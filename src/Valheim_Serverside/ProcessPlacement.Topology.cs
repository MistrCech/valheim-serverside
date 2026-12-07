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
		// ---- topology

		private static List<ulong> Chiplets(out string source)
		{
			List<ulong> found;
			if (s_windows)
			{
				found = WindowsGroups(RelationProcessorDie, 0);
				if (Several(found)) { source = "processor dies"; return found; }
				found = WindowsGroups(RelationNumaNode, 0);
				if (Several(found)) { source = "NUMA nodes"; return found; }
				found = WindowsGroups(RelationCache, 3);
				source = "processors sharing an L3 cache";
				return found;
			}
			found = LinuxDies();
			if (Several(found)) { source = "processor dies"; return found; }
			found = LinuxList("/sys/devices/system/node", "node", "cpulist");
			if (Several(found)) { source = "NUMA nodes"; return found; }
			found = LinuxL3();
			source = "processors sharing an L3 cache";
			return found;
		}

		private static bool Several(List<ulong> groups) => groups != null && groups.Distinct().Count() > 1;

		private const int RelationNumaNode = 1, RelationCache = 2, RelationProcessorDie = 5;

		[DllImport("kernel32.dll", SetLastError = true)]
		private static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint returnedLength);

		// The processor-group-0 masks of every record of that kind (for caches: of that level).
		private static List<ulong> WindowsGroups(int relationship, int cacheLevel)
		{
			uint length = 0;
			GetLogicalProcessorInformationEx(relationship, IntPtr.Zero, ref length);
			if (length == 0)
			{
				return null;
			}
			IntPtr buffer = Marshal.AllocHGlobal((int)length);
			try
			{
				if (!GetLogicalProcessorInformationEx(relationship, buffer, ref length))
				{
					return null;
				}
				List<ulong> masks = new List<ulong>();
				for (int offset = 0; offset + 8 <= length;)
				{
					IntPtr record = IntPtr.Add(buffer, offset);
					int kind = Marshal.ReadInt32(record, 0);
					int size = Marshal.ReadInt32(record, 4);
					if (size <= 0)
					{
						break;
					}
					if (kind == relationship && (kind != RelationCache || Marshal.ReadByte(record, 8) == cacheLevel))
					{
						// GroupCount and the GROUP_AFFINITY array: after 22 bytes for a processor or NUMA record, 30 for a cache.
						int countAt = kind == RelationCache ? 38 : 30;
						int groups = Math.Max(1, (int)Marshal.ReadInt16(record, countAt));
						ulong mask = 0;
						for (int g = 0; g < groups; g++)
						{
							int at = countAt + 2 + 16 * g;
							if (Marshal.ReadInt16(record, at + 8) == 0)
							{
								mask |= (ulong)Marshal.ReadInt64(record, at);
							}
						}
						if (mask != 0)
						{
							masks.Add(mask);
						}
					}
					offset += size;
				}
				return masks;
			}
			finally
			{
				Marshal.FreeHGlobal(buffer);
			}
		}

		private static List<ulong> LinuxDies()
		{
			Dictionary<string, ulong> dies = new Dictionary<string, ulong>();
			foreach (int cpu in LinuxCpus())
			{
				string topology = $"/sys/devices/system/cpu/cpu{cpu}/topology/";
				if (!File.Exists(topology + "die_id"))
				{
					return null;
				}
				string die = File.ReadAllText(topology + "die_id").Trim();
				string key = File.ReadAllText(topology + "physical_package_id").Trim() + "/" + die;
				dies[key] = (dies.TryGetValue(key, out ulong m) ? m : 0) | (cpu < 64 ? 1UL << cpu : 0);
			}
			return dies.Values.ToList();
		}

		private static List<ulong> LinuxL3()
		{
			HashSet<ulong> groups = new HashSet<ulong>();
			foreach (int cpu in LinuxCpus())
			{
				string cache = $"/sys/devices/system/cpu/cpu{cpu}/cache";
				if (!Directory.Exists(cache))
				{
					continue;
				}
				foreach (string index in Directory.GetDirectories(cache, "index*"))
				{
					if (File.Exists(index + "/level") && File.ReadAllText(index + "/level").Trim() == "3")
					{
						groups.Add(ParseList(File.ReadAllText(index + "/shared_cpu_list").Trim()));
					}
				}
			}
			return groups.ToList();
		}

		private static List<ulong> LinuxList(string dir, string prefix, string file)
		{
			if (!Directory.Exists(dir))
			{
				return null;
			}
			return Directory.GetDirectories(dir, prefix + "*")
				.Where(d => File.Exists(Path.Combine(d, file)))
				.Select(d => ParseList(File.ReadAllText(Path.Combine(d, file)).Trim()))
				.Where(m => m != 0).ToList();
		}

		// The processors that are online (an offline one has no topology and cannot be used).
		private static IEnumerable<int> LinuxCpus()
		{
			IEnumerable<int> all = Directory.GetDirectories("/sys/devices/system/cpu", "cpu*")
				.Select(d => Path.GetFileName(d).Substring(3))
				.Where(n => n.Length > 0 && n.All(char.IsDigit))
				.Select(int.Parse).OrderBy(n => n);
			const string online = "/sys/devices/system/cpu/online";
			if (!File.Exists(online))
			{
				return all;
			}
			ulong mask = ParseList(File.ReadAllText(online).Trim());
			return all.Where(cpu => cpu >= 64 || (mask & (1UL << cpu)) != 0);
		}
	}
}
