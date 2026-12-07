using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class WebMap
	{
		private static void Number(StringBuilder text, float value, string format)
		{
			text.Append(value.ToString(format, Inv));
		}

		private static void Quote(StringBuilder text, string value)
		{
			text.Append('"');
			foreach (char c in value ?? "")
			{
				switch (c)
				{
					case '"': text.Append("\\\""); break;
					case '\\': text.Append("\\\\"); break;
					case '\n': text.Append("\\n"); break;
					case '\r': text.Append("\\r"); break;
					case '\t': text.Append("\\t"); break;
					default:
						if (c < 0x20 || c == '\u2028' || c == '\u2029')
						{
							text.Append("\\u").Append(((int)c).ToString("x4", Inv));
						}
						else
						{
							text.Append(c);
						}
						break;
				}
			}
			text.Append('"');
		}

		private static string LiveJson()
		{
			bool onlyPublic = Configuration.webMapOnlyPublicPositions.Value;
			StringBuilder text = new StringBuilder(4096);
			// The id of the world, a string (a long does not survive a JavaScript number). Not the seed: that makes the whole world.
			text.Append("{\"v\":1,\"t\":").Append(Unix().ToString(Inv)).Append(",\"world\":\"").Append(ZNet.World.m_uid.ToString(Inv)).Append('"');
			text.Append(",\"time\":");
			Number(text, (float)ZNet.instance.GetTimeSeconds(), "0.0");
			int online = 0;
			StringBuilder players = new StringBuilder();
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (!peer.IsReady() || peer.m_characterID.IsNone())
				{
					continue;
				}
				online++;
				if (onlyPublic && !peer.m_publicRefPos)
				{
					continue;
				}
				Vector3 at = PositionOf(peer);
				players.Append(players.Length > 0 ? ",{\"n\":" : "{\"n\":");
				Quote(players, peer.m_playerName);
				players.Append(",\"x\":");
				Number(players, at.x, "0.0");
				players.Append(",\"y\":");
				Number(players, at.y, "0.0");
				players.Append(",\"z\":");
				Number(players, at.z, "0.0");
				players.Append('}');
			}
			text.Append(",\"online\":").Append(online.ToString(Inv)).Append(",\"players\":[").Append(players).Append("],\"portals\":[");
			string prefix = Configuration.webMapPortalPrefix.Value;
			bool first = true;
			if (!string.IsNullOrEmpty(prefix))
			{
				foreach (ZDOID id in WorldIndex.Portals)
				{
					ZDO portal = ZDOMan.instance.GetZDO(id);
					string tag = portal != null ? portal.GetString(ZDOVars.s_tag, "") : "";
					if (string.IsNullOrEmpty(tag) || !tag.StartsWith(prefix, StringComparison.Ordinal))
					{
						continue;
					}
					Vector3 at = portal.GetPosition();
					text.Append(first ? "{\"t\":" : ",{\"t\":");
					first = false;
					Quote(text, tag);
					text.Append(",\"x\":").Append(Mathf.RoundToInt(at.x).ToString(Inv)).Append(",\"z\":").Append(Mathf.RoundToInt(at.z).ToString(Inv)).Append('}');
				}
			}
			text.Append("],\"bases\":");
			if (!Configuration.webMapBases.Value || s_bases == null)
			{
				text.Append("null");
			}
			else
			{
				int min = Configuration.webMapBaseMinPieces.Value;
				text.Append("{\"cell\":").Append(Configuration.webMapBaseCell.Value.ToString(Inv)).Append(",\"min\":").Append(min.ToString(Inv)).Append(",\"cells\":[");
				first = true;
				foreach (KeyValuePair<long, int> cell in s_bases.Where(c => c.Value >= min).OrderBy(c => c.Key))
				{
					text.Append(first ? "{\"i\":" : ",{\"i\":").Append(CellI(cell.Key).ToString(Inv)).Append(",\"j\":").Append(CellJ(cell.Key).ToString(Inv)).Append(",\"n\":").Append(cell.Value.ToString(Inv)).Append('}');
					first = false;
				}
				text.Append("]}");
			}
			text.Append('}');
			return text.ToString();
		}

		private static long CellKey(int i, int j)
		{
			return unchecked(((long)i << 32) | (uint)j);
		}

		private static int CellI(long key)
		{
			return (int)(key >> 32);
		}

		private static int CellJ(long key)
		{
			return unchecked((int)(key & 0xFFFFFFFFL));
		}

		// The pieces that have a builder, counted per square, a slice of the world index per frame.
		private static void CountBases(float now)
		{
			if (!Configuration.webMapBases.Value)
			{
				return;
			}
			if (s_scanList == null)
			{
				if (now < s_nextBases || !WorldIndex.Ready())
				{
					return;
				}
				s_scanList = WorldIndex.Built;
				s_scanPos = 0;
				s_scanCells = new Dictionary<long, int>();
			}
			float cell = Mathf.Max(1, Configuration.webMapBaseCell.Value);
			int end = Math.Min(s_scanList.Count, s_scanPos + BasesPerFrame);
			s_scanWatch.Restart();
			for (; s_scanPos < end; s_scanPos++)
			{
				ZDO zdo = ZDOMan.instance.GetZDO(s_scanList[s_scanPos]);
				if (zdo == null || zdo.GetLong(ZDOVars.s_creator, 0L) == 0L)
				{
					continue;
				}
				Vector3 at = zdo.GetPosition();
				long key = CellKey(Mathf.FloorToInt(at.x / cell), Mathf.FloorToInt(at.z / cell));
				s_scanCells.TryGetValue(key, out int n);
				s_scanCells[key] = n + 1;
			}
			double ms = s_scanWatch.Elapsed.TotalMilliseconds;
			s_scanTotalMs += ms;
			s_scanWorstMs = Math.Max(s_scanWorstMs, ms);
			if (s_scanPos >= s_scanList.Count)
			{
				s_bases = s_scanCells;
				s_scanCells = null;
				s_nextBases = now + BasesEvery;
				if (!s_scanLogged)
				{
					s_scanLogged = true;
					int min = Configuration.webMapBaseMinPieces.Value;
					ServersidePlugin.logger.LogInfo($"Web map: counted {s_scanList.Count} index entries; {s_bases.Values.Sum()} pieces have a builder, in {s_bases.Count} square(s) of {cell:0} m, "
						+ $"{s_bases.Count(c => c.Value >= min)} of them with {min} or more; {s_scanTotalMs:0} ms in all, the worst frame {s_scanWorstMs:0.0} ms.");
				}
				s_scanList = null;
				s_scanTotalMs = 0;
				s_scanWorstMs = 0;
			}
		}

		private static string PlacesJson()
		{
			List<ZoneSystem.LocationInstance> all = ZoneSystem.instance.m_locationInstances.Values.Where(li => li.m_location != null).ToList();
			if (all.Count == 0)
			{
				return null;
			}
			StringBuilder text = new StringBuilder(all.Count * 70 + 512);
			text.Append("{\"v\":1,\"t\":").Append(Unix().ToString(Inv)).Append(",\"world\":\"").Append(ZNet.World.m_uid.ToString(Inv)).Append("\",\"seed\":").Append(ZNet.World.m_seed.ToString(Inv)).Append(",\"defeated\":[");
			bool first = true;
			foreach (string key in ZoneSystem.instance.GetGlobalKeys().Where(k => k.StartsWith("defeated_", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal))
			{
				text.Append(first ? "" : ",");
				first = false;
				Quote(text, key);
			}
			text.Append("],\"places\":[");
			first = true;
			foreach (ZoneSystem.LocationInstance li in all)
			{
				text.Append(first ? "{\"n\":" : ",{\"n\":");
				first = false;
				Quote(text, li.m_location.m_prefabName);
				text.Append(",\"x\":").Append(Mathf.RoundToInt(li.m_position.x).ToString(Inv)).Append(",\"z\":").Append(Mathf.RoundToInt(li.m_position.z).ToString(Inv));
				text.Append(",\"p\":").Append(li.m_placed ? '1' : '0').Append(",\"u\":").Append(li.m_location.m_unique ? '1' : '0');
				text.Append(",\"i\":").Append(li.m_location.m_iconPlaced ? '1' : '0').Append(",\"a\":").Append(li.m_location.m_iconAlways ? '1' : '0').Append('}');
			}
			text.Append("]}");
			return text.ToString();
		}
	}
}
