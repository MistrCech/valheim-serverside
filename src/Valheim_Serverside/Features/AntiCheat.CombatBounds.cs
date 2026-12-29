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
		// ---- what the game says is possible -------------------------------------------------------------------------------

		private static bool s_boundsReady;
		private static float s_maxHit;
		private static float s_maxHitTamedOnly;
		private static float s_shieldMax;
		private static float s_armorAdd;
		private static float s_armorMultiplier = 1f;
		private static readonly Dictionary<int, float> s_skillBonus = new Dictionary<int, float>();
		private static readonly Dictionary<int, float> s_skillStep = new Dictionary<int, float>();
		// For each skill a hit can name: the skills of the weapons that send it, whose level the hit carries (an axe on a tree: WoodCutting, with the level of Axes).
		private static readonly Dictionary<int, HashSet<int>> s_levelSkills = new Dictionary<int, HashSet<int>>();
		private static readonly float[] s_levelCost = new float[102];
		private static readonly Dictionary<int, ItemDrop.ItemData.SharedData> s_shared = new Dictionary<int, ItemDrop.ItemData.SharedData>();

		private static readonly Skills.SkillType[] TrackedSkills =
		{
			Skills.SkillType.Swords, Skills.SkillType.Knives, Skills.SkillType.Clubs, Skills.SkillType.Polearms, Skills.SkillType.Spears, Skills.SkillType.Axes,
			Skills.SkillType.Bows, Skills.SkillType.Crossbows, Skills.SkillType.Unarmed, Skills.SkillType.Pickaxes, Skills.SkillType.WoodCutting, Skills.SkillType.ElementalMagic,
		};

		private static bool IsMelee(Skills.SkillType skill)
		{
			switch (skill)
			{
				case Skills.SkillType.Swords:
				case Skills.SkillType.Knives:
				case Skills.SkillType.Clubs:
				case Skills.SkillType.Polearms:
				case Skills.SkillType.Spears:
				case Skills.SkillType.Axes:
				case Skills.SkillType.Unarmed:
				case Skills.SkillType.Pickaxes:
				case Skills.SkillType.WoodCutting:
					return true;
				default:
					return false;
			}
		}

		private static void LevelSkills()
		{
			void Add(Skills.SkillType named, Skills.SkillType weapon)
			{
				if (!s_levelSkills.TryGetValue((int)named, out HashSet<int> of))
				{
					s_levelSkills[(int)named] = of = new HashSet<int>();
				}
				of.Add((int)weapon);
			}
			foreach (GameObject prefab in ObjectDB.instance.m_items)
			{
				ItemDrop.ItemData.SharedData shared = prefab ? prefab.GetComponent<ItemDrop>()?.m_itemData?.m_shared : null;
				if (shared == null || !IsWeaponType(shared.m_itemType))
				{
					continue;
				}
				Add(shared.m_skillType, shared.m_skillType);
				foreach (Attack attack in new[] { shared.m_attack, shared.m_secondaryAttack })
				{
					if (attack != null && attack.m_specialHitSkill != Skills.SkillType.None)
					{
						Add(attack.m_specialHitSkill, shared.m_skillType);
					}
				}
			}
			ServersidePlugin.logger.LogInfo("Anti-cheat: a hit's level is that of the weapon's own skill: " + string.Join(", ", s_levelSkills.Where(kv => kv.Value.Any(v => v != kv.Key)).Select(kv => $"{(Skills.SkillType)kv.Key} carries {string.Join(" or ", kv.Value.Select(v => ((Skills.SkillType)v).ToString()))}")));
		}

		// The skill whose level a hit carries. The game counts the experience for the skill the target asks for (HitData.m_skill) but sends the level of the
		// weapon's own skill. None when the weapons that send this skill differ and the one in hand does not tell which it was.
		private static Skills.SkillType LevelSkill(ZDO character, Skills.SkillType named)
		{
			if (!s_levelSkills.TryGetValue((int)named, out HashSet<int> of) || of.Count == 0)
			{
				return named;
			}
			if (of.Count == 1)
			{
				return (Skills.SkillType)of.First();
			}
			ItemDrop.ItemData.SharedData held = WeaponIn(character, out _, out _);
			return held != null && of.Contains((int)held.m_skillType) ? held.m_skillType : Skills.SkillType.None;
		}

		private static bool IsTracked(Skills.SkillType skill)
		{
			return Array.IndexOf(TrackedSkills, skill) >= 0;
		}

		// What the server's game says is the most that anything gives: computed once, from the status effects and items of ObjectDB, and logged.
		// - the largest absorb a protection shield can have (SE_Shield, at skill 100, in the world's level);
		// - the armour a status effect adds to a character (SE_Stats), for the armour the Unhurt rule allows;
		// - for each tracked skill, the sum of all that any status effect adds to its level (the server cannot know which are active);
		// - the cost of each level (the experience from level 0 to L) and the experience step of each skill (from the Player prefab);
		// - the strongest hit a weapon can send (the best weapon at the best quality it has, every multiplier at its largest).
		private static void CombatBounds()
		{
			if (s_boundsReady)
			{
				return;
			}
			s_boundsReady = true;
			try
			{
				List<StatusEffect> effects = new List<StatusEffect>();
				HashSet<StatusEffect> known = new HashSet<StatusEffect>();
				void add(StatusEffect e)
				{
					if (e != null && known.Add(e))
					{
						effects.Add(e);
					}
				}
				foreach (StatusEffect e in ObjectDB.instance.m_StatusEffects)
				{
					add(e);
				}
				float strongestMelee = 0f, strongestAmmo = 0f, strongestBow = 0f, strongestTamedOnly = 0f, damageMultiplier = 1f;
				float worldLevel = Mathf.Max(0f, Game.m_worldLevel);
				float worldDamage = worldLevel * (Game.instance != null ? Game.instance.m_worldLevelGearBaseDamage : 120);
				List<(float hit, string name, float total, float multiplier)> melee = new List<(float, string, float, float)>();
				string meleeName = "?", ammoName = "?", bowName = "?", tamedOnlyName = "?";
				Dictionary<string, Recipe> recipeOf = new Dictionary<string, Recipe>();
				foreach (Recipe r in ObjectDB.instance.m_recipes)
				{
					if (r != null && r.m_enabled && r.m_item != null)
					{
						recipeOf[r.m_item.name] = r;
					}
				}
				HashSet<string> craftable = new HashSet<string>(recipeOf.Keys);
				// the status effects of the items first: what a status effect does to an attack (SE_Stats.ModifyAttack) is a multiplier on the whole
				// hit and a percentage on each damage type of its own, so the percentages are taken type by type (the Elder's +60% is chop only)
				foreach (GameObject go in ObjectDB.instance.m_items)
				{
					ItemDrop drop = go ? go.GetComponent<ItemDrop>() : null;
					if (drop != null)
					{
						ItemDrop.ItemData.SharedData s = drop.m_itemData.m_shared;
						add(s.m_equipStatusEffect);
						add(s.m_setStatusEffect);
						add(s.m_consumeStatusEffect);
						add(s.m_attackStatusEffect);
					}
				}
				HitData.DamageTypes percent = default;
				foreach (SE_Stats st in effects.OfType<SE_Stats>())
				{
					damageMultiplier = Mathf.Max(damageMultiplier, st.m_damageModifier);
					HitData.DamageTypes p = st.m_percentigeDamageModifiers;
					percent.m_damage = Mathf.Max(percent.m_damage, p.m_damage);
					percent.m_blunt = Mathf.Max(percent.m_blunt, p.m_blunt);
					percent.m_slash = Mathf.Max(percent.m_slash, p.m_slash);
					percent.m_pierce = Mathf.Max(percent.m_pierce, p.m_pierce);
					percent.m_chop = Mathf.Max(percent.m_chop, p.m_chop);
					percent.m_pickaxe = Mathf.Max(percent.m_pickaxe, p.m_pickaxe);
					percent.m_fire = Mathf.Max(percent.m_fire, p.m_fire);
					percent.m_frost = Mathf.Max(percent.m_frost, p.m_frost);
					percent.m_lightning = Mathf.Max(percent.m_lightning, p.m_lightning);
					percent.m_poison = Mathf.Max(percent.m_poison, p.m_poison);
					percent.m_spirit = Mathf.Max(percent.m_spirit, p.m_spirit);
					percent.m_nonPlayer = Mathf.Max(percent.m_nonPlayer, p.m_nonPlayer);
				}
				string percentText = string.Join(" ", new[] { ("damage", percent.m_damage), ("blunt", percent.m_blunt), ("slash", percent.m_slash), ("pierce", percent.m_pierce),
					("chop", percent.m_chop), ("pickaxe", percent.m_pickaxe), ("fire", percent.m_fire), ("frost", percent.m_frost), ("lightning", percent.m_lightning),
					("poison", percent.m_poison), ("spirit", percent.m_spirit), ("nonPlayer", percent.m_nonPlayer) }.Where(t => t.Item2 > 0f).Select(t => $"{t.Item1} +{t.Item2 * 100f:0}%"));
				foreach (GameObject go in ObjectDB.instance.m_items)
				{
					ItemDrop drop = go ? go.GetComponent<ItemDrop>() : null;
					if (drop == null)
					{
						continue;
					}
					ItemDrop.ItemData.SharedData shared = drop.m_itemData.m_shared;
					add(shared.m_equipStatusEffect);
					add(shared.m_setStatusEffect);
					add(shared.m_consumeStatusEffect);
					add(shared.m_attackStatusEffect);
					bool weapon = shared.m_itemType == ItemDrop.ItemData.ItemType.OneHandedWeapon || shared.m_itemType == ItemDrop.ItemData.ItemType.TwoHandedWeapon
						|| shared.m_itemType == ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft || shared.m_itemType == ItemDrop.ItemData.ItemType.Bow || shared.m_itemType == ItemDrop.ItemData.ItemType.Ammo;
					// only what a player can make: the items of creatures (their attacks are items too) and the admin-only ones (SledgeCheat) have no recipe
					if (!weapon || !craftable.Contains(drop.name))
					{
						continue;
					}
					HitData.DamageTypes damage = shared.m_damages;
					damage.Add(shared.m_damagesPerLevel, Mathf.Max(0, shared.m_maxQuality - 1));
					if (worldDamage > 0f)
					{
						// ItemData.GetDamage(quality, worldLevel): IncreaseEqually(..., separate utility damage). The chop part grows on top of the increase,
						// so the total grows by more than worldDamage; the game's own method says what it comes to.
						damage.IncreaseEqually(worldDamage, true);
					}
					damage.Modify(percent);
					float total = damage.GetTotalDamage();
					float multiplier = 1f;
					foreach (Attack attack in new[] { shared.m_attack, shared.m_secondaryAttack })
					{
						if (attack == null)
						{
							continue;
						}
						float m = Mathf.Max(1f, attack.m_damageMultiplier);
						if (attack.m_attackChainLevels > 1)
						{
							m *= Mathf.Max(1f, attack.m_lastChainDamageMultiplier);
						}
						m *= 1f + Mathf.Max(0f, attack.m_damageMultiplierByTotalHealthMissing);
						multiplier = Mathf.Max(multiplier, m);
					}
					float hit = total * multiplier;
					if (shared.m_tamedOnly)
					{
						// a weapon that only works on tamed animals (the butcher knife) has a bound of its own, used only against a tamed target
						if (hit > strongestTamedOnly)
						{
							strongestTamedOnly = hit;
							tamedOnlyName = drop.name;
						}
						continue;
					}
					if (shared.m_itemType == ItemDrop.ItemData.ItemType.Ammo)
					{
						if (hit > strongestAmmo)
						{
							strongestAmmo = hit;
							ammoName = drop.name;
						}
					}
					else if (shared.m_itemType == ItemDrop.ItemData.ItemType.Bow)
					{
						if (hit > strongestBow)
						{
							strongestBow = hit;
							bowName = drop.name;
						}
					}
					else
					{
						melee.Add((hit, drop.name + "[q" + shared.m_maxQuality + " a" + (shared.m_attack != null ? shared.m_attack.m_damageMultiplier.ToString("0.##") + "/" + shared.m_attack.m_attackChainLevels + "/" + shared.m_attack.m_lastChainDamageMultiplier.ToString("0.##") + "/" + shared.m_attack.m_damageMultiplierByTotalHealthMissing.ToString("0.##") : "-") + " b" + (shared.m_secondaryAttack != null ? shared.m_secondaryAttack.m_damageMultiplier.ToString("0.##") + "/" + shared.m_secondaryAttack.m_damageMultiplierByTotalHealthMissing.ToString("0.##") : "-") + " " + (recipeOf.TryGetValue(drop.name, out Recipe rec) ? (rec.m_craftingStation ? rec.m_craftingStation.name : "no station") + " " + rec.m_minStationLevel : "-") + "]", total, multiplier));
						if (hit > strongestMelee)
						{
							strongestMelee = hit;
							meleeName = drop.name;
						}
					}
				}
				foreach (StatusEffect e in effects)
				{
					if (e is SE_Shield shield)
					{
						s_shieldMax = Mathf.Max(s_shieldMax, shield.m_absorbDamage + shield.m_absorbDamagePerSkillLevel * 100f + shield.m_absorbDamageWorldLevel * worldLevel);
					}
				}
				// armour: the largest additions of two effects at once, and the largest multiplier
				List<float> adds = effects.OfType<SE_Stats>().Select(s => s.m_addArmor).Where(a => a > 0f).OrderByDescending(a => a).ToList();
				s_armorAdd = adds.Take(2).Sum();
				s_armorMultiplier = 1f + effects.OfType<SE_Stats>().Select(s => s.m_armorMultiplier).DefaultIfEmpty(0f).Max();
				foreach (Skills.SkillType skill in TrackedSkills)
				{
					float bonus = 0f;
					foreach (SE_Stats stats in effects.OfType<SE_Stats>())
					{
						if (stats.m_skillLevel != Skills.SkillType.None && (stats.m_skillLevel == Skills.SkillType.All || stats.m_skillLevel == skill) && stats.m_skillLevelModifier > 0f)
						{
							bonus += stats.m_skillLevelModifier;
						}
						if (stats.m_skillLevel2 != Skills.SkillType.None && (stats.m_skillLevel2 == Skills.SkillType.All || stats.m_skillLevel2 == skill) && stats.m_skillLevelModifier2 > 0f)
						{
							bonus += stats.m_skillLevelModifier2;
						}
					}
					s_skillBonus[(int)skill] = bonus;
				}
				LevelSkills();
				Skills skills = ZNetScene.instance.GetPrefab("Player")?.GetComponent<Skills>();
				if (skills != null)
				{
					foreach (Skills.SkillDef def in skills.m_skills)
					{
						s_skillStep[(int)def.m_skill] = def.m_increseStep;
					}
				}
				for (int level = 1; level <= 100; level++)
				{
					s_levelCost[level] = s_levelCost[level - 1] + Mathf.Pow(level, 1.5f) * 0.5f + 0.5f;
				}
				s_levelCost[101] = s_levelCost[100];
				// the percentages of status effects are in each weapon's total already (type by type); the multiplier is on the whole hit
				float strongest = Mathf.Max(strongestMelee, strongestBow + strongestAmmo) * damageMultiplier;
				s_maxHit = strongest * 1.5f;
				s_maxHitTamedOnly = strongestTamedOnly * damageMultiplier * 1.5f;
				ServersidePlugin.logger.LogInfo($"Anti-cheat: Damage bound {(Configuration.antiCheatMaxDamage.Value > 0f ? Configuration.antiCheatMaxDamage.Value.ToString("0") + " (MaxDamage)" : s_maxHit.ToString("0") + " (automatic)")}; automatic {s_maxHit:0} = the strongest hit {strongest:0} x 1.5, "
					+ $"tamed targets with a tamed-only weapon {s_maxHitTamedOnly:0} ({tamedOnlyName} {strongestTamedOnly:0}); status effects x{damageMultiplier:0.##} and by type {(percentText.Length > 0 ? percentText : "nothing")} at most, world level {worldLevel:0} adds {worldDamage:0} per weapon");
				ServersidePlugin.logger.LogInfo($"Anti-cheat: combat bounds from the game: the largest protection shield absorbs {s_shieldMax:0}; status effects add up to {s_armorAdd:0} armour (x{s_armorMultiplier:0.##}); "
					+ $"the strongest hit a weapon sends, all multipliers at their largest (x{damageMultiplier:0.##} and the percentages by type for status effects): {strongest:0} (melee {strongestMelee:0} {meleeName}; bow {strongestBow:0} {bowName} + arrow {strongestAmmo:0} {ammoName})");
				ServersidePlugin.logger.LogInfo("Anti-cheat: the strongest melee weapons (hit = damage at the top quality x the largest attack multiplier): "
					+ string.Join(", ", melee.OrderByDescending(m => m.hit).Take(12).Select(m => $"{m.name} {m.hit:0} ({m.total:0} x {m.multiplier:0.##})")));
				ServersidePlugin.logger.LogInfo("Anti-cheat: skill level bonus of status effects, most of any: " + string.Join(", ", TrackedSkills.Select(s => $"{s} +{s_skillBonus[(int)s]:0.#} (step {(s_skillStep.TryGetValue((int)s, out float step) ? step : 0f):0.##})")));
			}
			catch (Exception e)
			{
				s_boundsReady = false;
				s_shieldMax = 0f;
				s_maxHit = 0f;
				s_maxHitTamedOnly = 0f;
				Fault(e);
			}
		}

		// The item whose name hash a character's data holds in a slot (the game writes the hash of the prefab's name).
		private static ItemDrop.ItemData.SharedData SharedOf(int hash)
		{
			if (hash == 0)
			{
				return null;
			}
			if (!s_shared.TryGetValue(hash, out ItemDrop.ItemData.SharedData shared))
			{
				GameObject go = ObjectDB.instance.GetItemPrefab(hash);
				ItemDrop drop = go ? go.GetComponent<ItemDrop>() : null;
				s_shared[hash] = shared = drop != null ? drop.m_itemData.m_shared : null;
			}
			return shared;
		}

		private static bool IsWeaponType(ItemDrop.ItemData.ItemType type)
		{
			return type == ItemDrop.ItemData.ItemType.OneHandedWeapon || type == ItemDrop.ItemData.ItemType.TwoHandedWeapon || type == ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft;
		}

		// The weapon a character holds: the right hand's item, or the left hand's when that is a two-handed weapon that goes in the left. Its quality is
		// 0 when the character does not say.
		private static ItemDrop.ItemData.SharedData WeaponIn(ZDO character, out int quality, out string name)
		{
			quality = 0;
			name = "";
			int right = character.GetInt(ZDOVars.s_rightItem, 0);
			ItemDrop.ItemData.SharedData shared = SharedOf(right);
			if (shared != null && IsWeaponType(shared.m_itemType))
			{
				name = ObjectDB.instance.GetItemPrefab(right).name;
				quality = character.GetInt(ZDOVars.s_rightItemQuality, 0);
				return shared;
			}
			int left = character.GetInt(ZDOVars.s_leftItem, 0);
			shared = SharedOf(left);
			if (shared != null && shared.m_itemType == ItemDrop.ItemData.ItemType.TwoHandedWeaponLeft)
			{
				name = ObjectDB.instance.GetItemPrefab(left).name;
				quality = character.GetInt(ZDOVars.s_leftItemQuality, 0);
				return shared;
			}
			return null;
		}

		// The most armour the character could be wearing: each worn piece at its largest quality (and `over` steps past it), and what the effects can add, with a quarter over.
		private static float ArmorUpper(ZDO character, int over = 0)
		{
			float armor = 0f;
			float world = Mathf.Max(0f, Game.m_worldLevel) * (Game.instance != null ? Game.instance.m_worldLevelGearBaseAC : 38);
			foreach (int slot in new[] { ZDOVars.s_helmetItem, ZDOVars.s_chestItem, ZDOVars.s_legItem, ZDOVars.s_shoulderItem })
			{
				ItemDrop.ItemData.SharedData shared = SharedOf(character.GetInt(slot, 0));
				if (shared != null)
				{
					armor += shared.m_armor + shared.m_armorPerLevel * Mathf.Max(0, shared.m_maxQuality - 1 + over) + world;
				}
			}
			return (armor + s_armorAdd) * s_armorMultiplier * 1.25f;
		}
	}
}
