using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Valheim_Serverside
{
	public static partial class ProcessPlacement
	{
		// ---- applying

		[DllImport("kernel32.dll")]
		private static extern IntPtr GetCurrentProcess();

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool SetProcessAffinityMask(IntPtr process, UIntPtr mask);

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool GetProcessAffinityMask(IntPtr process, out UIntPtr processMask, out UIntPtr systemMask);

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool SetPriorityClass(IntPtr process, uint priorityClass);

		[DllImport("libc", SetLastError = true)]
		private static extern int sched_setaffinity(int pid, IntPtr cpusetsize, ulong[] mask);

		[DllImport("libc", SetLastError = true)]
		private static extern int setpriority(int which, int who, int prio);

		[DllImport("libc", SetLastError = true)]
		private static extern int sched_getaffinity(int pid, IntPtr cpusetsize, ulong[] mask);

		// The processors this process may run on now (the first 64), or 0 if the system does not say.
		private static ulong Allowed()
		{
			if (s_windows)
			{
				return GetProcessAffinityMask(GetCurrentProcess(), out UIntPtr process, out _) ? (ulong)process : 0;
			}
			ulong[] mask = new ulong[16];
			return sched_getaffinity(0, new IntPtr(8 * mask.Length), mask) == 0 ? mask[0] : 0;
		}

		private static ulong AllProcessors()
		{
			if (s_windows)
			{
				return GetProcessAffinityMask(GetCurrentProcess(), out _, out UIntPtr system) ? (ulong)system : 0;
			}
			return LinuxCpus().Where(c => c < 64).Aggregate(0UL, (m, c) => m | 1UL << c);
		}

		private static bool SetAffinity(ulong mask)
		{
			if (s_windows)
			{
				return SetProcessAffinityMask(GetCurrentProcess(), new UIntPtr(mask));
			}
			bool any = false;
			foreach (int tid in EveryThread())
			{
				if (sched_setaffinity(tid, new IntPtr(8), new[] { mask }) == 0)
				{
					any = true;
				}
			}
			return any;
		}

		/*
			Every thread of this process, each once. A thread started meanwhile by one not yet reached
			would keep the old setting, so the list is read again until a pass finds no new thread.
		*/
		private static IEnumerable<int> EveryThread()
		{
			HashSet<int> seen = new HashSet<int>();
			for (int pass = 0; pass < 20; pass++)
			{
				bool found = false;
				foreach (string task in Directory.GetDirectories("/proc/self/task"))
				{
					if (int.TryParse(Path.GetFileName(task), out int tid) && seen.Add(tid))
					{
						found = true;
						yield return tid;
					}
				}
				if (!found)
				{
					yield break;
				}
			}
		}

		private static string SetPriority(string priority)
		{
			if (s_windows)
			{
				uint value;
				switch (priority.ToLowerInvariant())
				{
					case "abovenormal": value = 0x8000; break;
					case "high": value = 0x80; break;
					default: return $"Process priority: '{priority}' is not Normal, AboveNormal or High; left as it was.";
				}
				return SetPriorityClass(GetCurrentProcess(), value) ? $"Process priority: {priority}." : "Process priority: the system refused it; left as it was.";
			}
			int nice;
			switch (priority.ToLowerInvariant())
			{
				case "abovenormal": nice = -5; break;
				case "high": nice = -10; break;
				default: return $"Process priority: '{priority}' is not Normal, AboveNormal or High; left as it was.";
			}
			int done = 0, tasks = 0;
			foreach (int tid in EveryThread())
			{
				tasks++;
				if (setpriority(0, tid, nice) == 0)
				{
					done++;
				}
			}
			return done > 0 ? $"Process priority: {priority} (nice {nice}) on {done} of {tasks} thread(s)." : "Process priority: the system refused it (raising priority on Linux needs CAP_SYS_NICE); left as it was.";
		}

		// ---- processor lists

		/*
			"0-7,16,32-39" -> mask. The system's own lists may name processors 64 and above, which are
			left out; a list from the config (strict) must be well-formed and name only processors 0-63.
		*/
		public static ulong ParseList(string list, bool strict = false)
		{
			ulong mask = 0;
			foreach (string part in list.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
			{
				string[] range = part.Trim().Split('-');
				if (range.Length > 2)
				{
					throw new FormatException($"'{part.Trim()}' is not a processor or a range of them");
				}
				int from = int.Parse(range[0].Trim(), CultureInfo.InvariantCulture);
				int to = range.Length > 1 ? int.Parse(range[1].Trim(), CultureInfo.InvariantCulture) : from;
				if (strict && (from > to || to > 63))
				{
					throw new FormatException(from > to ? $"'{part.Trim()}' runs backwards" : $"'{part.Trim()}' goes past processor 63, the last one this can use");
				}
				for (int cpu = from; cpu <= to && cpu < 64; cpu++)
				{
					mask |= 1UL << cpu;
				}
			}
			if (strict && mask == 0)
			{
				throw new FormatException("it names no processor");
			}
			return mask;
		}

		public static string Describe(ulong mask)
		{
			List<string> parts = new List<string>();
			for (int cpu = 0; cpu < 64; cpu++)
			{
				if ((mask & (1UL << cpu)) == 0)
				{
					continue;
				}
				int end = cpu;
				while (end + 1 < 64 && (mask & (1UL << (end + 1))) != 0)
				{
					end++;
				}
				parts.Add(end > cpu ? $"{cpu}-{end}" : cpu.ToString());
				cpu = end;
			}
			return parts.Count > 0 ? string.Join(",", parts) : "none";
		}
	}
}
