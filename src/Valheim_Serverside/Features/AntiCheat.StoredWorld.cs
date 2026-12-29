using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class AntiCheat
	{
		// ---- the stored world ---------------------------------------------------------------------------------------------

		private class Found
		{
			public ZDOID id;
			public Rule rule;
			public string prefab;
			public Vector3 pos;
			public long creator;
			public string detail;
			public bool reportOnly;
		}

		// What is in the world that the game's tools cannot make. The rules that need a player (distance, creator, ward, cultivated ground,
		// no-build places) cannot be judged any more; the others can. Only what no tool of the game makes (NotBuildable) and the dropped items
		// above their maximum are ever taken away by `revert`; the rest (biome, dungeon, the contents of chests) is only reported: the world may
		// have been built under a rule that was different then (a world modifier, an admin).
		private static List<Found> Sweep(Dictionary<long, int> plantRates, Dictionary<long, int> plants)
		{
			List<Found> found = new List<Found>();
			Dictionary<long, List<long>> times = new Dictionary<long, List<long>>();
			foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
			{
				int hash = zdo.GetPrefab();
				if (hash == 0)
				{
					continue;
				}
				long creator = zdo.GetLong(ZDOVars.s_creator, 0L);
				if (creator != 0L)
				{
					Info info = InfoOf(hash);
					Vector3 pos = zdo.GetPosition();
					if (info == null)
					{
						found.Add(new Found { id = zdo.m_uid, rule = Rule.UnknownPrefab, prefab = "#" + hash, pos = pos, creator = creator, detail = "the game has no such object" });
						continue;
					}
					if (!info.buildable)
					{
						found.Add(new Found { id = zdo.m_uid, rule = Rule.NotBuildable, prefab = info.name, pos = pos, creator = creator, detail = info.piece ? "in no build table" : "not a piece, yet it has a creator" });
						continue;
					}
					string tough = Tough(zdo);
					if (tough != null)
					{
						found.Add(new Found { id = zdo.m_uid, rule = Rule.Indestructible, prefab = info.name, pos = pos, creator = creator, reportOnly = true, detail = tough });
					}
					if (info.container)
					{
						ChestInfo(zdo, info, creator, found);
					}
					if (info.onlyInBiome != Heightmap.Biome.None)
					{
						// Where the ground is not loaded (most of the world) the world generator answers; near its borders it can differ from the ground.
						Heightmap.Biome here = Heightmap.FindBiome(pos);
						if (here == Heightmap.Biome.None)
						{
							here = WorldGenerator.instance.GetBiome(pos.x, pos.z);
						}
						if ((here & info.onlyInBiome) == 0)
						{
							found.Add(new Found { id = zdo.m_uid, rule = Rule.Biome, prefab = info.name, pos = pos, creator = creator, reportOnly = true, detail = $"belongs to {info.onlyInBiome}, this is {here}" });
						}
					}
					if (!info.allowedInDungeons && Character.InInterior(pos) && !ZoneSystem.instance.GetGlobalKey(GlobalKeys.DungeonBuild))
					{
						found.Add(new Found { id = zdo.m_uid, rule = Rule.Dungeon, prefab = info.name, pos = pos, creator = creator, reportOnly = true, detail = "may not be built in a dungeon" });
					}
					if (info.plant)
					{
						long planted = zdo.GetLong(ZDOVars.s_plantTime, 0L);
						if (planted != 0L)
						{
							if (!times.TryGetValue(creator, out List<long> list))
							{
								times[creator] = list = new List<long>();
							}
							list.Add(planted);
						}
					}
					continue;
				}
				ItemInfo(zdo, hash, found);
			}
			long window = (long)(Mathf.Max(0.01f, Configuration.antiCheatMinInterval.Value) * TimeSpan.TicksPerSecond);
			int need = Mathf.Max(2, Configuration.antiCheatRatePlants.Value);
			foreach (KeyValuePair<long, List<long>> kv in times)
			{
				kv.Value.Sort();
				bool[] member = new bool[kv.Value.Count];
				for (int i = 0; i + need <= kv.Value.Count; i++)
				{
					if (kv.Value[i + need - 1] - kv.Value[i] <= window)
					{
						for (int k = i; k < i + need; k++)
						{
							member[k] = true;
						}
					}
				}
				plants[kv.Key] = kv.Value.Count;
				plantRates[kv.Key] = member.Count(m => m);
			}
			return found;
		}

		private static void ItemInfo(ZDO zdo, int hash, List<Found> found)
		{
			Info info = InfoOf(hash);
			if (info == null || !info.item)
			{
				return;
			}
			if (Unobtainable(hash))
			{
				found.Add(new Found { id = zdo.m_uid, rule = Rule.CheatItem, prefab = info.name, pos = zdo.GetPosition(), creator = 0L, detail = "lies on the ground; nothing in the game gives it" });
				return;
			}
			ReadDrop(zdo, out int stack, out int quality, out float durability, out bool cheated, out _);
			string wrong = TooMuch(info, stack, quality, durability);
			if (wrong != null)
			{
				found.Add(new Found { id = zdo.m_uid, rule = Rule.Items, prefab = info.name, pos = zdo.GetPosition(), creator = 0L, detail = wrong });
			}
		}

		// What a chest holds that no item can be: read the way ItemLedger reads it (the 1.0 format, item by item). Only reported, never taken away:
		// the chest is someone's, and who put the stack in is not on the chest.
		private static void ChestInfo(ZDO zdo, Info info, long creator, List<Found> found)
		{
			byte[] data = zdo.GetByteArray(ZDOVars.s_items);
			if (data == null || data.Length < 8)
			{
				return;
			}
			try
			{
				ZPackage package = new ZPackage(data);
				global::Version.Item version = (global::Version.Item)package.ReadInt();
				if (version < global::Version.Item.Smaller)
				{
					return;
				}
				int count = package.ReadUShort();
				for (int i = 0; i < count; i++)
				{
					(int hash, ItemDrop.ItemData item) = ItemDrop.ItemData.Load(package, version);
					Info content = InfoOf(hash);
					if (content == null || !content.item)
					{
						continue;
					}
					if (Unobtainable(hash))
					{
						found.Add(new Found { id = zdo.m_uid, rule = Rule.CheatItem, prefab = info.name, pos = zdo.GetPosition(), creator = creator, reportOnly = true, detail = $"holds {content.name}, which nothing in the game gives" });
						return;
					}
					string wrong = TooMuch(content, item.m_stack, item.m_quality, item.m_durability);
					if (wrong != null)
					{
						found.Add(new Found { id = zdo.m_uid, rule = Rule.Items, prefab = info.name, pos = zdo.GetPosition(), creator = creator, reportOnly = true, detail = $"holds {content.name}: {wrong}" });
						return;
					}
				}
			}
			catch (Exception)
			{
				// not readable
			}
		}

		// Whether `anticheat revert` takes a finding away, and if not why. Only what no tool of the game makes (NotBuildable) and dropped items above
		// their maximum, when their rule is On; never an admin's, and never one whose maker the character guard does not know unless `all` is said (the
		// creator written on a piece is what the player's game wrote, and without a record there is no telling an admin's from a stranger's).
		private static bool Takes(Found f, bool all, out string why)
		{
			why = null;
			if (f.reportOnly || ModeOf(f.rule) != Mode.On || !Revertible(f.rule) || f.rule == Rule.UnknownPrefab)
			{
				why = "only reported";
				return false;
			}
			if (f.creator != 0L)
			{
				string account = CharacterGuard.AccountOf(f.creator);
				if (IsAdminAccount(account))
				{
					why = "an admin's";
					return false;
				}
				if (account == null && !all)
				{
					why = "creator not known to the character guard, `anticheat revert all` takes it";
					return false;
				}
			}
			return true;
		}

		public static string Console(string[] words)
		{
			if (!Configuration.antiCheatEnabled.Value)
			{
				return "the anti-cheat is off ([AntiCheat] Enabled)";
			}
			string sub = words.Length > 1 ? words[1].ToLowerInvariant() : "status";
			if (sub == "status")
			{
				StringBuilder text = new StringBuilder();
				text.Append($"anti-cheat: action {Configuration.antiCheatAction.Value}, admins {(Configuration.antiCheatExemptAdmins.Value ? "exempt" : "held to it as well")}{(s_fed ? "" : "; NOT RUNNING: no player's game has sent object data since the start (or [AntiCheat] Enabled was off at the start and the patches were not applied)")}; ");
				text.Append($"{s_judged} objects of players' games judged, {s_born.Count} waiting, {s_reverted} taken away, {s_kicks} kick(s), {s_unattributed} from a game that had left, {s_blank} that never got their data, {s_dropped} not looked at (queue full)\n");
				if (PaidPlanting())
				{
					text.Append($"paid planting: {s_groups} group(s) of plants since the start, {s_paidPlants} plant(s) in them let through as paid for\n");
				}
				foreach (Rule rule in Enum.GetValues(typeof(Rule)))
				{
					text.Append($"  {s_names[(int)rule],-16} {ModeOf(rule),-8} {s_hits[(int)rule],5} finding(s)  {s_labels[(int)rule]}\n");
				}
				text.Append("`anticheat scan` looks through the stored world, `anticheat revert` takes away what it finds that no tool of the game makes");
				return text.ToString();
			}
			if (sub != "scan" && sub != "revert")
			{
				return "usage: anticheat [status | scan | revert [all]]";
			}
			bool all = words.Length > 2 && words[2].ToLowerInvariant() == "all";
			Buildable();
			Dictionary<long, int> quick = new Dictionary<long, int>();
			Dictionary<long, int> plants = new Dictionary<long, int>();
			System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
			List<Found> found = Sweep(quick, plants);
			StringBuilder report = new StringBuilder();
			report.Append($"anti-cheat scan of {ZDOMan.instance.m_objectsByID.Count} objects in {watch.ElapsedMilliseconds} ms: {found.Count} finding(s)\n");
			int reverted = 0;
			int left = 0;
			foreach (IGrouping<Rule, Found> group in found.GroupBy(f => f.rule))
			{
				report.Append($"  {s_names[(int)group.Key]}: {group.Count()} ({s_labels[(int)group.Key]}), mode {ModeOf(group.Key)}\n");
				foreach (Found f in group.Take(30))
				{
					bool takes = Takes(f, all, out string why);
					report.Append($"    {f.prefab} at {At(f.pos)} by {(f.creator != 0L ? NameOfCharacter(f.creator) : "nobody")}: {f.detail}{(takes ? (sub == "revert" ? " -> taken away" : " (revert takes it away)") : " [" + why + "]")}\n");
				}
				if (group.Count() > 30)
				{
					report.Append($"    ... and {group.Count() - 30} more\n");
				}
			}
			if (sub == "revert")
			{
				foreach (Found f in found)
				{
					if (!Takes(f, all, out string why))
					{
						left++;
						continue;
					}
					ZDO zdo = ZDOMan.instance.GetZDO(f.id);
					if (zdo != null)
					{
						try
						{
							Revert(zdo);
							reverted++;
							GuardLog.Write($"AntiCheat: scan: {f.prefab} at {At(f.pos)} by {NameOfCharacter(f.creator)}: {s_labels[(int)f.rule]}: {f.detail}; taken away");
						}
						catch (Exception e)
						{
							Fault(e);
							left++;
						}
					}
				}
				report.Append($"taken away: {reverted}; left as they are: {left} (only reported, an admin's, a maker the character guard does not know, a chest's contents, an object the game does not have)\n");
			}
			int quickPlayers = 0;
			foreach (KeyValuePair<long, int> kv in quick.OrderByDescending(k => k.Value))
			{
				if (kv.Value == 0)
				{
					continue;
				}
				if (quickPlayers++ == 0)
				{
					report.Append($"plants put down {Mathf.Max(2, Configuration.antiCheatRatePlants.Value)} or more within {Configuration.antiCheatMinInterval.Value:0.##} s by the same player (the game plants one in 0.4 s; they are crops of the game, not taken away):\n");
				}
				report.Append($"    {NameOfCharacter(kv.Key)}: {kv.Value} of {plants[kv.Key]} plants\n");
			}
			return report.ToString().TrimEnd('\n');
		}
	}
}
