using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class WorldStats : IFeature
	{
		public bool FeatureEnabled()
		{
			return Configuration.worldStatsEnabled.Value;
		}

		private static readonly FaultLog s_faults = new FaultLog("WorldStats");
		private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
		private static bool Kills => Configuration.worldStatsKills.Value;
		private static bool Drops => Configuration.worldStatsDrops.Value;
		private static bool Paired => Kills && Drops && Configuration.worldStatsYield.Value;

		// Keep the overlap separately. An interval with only one counter on must never bias a ratio.
		private class Count
		{
			public long total;
			public long paired;
		}

		private const int MaxKeys = 32768;
		private static readonly Dictionary<string, Count> s_counts = new Dictionary<string, Count>();
		private static World s_world;
		private static string s_path;
		private static bool s_failed, s_dirty;

		private static bool Ready()
		{
			if (!Configuration.worldStatsEnabled.Value || !ZNet.instance || !ZNet.instance.IsServer() || ZNet.World == null)
			{
				return false;
			}
			if (s_world != ZNet.World)
			{
				s_world = ZNet.World;
				s_counts.Clear();
				s_recipes = null;
				s_locations.Clear();
				s_locationCount = -1;
				s_clients = new ConditionalWeakTable<ZNetPeer, Budget>();
				s_failed = s_dirty = false;
				try
				{
					s_path = Path.Combine(SaveSystem.GetWorldsSaveRootPath(s_world.m_fileSource),
						s_world.m_name + "." + s_world.m_uid.ToString(Inv) + ".worldstats.tsv");
					Load();
				}
				catch (Exception e)
				{
					Fail(e);
				}
			}
			return !s_failed;
		}

		private static void Fail(Exception e)
		{
			s_failed = true;
			s_faults.Warn("Off for this world until restart. The previous file is left intact", e);
		}

		private static void Load()
		{
			string path = File.Exists(s_path) ? s_path : s_path + ".tmp";
			if (!File.Exists(path))
			{
				return;
			}
			if (new FileInfo(path).Length > 8 * 1024 * 1024)
			{
				throw new InvalidDataException("Oversized world stats file");
			}
			using (StreamReader reader = File.OpenText(path))
			{
				if (reader.ReadLine() != "WORLDSTATS1\t" + s_world.m_uid.ToString(Inv))
				{
					throw new InvalidDataException("Wrong world or world stats format");
				}
				string line;
				while ((line = reader.ReadLine()) != null)
				{
					string[] fields = line.Split('\t');
					string[] key = fields[0].Split(',');
					// Reserved prefixes separate counters from real prefab names.
					string[] validation = key;
					if (key.Length == 2 && key[0].Length > 0 && "!#@$%&".IndexOf(key[0][0]) >= 0)
						validation = new[] { key[0].Substring(1), key[1] };
					if (fields.Length != 3 || !ValidKey(validation, key.Length == 3) || key[1] == "0" || s_counts.ContainsKey(fields[0])
						|| !long.TryParse(fields[1], NumberStyles.None, Inv, out long total)
						|| !long.TryParse(fields[2], NumberStyles.None, Inv, out long paired) || paired > total)
					{
						throw new InvalidDataException("Bad world stats record");
					}
					Add(key[0], key[1], key.Length == 3 ? key[2] : null, total, paired);
				}
			}
		}

		[HarmonyPatch(typeof(ZNet), "SaveWorld")]
		public static class SaveWorld_Patch
		{
			static void Prefix()
			{
				if (!Ready() || !s_dirty)
				{
					return;
				}
				try
				{
					List<string> lines = new List<string> { "WORLDSTATS1\t" + s_world.m_uid.ToString(Inv) };
					foreach (var entry in s_counts)
					{
						// Level zero is an index rebuilt on load.
						if (entry.Key.Split(',')[1] != "0")
						{
							lines.Add(entry.Key + "\t" + entry.Value.total.ToString(Inv) + "\t" + entry.Value.paired.ToString(Inv));
						}
					}
					Files.WriteAllLines(s_path, lines);
					s_dirty = false;
				}
				catch (Exception e)
				{
					s_faults.Warn("Will retry at the next world save", e);
				}
			}
		}

		private static void Add(string creature, string level, string item, long total, long paired)
		{
			string suffix = item == null ? "" : "," + item;
			Increment(creature + "," + level + suffix, total, paired);
			Increment(creature + ",0" + suffix, total, paired);
		}

		private static void Increment(string key, long total, long paired)
		{
			if (!s_counts.TryGetValue(key, out Count count))
			{
				if (s_counts.Count >= MaxKeys)
				{
					throw new InvalidDataException("Too many distinct world stats keys");
				}
				s_counts.Add(key, count = new Count());
			}
			checked
			{
				count.total += total;
				count.paired += paired;
			}
		}

		// The ragdoll and direct-drop paths both roll inside Character.OnDeath. Ignore rolls made
		// for other purposes, and restore the previous scope even if a mod causes a nested death.
		private class Death
		{
			public Character character;
			public string creature, level, cause;
			public bool kills, drops, paired, rolled, boss;
			public List<KeyValuePair<GameObject, int>> items = new List<KeyValuePair<GameObject, int>>();
		}

		private static Death s_death;

		[HarmonyPatch(typeof(Character), "OnDeath")]
		public static class OnDeath_Patch
		{
			static void Prefix(Character __instance, out Death __state)
			{
				__state = s_death;
				s_death = null;
				try
				{
					if ((!Configuration.worldStatsSessions.Value && !Kills && !Drops && !Configuration.worldStatsBosses.Value && !Configuration.worldStatsCauses.Value) || __instance.IsPlayer() || !__instance.m_nview || !__instance.m_nview.IsOwner() || !Ready())
					{
						return;
					}
					GameObject prefab = ZNetScene.instance.GetPrefab(__instance.m_nview.GetZDO().GetPrefab());
					int level = __instance.GetLevel();
					if (prefab && Name(prefab.name) && level >= 1 && level <= 100)
					{
						s_death = new Death
						{
							character = __instance, creature = prefab.name, level = level.ToString(Inv),
							cause = Configuration.worldStatsCauses.Value ? (__instance.m_lastHit?.m_hitType.ToString() ?? "Unknown") : null,
							boss = Configuration.worldStatsBosses.Value && __instance.IsBoss(), kills = Kills, drops = Drops, paired = Paired
						};
					}
				}
				catch (Exception e)
				{
					s_faults.Warn(e);
				}
			}

			static void Postfix()
			{
				Death death = s_death;
				if (death == null || s_failed)
				{
					return;
				}
				try
				{
					if (Configuration.worldStatsSessions.Value && death.character.m_lastHit != null)
					{
						var attacker = death.character.m_lastHit.m_attacker;
						var peer = ZNet.instance.GetPeer(attacker.UserID);
						if (Peers.OwnsCharacter(peer) && peer.m_characterID == attacker) s_clients.GetOrCreateValue(peer).kills++;
					}
					if (Name(death.cause)) Add("#" + death.cause, death.level, null, 1, 0);
					if (death.boss) Add("!" + death.creature, death.level, null, 1, 0);
					if (death.kills)
					{
						Add(death.creature, death.level, null, 1, death.paired && death.rolled ? 1 : 0);
					}
					foreach (var item in death.items)
					{
						if (item.Key && item.Value > 0 && Name(item.Key.name) && item.Key.GetComponent<ItemDrop>())
						{
							Add(death.creature, death.level, item.Key.name, item.Value, death.paired ? item.Value : 0);
						}
					}
					s_dirty = true;
				}
				catch (Exception e)
				{
					Fail(e);
				}
			}

			static void Finalizer(Death __state)
			{
				s_death = __state;
			}
		}

		[HarmonyPatch(typeof(CharacterDrop), "GenerateDropList")]
		public static class GenerateDropList_Patch
		{
			static void Postfix(CharacterDrop __instance, List<KeyValuePair<GameObject, int>> __result)
			{
				if (s_death != null && s_death.drops && !s_death.rolled && __instance.m_character == s_death.character && __result != null)
				{
					s_death.rolled = true;
					s_death.items.AddRange(__result);
				}
			}
		}
	}
}
