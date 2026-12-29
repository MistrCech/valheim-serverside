using FeaturesLib;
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
		// ---- values that no game makes: WorldLevel, Hits, Dodge, Armor, Altered -----------------------------------------------------

		/*
			WorldLevel: every item carries the level of the world it was made in (0 to 255 in the save, 0 to 10 in the game), and each level is worth 38 armour
			and 120 damage. The game takes the number in a character's save as it is. The server sees it on an item dropped on the ground, in the hits of
			a weapon, and in a grave, which is the one place where a helmet, a chest piece and leggings are seen with their numbers. (The graves are also looked
			through for Quality and CheatItems.)

			A character may bring an item from another world of a higher level, so the bound is MaxWorldLevel (10, the game's own ceiling) or the level of this world.
		*/
		private static int WorldLevelBound()
		{
			return Mathf.Max(Game.m_worldLevel, Configuration.antiCheatMaxWorldLevel.Value);
		}

		private static string WorldLevelText(int level)
		{
			return $"world level {level}, this world is at {Game.m_worldLevel} and at most {WorldLevelBound()} is allowed";
		}

		// What a new grave holds. The grave and what is in it stay: only the player is acted on.
		private static void Grave(ZDO zdo, ZNetPeer peer, long user, Info info, Vector3 pos)
		{
			bool world = ModeOf(Rule.WorldLevel) != Mode.Off, quality = ModeOf(Rule.Quality) != Mode.Off, none = ModeOf(Rule.CheatItem) != Mode.Off;
			byte[] data = world || quality || none ? zdo.GetByteArray(ZDOVars.s_items) : null;
			if (data == null || data.Length < 8)
			{
				return;
			}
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
				if (world && item.m_worldLevel > WorldLevelBound())
				{
					Hit(Rule.WorldLevel, user, peer, null, content.name, "in the player's grave: " + WorldLevelText(item.m_worldLevel), pos);
				}
				if (quality && item.m_quality > QualityBound(content.maxQuality))
				{
					Hit(Rule.Quality, user, peer, null, content.name, $"in the player's grave: quality {item.m_quality}, its recipe ends at {content.maxQuality}", pos);
				}
				if (none && Unobtainable(hash))
				{
					Hit(Rule.CheatItem, user, peer, null, content.name, "in the player's grave; no recipe, drop, chest, trader or anything else in the game gives it", pos);
				}
			}
		}

		/*
			Hits: the game that hits writes everything the hit does, and the receiver believes it. Damage bounds the sum of a player's own hits; this rule looks
			at the rest:
			- a part of the damage that is negative or not a number (a negative part hides a large one from the sum);
			- the bonus of a hit from behind, the stagger multiplier and the tool tier, against the largest that any item, projectile or area of the game has;
			- a hit past the target's PvP setting (the game does that only to the one who made the area, unless an area says otherwise);
			- a hit in the name of another player's character;
			- a hit with no attacker, or a creature's, on a creature, another player or a building that is stronger than anything in the game deals.
			  (The game sends a hit of 1E10 with no attacker when a player takes down a piece that is a creature, such as a training dummy: let through.)
		*/
		private static bool s_hitBoundsReady;
		private static float s_maxBackstab, s_maxStagger, s_maxCreatureHit;
		private static int s_maxTier;
		// The largest stagger multiplier of the items of each skill: a bash with a shield has x1000, a weapon a few times.
		private static readonly Dictionary<Skills.SkillType, float> s_staggerOf = new Dictionary<Skills.SkillType, float>();
		// 1 a creature, 2 a player's character, 3 a building; 0 anything else, and a piece that is a creature
		private static readonly Dictionary<int, int> s_targetKind = new Dictionary<int, int>();

		private static void HitBounds()
		{
			if (s_hitBoundsReady)
			{
				return;
			}
			s_hitBoundsReady = true;
			CombatBounds();
			string back = "?", stagger = "?", tier = "?", creature = "?";
			void most(ref float largest, ref string of, float value, string name)
			{
				if (value > largest)
				{
					largest = value;
					of = name;
				}
			}
			float tiers = 0f;
			List<string> past = new List<string>();
			foreach (GameObject go in ObjectDB.instance.m_items.Where(i => i))
			{
				ItemDrop.ItemData.SharedData shared = go.GetComponent<ItemDrop>()?.m_itemData?.m_shared;
				// the hair of the character editor is an item too, with a tier of its own meaning
				if (shared == null || shared.m_itemType == ItemDrop.ItemData.ItemType.Customization || shared.m_toolTier >= 1000 || Unobtainable(go.name.GetStableHashCode()))
				{
					continue;
				}
				most(ref s_maxBackstab, ref back, shared.m_backstabBonus, go.name);
				most(ref tiers, ref tier, shared.m_toolTier, go.name);
				foreach (Attack attack in new[] { shared.m_attack, shared.m_secondaryAttack }.Where(a => a != null))
				{
					most(ref s_maxStagger, ref stagger, attack.m_staggerMultiplier, go.name);
					s_staggerOf.TryGetValue(shared.m_skillType, out float before);
					s_staggerOf[shared.m_skillType] = Mathf.Max(1f, before, attack.m_staggerMultiplier);
				}
			}
			foreach (GameObject prefab in ZNetScene.instance.m_prefabs.Concat(ZNetScene.instance.m_nonNetViewPrefabs).Where(p => p).Distinct())
			{
				foreach (Projectile part in prefab.GetComponentsInChildren<Projectile>(true))
				{
					most(ref s_maxBackstab, ref back, part.m_backstabBonus, prefab.name);
				}
				foreach (Aoe part in prefab.GetComponentsInChildren<Aoe>(true))
				{
					most(ref s_maxBackstab, ref back, part.m_backstabBonus, prefab.name);
					most(ref tiers, ref tier, part.m_toolTier, prefab.name);
					if (part.m_ignorePVP)
					{
						past.Add(prefab.name);
					}
				}
				foreach (ImpactEffect part in prefab.GetComponentsInChildren<ImpactEffect>(true))
				{
					most(ref tiers, ref tier, part.m_toolTier, prefab.name);
					most(ref s_maxCreatureHit, ref creature, part.m_damages.GetTotalDamage(), prefab.name);
				}
				foreach (Fire part in prefab.GetComponentsInChildren<Fire>(true))
				{
					most(ref tiers, ref tier, part.m_toolTier, prefab.name);
				}
				Humanoid humanoid = prefab.GetComponent<Humanoid>();
				if (!humanoid || humanoid is Player)
				{
					continue;
				}
				IEnumerable<GameObject> arms = new[] { humanoid.m_defaultItems, humanoid.m_randomWeapon, humanoid.m_randomShield }.Where(a => a != null).SelectMany(a => a)
					.Concat((humanoid.m_randomSets ?? new Humanoid.ItemSet[0]).Where(s => s?.m_items != null).SelectMany(s => s.m_items));
				foreach (ItemDrop.ItemData.SharedData shared in arms.Where(a => a).Select(a => a.GetComponent<ItemDrop>()?.m_itemData?.m_shared).Where(s => s != null))
				{
					float factor = Mathf.Max(1f, shared.m_attack?.m_damageMultiplier ?? 1f) * Mathf.Max(1f, shared.m_attack?.m_lastChainDamageMultiplier ?? 1f);
					most(ref s_maxCreatureHit, ref creature, shared.m_damages.GetTotalDamage() * factor, prefab.name);
				}
			}
			s_maxTier = Mathf.RoundToInt(tiers);
			// a creature's level adds half its damage each; twice over for what the prefabs do not say (a projectile's own damage, the world's modifiers)
			s_maxCreatureHit *= (1f + 0.5f * Mathf.Max(3, Configuration.antiCheatMaxLevel.Value - 1)) * 2f;
			ServersidePlugin.logger.LogInfo($"Anti-cheat: Hits bounds from the game: from behind x{s_maxBackstab:0.##} ({back}), stagger x{s_maxStagger:0.##} ({stagger}; by skill {string.Join(", ", s_staggerOf.Where(s => s.Value > 1f).Select(s => $"{s.Key} x{s.Value:0.##}"))}), tool tier {s_maxTier} ({tier}), "
				+ $"areas that hit past PvP: {string.Join(", ", past.Distinct())}; a hit that is not a player's own at most {Mathf.Max(s_maxHit, s_maxCreatureHit):0} (creatures {s_maxCreatureHit:0}, {creature})");
		}

		private static int TargetKind(ZDO target)
		{
			int hash = target.GetPrefab();
			if (!s_targetKind.TryGetValue(hash, out int kind))
			{
				GameObject prefab = ZNetScene.instance.GetPrefab(hash);
				Character creature = prefab ? prefab.GetComponent<Character>() : null;
				kind = !prefab ? 0 : creature is Player ? 2 : creature ? prefab.GetComponent<Piece>() ? 0 : 1 : prefab.GetComponent<WearNTear>() ? 3 : 0;
				s_targetKind[hash] = kind;
			}
			return kind;
		}

		private static bool Sane(float value)
		{
			return !float.IsNaN(value) && !float.IsInfinity(value) && value > -0.01f;
		}

		// What is wrong with a hit that a player's game sent, or null.
		private static string OddHit(ZNetPeer peer, ZDO target, HitData hit)
		{
			HitBounds();
			HitData.DamageTypes d = hit.m_damage;
			foreach ((string name, float value) part in new[] { ("damage", d.m_damage), ("blunt", d.m_blunt), ("slash", d.m_slash), ("pierce", d.m_pierce), ("chop", d.m_chop), ("pickaxe", d.m_pickaxe),
				("fire", d.m_fire), ("frost", d.m_frost), ("lightning", d.m_lightning), ("poison", d.m_poison), ("spirit", d.m_spirit), ("nonPlayer", d.m_nonPlayer),
				("bonus from behind", hit.m_backstabBonus), ("stagger", hit.m_staggerMultiplier) })
			{
				if (!Sane(part.value))
				{
					return $"{part.name} of {part.value}";
				}
			}
			if (hit.m_backstabBonus > s_maxBackstab * 1.01f)
			{
				return $"x{hit.m_backstabBonus:0.#} from behind, the most in the game is x{s_maxBackstab:0.#}";
			}
			float stagger = s_staggerOf.TryGetValue(hit.m_skill, out float most) ? most : s_maxStagger;
			if (hit.m_staggerMultiplier > stagger * 1.01f)
			{
				return $"x{hit.m_staggerMultiplier:0.#} stagger, the most in the game is x{stagger:0.#} ({hit.m_skill})";
			}
			int kind = target != null ? TargetKind(target) : 0;
			bool own = hit.m_attacker == peer.m_characterID;
			if (own && hit.m_toolTier > s_maxTier)
			{
				return $"a tool of tier {hit.m_toolTier}, the best in the game is {s_maxTier}";
			}
			bool other = kind == 2 && target.m_uid.UserID != peer.m_uid;
			// Only an area (a few staffs make one) goes past it, and the hit of an area never names a skill; that of a weapon or a projectile does.
			if (other && own && hit.m_ignorePVP && hit.m_skill != Skills.SkillType.None)
			{
				return $"it goes past the PvP setting of the player it hits ({hit.m_skill})";
			}
			if (own)
			{
				return null;
			}
			if (!hit.m_attacker.IsNone() && hit.m_attacker.UserID != peer.m_uid)
			{
				ZDO attacker = ZDOMan.instance.GetZDO(hit.m_attacker);
				if (attacker != null && attacker.GetPrefab() == s_playerPrefab)
				{
					return "it is sent in the name of another player's character";
				}
			}
			if (kind == 1 || kind == 3 || other)
			{
				float total = hit.GetTotalDamage(), bound = Mathf.Max(s_maxHit, s_maxCreatureHit);
				if (bound > 0f && total > bound)
				{
					return $"{total:0} damage {(hit.m_attacker.IsNone() ? "with no attacker" : "in the name of a creature")} ({hit.m_hitType}), the most anything in the game deals is {bound:0}";
				}
			}
			return null;
		}

		// False = drop the hit.
		private static bool HitAllowed(ZNetPeer peer, ZDO character, ZDOID targetId, HitData hit)
		{
			Mode hits = ModeOf(Rule.Hits), world = ModeOf(Rule.WorldLevel);
			if (hits == Mode.Off && world == Mode.Off)
			{
				return true;
			}
			ZDO target = targetId.IsNone() ? null : ZDOMan.instance.GetZDO(targetId);
			string name = target == null ? "?" : ZNetScene.instance.GetPrefab(target.GetPrefab())?.name ?? "#" + target.GetPrefab();
			Vector3 pos = target != null ? target.GetPosition() : character.GetPosition();
			bool pass = true;
			if (world != Mode.Off && hit.m_attacker == peer.m_characterID && hit.m_itemWorldLevel > WorldLevelBound())
			{
				Finding(Rule.WorldLevel, peer, name, "hit with a weapon of " + WorldLevelText(hit.m_itemWorldLevel), pos);
				pass = world != Mode.On;
			}
			string odd = hits != Mode.Off ? OddHit(peer, target, hit) : null;
			if (odd != null)
			{
				Finding(Rule.Hits, peer, name, odd, pos);
				pass &= hits != Mode.On;
			}
			return pass;
		}

		/*
			Dodge: a roll makes the character untouchable for a part of a second, and the player's own game says when (dodgeinv in the character's data). A game that
			leaves it on is never hit, and Unhurt does not count hits on a character that is dodging. Rolls one after another have a gap between them, so
			DodgeSeconds without one, while the character goes on sending fresh data (a connection that stands still says nothing), is no roll.
		*/
		private class Rolling
		{
			public ZDOID id;
			public float since;
			public uint revision;
			public int fresh;
		}

		private static readonly Dictionary<long, Rolling> s_rolling = new Dictionary<long, Rolling>();
		private const int RollingFresh = 12;
		private static float s_nextRolling;

		private static void Rolls()
		{
			if (Time.time < s_nextRolling || ModeOf(Rule.Dodge) == Mode.Off)
			{
				return;
			}
			s_nextRolling = Time.time + 0.1f;
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				ZDO character = Fighting(peer);
				if (character == null || !character.GetBool(ZDOVars.s_dodgeinv) || character.GetBool(ZDOVars.s_dead))
				{
					s_rolling.Remove(peer.m_uid);
					continue;
				}
				if (!s_rolling.TryGetValue(peer.m_uid, out Rolling r) || r.id != character.m_uid)
				{
					s_rolling[peer.m_uid] = new Rolling { id = character.m_uid, since = Time.time, revision = character.DataRevision };
					continue;
				}
				if (character.DataRevision != r.revision)
				{
					r.revision = character.DataRevision;
					r.fresh++;
				}
				float seconds = Time.time - r.since;
				if (seconds >= Configuration.antiCheatDodgeSeconds.Value && r.fresh >= RollingFresh)
				{
					s_rolling.Remove(peer.m_uid);
					Hit(Rule.Dodge, peer.m_uid, peer, null, "Player", $"untouchable for {seconds:0} s without a gap; a roll lasts about a second", character.GetPosition());
				}
			}
		}

		/*
			Armor: the numbers of the helmet, the chest piece and the leggings, and the protections against fire, frost and the rest, are never sent, so an edited save or
			a mod that raises them is not seen; what is seen is that the hits of the server's creatures take less than they must. For each hit the least it can take is
			worked out from what the character wears, each piece QualityOver steps past its recipe, with every effect on armour and the strongest resistance
			of the game. ArmorHits such hits in a row that together took less than a quarter of that least, and lack more than a protection shield absorbs, are a finding.
			Only the blunt, slash and pierce parts count: the others work over time.
		*/
		private static void Armored(Fighter f, ZNetPeer peer, ZDO character, Pending p, float health, bool dead)
		{
			if (ModeOf(Rule.Armor) == Mode.Off || p.least < 1f || p.blocked || p.dodging || character.GetBool(ZDOVars.s_isBlockingHash) || character.GetBool(ZDOVars.s_dodgeinv))
			{
				return;
			}
			if (dead)
			{
				f.armored.Clear();
				return;
			}
			f.armored.Enqueue(new KeyValuePair<float, float>(p.least, Mathf.Max(0f, p.before - health)));
			while (f.armored.Count > Configuration.antiCheatArmorHits.Value)
			{
				f.armored.Dequeue();
			}
			if (f.armored.Count < Configuration.antiCheatArmorHits.Value)
			{
				return;
			}
			float least = f.armored.Sum(h => h.Key), lost = f.armored.Sum(h => h.Value);
			if (lost < 0.25f * least && least - lost > s_shieldMax)
			{
				int hits = f.armored.Count;
				f.armored.Clear();
				Finding(Rule.Armor, peer, "Player", $"{hits} hits took {lost:0.#} health; with the best armour it could be wearing they take {least:0} at the least", character.GetPosition());
			}
		}

		// Requests about one character that the game of its own player, or the game that runs a creature, answers. In the unmodified game a player's game asks them only
		// about its own character, or a creature it runs itself, and then no request is sent at all.
		private static readonly int s_rpcSetTamed = "RPC_SetTamed".GetStableHashCode();
		private static readonly Dictionary<int, string> s_personal = new Dictionary<string, string>
		{
			{ "RPC_TeleportTo", "it moves another player's character" },
			{ "RPC_Heal", "it changes the health of another player's character" },
			{ "OnDeath", "it makes another player's character vanish as if it died" },
			{ "RPC_SetTamed", "it tames or untames a creature, or another player's character, that its game does not run" },
		}.ToDictionary(kv => kv.Key.GetStableHashCode(), kv => kv.Key + ": " + kv.Value + "; the unmodified game never sends that");

		private static bool AboutAnother(ZNetPeer peer, int method, ZDOID target)
		{
			ZDO zdo = ZDOMan.instance.GetZDO(target);
			if (zdo == null || zdo.GetOwner() == peer.m_uid)
			{
				return false;
			}
			return zdo.GetPrefab() == s_playerPrefab ? target.UserID != peer.m_uid : method == s_rpcSetTamed;
		}

		// ---- a creature that lives already, changed by a player's game: Altered ---------------------------------------------

		/*
			The server takes any write to any object from any game, so a changed game can make a troll tame, or a tamed wolf three-star, without a request.
			The game itself sets the level of a creature only in the moment it makes it, and makes one tame only when the time it still needs has run out: 3 s
			of it pass every 3 s, twice as fast for every player near it with the effect for taming. An object that is still waiting to be judged (the first
			second of its life) is not looked at, and neither is one that is born tame.
		*/
		private struct Beast
		{
			public bool known;
			public int level;
			public bool tame;
			public float left;
			public float maxHealth;
			public bool hasLeft;
			public bool hasMaxHealth;
		}

		private struct Alteration
		{
			public long user;
			public ZDOID id;
			public Beast before;
			public string wrong;
		}

		private static readonly Queue<Alteration> s_altered = new Queue<Alteration>();
		// What a creature needs to become tame, in seconds; -1 = it cannot be tamed, -2 = it is born tame.
		private static readonly Dictionary<int, float> s_taming = new Dictionary<int, float>();

		private static float TamingOf(int hash)
		{
			if (!s_taming.TryGetValue(hash, out float time))
			{
				GameObject prefab = ZNetScene.instance.GetPrefab(hash);
				Tameable tameable = prefab != null ? prefab.GetComponent<Tameable>() : null;
				s_taming[hash] = time = tameable == null ? -1f : tameable.m_startsTamed ? -2f : tameable.m_tamingTime;
			}
			return time;
		}

		private static Beast BeastOf(ZDO zdo)
		{
			Beast c = new Beast { known = true, level = zdo.GetInt(ZDOVars.s_level, 1), tame = zdo.GetBool(ZDOVars.s_tamed, false) };
			c.hasLeft = zdo.GetFloat(ZDOVars.s_tameTimeLeft, out c.left);
			c.hasMaxHealth = zdo.GetFloat(ZDOVars.s_maxHealth, out c.maxHealth);
			return c;
		}

		// The most taming time that can have passed between two pieces of data of an honest game: 3 s at a time, doubled by every player within 60 m who
		// has the effect (nobody sends whether they have it, so all who are near count), a few of those at once, and a minute more.
		private static float TamingStep(Vector3 pos)
		{
			int near = ZNet.instance.m_peers.Count(p => p.IsReady() && Vector3.Distance(p.m_refPos, pos) < 80f);
			return 60f + 9f * Mathf.Pow(2f, Mathf.Clamp(near, 1, 10));
		}

		private static string Altering(ZDO zdo, Beast before)
		{
			Beast now = BeastOf(zdo);
			if (now.level != before.level)
			{
				return $"level {before.level} made {now.level}; the game sets it only when the creature is made";
			}
			float time = TamingOf(zdo.GetPrefab());
			if (time == -2f || before.tame)
			{
				return null;
			}
			if (time == -1f)
			{
				return now.tame ? "made tame, and it is of a kind that cannot be tamed" : null;
			}
			float left = before.hasLeft ? before.left : time, after = now.hasLeft ? now.left : time;
			if (!now.tame && !(after < left) && !float.IsNaN(after))
			{
				return null;
			}
			float step = TamingStep(zdo.GetPosition());
			if (now.tame && left > step)
			{
				return $"made tame with {left:0} s of taming still to go";
			}
			return float.IsNaN(after) || left - after > step ? $"taming put forward from {left:0} s to {after:0} s in one step" : null;
		}

		[HarmonyPatch(typeof(ZDO), "Deserialize", typeof(ZPackage))]
		public static class ZDO_Deserialize_Altered_Patch
		{
			static void Prefix(ZDO __instance, out Beast __state)
			{
				__state = default;
				int hash = __instance.GetPrefab();
				if (s_sender == null || hash == 0 || hash == s_playerPrefab || ModeOf(Rule.Altered) == Mode.Off || s_pending.ContainsKey(__instance.m_uid))
				{
					return;
				}
				try
				{
					Info info = InfoOf(hash);
					if (info != null && info.character)
					{
						__state = BeastOf(__instance);
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}

			static void Postfix(ZDO __instance, Beast __state)
			{
				if (!__state.known || s_sender == null)
				{
					return;
				}
				try
				{
					string wrong = Altering(__instance, __state);
					if (wrong != null && !AdminOf(s_sender) && s_altered.Count < 5000)
					{
						s_altered.Enqueue(new Alteration { user = s_sender.m_uid, id = __instance.m_uid, before = __state, wrong = wrong });
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		private static void Alterations()
		{
			int budget = 100;
			while (s_altered.Count > 0 && budget-- > 0)
			{
				Alteration one = s_altered.Dequeue();
				ZDO zdo = ZDOMan.instance.GetZDO(one.id);
				if (zdo == null)
				{
					continue;
				}
				bool mend = ModeOf(Rule.Altered) == Mode.On && Configuration.antiCheatAction.Value >= Action.Revert;
				Hit(Rule.Altered, one.user, ZNet.instance.GetPeer(one.user), null, InfoOf(zdo.GetPrefab())?.name ?? "#" + zdo.GetPrefab(),
					one.wrong + (mend ? "; it is put back as it was" : ""), zdo.GetPosition());
				if (mend)
				{
					zdo.SetOwner(ZDOMan.GetSessionID());
					zdo.Set(ZDOVars.s_level, one.before.level);
					zdo.Set(ZDOVars.s_tamed, one.before.tame);
					float time = TamingOf(zdo.GetPrefab());
					if (one.before.hasLeft || time > 0f)
					{
						zdo.Set(ZDOVars.s_tameTimeLeft, one.before.hasLeft ? one.before.left : time);
					}
					if (one.before.hasMaxHealth)
					{
						zdo.Set(ZDOVars.s_maxHealth, one.before.maxHealth);
						if (zdo.GetFloat(ZDOVars.s_health, 0f) > one.before.maxHealth)
						{
							zdo.Set(ZDOVars.s_health, one.before.maxHealth);
						}
					}
				}
			}
		}
	}
}
