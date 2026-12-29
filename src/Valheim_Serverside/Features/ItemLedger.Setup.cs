using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class ItemLedger
	{
		private static void Setup()
		{
			List<string> unknown = new List<string>();
			string spec = Configuration.itemLedgerItems.Value.Trim();
			Dictionary<string, string> why = new Dictionary<string, string>(StringComparer.Ordinal);
			if (spec.Equals("auto", StringComparison.OrdinalIgnoreCase))
			{
				ProgressItems(why);
			}
			else
			{
				foreach (string name in SplitNames(spec))
				{
					why[name] = "listed";
				}
			}
			foreach (string name in SplitNames(Configuration.itemLedgerExtra.Value))
			{
				why[name] = "ExtraItems";
			}
			foreach (string name in SplitNames(Configuration.itemLedgerExclude.Value))
			{
				why.Remove(name);
			}
			foreach (KeyValuePair<string, string> entry in why)
			{
				GameObject prefab = ObjectDB.instance.GetItemPrefab(entry.Key);
				ItemDrop drop = prefab ? prefab.GetComponent<ItemDrop>() : null;
				if (!drop)
				{
					unknown.Add(entry.Key);
					continue;
				}
				s_tracked[entry.Key.GetStableHashCode()] = entry.Key;
				s_why[entry.Key] = entry.Value;
				s_sharedNames[entry.Key] = drop.m_itemData.m_shared.m_name;
			}
			// What traders sell can be bought unseen.
			List<string> sold = new List<string>();
			foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
			{
				Trader trader = prefab ? prefab.GetComponent<Trader>() : null;
				if (trader)
				{
					foreach (Trader.TradeItem item in trader.m_items.Where(t => t.m_prefab))
					{
						string name = item.m_prefab.gameObject.name;
						if (s_tracked.Remove(name.GetStableHashCode()))
						{
							s_why.Remove(name);
							sold.Add(name);
						}
					}
				}
			}
			s_tombstone = "Player_tombstone".GetStableHashCode();
			List<string> fishing = new List<string>();
			foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
			{
				if (!prefab)
				{
					continue;
				}
				int hash = prefab.name.GetStableHashCode();
				// A caught fish's extra drops go straight into the bag, unseen; the most one catch can bring is counted in.
				Fish fishWithExtras = prefab.GetComponent<Fish>();
				DropTable extraDrops = fishWithExtras ? fishWithExtras.m_extraDrops : null;
				if (extraDrops != null && !extraDrops.IsEmpty() && extraDrops.m_dropChance > 0f)
				{
					List<FishExtra> extras = new List<FishExtra>();
					foreach (DropTable.DropData d in extraDrops.m_drops.Where(d => d.m_item && d.m_item.GetComponent<ItemDrop>() && s_tracked.ContainsKey(d.m_item.name.GetStableHashCode())))
					{
						ItemDrop.ItemData.SharedData shared = d.m_item.GetComponent<ItemDrop>().m_itemData.m_shared;
						extras.Add(new FishExtra
						{
							item = d.m_item.name,
							most = Mathf.Max(Mathf.Max(1, d.m_stackMin), Mathf.Min(shared.m_maxStackSize, d.m_stackMax)),
							rolls = extraDrops.m_oneOfEach ? 1 : Mathf.Max(1, extraDrops.m_dropMax),
							scales = !d.m_dontScale,
							maxStack = shared.m_maxStackSize,
						});
					}
					if (extras.Count > 0)
					{
						s_fishExtras[hash] = extras;
						fishing.Add($"{prefab.name} {string.Join(" ", extras.Select(e => $"{CaughtWith(e)} {e.item}"))}");
					}
				}
				Container container = prefab.GetComponentInChildren<Container>(true);
				if (container)
				{
					s_containers[hash] = new Vector2i(Mathf.Max(8, container.m_width), Mathf.Max(8, container.m_height));
					if (container.m_autoDestroyEmpty || prefab.GetComponent<TombStone>())
					{
						s_goneWhenEmpty.Add(hash);
					}
					// Destroyed, a ship or cart moves its cargo into a crate; a chest spills it.
					if (!container.m_destroyedLootPrefab)
					{
						s_dumpingContainers.Add(hash);
					}
				}
				if (prefab.GetComponent<ItemStand>())
				{
					s_itemStands.Add(hash);
				}
				Fish fishPrefab = prefab.GetComponent<Fish>();
				if (fishPrefab && !prefab.GetComponent<ItemDrop>() && fishPrefab.m_pickupItem
					&& s_tracked.ContainsKey(fishPrefab.m_pickupItem.name.GetStableHashCode()))
				{
					s_fishPickups[hash] = new KeyValuePair<string, int>(fishPrefab.m_pickupItem.name, Mathf.Max(1, fishPrefab.m_pickupItemStackSize));
				}
				ArmorStand armorStand = prefab.GetComponent<ArmorStand>();
				if (armorStand && armorStand.m_slots.Count > 0)
				{
					s_armorStands[hash] = Mathf.Min(armorStand.m_slots.Count, SlotItem.Length);
				}
				Piece piece = prefab.GetComponent<Piece>();
				if (piece && piece.m_resources != null)
				{
					List<KeyValuePair<string, int>> cost = piece.m_resources
						.Where(r => r.m_resItem && s_tracked.ContainsKey(r.m_resItem.gameObject.name.GetStableHashCode()) && r.m_amount > 0)
						.Select(r => new KeyValuePair<string, int>(r.m_resItem.gameObject.name, r.m_amount)).ToList();
					if (cost.Count > 0)
					{
						s_pieceCosts[hash] = cost;
					}
				}
			}
			/*
				The crafting bonus (InventoryGui.DoCrafting): at a station with a crafting skill, each craft of a
				stack may add m_craftBonusAmount, cumulatively over a multi-craft -- the n-th lucky craft of a batch
				adds n of them. A whole batch of five in luck yields fifteen more, three per craft: that much is
				counted as possible, so no amount of luck reads as another world.
			*/
			InventoryGui gui = Resources.FindObjectsOfTypeAll<InventoryGui>().FirstOrDefault();
			int batch = gui ? Mathf.Max(1, gui.m_multiCraftAmount) : 5;
			int luck = gui && gui.m_craftBonusChance <= 0f ? 0 : Mathf.CeilToInt((gui ? gui.m_craftBonusAmount : 1) * (batch + 1) / 2f);
			foreach (Recipe recipe in ObjectDB.instance.m_recipes)
			{
				if (!recipe || !recipe.m_enabled || recipe.m_noCraftOnlyUpgrade || !recipe.m_item || !s_tracked.ContainsKey(recipe.m_item.gameObject.name.GetStableHashCode()))
				{
					continue;
				}
				string made = recipe.m_item.gameObject.name;
				if (!s_recipes.TryGetValue(made, out List<RecipeInfo> list))
				{
					s_recipes[made] = list = new List<RecipeInfo>();
				}
				List<Ingredient> ingredients = recipe.m_resources.Where(r => r != null && r.m_resItem && (r.m_amount > 0 || r.m_amountPerLevel > 0)).Select(r => new Ingredient
				{
					item = r.m_resItem.gameObject.name,
					tracked = s_tracked.ContainsKey(r.m_resItem.gameObject.name.GetStableHashCode()),
					upgrader = r.m_upgraderResource,
					requirement = r,
				}).ToList();
				ItemDrop.ItemData.SharedData shared = recipe.m_item.m_itemData.m_shared;
				// One of several ingredients (Recipe.GetAmount): a better one, or one that gives extra, yields more.
				int better = !recipe.m_requireOnlyOneIngredient ? 0 : ingredients.Where(i => !i.upgrader)
					.Select(i => Mathf.CeilToInt((Mathf.Max(1, i.requirement.m_resItem.m_itemData.m_shared.m_maxQuality) - 1) * recipe.m_amount * recipe.m_qualityResultAmountMultiplier)
						+ Mathf.Max(0, i.requirement.m_extraAmountOnlyOneIngredient))
					.DefaultIfEmpty(0).Max();
				bool lucky = recipe.m_craftingStation && recipe.m_craftingStation.m_craftingSkill != Skills.SkillType.None && shared.m_maxStackSize > 1;
				float returns = ingredients.Where(i => i.upgrader).Select(i => i.requirement.m_resItem.m_itemData.m_shared)
					.Where(s => s.m_breakChance > 0f).Select(s => s.m_breakReturnIngreientsAmount).DefaultIfEmpty(0f).Max();
				RecipeInfo info = new RecipeInfo
				{
					amount = Mathf.Max(1, recipe.m_amount),
					anyOne = recipe.m_requireOnlyOneIngredient,
					maxQuality = Mathf.Max(1, shared.m_maxQuality),
					upgradeStation = ingredients.Any(i => i.upgrader),
					breakReturns = returns,
					ingredients = ingredients,
				};
				info.most = info.amount + better + (lucky ? luck : 0);
				list.Add(info);
				list.Sort((a, b) => a.amount.CompareTo(b.amount));
				if (returns > 0f)
				{
					foreach (Ingredient ingredient in ingredients.Where(i => i.tracked && !i.upgrader && i.requirement.m_recover))
					{
						if (!s_salvage.TryGetValue(ingredient.item, out List<string> from))
						{
							s_salvage[ingredient.item] = from = new List<string>();
						}
						if (!from.Contains(made))
						{
							from.Add(made);
						}
					}
				}
			}
			Load();
			string summary = $"Item ledger: {Configuration.itemLedgerMode.Value}. Tracking {s_tracked.Count} item(s); {s_accounts.Count} account(s) in {Path.GetFileName(s_path)}, "
				+ $"counting since {s_started:yyyy-MM-dd HH:mm} UTC{(InGrace() ? $" (grace until {s_started.AddHours(Configuration.itemLedgerGraceHours.Value):yyyy-MM-dd HH:mm}: no character counts as new)" : "")}; "
				+ $"{s_recipes.Count} of them have recipes, {s_pieceCosts.Count} kinds of piece are built with them; a craft at a station may yield {luck} more of a stack by luck."
				+ (unknown.Count > 0 ? $" Unknown item names ignored: {string.Join(", ", unknown)}." : "")
				+ (sold.Count > 0 ? $" Sold by traders, not tracked: {string.Join(", ", sold.OrderBy(n => n))}." : "")
				+ (fishing.Count > 0 ? $" A caught fish counts in at most: {string.Join(", ", fishing.OrderBy(n => n))}." : "");
			ServersidePlugin.logger.LogInfo(summary);
			GuardLog.Write(summary);
			foreach (IGrouping<string, string> group in s_why.GroupBy(kv => kv.Value.StartsWith("dropped by ", StringComparison.Ordinal) ? "dropped by a boss" : kv.Value, kv => kv.Key).OrderBy(g => g.Key))
			{
				GuardLog.Write($"Item ledger: tracked, {group.Key} ({group.Count()}): {string.Join(", ", group.OrderBy(n => n))}");
			}
			s_ready = true;
		}

		private static IEnumerable<string> SplitNames(string list)
		{
			return (list ?? "").Split(',').Select(n => n.Trim()).Where(n => n.Length > 0);
		}

		private static bool IsWorkbench(CraftingStation station)
		{
			return station && global::Utils.GetPrefabName(station.gameObject) == "piece_workbench";
		}

		/*
			The items that lock progress, from the game's own data:
			- what the game does not let through a portal (ores, metals, dragon eggs);
			- what bosses drop, and what summons them;
			- materials that every recipe and piece using them needs more than a level 1 workbench for, and
			  items that every recipe making them needs more for: what a forge, cauldron, black forge,
			  galdr table ... or an upgraded workbench makes, and what goes into it.
		*/
		private static void ProgressItems(Dictionary<string, string> why)
		{
			void Add(string name, string reason)
			{
				if (!why.ContainsKey(name))
				{
					why[name] = reason;
				}
			}
			foreach (GameObject item in ObjectDB.instance.m_items)
			{
				ItemDrop drop = item ? item.GetComponent<ItemDrop>() : null;
				if (drop && !drop.m_itemData.m_shared.m_teleportable)
				{
					Add(item.name, "cannot go through a portal");
				}
			}
			foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
			{
				Character character = prefab ? prefab.GetComponent<Character>() : null;
				CharacterDrop drops = character && character.m_boss ? prefab.GetComponent<CharacterDrop>() : null;
				if (drops)
				{
					foreach (CharacterDrop.Drop d in drops.m_drops.Where(d => d.m_prefab && d.m_prefab.GetComponent<ItemDrop>()))
					{
						Add(d.m_prefab.name, "dropped by " + prefab.name);
					}
				}
			}
			foreach (string name in BossSummonItems)
			{
				Add(name, "summons a boss");
			}
			// Materials: true while a basic use (no station, or a level 1 workbench) has been seen.
			Dictionary<string, bool> basicUse = new Dictionary<string, bool>(StringComparer.Ordinal);
			Dictionary<string, bool> basicMake = new Dictionary<string, bool>(StringComparer.Ordinal);
			void Use(Piece.Requirement[] requirements, bool advanced)
			{
				foreach (Piece.Requirement r in requirements ?? new Piece.Requirement[0])
				{
					if (r != null && r.m_resItem)
					{
						string name = r.m_resItem.gameObject.name;
						basicUse[name] = (basicUse.TryGetValue(name, out bool basic) && basic) || !advanced;
					}
				}
			}
			foreach (Recipe recipe in ObjectDB.instance.m_recipes)
			{
				if (recipe && recipe.m_enabled && recipe.m_item)
				{
					bool advanced = recipe.m_craftingStation && (!IsWorkbench(recipe.m_craftingStation) || recipe.m_minStationLevel > 1);
					Use(recipe.m_resources, advanced);
					string made = recipe.m_item.gameObject.name;
					basicMake[made] = (basicMake.TryGetValue(made, out bool basic) && basic) || !advanced;
				}
			}
			// Pieces the player can build: those in the build tools' piece tables.
			foreach (GameObject item in ObjectDB.instance.m_items)
			{
				PieceTable table = item ? item.GetComponent<ItemDrop>()?.m_itemData.m_shared.m_buildPieces : null;
				if (!table)
				{
					continue;
				}
				foreach (GameObject pieceObject in table.m_pieces)
				{
					Piece piece = pieceObject ? pieceObject.GetComponent<Piece>() : null;
					if (piece)
					{
						Use(piece.m_resources, piece.m_craftingStation && !IsWorkbench(piece.m_craftingStation));
					}
				}
			}
			foreach (KeyValuePair<string, bool> use in basicUse.Where(u => !u.Value))
			{
				Add(use.Key, "only used past a level 1 workbench");
			}
			foreach (KeyValuePair<string, bool> make in basicMake.Where(m => !m.Value))
			{
				Add(make.Key, "only made past a level 1 workbench");
			}
		}
	}
}
