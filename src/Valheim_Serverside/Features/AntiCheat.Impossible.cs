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
		// ---- what no character can have: Vitals and CheatItems ------------------------------------------------------------

		/*
			Both rules read the character itself, which its own game writes, so they need no hit, no drop and no building to see a cheat.

			Vitals: the game sets the largest health, stamina and eitr once a second to a base (of the Player prefab) plus what the three foods in the
			stomach give; nothing else raises them for longer than that second. The three best foods of the game are therefore a hard ceiling. The bound
			is VitalsFactor times it, and it must be broken at two looks in a row (the looks are two seconds apart).

			CheatItems: an item that nothing in the game gives: no recipe (a switched-off one counts as a recipe: seasonal items), and no field of any
			component of any object names it (drops, chests, pickables, traders, smelters, cooking, offerings, fish, ...), except the fields that arm
			creatures. What is left are the attacks of creatures, which are items too, and the developers' items (SwordCheat).
		*/
		private static float s_maxHealthBound;
		private static float s_maxStaminaBound;
		private static float s_maxEitrBound;
		private static bool s_vitalsReady;
		private static HashSet<int> s_unobtainable;
		private static readonly Dictionary<long, int> s_vitalLooks = new Dictionary<long, int>();
		private static readonly Dictionary<Type, FieldInfo[]> s_fieldsOf = new Dictionary<Type, FieldInfo[]>();
		private static readonly Assembly s_game = typeof(ItemDrop).Assembly;
		private static readonly int[] s_worn =
		{
			ZDOVars.s_rightItem, ZDOVars.s_leftItem, ZDOVars.s_rightBackItem, ZDOVars.s_leftBackItem, ZDOVars.s_helmetItem,
			ZDOVars.s_chestItem, ZDOVars.s_legItem, ZDOVars.s_shoulderItem, ZDOVars.s_utilityItem, ZDOVars.s_trinketItem
		};

		private static void VitalBounds()
		{
			if (s_vitalsReady)
			{
				return;
			}
			Player player = ZNetScene.instance.GetPrefab(s_playerPrefab)?.GetComponent<Player>();
			if (!player)
			{
				return;
			}
			// an uncooked pie has the numbers of the cooked one, but it is a material: nobody can eat it
			List<ItemDrop> foods = ObjectDB.instance.m_items.Where(i => i).Select(i => i.GetComponent<ItemDrop>()).Where(d => d && d.m_itemData?.m_shared != null && d.m_itemData.m_shared.m_itemType == ItemDrop.ItemData.ItemType.Consumable).ToList();
			float best(Func<ItemDrop.ItemData.SharedData, float> value, out string names)
			{
				List<ItemDrop> top = foods.OrderByDescending(d => value(d.m_itemData.m_shared)).Take(3).ToList();
				names = string.Join(" + ", top.Select(d => $"{d.name} {value(d.m_itemData.m_shared):0}"));
				return top.Sum(d => Mathf.Max(0f, value(d.m_itemData.m_shared)));
			}
			// Until the first second of a character has passed its health is what the prefab says, whatever it ate.
			s_maxHealthBound = Mathf.Max(player.m_health, player.m_baseHP + best(s => s.m_food, out string health));
			s_maxStaminaBound = player.m_baseStamina + best(s => s.m_foodStamina, out string stamina);
			s_maxEitrBound = best(s => s.m_foodEitr, out string eitr);
			s_vitalsReady = true;
			float factor = Configuration.antiCheatVitalsFactor.Value;
			ServersidePlugin.logger.LogInfo($"Anti-cheat: Vitals bounds (x{factor:0.##}): health {s_maxHealthBound * factor:0} (the most the game gives is {s_maxHealthBound:0}: {health}); "
				+ $"stamina {s_maxStaminaBound * factor:0} ({s_maxStaminaBound:0}: {stamina}); eitr {s_maxEitrBound * factor:0} ({s_maxEitrBound:0}: {eitr})");
		}

		private static void Vitals(ZNetPeer peer, ZDO character)
		{
			VitalBounds();
			if (!s_vitalsReady)
			{
				return;
			}
			List<string> wrong = new List<string>();
			void check(string what, float value, float most)
			{
				float bound = most * Configuration.antiCheatVitalsFactor.Value;
				if (float.IsNaN(value) || value > bound)
				{
					wrong.Add($"{what} {value:0} (the most the game gives is {most:0}, allowed {bound:0})");
				}
			}
			check("largest health", character.GetFloat(ZDOVars.s_maxHealth, 0f), s_maxHealthBound);
			check("health", character.GetFloat(ZDOVars.s_health, 0f), s_maxHealthBound);
			check("stamina", character.GetFloat(ZDOVars.s_stamina, 0f), s_maxStaminaBound);
			check("eitr", character.GetFloat(ZDOVars.s_eitr, 0f), s_maxEitrBound);
			if (wrong.Count == 0)
			{
				s_vitalLooks.Remove(peer.m_uid);
				return;
			}
			s_vitalLooks.TryGetValue(peer.m_uid, out int looks);
			s_vitalLooks[peer.m_uid] = ++looks;
			if (looks >= 2)
			{
				Hit(Rule.Vitals, peer.m_uid, peer, null, "Player", string.Join(", ", wrong), character.GetPosition());
			}
		}

		// Whether an item (by the hash of its prefab's name) is one that nothing in the game gives a player.
		private static bool Unobtainable(int hash)
		{
			Sources();
			return s_unobtainable != null && s_unobtainable.Contains(hash) && !AllowedItem(hash);
		}

		private static bool AllowedItem(int hash)
		{
			string list = Configuration.antiCheatCheatItemsAllowed.Value;
			return !string.IsNullOrWhiteSpace(list) && list.Split(',').Any(n => n.Trim().Length > 0 && n.Trim().GetStableHashCode() == hash);
		}

		/*
			Quality: the character's save keeps the quality of every item, and the game takes it as it is: armour, damage, block and durability grow with
			it, without a ceiling. The upgrade station of 1.0 goes one step at a time past the recipe's top, each step dearer than the last, and may break
			the item (m_upgradeChance 0.65, m_breakChance 0.1), so an honest item can be past the top, but not tens of steps.
		*/
		private static readonly (int item, int quality, string where)[] s_qualitySlots =
		{
			(ZDOVars.s_rightItem, ZDOVars.s_rightItemQuality, "in the right hand"),
			(ZDOVars.s_leftItem, ZDOVars.s_leftItemQuality, "in the left hand"),
			(ZDOVars.s_rightBackItem, ZDOVars.s_rightBackItemQuality, "on the back"),
			(ZDOVars.s_leftBackItem, ZDOVars.s_leftBackItemQuality, "on the back"),
			(ZDOVars.s_shoulderItem, ZDOVars.s_shoulderItemQuality, "on the shoulders")
		};

		private static int QualityBound(int maxQuality)
		{
			return Mathf.Max(1, maxQuality) + Configuration.antiCheatQualityOver.Value;
		}

		private static void WornQuality(ZNetPeer peer, ZDO character)
		{
			foreach ((int item, int quality, string where) slot in s_qualitySlots)
			{
				int hash = character.GetInt(slot.item, 0);
				int quality = hash != 0 ? character.GetInt(slot.quality, 0) : 0;
				if (quality <= 1)
				{
					continue;
				}
				GameObject item = ObjectDB.instance.GetItemPrefab(hash);
				ItemDrop drop = item ? item.GetComponent<ItemDrop>() : null;
				if (!drop)
				{
					continue;
				}
				int top = Mathf.Max(1, drop.m_itemData.m_shared.m_maxQuality);
				if (quality > QualityBound(top))
				{
					Hit(Rule.Quality, peer.m_uid, peer, null, item.name, $"{slot.where}: quality {quality}, its recipe ends at {top}", character.GetPosition());
				}
			}
		}

		private static void Worn(ZNetPeer peer, ZDO character)
		{
			foreach (int slot in s_worn)
			{
				int hash = character.GetInt(slot, 0);
				if (hash == 0)
				{
					continue;
				}
				GameObject item = ObjectDB.instance.GetItemPrefab(hash);
				if (!item)
				{
					if (!AllowedItem(hash))
					{
						Hit(Rule.UnknownPrefab, peer.m_uid, peer, null, "#" + hash, "the character holds or wears an item that the server's game does not have", character.GetPosition());
					}
				}
				else if (Unobtainable(hash))
				{
					Hit(Rule.CheatItem, peer.m_uid, peer, null, item.name, "the character holds or wears it; no recipe, drop, chest, trader or anything else in the game gives it", character.GetPosition());
				}
			}
		}

		private static void Sources()
		{
			if (s_unobtainable != null)
			{
				return;
			}
			System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
			HashSet<int> found = new HashSet<int>();
			foreach (Recipe recipe in ObjectDB.instance.m_recipes.Where(r => r))
			{
				Gather(recipe, found, null, 0);
			}
			foreach (GameObject prefab in ZNetScene.instance.m_prefabs.Concat(ZNetScene.instance.m_nonNetViewPrefabs).Where(p => p).Distinct())
			{
				bool player = prefab.GetComponent<Player>();
				foreach (MonoBehaviour part in prefab.GetComponentsInChildren<MonoBehaviour>(true))
				{
					// what arms a creature is not given to a player
					if (part && part.GetType().Assembly == s_game && (player || !(part is Humanoid)))
					{
						Gather(part, found, prefab, 0);
					}
				}
			}
			List<string> none = ObjectDB.instance.m_items.Where(i => i && Worn(i.GetComponent<ItemDrop>()) && !found.Contains(i.name.GetStableHashCode())).Select(i => i.name).OrderBy(n => n, StringComparer.Ordinal).ToList();
			s_unobtainable = new HashSet<int>(none.Select(n => n.GetStableHashCode()));
			ServersidePlugin.logger.LogInfo($"Anti-cheat: CheatItems: {none.Count} of {ObjectDB.instance.m_items.Count} items that can be held or worn are given by nothing in the game (looked through in {watch.ElapsedMilliseconds} ms): {string.Join(", ", none)}");
		}

		// Whether the item is one to hold or wear. The others are left alone: a material that the game no longer gives (FlametalOre) can still be in
		// an old world's chests, and hair and beards are items too.
		private static bool Worn(ItemDrop drop)
		{
			if (!drop || drop.m_itemData?.m_shared == null)
			{
				return false;
			}
			switch (drop.m_itemData.m_shared.m_itemType)
			{
				case ItemDrop.ItemData.ItemType.OneHandedWeapon:
				case ItemDrop.ItemData.ItemType.TwoHandedWeapon:
				case ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft:
				case ItemDrop.ItemData.ItemType.Bow:
				case ItemDrop.ItemData.ItemType.Shield:
				case ItemDrop.ItemData.ItemType.Helmet:
				case ItemDrop.ItemData.ItemType.Chest:
				case ItemDrop.ItemData.ItemType.Legs:
				case ItemDrop.ItemData.ItemType.Hands:
				case ItemDrop.ItemData.ItemType.Shoulder:
				case ItemDrop.ItemData.ItemType.Torch:
				case ItemDrop.ItemData.ItemType.Tool:
				case ItemDrop.ItemData.ItemType.Utility:
				case ItemDrop.ItemData.ItemType.Trinket:
					return true;
				default:
					return false;
			}
		}

		// Every item that a field of the object (or of what it holds, a few levels down) names. The item an object itself is does not count.
		private static void Gather(object holder, HashSet<int> found, GameObject self, int depth)
		{
			if (holder == null || depth > 4)
			{
				return;
			}
			foreach (FieldInfo field in FieldsOf(holder.GetType()))
			{
				Take(field.GetValue(holder), found, self, depth);
			}
		}

		private static void Take(object value, HashSet<int> found, GameObject self, int depth)
		{
			switch (value)
			{
				case null:
				case string _:
					return;
				case UnityEngine.Object unity:
					GameObject go = !unity ? null : unity as GameObject ?? (unity as ItemDrop)?.gameObject;
					if (go && go != self && go.GetComponent<ItemDrop>())
					{
						found.Add(go.name.GetStableHashCode());
					}
					return;
				case IEnumerable many:
					foreach (object one in many)
					{
						Take(one, found, self, depth);
					}
					return;
				default:
					if (value.GetType().Assembly == s_game)
					{
						Gather(value, found, self, depth + 1);
					}
					return;
			}
		}

		// The fields the game's data fills in (public, not static) that can lead to an item.
		private static FieldInfo[] FieldsOf(Type type)
		{
			if (!s_fieldsOf.TryGetValue(type, out FieldInfo[] fields))
			{
				s_fieldsOf[type] = fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public).Where(f => LeadsToItem(f.FieldType)).ToArray();
			}
			return fields;
		}

		private static bool LeadsToItem(Type type)
		{
			if (type.IsArray)
			{
				return LeadsToItem(type.GetElementType());
			}
			if (type.IsGenericType)
			{
				return type.GetGenericTypeDefinition() == typeof(List<>) && LeadsToItem(type.GetGenericArguments()[0]);
			}
			if (typeof(UnityEngine.Object).IsAssignableFrom(type))
			{
				return type == typeof(GameObject) || type == typeof(ItemDrop);
			}
			return type.Assembly == s_game && !type.IsEnum;
		}
	}
}
