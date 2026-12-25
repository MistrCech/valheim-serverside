using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class AntiCheat
	{
		// ---- what cheats leave in the objects: NoCreator, Indestructible, Summons, Ghost, Removals ------------------------

		/*
			NoCreator: a piece that the game's tools build, made by a player's game, with no creator on it. The game writes the builder into every piece it
			places (Player.PlacePiece), and every rule about building goes by that name; a cheat that leaves it out would pass all of them. Pieces
			that the game also makes in other ways (what an object of the game names as something it spawns, and items that are pieces) are left out.

			Indestructible: a piece whose health is not a number or a hundred times what it can have, or that carries one of the marks known from cheat
			menus. A new piece is taken away. A piece that was there before and that the player's game made so (the health was in order in the server's
			copy until its data came) is not: it may be somebody else's. Its health is put back and the mark taken off.

			The other three are for the log (they have honest sources that the server cannot tell apart in every case):
			Summons: a creature that a player's game made. The server runs nearly all of them here; honest ones are what a staff summons, what hatches or grows
			up, and what a spawner makes in a place that the player's game runs.
			Ghost: a character whose sneaking factor stays at exactly 0 for GhostLooks looks in a row. The game moves it to 1 for one who stands and never
			below what a crouching one has; menus that hide a player from creatures write 0.
			Removals: a living creature that a player's game asked to be destroyed while another game (or the server) ran it, or less than
			TakenSeconds after it had taken it over. The game does neither; menus that delete what the player points at do.
		*/
		private static readonly KeyValuePair<int, string>[] s_cheatMarks = new[] { "vt_noRemove", "vt_noPhysics" }.Select(n => new KeyValuePair<int, string>(n.GetStableHashCode(), n)).ToArray();
		private const float ToughTimes = 100f;
		private const int GhostLooks = 8;
		private const float TakenSeconds = 10f;
		private static HashSet<int> s_spawnedPieces;
		private static readonly Dictionary<long, int> s_ghostLooks = new Dictionary<long, int>();
		private static readonly Dictionary<ZDOID, KeyValuePair<long, float>> s_taken = new Dictionary<ZDOID, KeyValuePair<long, float>>();
		private static readonly Queue<KeyValuePair<long, ZDOID>> s_toughened = new Queue<KeyValuePair<long, ZDOID>>();

		// What makes the piece indestructible, or null. Only what has the health of a piece (WearNTear) is looked at.
		private static string Tough(ZDO zdo)
		{
			float limit = Decay.MaxHealthOf(zdo.GetPrefab());
			if (limit <= 0f)
			{
				return null;
			}
			float health = zdo.GetFloat(ZDOVars.s_health, limit);
			if (float.IsNaN(health) || health > limit * ToughTimes)
			{
				return $"health {health:0.###E+0}, the most it can have is {limit:0}";
			}
			foreach (KeyValuePair<int, string> mark in s_cheatMarks)
			{
				if (zdo.GetInt(mark.Key, 0) != 0)
				{
					return $"it carries the mark {mark.Value} of a cheat menu";
				}
			}
			return null;
		}

		// A piece that was in order before a player's game sent its data, and is not after: who sent it did that.
		[HarmonyPatch(typeof(ZDO), "Deserialize", typeof(ZPackage))]
		public static class ZDO_Deserialize_Tough_Patch
		{
			static void Prefix(ZDO __instance, out bool __state)
			{
				__state = false;
				if (s_sender == null || ModeOf(Rule.Indestructible) == Mode.Off || s_pending.ContainsKey(__instance.m_uid) || __instance.GetPrefab() == 0)
				{
					return;
				}
				try
				{
					__state = Decay.MaxHealthOf(__instance.GetPrefab()) > 0f && Tough(__instance) == null;
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}

			static void Postfix(ZDO __instance, bool __state)
			{
				if (!__state || s_sender == null)
				{
					return;
				}
				try
				{
					if (Tough(__instance) != null && !AdminOf(s_sender) && s_toughened.Count < 5000)
					{
						s_toughened.Enqueue(new KeyValuePair<long, ZDOID>(s_sender.m_uid, __instance.m_uid));
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		private static void Toughened()
		{
			int budget = 100;
			while (s_toughened.Count > 0 && budget-- > 0)
			{
				KeyValuePair<long, ZDOID> one = s_toughened.Dequeue();
				ZDO zdo = ZDOMan.instance.GetZDO(one.Value);
				string wrong = zdo != null ? Tough(zdo) : null;
				if (wrong == null)
				{
					continue;
				}
				bool mend = ModeOf(Rule.Indestructible) == Mode.On && Configuration.antiCheatAction.Value >= Action.Revert;
				Hit(Rule.Indestructible, one.Key, ZNet.instance.GetPeer(one.Key), null, InfoOf(zdo.GetPrefab())?.name ?? "#" + zdo.GetPrefab(),
					$"{wrong}; it was in order until this player's game sent its data{(mend ? ", and is put right" : "")}", zdo.GetPosition());
				if (mend)
				{
					zdo.SetOwner(ZDOMan.GetSessionID());
					zdo.Set(ZDOVars.s_health, Decay.MaxHealthOf(zdo.GetPrefab()));
					foreach (KeyValuePair<int, string> mark in s_cheatMarks)
					{
						if (zdo.GetInt(mark.Key, 0) != 0)
						{
							zdo.Set(mark.Key, 0);
						}
					}
				}
			}
		}

		// The buildable pieces that an object of the game names in a field of its own (a ship under construction names the ship, for one).
		private static bool Spawned(int hash)
		{
			if (s_spawnedPieces == null)
			{
				HashSet<int> found = new HashSet<int>();
				void take(object value, int depth)
				{
					if (value == null || value is string || depth > 4)
					{
						return;
					}
					if (value is UnityEngine.Object unity)
					{
						GameObject go = unity ? unity as GameObject : null;
						if (go && Buildable().Contains(go.name.GetStableHashCode()))
						{
							found.Add(go.name.GetStableHashCode());
						}
						return;
					}
					if (value is IEnumerable many)
					{
						foreach (object one in many)
						{
							take(one, depth);
						}
						return;
					}
					if (value.GetType().Assembly == s_game)
					{
						foreach (FieldInfo field in FieldsOf(value.GetType()))
						{
							take(field.GetValue(value), depth + 1);
						}
					}
				}
				foreach (GameObject prefab in ZNetScene.instance.m_prefabs.Concat(ZNetScene.instance.m_nonNetViewPrefabs).Where(p => p).Distinct())
				{
					foreach (MonoBehaviour part in prefab.GetComponentsInChildren<MonoBehaviour>(true))
					{
						if (part && part.GetType().Assembly == s_game && !(part is PieceTable))
						{
							foreach (FieldInfo field in FieldsOf(part.GetType()))
							{
								object value = field.GetValue(part);
								// a field that names the object it is on (or a part of it) does not make another one
								if (!(value is GameObject self) || !self || self.transform.root != prefab.transform)
								{
									take(value, 0);
								}
							}
						}
					}
				}
				s_spawnedPieces = found;
				ServersidePlugin.logger.LogInfo($"Anti-cheat: NoCreator: {found.Count} buildable piece(s) are also made by other objects of the game and are left out: {string.Join(", ", found.Select(h => InfoOf(h)?.name ?? "#" + h).OrderBy(n => n, StringComparer.Ordinal))}");
			}
			return s_spawnedPieces.Contains(hash);
		}

		private static void Ghost(ZNetPeer peer, ZDO character)
		{
			if (character.GetFloat(ZDOVars.s_stealth, 0f) != 0f || character.GetBool(ZDOVars.s_dead) || character.GetFloat(ZDOVars.s_health, 1f) <= 0f)
			{
				s_ghostLooks.Remove(peer.m_uid);
				return;
			}
			s_ghostLooks.TryGetValue(peer.m_uid, out int looks);
			s_ghostLooks[peer.m_uid] = ++looks;
			if (looks >= GhostLooks && Rate("ghost" + peer.m_uid, 60f))
			{
				Hit(Rule.Ghost, peer.m_uid, peer, null, "Player", $"creatures cannot see it: its sneaking factor has been exactly 0 at {looks} looks in a row, two seconds apart (noise {character.GetFloat(ZDOVars.s_noise, 0f):0.#})", character.GetPosition());
			}
		}

		// A creature that another game (or the server) ran, taken over by the sender of the data that is being read.
		[HarmonyPatch(typeof(ZDO), nameof(ZDO.SetOwnerInternal))]
		public static class ZDO_SetOwnerInternal_Taken_Patch
		{
			static void Prefix(ZDO __instance, long uid)
			{
				ZNetPeer sender = s_sender;
				if (sender == null || uid != sender.m_uid || ModeOf(Rule.Removal) == Mode.Off)
				{
					return;
				}
				try
				{
					long owner = __instance.GetOwner();
					if (owner != 0L && owner != uid && Creature(__instance))
					{
						s_taken[__instance.m_uid] = new KeyValuePair<long, float>(uid, Time.time);
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		private static bool Creature(ZDO zdo)
		{
			int hash = zdo.GetPrefab();
			return hash != 0 && hash != s_playerPrefab && (InfoOf(hash)?.character ?? false);
		}

		// The ids of a request to destroy objects; only creatures are looked at (the ward guard looks at builds).
		private static void Removing(ZNetPeer peer, ZPackage ids)
		{
			long count = Math.Min(ids.ReadInt(), (ids.Size() - ids.GetPos()) / 12L);
			for (long i = 0; i < count; i++)
			{
				ZDO zdo = ZDOMan.instance.GetZDO(ids.ReadZDOID());
				if (zdo == null || !Creature(zdo))
				{
					continue;
				}
				float health = zdo.GetFloat(ZDOVars.s_health, 1f);
				long owner = zdo.GetOwner();
				bool foreign = owner != 0L && owner != peer.m_uid;
				bool taken = s_taken.TryGetValue(zdo.m_uid, out KeyValuePair<long, float> by) && by.Key == peer.m_uid && Time.time - by.Value < TakenSeconds;
				s_taken.Remove(zdo.m_uid);
				if (health > 0f && (foreign || taken))
				{
					Hit(Rule.Removal, peer.m_uid, peer, null, InfoOf(zdo.GetPrefab()).name,
						$"{(zdo.GetBool(ZDOVars.s_tamed) ? "tame, " : "")}health {health:0.#}: it asked for the creature to be destroyed {(foreign ? "while another game ran it" : $"{Time.time - by.Value:0.0} s after it had taken it over")}", zdo.GetPosition());
				}
			}
		}

		private static void PruneTraces()
		{
			foreach (long user in s_ghostLooks.Keys.Where(u => ZNet.instance.GetPeer(u) == null).ToList())
			{
				s_ghostLooks.Remove(user);
			}
			foreach (ZDOID id in s_taken.Where(kv => Time.time - kv.Value.Value > TakenSeconds).Select(kv => kv.Key).ToList())
			{
				s_taken.Remove(id);
			}
		}
	}
}
