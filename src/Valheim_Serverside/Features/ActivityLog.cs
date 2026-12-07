using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	/*
		What the players do, one JSON line at a time, in <world>.activity/<yyyy-MM-dd>.jsonl (UTC days, kept for Days days; docs/ACTIVITYLOG.md has every line).

		A reader only: nothing is dropped, nothing is changed. It sees what the server sees, which is a good deal, but not everything: a player's game
		simulates the creatures around it, so its hits on them never pass the server. What the server does get is the write of the creature's health into
		its ZDO (in ZDOMan.RPC_ZDOData, from the game that owns the creature), and that is the "mobhp" line: every drop of a creature's health, and whose
		game wrote it.

		Off, nothing of this runs: no patch is applied (they are the nested classes, applied only for an enabled feature), no tick does anything, no folder is made.
	*/
	public partial class ActivityLog : IFeature
	{
		public bool FeatureEnabled()
		{
			return Configuration.activityLogEnabled.Value;
		}

		private const float PollSeconds = 1f;
		private const float JumpMetres = 40f, AfkMetres = 0.5f, AfkSeconds = 60f, AggregateSeconds = 60f;
		private const float ForgetSeconds = 300f, NearMetres = 40f, RagdollMetres = 6f, RagdollGrace = 2f;
		private const int MaxTracked = 5000, MaxBuffered = 200000;

		private static readonly int s_rpcDamage = "RPC_Damage".GetStableHashCode();
		private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
		private static readonly Regex s_fileName = new Regex(@"^\d{4}-\d{2}-\d{2}\.jsonl$", RegexOptions.Compiled);
		private static readonly UTF8Encoding s_utf8 = new UTF8Encoding(false);

		private static int s_errors;
		private static bool s_started, s_quitHooked;
		private static float s_next;
		private static string s_dir, s_today;

		// the line being built, and the lines waiting for the next flush (each with the UTC day of its own t)
		private static readonly StringBuilder s_b = new StringBuilder(512);
		private static string s_ev;
		private static readonly List<string> s_buf = new List<string>();
		private static readonly List<string> s_bufDay = new List<string>();
		private static int s_dropped;
		private static string s_capDay;
		private static long s_capBytes;
		private static bool s_capHit;
		private static float s_nextWarn;

		private static bool On()
		{
			return Configuration.activityLogEnabled.Value && ZNet.instance != null && ZNet.instance.IsServer();
		}

		private static void Fault(Exception e)
		{
			if (s_errors++ < 20)
			{
				ServersidePlugin.logger.LogWarning($"Activity log: {e}");
			}
		}

		// ---- people -------------------------------------------------------------------------------------------------------

		// The account id as the guard log writes it (AntiCheat.Who: <name> (<id>, character <n>)).
		private static string AccountOf(ZNetPeer peer)
		{
			return peer != null && peer.m_socket != null ? peer.m_socket.GetHostName() : "?";
		}

		// The peer's own character: the id carries the session of the game that plays it (what another game made says nothing about this one).
		private static bool Own(ZNetPeer peer)
		{
			return peer != null && !peer.m_characterID.IsNone() && peer.m_characterID.UserID == peer.m_uid;
		}

		// The character number the guard log writes after "character" (AntiCheat.PlayerId); 0 when there is none yet.
		private static long PlayerId(ZNetPeer peer)
		{
			if (!Own(peer))
			{
				return 0L;
			}
			ZDO character = ZDOMan.instance.GetZDO(peer.m_characterID);
			return character != null ? character.GetLong(ZDOVars.s_playerID, 0L) : 0L;
		}

		private static ZNetPeer PeerOfCharacter(ZDOID id)
		{
			if (id.IsNone())
			{
				return null;
			}
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (peer != null && Own(peer) && peer.m_characterID == id)
				{
					return peer;
				}
			}
			return null;
		}

		private static string Clean(string name)
		{
			if (string.IsNullOrEmpty(name))
			{
				return "?";
			}
			char[] c = name.ToCharArray();
			for (int i = 0; i < c.Length; i++)
			{
				if (char.IsControl(c[i]) || c[i] == '\u2028' || c[i] == '\u2029')
				{
					c[i] = ' ';
				}
			}
			return new string(c);
		}

		// ---- what is written ----------------------------------------------------------------------------------------------

		private static StringBuilder Begin(string ev)
		{
			s_ev = ev;
			s_b.Clear();
			return s_b.Append("{\"t\":\"").Append(DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", Inv)).Append("\",\"ev\":\"").Append(ev).Append('"');
		}

		private static string Num(float value)
		{
			return float.IsNaN(value) || float.IsInfinity(value) ? "null" : value.ToString("0.0", Inv);
		}

		private static string Vec(Vector3 v)
		{
			return "[" + Num(v.x) + "," + Num(v.y) + "," + Num(v.z) + "]";
		}

		private static StringBuilder Str(StringBuilder b, string key, string value)
		{
			return b.Append(",\"").Append(key).Append("\":").Append(Json(value));
		}

		private static StringBuilder Raw(StringBuilder b, string key, string json)
		{
			return b.Append(",\"").Append(key).Append("\":").Append(json);
		}

		private static StringBuilder Flt(StringBuilder b, string key, float value)
		{
			return b.Append(",\"").Append(key).Append("\":").Append(Num(value));
		}

		private static StringBuilder Int(StringBuilder b, string key, long value)
		{
			return b.Append(",\"").Append(key).Append("\":").Append(value.ToString(Inv));
		}

		private static StringBuilder Bool(StringBuilder b, string key, bool value)
		{
			return b.Append(",\"").Append(key).Append("\":").Append(value ? "true" : "false");
		}

		// The player fields of a line: p, acc, pid.
		private static StringBuilder Who(StringBuilder b, ZNetPeer peer, long pid)
		{
			Str(b, "p", Clean(peer.m_playerName));
			Str(b, "acc", AccountOf(peer));
			return pid != 0L ? Int(b, "pid", pid) : Raw(b, "pid", "null");
		}

		// The line is complete: queued for the next flush, unless the day's file is over its size.
		private static void End()
		{
			string ev = s_ev;
			string line = s_b.Append('}').ToString();
			Queue(ev, line);
		}

		private static bool AllowedAfterCap(string ev)
		{
			return ev == "start" || ev == "join" || ev == "leave" || ev == "spawn" || ev == "died" || ev == "mobend" || ev == "guard" || ev == "cap";
		}

		private static void Queue(string ev, string line)
		{
			string day = line.Substring(6, 10);
			if (day != s_capDay)
			{
				// a new day's file: its size so far is what is on disk
				s_capDay = day;
				s_capBytes = 0L;
				s_capHit = false;
				try
				{
					FileInfo info = new FileInfo(DayFile(day));
					if (info.Exists)
					{
						s_capBytes = info.Length;
					}
				}
				catch (Exception)
				{
				}
			}
			if (s_capHit && !AllowedAfterCap(ev))
			{
				return;
			}
			if (s_buf.Count >= MaxBuffered)
			{
				s_dropped++;
				return;
			}
			s_buf.Add(line);
			s_bufDay.Add(day);
			s_capBytes += s_utf8.GetByteCount(line) + 1;
			double max = Configuration.activityLogMaxMegabytes.Value * 1048576.0;
			if (!s_capHit && max > 0.0 && s_capBytes >= max)
			{
				s_capHit = true;
				Begin("cap");
				Raw(s_b, "mb", Configuration.activityLogMaxMegabytes.Value.ToString("0.###", Inv));
				Int(s_b, "bytes", s_capBytes);
				Str(s_b, "day", day);
				End();
			}
		}

		private static string DayFile(string day)
		{
			return Path.Combine(s_dir, day + ".jsonl");
		}

		// Appended once a second, at a save and at shutdown: open, append, close, so nothing keeps a file open.
		private static void Flush()
		{
			if (s_buf.Count == 0 || s_dir == null)
			{
				return;
			}
			try
			{
				Directory.CreateDirectory(s_dir);
				StringBuilder text = new StringBuilder();
				string day = s_bufDay[0];
				for (int i = 0; i < s_buf.Count; i++)
				{
					if (s_bufDay[i] != day)
					{
						File.AppendAllText(DayFile(day), text.ToString(), s_utf8);
						text.Clear();
						day = s_bufDay[i];
					}
					text.Append(s_buf[i]).Append('\n');
				}
				File.AppendAllText(DayFile(day), text.ToString(), s_utf8);
				s_buf.Clear();
				s_bufDay.Clear();
			}
			catch (Exception e)
			{
				// the lines stay for the next try; a folder that cannot be written does not fill the memory
				if (Time.realtimeSinceStartup >= s_nextWarn)
				{
					s_nextWarn = Time.realtimeSinceStartup + 300f;
					ServersidePlugin.logger.LogWarning($"Activity log: could not write {s_dir}: {e.Message}");
				}
			}
		}

		// A JSON string (or null): quotes, backslashes and control characters escaped, so a name cannot break the line; a lone surrogate is written as an escape.
		private static string Json(string text)
		{
			if (text == null)
			{
				return "null";
			}
			StringBuilder b = new StringBuilder(text.Length + 2);
			b.Append('"');
			for (int i = 0; i < text.Length; i++)
			{
				char ch = text[i];
				switch (ch)
				{
					case '"': b.Append("\\\""); break;
					case '\\': b.Append("\\\\"); break;
					case '\n': b.Append("\\n"); break;
					case '\r': b.Append("\\r"); break;
					case '\t': b.Append("\\t"); break;
					default:
						bool pair = char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
						if (pair)
						{
							b.Append(ch).Append(text[++i]);
						}
						else if (ch < 0x20 || ch == 0x7f || ch == '\u2028' || ch == '\u2029' || char.IsSurrogate(ch) || char.IsControl(ch))
						{
							b.Append("\\u").Append(((int)ch).ToString("x4"));
						}
						else
						{
							b.Append(ch);
						}
						break;
				}
			}
			return b.Append('"').ToString();
		}
	}
}
