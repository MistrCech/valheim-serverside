using System;
using System.Diagnostics;

namespace Valheim_Serverside
{
	/*
		Warnings about a fault that can come back every frame: the first few are written, the rest are only counted, and
		a quarter of an hour later the count starts again -- so a fault that lasts does not fill the log, and one that comes
		back the next day is not silent. Safe from any thread (it does not read Unity's clock).
	*/
	public sealed class FaultLog
	{
		private readonly string m_label;
		private readonly int m_max;
		private readonly long m_window;
		private readonly object m_lock = new object();
		private long m_since;
		private int m_count;

		public FaultLog(string label, int max = 20, int windowSeconds = 900)
		{
			m_label = label;
			m_max = max;
			m_window = windowSeconds * Stopwatch.Frequency;
			m_since = Stopwatch.GetTimestamp();
		}

		public void Warn(Exception e)
		{
			Warn(null, e);
		}

		public void Warn(string what, Exception e)
		{
			string text = e != null ? e.ToString() : "";
			Warn(string.IsNullOrEmpty(what) ? text : $"{what}: {text}");
		}

		public void Warn(string line)
		{
			Write(line, false);
		}

		// The same count for a line that is not a fault, only one a player's game can cause as often as it likes.
		public void Info(string line)
		{
			Write(line, true);
		}

		private void Write(string line, bool info)
		{
			int count, missed = 0;
			lock (m_lock)
			{
				long now = Stopwatch.GetTimestamp();
				if (now - m_since > m_window)
				{
					missed = Math.Max(0, m_count - m_max);
					m_since = now;
					m_count = 0;
				}
				count = ++m_count;
			}
			if (missed > 0)
			{
				ServersidePlugin.logger.LogWarning($"{m_label}: {missed} more warning(s) were not written in the last {m_window / Stopwatch.Frequency / 60} minutes");
			}
			if (count > m_max)
			{
				return;
			}
			string text = $"{m_label}: {line}{(count == m_max ? " (the next ones are only counted)" : "")}";
			if (info)
			{
				ServersidePlugin.logger.LogInfo(text);
			}
			else
			{
				ServersidePlugin.logger.LogWarning(text);
			}
		}
	}
}
