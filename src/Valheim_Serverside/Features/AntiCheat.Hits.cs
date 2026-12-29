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
		// ---- evidence ---------------------------------------------------------------------------------------------------------

		private static void Remember<T>(Queue<T> ring, T entry)
		{
			ring.Enqueue(entry);
			while (ring.Count > EvidenceKept)
			{
				ring.Dequeue();
			}
		}

		// After a finding of the combat rules: the last hits taken or dealt, for the owner to read next to the finding.
		private static void Evidence(Rule rule, long user)
		{
			if (!s_fighters.TryGetValue(user, out Fighter f))
			{
				return;
			}
			float now = Time.time;
			List<string> lines;
			if (rule == Rule.Unhurt || rule == Rule.Armor)
			{
				lines = f.taken.Reverse().Take(EvidenceShown).Reverse().Select(t => $"-{now - t.at:0.0}s {t.attacker} raw {t.raw:0} expected {t.expected:0} health {t.before:0.###}>{(t.after < 0f ? "?" : t.after.ToString("0.###"))}{(t.blocked ? " blocking" : "")}{(t.dodging ? " dodging" : "")}").ToList();
			}
			else
			{
				lines = f.dealt.Reverse().Take(EvidenceShown).Reverse().Select(d => $"-{now - d.at:0.0}s {d.target} {d.skill} lvl {d.level:0} item {d.itemLevel} dmg {d.damage:0} stamina {d.stamina:0.#}").ToList();
			}
			if (lines.Count > 0)
			{
				Write("  evidence: " + string.Join("; ", lines));
			}
		}

		// A finding of the combat rules (and of Items, for the weapon): the line, and the evidence under it when the line was written.
		private static void Finding(Rule rule, ZNetPeer peer, string prefab, string detail, Vector3 pos)
		{
			if (Hit(rule, peer.m_uid, peer, null, prefab, detail, pos))
			{
				Evidence(rule, peer.m_uid);
			}
		}

		// ---- Unhurt: hits taken ------------------------------------------------------------------------------------------------

		// Character.Damage on the server for a player's character: the server's creatures (their Attack, Projectile and Aoe) call it, and it sends the hit on to
		// the player's game, which armours, resists, blocks, dodges and applies it. Here the hit is noted, with what the character looked like.
		[HarmonyPatch(typeof(Character), "Damage")]
		public static class Character_Damage_Patch
		{
			static void Prefix(Character __instance, HitData hit)
			{
				if (hit == null || !(__instance is Player) || !Configuration.antiCheatEnabled.Value || (ModeOf(Rule.Unhurt) == Mode.Off && ModeOf(Rule.Armor) == Mode.Off))
				{
					return;
				}
				try
				{
					Struck((Player)__instance, hit);
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		private static void Struck(Player player, HitData hit)
		{
			if (ZNet.instance == null || !ZNet.instance.IsServer() || ZDOMan.instance == null)
			{
				return;
			}
			ZNetView view = player.GetComponent<ZNetView>();
			ZDO zdo = view != null ? view.GetZDO() : null;
			if (zdo == null || zdo.GetOwner() == ZDOMan.GetSessionID())
			{
				return;
			}
			ZNetPeer peer = ZNet.instance.GetPeer(zdo.GetOwner());
			if (peer == null || peer.m_characterID != zdo.m_uid || Fighting(peer) == null)
			{
				return;
			}
			// A hit of another player (PvP) is another matter; a hit whose attacker the game cannot find is not applied by it.
			Character attacker = null;
			if (hit.HaveAttacker())
			{
				attacker = hit.GetAttacker();
				if (attacker == null || attacker.IsPlayer())
				{
					return;
				}
			}
			float max = zdo.GetFloat(ZDOVars.s_maxHealth, 0f);
			float before = zdo.GetFloat(ZDOVars.s_health, max);
			if (max <= 0f || before <= 0f || zdo.GetBool(ZDOVars.s_dead) || zdo.GetBool(ZDOVars.s_debugFly))
			{
				return;
			}
			// What the player's game does to a creature's hit before it armours it (Character.RPC_Damage).
			float scale = 1f;
			if (attacker != null)
			{
				try
				{
					scale = Game.instance.GetDifficultyDamageScalePlayer(player.transform.position) * Game.m_enemyDamageRate;
				}
				catch (Exception)
				{
					scale = Game.m_enemyDamageRate;
				}
			}
			float armor = ArmorUpper(zdo), most = ModeOf(Rule.Armor) != Mode.Off ? ArmorUpper(zdo, Configuration.antiCheatQualityOver.Value) : armor;
			HitData.DamageTypes d = hit.m_damage;
			float expected = 0f, least = 0f;
			foreach (float part in new[] { d.m_blunt, d.m_slash, d.m_pierce })
			{
				if (part > 0f)
				{
					expected += HitData.DamageTypes.ApplyArmor(part * scale, armor);
					least += HitData.DamageTypes.ApplyArmor(part * scale, most);
				}
			}
			expected *= 0.25f;
			Fighter f = FighterOf(peer);
			Taken taken = new Taken
			{
				at = Time.time, attacker = attacker != null ? global::Utils.GetPrefabName(attacker.gameObject) : hit.m_hitType.ToString(), raw = hit.GetTotalDamage() * scale, expected = expected, before = before,
				blocked = zdo.GetBool(ZDOVars.s_isBlockingHash), dodging = zdo.GetBool(ZDOVars.s_dodgeinv),
			};
			Remember(f.taken, taken);
			f.pending.Add(new Pending
			{
				at = taken.at, revision = zdo.DataRevision, before = before, max = max, raw = taken.raw, expected = expected, least = least * 0.25f, blocked = taken.blocked, dodging = taken.dodging, entry = taken,
			});
			if (f.pending.Count > MaxPending)
			{
				f.pending.RemoveAt(0);
			}
		}

		// The checks that have had the character's own data since the hit (at least three newer revisions: the player's game writes health every
		// frame it changes), 1.5 s or more after it; the ones that get none within 6 s are dropped without a verdict.
		private static void JudgeTaken()
		{
			foreach (Fighter f in s_fighters.Values.ToList())
			{
				if (f.pending.Count == 0)
				{
					continue;
				}
				ZNetPeer peer = ZNet.instance.GetPeer(f.user);
				ZDO character = Peers.Character(peer);
				if (peer == null || character == null || (ModeOf(Rule.Unhurt) == Mode.Off && ModeOf(Rule.Armor) == Mode.Off))
				{
					f.pending.Clear();
					continue;
				}
				float now = Time.time;
				foreach (Pending p in f.pending.ToList())
				{
					float age = now - p.at;
					if (age < JudgeAfterSeconds)
					{
						continue;
					}
					if (character.DataRevision < p.revision + 3)
					{
						if (age > JudgeUntilSeconds)
						{
							f.pending.Remove(p);
						}
						continue;
					}
					f.pending.Remove(p);
					try
					{
						JudgeOne(f, peer, character, p, now);
					}
					catch (Exception e)
					{
						Fault(e);
					}
				}
			}
		}

		private static void JudgeOne(Fighter f, ZNetPeer peer, ZDO character, Pending p, float now)
		{
			float health = character.GetFloat(ZDOVars.s_health, p.max);
			bool dead = character.GetBool(ZDOVars.s_dead);
			p.entry.after = health;
			Armored(f, peer, character, p, health, dead);
			if (ModeOf(Rule.Unhurt) == Mode.Off)
			{
				return;
			}
			// A lethal hit that left exactly 1.0: the game's god mode clamps to it, an honest health never lands on it.
			if (!dead && Mathf.Abs(health - 1f) < 0.0005f && p.before > 1.5f && p.raw >= p.before - 1f)
			{
				f.clamps.RemoveAll(t => now - t > 600f);
				f.clamps.Add(now);
				f.streak = 0;
				f.streakTotal = 0f;
				if (f.clamps.Count >= 2)
				{
					Finding(Rule.Unhurt, peer, "Player", $"a lethal hit left it at exactly 1 health, {f.clamps.Count} times in {(now - f.clamps[0]) / 60f:0.#} min", character.GetPosition());
				}
				return;
			}
			if (dead || health < p.before - 0.05f)
			{
				f.streak = 0;
				f.streakTotal = 0f;
				return;
			}
			bool telling = !p.blocked && !p.dodging && !character.GetBool(ZDOVars.s_isBlockingHash) && !character.GetBool(ZDOVars.s_dodgeinv) && p.expected >= Mathf.Max(0.1f * p.max, 5f);
			if (!telling)
			{
				return;
			}
			f.streak++;
			f.streakTotal += p.expected;
			if (f.streak >= Configuration.antiCheatUnhurtHits.Value && f.streakTotal >= s_shieldMax)
			{
				Finding(Rule.Unhurt, peer, "Player", $"{f.streak} hits in a row did not lower its health (they were worth {f.streakTotal:0} at the least; a protection shield absorbs {s_shieldMax:0} at the most)", character.GetPosition());
				f.streak = 0;
				f.streakTotal = 0f;
			}
		}

		// ---- hits dealt: Damage, Stamina, Skills, Items ------------------------------------------------------------------------

		// First of the routed RPCs, in AntiCheat: it looks only at the three methods it needs (compared by hash before anything is read), reads a copy
		// of the package and puts the position back; false only drops a hit of the Damage rule.
		[HarmonyPatch(typeof(ZRoutedRpc), "RPC_RoutedRPC")]
		public static class ZRoutedRpc_RPC_RoutedRPC_Patch
		{
			static bool Prefix(ZRpc rpc, ZPackage pkg, bool __runOriginal)
			{
				// an RPC another prefix already dropped reaches nobody, and that prefix may have left the package read to its end
				if (!__runOriginal)
				{
					return true;
				}
				if (pkg == null || !Configuration.antiCheatEnabled.Value || !(CombatOn() || ModeOf(Rule.Items) != Mode.Off || ModeOf(Rule.WorldLevel) != Mode.Off) || ZNet.instance == null || !ZNet.instance.IsServer())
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
					if (method != s_rpcDamage && method != s_rpcHit && method != s_rpcApplyOperation)
					{
						return true;
					}
					ZNetPeer peer = ZNet.instance.GetPeer(rpc);
					if (peer == null)
					{
						return true;
					}
					ZPackage parameters = pkg.ReadPackage();
					return Dealing(peer, method, target, parameters);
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
		private static bool Dealing(ZNetPeer peer, int method, ZDOID target, ZPackage parameters)
		{
			ZDO character = Fighting(peer);
			if (character == null)
			{
				return true;
			}
			if (method == s_rpcApplyOperation)
			{
				if (ModeOf(Rule.Skills) != Mode.Off)
				{
					Dug(peer, character);
				}
				return true;
			}
			HitData hit = new HitData();
			hit.Deserialize(ref parameters);
			if (!HitAllowed(peer, character, target, hit))
			{
				return false;
			}
			// Only a player's own hit: what is sent in the name of a creature, or of another player, is not about this player's game.
			if (hit.m_attacker.IsNone() || hit.m_attacker != peer.m_characterID)
			{
				return true;
			}
			float now = Time.time;
			bool combat = CombatOn();
			Fighter f = combat ? FighterOf(peer) : null;
			ZDO targetZdo = target.IsNone() ? null : ZDOMan.instance.GetZDO(target);
			string targetName = "?";
			if (targetZdo != null)
			{
				GameObject prefab = ZNetScene.instance.GetPrefab(targetZdo.GetPrefab());
				targetName = prefab ? prefab.name : targetZdo.GetPrefab().ToString();
			}
			Vector3 pos = targetZdo != null ? targetZdo.GetPosition() : character.GetPosition();
			float total = hit.GetTotalDamage();
			float stamina = character.GetFloat(ZDOVars.s_stamina, -1f);
			if (combat)
			{
				Remember(f.dealt, new Dealt { at = now, target = targetName, skill = hit.m_skill, level = hit.m_skillLevel, itemLevel = hit.m_itemLevel, damage = total, stamina = stamina });
			}
			bool pass = true;
			Mode damage = ModeOf(Rule.Damage);
			if (damage != Mode.Off)
			{
				CombatBounds();
				float maxDamage = Configuration.antiCheatMaxDamage.Value > 0f ? Configuration.antiCheatMaxDamage.Value : s_maxHit;
				string basis = Configuration.antiCheatMaxDamage.Value > 0f ? "MaxDamage" : "automatic";
				// A tamed animal hit with a weapon that only works on tamed animals (the butcher knife): that weapon's own bound, always the automatic one.
				if (s_maxHitTamedOnly > 0f && targetZdo != null && targetZdo.GetBool(ZDOVars.s_tamed, false))
				{
					ItemDrop.ItemData.SharedData held = WeaponIn(character, out int heldQuality, out string heldName);
					if (held != null && held.m_tamedOnly)
					{
						maxDamage = s_maxHitTamedOnly;
						basis = "automatic, " + heldName + " on a tamed animal";
					}
				}
				if (maxDamage > 0f && (float.IsNaN(total) || total > maxDamage))
				{
					Finding(Rule.Damage, peer, targetName, $"a hit of {total:0} damage (the most allowed is {maxDamage:0}, {basis}), {hit.m_skill}, on {targetName}", pos);
					pass = damage != Mode.On;
				}
			}
			if (IsMelee(hit.m_skill) && !hit.m_ranged)
			{
				if (combat && ModeOf(Rule.Stamina) != Mode.Off)
				{
					Swung(peer, character, f, now, stamina);
				}
				if (ModeOf(Rule.Items) != Mode.Off)
				{
					ItemDrop.ItemData.SharedData weapon = WeaponIn(character, out int held, out string weaponName);
					if (weapon != null && held > 0 && hit.m_itemLevel > held)
					{
						Finding(Rule.Items, peer, weaponName, $"a hit from a weapon of quality {hit.m_itemLevel}, the weapon in hand is quality {held}", pos);
					}
				}
			}
			if (ModeOf(Rule.Skills) != Mode.Off && IsTracked(hit.m_skill))
			{
				Learned(peer, character, f, hit, pos);
			}
			return pass;
		}
	}
}
