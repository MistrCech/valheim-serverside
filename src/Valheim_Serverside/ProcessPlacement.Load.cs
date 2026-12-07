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
		// ---- load

		[DllImport("ntdll.dll")]
		private static extern int NtQuerySystemInformation(int informationClass, IntPtr information, int length, out int returnLength);

		// Busy share of each processor over the given time, or null if the system does not say.
		private static double[] Busy(int milliseconds)
		{
			ulong[,] first = Times();
			if (first == null)
			{
				return null;
			}
			Thread.Sleep(milliseconds);
			ulong[,] second = Times();
			if (second == null || second.GetLength(0) != first.GetLength(0))
			{
				return null;
			}
			double[] busy = new double[first.GetLength(0)];
			for (int cpu = 0; cpu < busy.Length; cpu++)
			{
				double total = second[cpu, 0] - first[cpu, 0];
				double idle = second[cpu, 1] - first[cpu, 1];
				busy[cpu] = total > 0 ? Math.Max(0, Math.Min(1, 1 - idle / total)) : 0;
			}
			return busy;
		}

		// Per processor: total time and idle time, in the system's own units.
		private static ulong[,] Times()
		{
			if (s_windows)
			{
				// SYSTEM_PROCESSOR_PERFORMANCE_INFORMATION: idle, kernel (with idle), user, ... 48 bytes each.
				int size = 48 * 64;
				IntPtr buffer = Marshal.AllocHGlobal(size);
				try
				{
					if (NtQuerySystemInformation(8, buffer, size, out int returned) != 0 || returned < 48)
					{
						return null;
					}
					int n = returned / 48;
					ulong[,] times = new ulong[n, 2];
					for (int i = 0; i < n; i++)
					{
						ulong idle = (ulong)Marshal.ReadInt64(buffer, 48 * i);
						ulong kernel = (ulong)Marshal.ReadInt64(buffer, 48 * i + 8);
						ulong user = (ulong)Marshal.ReadInt64(buffer, 48 * i + 16);
						times[i, 0] = kernel + user;
						times[i, 1] = idle;
					}
					return times;
				}
				finally
				{
					Marshal.FreeHGlobal(buffer);
				}
			}
			if (!File.Exists("/proc/stat"))
			{
				return null;
			}
			List<string> lines = File.ReadAllLines("/proc/stat").Where(l => l.StartsWith("cpu") && l.Length > 3 && char.IsDigit(l[3])).ToList();
			int count = lines.Select(l => int.Parse(l.Split(' ')[0].Substring(3))).DefaultIfEmpty(-1).Max() + 1;
			if (count <= 0)
			{
				return null;
			}
			ulong[,] linux = new ulong[count, 2];
			foreach (string line in lines)
			{
				string[] f = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
				int cpu = int.Parse(f[0].Substring(3));
				ulong[] v = f.Skip(1).Take(8).Select(x => ulong.Parse(x, CultureInfo.InvariantCulture)).ToArray();
				linux[cpu, 0] = v.Aggregate(0UL, (a, b) => a + b);
				linux[cpu, 1] = v[3] + (v.Length > 4 ? v[4] : 0); // idle + iowait
			}
			return linux;
		}
	}
}
