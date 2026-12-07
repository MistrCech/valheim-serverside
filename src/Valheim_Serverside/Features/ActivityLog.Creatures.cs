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
	public partial class ActivityLog
	{
		// ---- creatures: the health a player's game takes off what it owns ------------------------------------------------------

		private sealed class Track
		{
			public int prefab, level, n;
			public float first, lastDrop, total, big, lastHp, hpmax;
			public bool boss;
			public Vector3 pos;
			public float goneAt = -1f;
			public readonly Dictionary<string, float> by = new Dictionary<string, float>();
		}

		private static readonly Dictionary<ZDOID, Track> s_tracked = new Dictionary<ZDOID, Track>();
		private static readonly List<ZDOID> s_ended = new List<ZDOID>();
		private static readonly List<ZDO> s_found = new List<ZDO>();

		// While RPC_ZDOData of a player's game is handled: who sent it, and the ZDO whose health was read before it was written / the one it created.
		private static ZNetPeer s_from;
		private static ZDO s_hpZdo, s_created;
		private static float s_hp0;

		private static float CreatureHealth(ZDO z, CreatureInfo c)
		{
			float h = z.GetFloat(ZDOVars.s_health, -1f);
			return h >= 0f ? h : z.GetFloat(ZDOVars.s_maxHealth, c.health);
		}

		[HarmonyPatch(typeof(ZDOMan), "RPC_ZDOData")]
		public static class ZDOMan_RPC_ZDOData_Patch
		{
			static void Prefix(ZRpc rpc)
			{
				s_from = null;
				s_hpZdo = null;
				s_created = null;
				if (!Configuration.activityLogEnabled.Value)
				{
					return;
				}
				try
				{
					s_from = On() && s_started ? ZNet.instance.GetPeer(rpc) : null;
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}

			static void Finalizer()
			{
				s_from = null;
				s_hpZdo = null;
				s_created = null;
			}
		}

		[HarmonyPatch(typeof(ZDOMan), "CreateNewZDO", typeof(ZDOID), typeof(Vector3), typeof(int))]
		public static class ZDOMan_CreateNewZDO_Patch
		{
			static void Postfix(ZDO __result)
			{
				if (s_from != null)
				{
					s_created = __result;
				}
			}
		}

		// The hot path: it returns at once unless a player's game is being handled and the ZDO is a creature's.
		[HarmonyPatch(typeof(ZDO), "Deserialize", typeof(ZPackage))]
		public static class ZDO_Deserialize_Patch
		{
			static void Prefix(ZDO __instance)
			{
				s_hpZdo = null;
				if (s_from == null || s_creatures == null)
				{
					return;
				}
				try
				{
					if (s_creatures.TryGetValue(__instance.GetPrefab(), out CreatureInfo c))
					{
						s_hp0 = CreatureHealth(__instance, c);
						s_hpZdo = __instance;
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}

			static void Postfix(ZDO __instance)
			{
				if (s_hpZdo == null && s_created == null)
				{
					return;
				}
				ZNetPeer from = s_from;
				bool measured = s_hpZdo == __instance;
				bool created = s_created == __instance;
				s_hpZdo = null;
				if (created)
				{
					s_created = null;
				}
				if (from == null)
				{
					return;
				}
				try
				{
					if (measured && s_creatures.TryGetValue(__instance.GetPrefab(), out CreatureInfo c))
					{
						float hp1 = CreatureHealth(__instance, c);
						if (s_hp0 > 0f && hp1 < s_hp0 - 0.01f)
						{
							Dropped(__instance, c, s_hp0, hp1, from, null);
						}
					}
					if (created && s_pieces != null && s_pieces.Contains(__instance.GetPrefab()))
					{
						Session s = SessionOf(from);
						if (s != null)
						{
							Aggregate(s.build, __instance.GetPrefab(), __instance.GetPosition(), 0, false);
						}
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		// The server's own damage to a creature it owns: what it did to it is written like what a game wrote.
		[HarmonyPatch(typeof(Character), "ApplyDamage")]
		public static class Character_ApplyDamage_Patch
		{
			static void Prefix(Character __instance, out float __state)
			{
				__state = -1f;
				if (!Configuration.activityLogEnabled.Value || s_creatures == null || __instance is Player)
				{
					return;
				}
				try
				{
					ZNetView view = __instance.m_nview;
					if (view != null && view.IsValid() && view.IsOwner())
					{
						__state = __instance.GetHealth();
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}

			static void Postfix(Character __instance, HitData hit, float __state)
			{
				if (__state <= 0f)
				{
					return;
				}
				try
				{
					float after = __instance.GetHealth();
					if (after >= __state - 0.01f)
					{
						return;
					}
					ZDO zdo = __instance.m_nview.GetZDO();
					if (zdo == null || !s_creatures.TryGetValue(zdo.GetPrefab(), out CreatureInfo c))
					{
						return;
					}
					string hitBy = null;
					if (hit != null && hit.HaveAttacker())
					{
						Character attacker = hit.GetAttacker();
						if (attacker != null)
						{
							hitBy = attacker is Player player ? Peers.CleanName(player.GetPlayerName()) : global::Utils.GetPrefabName(attacker.gameObject);
						}
					}
					Dropped(zdo, c, __state, after, null, hitBy);
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		// A creature lost health: from == the game that wrote it (null: the server did).
		private static void Dropped(ZDO zdo, CreatureInfo c, float hp0, float hp1, ZNetPeer from, string hitBy)
		{
			float drop = hp0 - hp1;
			float max = zdo.GetFloat(ZDOVars.s_maxHealth, c.health);
			int level = zdo.GetInt(ZDOVars.s_level, -1);
			string by = from != null ? Peers.CleanName(from.m_playerName) : "server";
			Vector3 pos = zdo.GetPosition();
			Raw(Begin("mobhp"), "by", Json(by));
			Raw(s_b, "acc", from != null ? Json(AccountOf(from)) : "null");
			Raw(s_b, "target", Json(c.name));
			Raw(s_b, "tlevel", level >= 0 ? level.ToString(Inv) : "null");
			Flt(s_b, "hp0", hp0);
			Flt(s_b, "hp1", hp1);
			Flt(s_b, "drop", drop);
			Flt(s_b, "hpmax", max);
			Raw(s_b, "pos", Vec(pos));
			ZDO me = from != null && Own(from) ? ZDOMan.instance.GetZDO(from.m_characterID) : null;
			Raw(s_b, "dist", me != null ? Num(Vector3.Distance(me.GetPosition(), pos)) : "null");
			Bool(s_b, "boss", c.boss);
			Bool(s_b, "tamed", zdo.GetBool(ZDOVars.s_tamed, false));
			if (hitBy != null)
			{
				Str(s_b, "hitby", hitBy);
			}
			End();

			float now = Time.time;
			if (!s_tracked.TryGetValue(zdo.m_uid, out Track t))
			{
				if (s_tracked.Count >= MaxTracked)
				{
					ZDOID oldest = ZDOID.None;
					float first = float.MaxValue;
					foreach (KeyValuePair<ZDOID, Track> kv in s_tracked)
					{
						if (kv.Value.first < first)
						{
							first = kv.Value.first;
							oldest = kv.Key;
						}
					}
					s_tracked.Remove(oldest);
				}
				s_tracked[zdo.m_uid] = t = new Track { prefab = zdo.GetPrefab(), first = now };
			}
			t.lastDrop = now;
			t.total += drop;
			t.n++;
			t.big = Mathf.Max(t.big, drop);
			t.lastHp = hp1;
			t.hpmax = max;
			t.level = level;
			t.boss = c.boss;
			t.pos = pos;
			t.by.TryGetValue(by, out float sum);
			t.by[by] = sum + drop;
		}

		private static bool HasRagdoll(Vector3 pos)
		{
			if (s_ragdolls == null || s_ragdolls.Count == 0)
			{
				return false;
			}
			s_found.Clear();
			ZDOMan.instance.FindSectorObjects(ZoneSystem.GetZone(pos), new SimulationDistance(1, 0, true), s_found);
			foreach (ZDO z in s_found)
			{
				if (s_ragdolls.Contains(z.GetPrefab()) && Vector3.Distance(z.GetPosition(), pos) <= RagdollMetres)
				{
					s_found.Clear();
					return true;
				}
			}
			s_found.Clear();
			return false;
		}

		// Each second: a tracked creature that is gone from the world has ended (a ragdoll near its last spot says it died); one nobody has hurt for a while is forgotten.
		private static void Mobs(float now)
		{
			if (s_tracked.Count == 0)
			{
				return;
			}
			s_ended.Clear();
			foreach (KeyValuePair<ZDOID, Track> kv in s_tracked)
			{
				Track t = kv.Value;
				if (now - t.lastDrop > ForgetSeconds)
				{
					s_ended.Add(kv.Key);
					continue;
				}
				ZDO zdo = ZDOMan.instance.GetZDO(kv.Key);
				if (zdo != null)
				{
					t.pos = zdo.GetPosition();
					if (s_creatures != null && s_creatures.TryGetValue(t.prefab, out CreatureInfo c))
					{
						float hp = CreatureHealth(zdo, c);
						t.lastHp = hp;
					}
					continue;
				}
				if (t.goneAt < 0f)
				{
					t.goneAt = now;
				}
				bool died = HasRagdoll(t.pos);
				if (died || now - t.goneAt >= RagdollGrace)
				{
					MobEnd(t, died, now);
					s_ended.Add(kv.Key);
				}
			}
			foreach (ZDOID id in s_ended)
			{
				s_tracked.Remove(id);
			}
		}

		private static void MobEnd(Track t, bool died, float now)
		{
			StringBuilder by = new StringBuilder("{");
			foreach (KeyValuePair<string, float> kv in t.by)
			{
				by.Append(by.Length > 1 ? "," : "").Append(Json(kv.Key)).Append(':').Append(Num(kv.Value));
			}
			by.Append('}');
			StringBuilder near = new StringBuilder("[");
			foreach (Session s in s_sessions.Values)
			{
				ZDO z = Own(s.peer) ? ZDOMan.instance.GetZDO(s.peer.m_characterID) : null;
				if (z != null && Vector3.Distance(z.GetPosition(), t.pos) <= NearMetres)
				{
					near.Append(near.Length > 1 ? "," : "").Append(Json(Peers.CleanName(s.peer.m_playerName)));
				}
			}
			near.Append(']');
			Raw(Begin("mobend"), "target", PrefabJson(t.prefab));
			Raw(s_b, "tlevel", t.level >= 0 ? t.level.ToString(Inv) : "null");
			Flt(s_b, "hpmax", t.hpmax);
			Flt(s_b, "total", t.total);
			Int(s_b, "n", t.n);
			Flt(s_b, "big", t.big);
			Flt(s_b, "secs", now - t.first);
			Flt(s_b, "last_hp", t.lastHp);
			Bool(s_b, "died", died);
			Raw(s_b, "by", by.ToString());
			Raw(s_b, "near", near.ToString());
			Bool(s_b, "boss", t.boss);
			Raw(s_b, "pos", Vec(t.pos));
			End();
		}
	}
}
