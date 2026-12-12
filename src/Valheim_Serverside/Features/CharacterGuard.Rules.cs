using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class CharacterGuard
	{
		// What a fresh character could not have: progress past Eikthyr, gear past a level 1 workbench.
		private static List<string> FreshnessProblems(string[] wearing, string events, bool haveEvents)
		{
			List<string> problems = new List<string>();
			string freshEvent = Configuration.characterGuardFreshEvent.Value;
			if (haveEvents && !string.IsNullOrEmpty(freshEvent) && !Split(events).Contains(freshEvent))
			{
				problems.Add($"no longer ready for {freshEvent} (knows items past the first boss)");
			}
			List<string> gear = wearing.Where(w => IsAdvanced(w)).ToList();
			if (gear.Count > 0)
			{
				problems.Add("wears " + string.Join(", ", gear));
			}
			return problems;
		}

		private static List<string> Changes(Record known, string[] wearing, string[] progress)
		{
			List<string> changes = new List<string>();
			if (known.wearing != null)
			{
				// Only gear past a level 1 workbench tells of play elsewhere: a club or rags are made anywhere in minutes.
				List<string> added = wearing.Except(known.wearing).Where(IsAdvanced).ToList();
				if (added.Count > 0)
				{
					changes.Add("now wears " + string.Join(", ", added));
				}
			}
			if (known.progress != null && progress != null)
			{
				List<string> gained = progress.Except(known.progress).ToList();
				List<string> lost = known.progress.Except(progress).ToList();
				if (gained.Count > 0 || lost.Count > 0)
				{
					changes.Add($"raid readiness changed (+{string.Join(",", gained)} -{string.Join(",", lost)})");
				}
			}
			return changes;
		}

		// Item prefab name, with the upgrade level where the game syncs one ("SwordIron@3").
		private static string[] Wearing(ZDO character)
		{
			List<string> worn = new List<string>();
			foreach (int slot in Worn)
			{
				int hash = character.GetInt(slot, 0);
				if (hash == 0)
				{
					continue;
				}
				GameObject prefab = ObjectDB.instance.GetItemPrefab(hash);
				string name = prefab ? prefab.name : hash.ToString(CultureInfo.InvariantCulture);
				if (WornQuality.TryGetValue(slot, out int qualitySlot))
				{
					int quality = character.GetInt(qualitySlot, 1);
					if (quality > 1)
					{
						name += "@" + quality.ToString(CultureInfo.InvariantCulture);
					}
				}
				worn.Add(name);
			}
			worn.Sort(StringComparer.Ordinal);
			return worn.ToArray();
		}

		// Raids whose readiness depends on the character's own progress; the rest are ready for everyone.
		private static string[] Progress(string events)
		{
			if (s_progressEvents == null)
			{
				s_progressEvents = new HashSet<string>(RandEventSystem.instance.m_events
					.Where(e => e.m_altRequiredKnownItems.Count > 0 || e.m_altRequiredNotKnownItems.Count > 0 || e.m_altRequiredPlayerKeysAny.Count > 0
						|| e.m_altRequiredPlayerKeysAll.Count > 0 || e.m_altNotRequiredPlayerKeys.Count > 0)
					.Select(e => e.m_name));
			}
			string[] progress = Split(events).Where(s_progressEvents.Contains).ToArray();
			Array.Sort(progress, StringComparer.Ordinal);
			return progress;
		}

		private static string[] Split(string list)
		{
			return string.IsNullOrEmpty(list) ? new string[0] : list.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
		}

		/*
			Gear a new character could not have made: anything crafted at a station other than the
			workbench, or at a workbench above level 1, and anything with no recipe at all (loot,
			boss drops). Taken from the item's easiest recipe.
		*/
		private static bool IsAdvanced(string worn)
		{
			if (s_advanced == null)
			{
				Dictionary<int, bool> table = new Dictionary<int, bool>();
				foreach (Recipe recipe in ObjectDB.instance.m_recipes)
				{
					if (recipe == null || !recipe.m_item || !recipe.m_enabled)
					{
						continue;
					}
					int hash = recipe.m_item.gameObject.name.GetStableHashCode();
					bool advanced = recipe.m_craftingStation
						&& (global::Utils.GetPrefabName(recipe.m_craftingStation.gameObject) != "piece_workbench" || recipe.m_minStationLevel > 1);
					table[hash] = table.TryGetValue(hash, out bool before) ? before && advanced : advanced;
				}
				s_advanced = table;
			}
			string name = worn.Split('@')[0];
			if (worn.Contains("@"))
			{
				// An upgraded weapon needs a workbench above level 1, or the station it came from.
				return true;
			}
			return !s_advanced.TryGetValue(name.GetStableHashCode(), out bool isAdvanced) || isAdvanced;
		}

		// Every character that has left a mark on this world: built pieces, beds, tombstones.
		private static IEnumerator CollectFootprint()
		{
			HashSet<long> ids = new HashSet<long>();
			List<ZDO> zdos = new List<ZDO>(ZDOMan.instance.m_objectsByID.Values);
			int tombstone = "Player_tombstone".GetStableHashCode();
			for (int i = 0; i < zdos.Count; i++)
			{
				ZDO zdo = zdos[i];
				long creator = zdo.GetLong(ZDOVars.s_creator, 0L);
				if (creator != 0L)
				{
					ids.Add(creator);
				}
				// Beds and tombstones keep their owner's player id.
				long owner = zdo.GetLong(ZDOVars.s_owner, 0L);
				if (owner != 0L && (zdo.GetPrefab() == tombstone || !string.IsNullOrEmpty(zdo.GetString(ZDOVars.s_ownerName, ""))))
				{
					ids.Add(owner);
				}
				if (i % 50000 == 49999)
				{
					yield return null;
				}
			}
			s_footprint = ids;
			ServersidePlugin.logger.LogInfo($"Character guard: on. {s_records.Count} character(s) in {Path.GetFileName(s_path)}, {ids.Count} with builds, beds or tombstones in this world. "
				+ $"New characters: {Configuration.characterGuardNewCharacters.Value}, action {Configuration.characterGuardNewCharacterAction.Value}; changed while away: {Configuration.characterGuardChangedAway.Value}." + ForbiddenNamesStartLine());
		}
	}
}
