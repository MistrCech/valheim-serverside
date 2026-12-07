using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Valheim_Serverside
{
	/*
		Which processors the server runs on, and at what priority.

		A game server often shares its host, and the operating system moves its threads freely over
		every core. On a chiplet CPU (AMD EPYC, Ryzen) the cores sit on separate dies, each with its
		own L3 cache and, on the first EPYC generation, its own memory controller: a thread moved to
		another die starts with a cold cache and reads its memory over the fabric. Keeping the whole
		process on one chiplet avoids that.

		The chiplets are read from the operating system's own topology, in this order: processor dies
		(Windows: GetLogicalProcessorInformationEx RelationProcessorDie; Linux: /sys topology die_id),
		else NUMA nodes when there is more than one, else the processors sharing an L3 cache -- never
		a group that spans two chiplets. "auto" takes the chiplet that was least busy over one second
		at startup; a list ("16-31,48") takes those processors. When the system reports nothing
		usable, nothing changes.

		Windows applies the mask to the whole process (SetProcessAffinityMask): every thread, also
		later ones, stays within it. Linux sets it on every thread there is (sched_setaffinity per
		thread); threads created later inherit their creator's, and the few that set their own are
		moved back 30 s and 5 min after startup. Processor groups beyond the first 64 processors are
		not used.
	*/
	public static partial class ProcessPlacement
	{
		private static readonly bool s_windows = Environment.OSVersion.Platform == PlatformID.Win32NT;

		// Called once at startup; "auto" is measured on a background thread so startup does not wait.
		public static void Apply(string affinity, string priority, Action<string> log)
		{
			affinity = (affinity ?? "").Trim();
			priority = (priority ?? "").Trim();
			if (priority.Length > 0 && !priority.Equals("Normal", StringComparison.OrdinalIgnoreCase))
			{
				try
				{
					log(SetPriority(priority));
				}
				catch (Exception e)
				{
					log("Process priority failed, left as it was: " + e.Message);
				}
			}
			if (affinity.Length == 0)
			{
				return;
			}
			if (affinity.Equals("auto", StringComparison.OrdinalIgnoreCase))
			{
				new Thread(() =>
				{
					try
					{
						log(PlaceOnChiplet(out ulong placed));
						KeepPlaced(placed, log);
					}
					catch (Exception e)
					{
						log("Processor placement failed, left as it was: " + e.Message);
					}
				}) { IsBackground = true, Name = "ProcessPlacement" }.Start();
				return;
			}
			try
			{
				ulong mask = ParseList(affinity, strict: true);
				ulong all = AllProcessors();
				if (all != 0 && (mask & ~all) != 0)
				{
					log($"Processor placement: '{affinity}' names processors this system does not have ({Describe(all)}); left as it was.");
					return;
				}
				bool set = SetAffinity(mask);
				log(set ? $"Processor placement: processors {Describe(mask)}, as configured." : "Processor placement: the system refused the affinity; left as it was.");
				if (set && !s_windows)
				{
					new Thread(() => KeepPlaced(mask, log)) { IsBackground = true, Name = "ProcessPlacement" }.Start();
				}
			}
			catch (Exception e)
			{
				log($"Processor placement: '{affinity}' cannot be used ({e.Message}); left as it was.");
			}
		}

		/*
			Linux only: a thread that sets its own processors keeps them (Steam's starts three such
			threads a few seconds after the plugin has run), so the setting is checked again 30 s and
			5 min after startup and any thread off it is moved back. Windows needs none of this: no
			thread can run outside its process's mask.
		*/
		private static void KeepPlaced(ulong mask, Action<string> log)
		{
			if (s_windows || mask == 0)
			{
				return;
			}
			foreach (int seconds in new[] { 30, 270 })
			{
				Thread.Sleep(seconds * 1000);
				int moved = 0;
				ulong[] current = new ulong[16];
				foreach (int tid in EveryThread())
				{
					Array.Clear(current, 0, current.Length);
					// Only a thread allowed onto processors outside the mask; one kept to some of them chose that itself.
					if (sched_getaffinity(tid, new IntPtr(8 * current.Length), current) == 0 && (current[0] & ~mask) != 0
						&& sched_setaffinity(tid, new IntPtr(8), new[] { mask }) == 0)
					{
						moved++;
					}
				}
				if (moved > 0)
				{
					log($"Processor placement: {moved} thread(s) started since with processors of their own, moved back to {Describe(mask)}.");
				}
			}
		}

		private static string PlaceOnChiplet(out ulong placed)
		{
			placed = 0;
			string source;
			List<ulong> chiplets = Chiplets(out source);
			// Processors the process was already kept off (started with an affinity) stay out of it.
			ulong allowed = Allowed();
			if (chiplets != null && allowed != 0)
			{
				chiplets = chiplets.Select(c => c & allowed).Where(c => c != 0).Distinct().ToList();
			}
			if (chiplets == null || chiplets.Count < 2)
			{
				return $"Processor placement: the system reports {(chiplets == null ? "no" : "one")} chiplet ({source}{(allowed != 0 && allowed != AllProcessors() ? $", of processors {Describe(allowed)} it may use" : "")}); left as it was.";
			}
			double[] busy = Busy(1000);
			if (busy == null)
			{
				return "Processor placement: the system does not say how busy its processors are; left as it was.";
			}
			int best = -1;
			double bestBusy = double.MaxValue;
			for (int i = 0; i < chiplets.Count; i++)
			{
				double b = Average(busy, chiplets[i]);
				// Ties go to the later chiplet: the first one usually also handles the system's interrupts.
				if (b <= bestBusy)
				{
					bestBusy = b;
					best = i;
				}
			}
			ulong mask = chiplets[best];
			if (!SetAffinity(mask))
			{
				return "Processor placement: the system refused the affinity; left as it was.";
			}
			placed = mask;
			return $"Processor placement: chiplet {best + 1} of {chiplets.Count} ({source}), processors {Describe(mask)}, {100 * bestBusy:0}% busy over 1 s, the least of {chiplets.Count}.";
		}

		private static double Average(double[] busy, ulong mask)
		{
			double sum = 0;
			int n = 0;
			for (int cpu = 0; cpu < 64 && cpu < busy.Length; cpu++)
			{
				if ((mask & (1UL << cpu)) != 0)
				{
					sum += busy[cpu];
					n++;
				}
			}
			return n > 0 ? sum / n : 1;
		}
	}
}
