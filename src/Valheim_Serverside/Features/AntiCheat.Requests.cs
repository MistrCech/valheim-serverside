using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class AntiCheat
	{
		// ---- what a player's game may ask for: Requests and WorldKeys -----------------------------------------------------

		/*
			A routed RPC is a request that the server carries out or passes on, and the game does not check who sent it. Two kinds are ones that the game
			of a player who is not an admin never sends:

			Requests: an RPC that only the server sends in the unmodified game (an event, the night's sleep, the list of world keys, the icons of
			the map, a portal's connection), one that only an admin's console sends (recall: it moves another player's character), and one that
			nothing in the game sends at all (SpawnObject: every game that gets it makes the object). So are requests about another player's character
			that a player's game makes only about its own (s_personal in AntiCheat.Values.cs).

			WorldKeys: the server adds or removes any world key that any game names. Of the keys, those of the world's settings (GlobalKeys below NonServerOption:
			damage, drops, no map, no portals, free building) are set only by the server's own command line, its console and an admin's console;
			what the game of a player sets are the keys of its progress (a boss or a creature that died in that game, an altar, a trader). It
			removes only a key of a boss stone. A key of a creature's death that comes from a game that runs no such creature is written to
			the guard log and let through: the kill of a boss must never be lost to a mistake of this rule.

			On drops the RPC; LogOnly lets it through.
		*/
		private static readonly Dictionary<int, string> s_refused = new Dictionary<string, string>
		{
			{ "RPC_TeleportPlayer", "it moves another player's character; in the game only an admin's recall and the server send it" },
			{ "SpawnObject", "it makes an object in every player's game; nothing in the game sends it" },
			{ "SetEvent", "it starts or stops a raid; only the server sends it" },
			{ "SleepStart", "it puts everyone to sleep; only the server sends it" },
			{ "SleepStop", "it wakes everyone up; only the server sends it" },
			{ "GlobalKeys", "it replaces the world's keys in a player's game; only the server sends it" },
			{ "LocationIcons", "it replaces the icons of a player's map; only the server sends it" },
			{ "RPC_DiscoverLocationResponse", "it puts a pin on a player's map; only the server sends it" },
			{ "RPC_SetConnection", "it connects portals; only the server sends it" },
			{ "UpdateClientEventsList", "it replaces the list of events in a player's game; only the server sends it" },
		}.ToDictionary(kv => kv.Key.GetStableHashCode(), kv => kv.Key + ": " + kv.Value);

		private static readonly int s_rpcSetKey = "SetGlobalKey".GetStableHashCode();
		private static readonly int s_rpcRemoveKey = "RemoveGlobalKey".GetStableHashCode();
		private static readonly int s_rpcDestroy = "DestroyZDO".GetStableHashCode();

		// The keys that the game's own objects set (by what a creature, a boss stone, an altar, a trader or a vegvisir names), and of them those of a creature's death.
		private static HashSet<string> s_gameKeys;
		private static HashSet<string> s_stoneKeys;
		private static Dictionary<string, HashSet<int>> s_deathKeys;

		[HarmonyPatch(typeof(ZRoutedRpc), "RPC_RoutedRPC")]
		public static class ZRoutedRpc_RPC_RoutedRPC_Requests_Patch
		{
			static bool Prefix(ZRpc rpc, ZPackage pkg, bool __runOriginal)
			{
				if (!__runOriginal || pkg == null || !Configuration.antiCheatEnabled.Value || ZNet.instance == null || !ZNet.instance.IsServer())
				{
					return true;
				}
				int start = pkg.GetPos();
				try
				{
					pkg.ReadLong();
					pkg.ReadLong();
					pkg.ReadLong();
					ZDOID target = pkg.ReadZDOID();
					int method = pkg.ReadInt();
					bool key = method == s_rpcSetKey || method == s_rpcRemoveKey;
					bool destroy = method == s_rpcDestroy;
					string why = null;
					if (!target.IsNone() && s_personal.TryGetValue(method, out why))
					{
						ZNetPeer asker = ModeOf(Rule.Request) != Mode.Off ? ZNet.instance.GetPeer(rpc) : null;
						if (asker == null || AdminOf(asker) || !AboutAnother(asker, method, target))
						{
							return true;
						}
						Hit(Rule.Request, asker.m_uid, asker, null, why.Substring(0, why.IndexOf(':')), why.Substring(why.IndexOf(':') + 2), asker.m_refPos);
						return ModeOf(Rule.Request) != Mode.On;
					}
					if (!key && !destroy && !s_refused.TryGetValue(method, out why))
					{
						return true;
					}
					// The game looks for the receiver of an RPC to an object among that object's own methods.
					if (!target.IsNone() || ModeOf(key ? Rule.WorldKey : destroy ? Rule.Removal : Rule.Request) == Mode.Off)
					{
						return true;
					}
					ZNetPeer peer = ZNet.instance.GetPeer(rpc);
					if (peer == null || AdminOf(peer))
					{
						return true;
					}
					if (destroy)
					{
						Removing(peer, pkg.ReadPackage().ReadPackage());
						return true;
					}
					if (key)
					{
						return KeyAllowed(peer, pkg.ReadPackage().ReadString(), method == s_rpcRemoveKey);
					}
					Hit(Rule.Request, peer.m_uid, peer, null, why.Substring(0, why.IndexOf(':')), why.Substring(why.IndexOf(':') + 2), peer.m_refPos);
					return ModeOf(Rule.Request) != Mode.On;
				}
				catch (Exception e)
				{
					Fault(e);
					return true;
				}
				finally
				{
					pkg.SetPos(start);
				}
			}
		}

		// False = drop the RPC.
		private static bool KeyAllowed(ZNetPeer peer, string text, bool remove)
		{
			GameKeys();
			string name = ZoneSystem.GetKeyValue(text ?? "", out _, out GlobalKeys key).ToLowerInvariant();
			string shown = Peers.CleanName(text ?? "");
			bool setting = key < GlobalKeys.NonServerOption;
			if (remove)
			{
				// Nothing in a player's game removes a key but a boss stone, and then only its own.
				if (s_stoneKeys.Contains(name) || !ZoneSystem.instance.m_globalKeysValues.ContainsKey(name))
				{
					return true;
				}
				Hit(Rule.WorldKey, peer.m_uid, peer, null, shown, "it asked for this key of the world to be removed; the game of a player removes none but a boss stone's", peer.m_refPos);
				return ModeOf(Rule.WorldKey) != Mode.On;
			}
			if (setting && !s_gameKeys.Contains(name))
			{
				Hit(Rule.WorldKey, peer.m_uid, peer, null, shown, "it asked for this setting of the world; only the server and an admin's console set it", peer.m_refPos);
				return ModeOf(Rule.WorldKey) != Mode.On;
			}
			if (s_deathKeys.TryGetValue(name, out HashSet<int> creatures) && !ZoneSystem.instance.m_globalKeysValues.ContainsKey(name) && Rate("key" + peer.m_uid, 5f)
				&& !ZDOMan.instance.m_objectsByID.Values.Any(z => creatures.Contains(z.GetPrefab()) && z.GetOwner() == peer.m_uid))
			{
				Write($"{Who(peer)}: set the world key {shown}, which a creature's death sets, and its game runs no such creature; let through");
			}
			return true;
		}

		private static void GameKeys()
		{
			if (s_gameKeys != null)
			{
				return;
			}
			HashSet<string> all = new HashSet<string>();
			HashSet<string> stones = new HashSet<string>();
			Dictionary<string, HashSet<int>> deaths = new Dictionary<string, HashSet<int>>();
			string add(string key)
			{
				if (string.IsNullOrEmpty(key))
				{
					return null;
				}
				string name = ZoneSystem.GetKeyValue(key, out _, out _).ToLowerInvariant();
				all.Add(name);
				return name;
			}
			foreach (GameObject prefab in ZNetScene.instance.m_prefabs.Concat(ZNetScene.instance.m_nonNetViewPrefabs).Where(p => p).Distinct())
			{
				string death = add(prefab.GetComponent<Character>()?.m_defeatSetGlobalKey);
				if (death != null)
				{
					if (!deaths.TryGetValue(death, out HashSet<int> of))
					{
						deaths[death] = of = new HashSet<int>();
					}
					of.Add(prefab.name.GetStableHashCode());
				}
				foreach (BossStone stone in prefab.GetComponentsInChildren<BossStone>(true))
				{
					string name = add(stone.m_setsWorldKey);
					if (name != null)
					{
						stones.Add(name);
					}
				}
				foreach (OfferingBowl bowl in prefab.GetComponentsInChildren<OfferingBowl>(true))
				{
					add(bowl.m_setGlobalKey);
				}
				foreach (Vegvisir stone in prefab.GetComponentsInChildren<Vegvisir>(true))
				{
					add(stone.m_setsGlobalKey);
				}
				foreach (Trader trader in prefab.GetComponentsInChildren<Trader>(true).Where(t => t.m_useItems != null))
				{
					foreach (Trader.TraderUseItem use in trader.m_useItems)
					{
						add(use.m_setsGlobalKey);
					}
				}
			}
			s_stoneKeys = stones;
			s_deathKeys = deaths;
			s_gameKeys = all;
			ServersidePlugin.logger.LogInfo($"Anti-cheat: WorldKeys: the game's own objects set {string.Join(", ", all.OrderBy(k => k, StringComparer.Ordinal))}; boss stones also remove {(stones.Count > 0 ? string.Join(", ", stones.OrderBy(k => k, StringComparer.Ordinal)) : "none")}");
		}
	}
}
