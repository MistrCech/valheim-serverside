using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class DeathLog
	{
		// ---- the death ----------------------------------------------------------------------------------------------------

		private static void Death(ZNetPeer peer, string source)
		{
			ZDO zdo = ZDOMan.instance.GetZDO(peer.m_characterID);
			if (zdo == null)
			{
				return;
			}
			State state = StateOf(peer.m_characterID);
			if (state.logged)
			{
				return;
			}
			state.logged = true;
			string[] fields = Verdict(peer, zdo, state, out string cause, out string detail);
			Append(string.Join(",", fields));
			ServersidePlugin.logger.LogInfo($"Death log: {Peers.CleanName(peer.m_playerName)} died: {cause}{(detail.Length > 0 ? " " + detail : "")} ({source})");
		}

		private static Hit Latest(State state, float now, float within, Func<Hit, bool> fits)
		{
			Hit best = null;
			foreach (Hit h in state.hits)
			{
				if (now - h.t <= within && fits(h) && (best == null || h.t >= best.t))
				{
					best = h;
				}
			}
			return best;
		}

		private static float GroundAt(Vector3 p)
		{
			if (ZoneSystem.instance != null && ZoneSystem.instance.GetGroundHeight(p, out float height))
			{
				return height;
			}
			return WorldGenerator.instance.GetHeight(p.x, p.z);
		}

		private static bool InWater(Sample s)
		{
			return s.pos.y <= ZoneSystem.instance.m_waterLevel + 0.3f && GroundAt(s.pos) <= s.pos.y - 1f;
		}

		private static string[] Verdict(ZNetPeer peer, ZDO zdo, State state, out string cause, out string detail)
		{
			float now = Time.time;
			Sample at = Take(zdo);
			List<Sample> all = new List<Sample>(state.samples);
			Sample before = all.Count > 0 ? all[all.Count - 1] : at;
			// what it was like before it died: the last sample the character was not dead in
			for (int i = all.Count - 1; i >= 0; i--)
			{
				if (!all[i].dead)
				{
					before = all[i];
					break;
				}
			}
			all.Add(at);
			Vector3 pos = at.pos;
			Heightmap.Biome biome = WorldGenerator.instance.GetBiome(pos);

			bool water = all.Count >= 2 ? InWater(all[all.Count - 1]) && InWater(all[all.Count - 2]) : InWater(at);
			float high = at.pos.y;
			foreach (Sample s in all)
			{
				if (now - s.t <= FallWindow && s.pos.y > high)
				{
					high = s.pos.y;
				}
			}
			float drop = Mathf.Max(0f, high - at.pos.y);

			string by = null, byId = null, token = null, hitName = null, effect = null;
			int? level = null;
			bool? boss = null;
			void FromHit(Hit h)
			{
				by = h.by;
				byId = h.kind == Kind.Player ? h.byId : null;
				if (h.kind == Kind.Creature)
				{
					token = h.token;
					level = h.level;
					boss = h.boss;
				}
				hitName = h.hitType;
			}

			Hit pvp = Latest(state, now, DirectSeconds, h => h.kind == Kind.Player);
			Hit creature = Latest(state, now, DirectSeconds, h => h.kind == Kind.Creature);
			Hit thing = Latest(state, now, DirectSeconds, h => h.kind == Kind.Object);
			Hit burn = Latest(state, now, FireSeconds, h => h.fire > 0f);
			Hit poison = Latest(state, now, PoisonSeconds, h => h.poison > 0f);
			Hit dot = burn == null ? poison : (poison == null || burn.t >= poison.t ? burn : poison);

			if (pvp != null)
			{
				cause = "player";
				FromHit(pvp);
			}
			else if (creature != null)
			{
				cause = "creature";
				FromHit(creature);
			}
			else if (thing != null)
			{
				cause = "object";
				hitName = thing.hitType;
			}
			else if (Mathf.Sqrt(pos.x * pos.x + pos.z * pos.z) >= EdgeMetres)
			{
				cause = "edge";
			}
			else if (water && biome == Heightmap.Biome.AshLands)
			{
				cause = "boiled";
			}
			else if (water)
			{
				cause = "drowned";
			}
			else if (drop >= FallMetres)
			{
				cause = "fall";
			}
			else if (dot != null)
			{
				cause = "dot";
				effect = dot == burn ? "fire" : "poison";
				FromHit(dot);
			}
			else if (biome == Heightmap.Biome.AshLands && ZoneSystem.instance.IsLava(pos))
			{
				cause = "lava";
			}
			else if (biome == Heightmap.Biome.Mountain || biome == Heightmap.Biome.DeepNorth)
			{
				cause = "frozen";
			}
			else
			{
				cause = "unknown";
			}

			List<string> recent = new List<string>();
			List<Hit> byTime = new List<Hit>(state.hits);
			byTime.Sort((a, b) => b.t.CompareTo(a.t));
			foreach (Hit h in byTime)
			{
				if (now - h.t > RecentSeconds || recent.Count >= 5)
				{
					continue;
				}
				string label = h.by ?? h.hitType;
				if (!recent.Contains(label))
				{
					recent.Add(label);
				}
			}

			detail = cause == "dot" ? effect + (by != null ? " " + by : (hitName != null ? " " + hitName : "")) : (by ?? hitName ?? "");

			CultureInfo c = CultureInfo.InvariantCulture;
			StringBuilder list = new StringBuilder("[");
			for (int i = 0; i < recent.Count; i++)
			{
				list.Append(i > 0 ? "," : "").Append(Json(recent[i]));
			}
			list.Append(']');
			return new[]
			{
				"{\"time\":" + Json(DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", c)),
				"\"player\":" + Json(peer.m_playerName),
				"\"id\":" + Json(AccountOf(peer)),
				"\"cause\":" + Json(cause),
				"\"by\":" + Json(by),
				"\"byId\":" + Json(byId),
				"\"name\":" + Json(token),
				"\"level\":" + (level.HasValue ? level.Value.ToString(c) : "null"),
				"\"boss\":" + (boss.HasValue ? (boss.Value ? "true" : "false") : "null"),
				"\"hit\":" + Json(hitName),
				"\"effect\":" + Json(effect),
				"\"fell\":" + drop.ToString("0.0", c),
				"\"water\":" + (water ? "true" : "false"),
				"\"biome\":" + Json(biome.ToString()),
				"\"health\":" + Number(before.health),
				"\"stamina\":" + Number(before.stamina),
				"\"recent\":" + list,
				"\"pos\":[" + Mathf.RoundToInt(pos.x).ToString(c) + "," + Mathf.RoundToInt(pos.y).ToString(c) + "," + Mathf.RoundToInt(pos.z).ToString(c) + "]}"
			};
		}

		private static string Number(float value)
		{
			return value < 0f ? "null" : value.ToString("0.0", CultureInfo.InvariantCulture);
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

		// <world>.deaths.log next to the world save, as GuardLog finds its file; UTF-8, LF.
		private static void Append(string line)
		{
			try
			{
				if (s_path == null)
				{
					if (ZNet.World == null)
					{
						return;
					}
					s_path = Path.Combine(SaveSystem.GetWorldsSaveRootPath(ZNet.World.m_fileSource), ZNet.World.m_name + ".deaths.log");
				}
				File.AppendAllText(s_path, line + "\n", new UTF8Encoding(false));
			}
			catch (Exception e)
			{
				ServersidePlugin.logger.LogWarning($"Death log: {e.Message}");
			}
		}
	}
}
