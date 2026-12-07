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
		// ---- names --------------------------------------------------------------------------------------------------------

		private sealed class CreatureInfo
		{
			public string name;
			public float health;
			public bool boss;
		}

		// Built once from the game's prefabs, when the scene is there: creatures (a Character that is not a Player), pieces (a Piece that is no ItemDrop
		// and no Character), item drops, ragdolls. Until then the hooks below do nothing.
		private static Dictionary<int, CreatureInfo> s_creatures;
		private static HashSet<int> s_pieces, s_drops, s_ragdolls;
		private static readonly Dictionary<int, string> s_prefabJson = new Dictionary<int, string>();
		private static readonly Dictionary<int, string> s_itemJson = new Dictionary<int, string>();

		private static void BuildSets()
		{
			Dictionary<int, CreatureInfo> creatures = new Dictionary<int, CreatureInfo>();
			HashSet<int> pieces = new HashSet<int>(), drops = new HashSet<int>(), ragdolls = new HashSet<int>();
			foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
			{
				if (prefab == null)
				{
					continue;
				}
				int hash = prefab.name.GetStableHashCode();
				Character character = prefab.GetComponent<Character>();
				if (character != null && !(character is Player))
				{
					creatures[hash] = new CreatureInfo { name = prefab.name, health = character.m_health, boss = character.m_boss };
				}
				else if (character == null && prefab.GetComponent<ItemDrop>() != null)
				{
					drops.Add(hash);
				}
				else if (character == null && prefab.GetComponent<Piece>() != null)
				{
					pieces.Add(hash);
				}
				if (prefab.name.EndsWith("_ragdoll", StringComparison.Ordinal))
				{
					ragdolls.Add(hash);
				}
			}
			s_pieces = pieces;
			s_drops = drops;
			s_ragdolls = ragdolls;
			s_creatures = creatures;
		}

		// The prefab's name as a JSON value (the hash as a number when the game has no such prefab).
		private static string PrefabJson(int hash)
		{
			if (!s_prefabJson.TryGetValue(hash, out string json))
			{
				GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(hash) : null;
				json = prefab != null ? Json(prefab.name) : hash.ToString(Inv);
				if (prefab != null || ZNetScene.instance != null)
				{
					s_prefabJson[hash] = json;
				}
			}
			return json;
		}

		// An item's name from the object database as a JSON value: null for none, the hash as a number for an unknown one.
		private static string ItemJson(int hash)
		{
			if (hash == 0)
			{
				return "null";
			}
			if (!s_itemJson.TryGetValue(hash, out string json))
			{
				if (ObjectDB.instance == null)
				{
					return hash.ToString(Inv);
				}
				GameObject item = ObjectDB.instance.GetItemPrefab(hash);
				s_itemJson[hash] = json = item != null ? Json(item.name) : hash.ToString(Inv);
			}
			return json;
		}

		// ---- the sessions -------------------------------------------------------------------------------------------------

		private sealed class Agg
		{
			public int n, own, items;
			public Vector3 pos;
			public float since;
		}

		private sealed class Session
		{
			public ZNetPeer peer;
			public float joined;
			public long pid;
			public ZDOID charId = ZDOID.None;
			public bool sampled, dead, equipKnown;
			public Vector3 lastPos;
			public float lastT, hp = float.NaN;
			public float winT0, winDist, winMax;
			public readonly int[] equip = new int[7];
			// the last written pos line, for the AFK rule
			public bool wrote;
			public Vector3 wPos;
			public float wHp, wSt, wAt;
			public int wR, wL;
			public readonly Dictionary<int, Agg> build = new Dictionary<int, Agg>(), unbuild = new Dictionary<int, Agg>(), pickup = new Dictionary<int, Agg>();
		}

		private static readonly Dictionary<ZNetPeer, Session> s_sessions = new Dictionary<ZNetPeer, Session>();
		private static readonly List<ZNetPeer> s_gone = new List<ZNetPeer>();
		private static readonly HashSet<ZNetPeer> s_present = new HashSet<ZNetPeer>();

		private static readonly int[] s_equipVars =
		{
			ZDOVars.s_rightItem, ZDOVars.s_leftItem, ZDOVars.s_chestItem, ZDOVars.s_legItem, ZDOVars.s_helmetItem, ZDOVars.s_shoulderItem, ZDOVars.s_utilityItem
		};
		private static readonly string[] s_equipKeys = { "r", "l", "chest", "legs", "helmet", "shoulder", "utility" };

		private static Session SessionOf(ZNetPeer peer)
		{
			return peer != null && s_sessions.TryGetValue(peer, out Session s) ? s : null;
		}

		private static void Join(ZNetPeer peer)
		{
			Session s = new Session { peer = peer, joined = Time.realtimeSinceStartup };
			s_sessions[peer] = s;
			Who(Begin("join"), peer, 0L);
			End();
		}

		private static void Leave(Session s)
		{
			if (!s_sessions.Remove(s.peer))
			{
				return;
			}
			FlushAggregates(s, true);
			Who(Begin("leave"), s.peer, s.pid);
			Flt(s_b, "secs", Time.realtimeSinceStartup - s.joined);
			End();
		}

		private static void Aggregate(Dictionary<int, Agg> into, int prefab, Vector3 pos, int items, bool own)
		{
			if (!into.TryGetValue(prefab, out Agg a))
			{
				into[prefab] = a = new Agg { pos = pos, since = Time.time };
			}
			a.n++;
			a.items += items;
			if (own)
			{
				a.own++;
			}
		}

		private static void FlushAggregates(Session s, bool all)
		{
			float now = Time.time;
			WriteAggregates(s, s.build, "build", all, now);
			WriteAggregates(s, s.unbuild, "unbuild", all, now);
			WriteAggregates(s, s.pickup, "pickup", all, now);
		}

		private static readonly List<int> s_done = new List<int>();

		private static void WriteAggregates(Session s, Dictionary<int, Agg> from, string ev, bool all, float now)
		{
			if (from.Count == 0)
			{
				return;
			}
			s_done.Clear();
			foreach (KeyValuePair<int, Agg> kv in from)
			{
				if (all || now - kv.Value.since >= AggregateSeconds)
				{
					s_done.Add(kv.Key);
				}
			}
			foreach (int prefab in s_done)
			{
				Agg a = from[prefab];
				from.Remove(prefab);
				Who(Begin(ev), s.peer, s.pid);
				Raw(s_b, "prefab", PrefabJson(prefab));
				Int(s_b, "n", a.n);
				if (ev == "unbuild")
				{
					Int(s_b, "own", a.own);
				}
				else if (ev == "pickup")
				{
					Int(s_b, "items", a.items);
				}
				if (ev != "unbuild")
				{
					Raw(s_b, "pos", Vec(a.pos));
				}
				End();
			}
		}
	}
}
