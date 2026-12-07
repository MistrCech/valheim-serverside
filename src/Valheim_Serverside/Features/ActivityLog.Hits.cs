using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class ActivityLog
	{
		// ---- hits ---------------------------------------------------------------------------------------------------------

		private static float Total(HitData hit)
		{
			try
			{
				return hit.GetTotalDamage();
			}
			catch (Exception)
			{
				return hit.m_damage.GetTotalDamage();
			}
		}

		private static void AddType(StringBuilder b, string key, float value)
		{
			if (value != 0f)
			{
				b.Append(b.Length > 1 ? "," : "").Append('"').Append(key).Append("\":").Append(Num(value));
			}
		}

		private static string Types(HitData.DamageTypes d)
		{
			StringBuilder b = new StringBuilder("{");
			AddType(b, "blunt", d.m_blunt);
			AddType(b, "slash", d.m_slash);
			AddType(b, "pierce", d.m_pierce);
			AddType(b, "chop", d.m_chop);
			AddType(b, "pickaxe", d.m_pickaxe);
			AddType(b, "fire", d.m_fire);
			AddType(b, "frost", d.m_frost);
			AddType(b, "lightning", d.m_lightning);
			AddType(b, "poison", d.m_poison);
			AddType(b, "spirit", d.m_spirit);
			return b.Append('}').ToString();
		}

		// What the owner of a ZDO is called: the server, a player, or "?".
		private static string OwnerName(ZDO zdo)
		{
			if (zdo == null)
			{
				return "?";
			}
			long owner = zdo.GetOwner();
			if (owner == ZDOMan.GetSessionID())
			{
				return "server";
			}
			ZNetPeer peer = ZNet.instance.GetPeer(owner);
			return peer != null ? Peers.CleanName(peer.m_playerName) : "?";
		}

		// A routed RPC_Damage from a player's game whose attacker is its own character: the hit the server sees.
		private static void Hit(ZNetPeer sender, ZDOID target, HitData hit)
		{
			ZDO zdo = ZDOMan.instance.GetZDO(target);
			ZDO me = ZDOMan.instance.GetZDO(sender.m_characterID);
			ZNetPeer victim = PeerOfCharacter(target);
			Who(Begin("hit"), sender, PlayerId(sender));
			Raw(s_b, "target", zdo != null ? PrefabJson(zdo.GetPrefab()) : "null");
			int level = zdo != null ? zdo.GetInt(ZDOVars.s_level, -1) : -1;
			Raw(s_b, "tlevel", level >= 0 ? level.ToString(Inv) : "null");
			if (victim != null)
			{
				Str(s_b, "tplayer", Peers.CleanName(victim.m_playerName));
			}
			Str(s_b, "towner", OwnerName(zdo));
			Str(s_b, "skill", hit.m_skill.ToString());
			Flt(s_b, "slvl", hit.m_skillLevel);
			Int(s_b, "ilvl", hit.m_itemLevel);
			Flt(s_b, "dmg", Total(hit));
			Raw(s_b, "types", Types(hit.m_damage));
			Bool(s_b, "ranged", hit.m_ranged);
			Raw(s_b, "dist", me != null ? Num(Vector3.Distance(me.GetPosition(), hit.m_point)) : "null");
			Raw(s_b, "st", me != null ? Num(Stamina(me)) : "null");
			Raw(s_b, "r", me != null ? ItemJson(me.GetInt(ZDOVars.s_rightItem, 0)) : "null");
			if (!hit.m_backstabBonus.Equals(1f))
			{
				Flt(s_b, "backstab", hit.m_backstabBonus);
			}
			End();
		}

		// A hit on a player's character from something that is not a player: by = the creature's prefab, or the hit's type.
		private static void Hurt(ZNetPeer victim, HitData hit, string by, int level, string via)
		{
			ZDO zdo = ZDOMan.instance.GetZDO(victim.m_characterID);
			Who(Begin("hurt"), victim, PlayerId(victim));
			Str(s_b, "by", by);
			Raw(s_b, "blvl", level >= 0 ? level.ToString(Inv) : "null");
			Flt(s_b, "dmg", Total(hit));
			Raw(s_b, "types", Types(hit.m_damage));
			Flt(s_b, "hp", zdo != null ? HealthOf(zdo) : float.NaN);
			if (via != null)
			{
				Str(s_b, "via", via);
			}
			End();
		}

		// The server's own Character.Damage on a player's character instance (creatures' attacks, projectiles, falling trees, ballistas), before it is applied.
		[HarmonyPatch(typeof(Character), "Damage")]
		public static class Character_Damage_Patch
		{
			static void Prefix(Character __instance, HitData hit)
			{
				if (hit == null || !(__instance is Player) || !On())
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
			ZNetView view = player.GetComponent<ZNetView>();
			ZDO zdo = view != null ? view.GetZDO() : null;
			if (zdo == null || zdo.GetOwner() == ZDOMan.GetSessionID())
			{
				return;
			}
			ZNetPeer peer = ZNet.instance.GetPeer(zdo.GetOwner());
			if (peer == null || !Own(peer) || peer.m_characterID != zdo.m_uid || SessionOf(peer) == null)
			{
				return;
			}
			Character attacker = hit.HaveAttacker() ? hit.GetAttacker() : null;
			if (attacker != null)
			{
				if (hit.m_attacker == zdo.m_uid || attacker.IsPlayer())
				{
					return;
				}
				Hurt(peer, hit, global::Utils.GetPrefabName(attacker.gameObject), attacker.GetLevel(), null);
			}
			else
			{
				Hurt(peer, hit, hit.m_hitType.ToString(), -1, null);
			}
		}

		// A reader of the routed RPCs, like AntiCheat's and DeathLog's: compares the method by hash before it reads anything more, reads the package and puts
		// the position back, and never drops anything.
		[HarmonyPatch(typeof(ZRoutedRpc), "RPC_RoutedRPC")]
		public static class ZRoutedRpc_RPC_RoutedRPC_Patch
		{
			[HarmonyPriority(Priority.Last)]
			static void Prefix(ZRpc rpc, ZPackage pkg, bool __runOriginal)
			{
				// a hit another prefix dropped (the anti-cheat's Damage rule) never reaches its target
				if (pkg == null || !__runOriginal || !Configuration.activityLogEnabled.Value || !s_started)
				{
					return;
				}
				int start = pkg.GetPos();
				try
				{
					pkg.ReadLong();
					pkg.ReadLong();
					pkg.ReadLong();
					ZDOID target = pkg.ReadZDOID();
					int method = pkg.ReadInt();
					if (method != s_rpcDamage || !On())
					{
						return;
					}
					ZNetPeer sender = ZNet.instance.GetPeer(rpc);
					if (sender == null || !Own(sender) || target.IsNone() || SessionOf(sender) == null)
					{
						return;
					}
					ZPackage parameters = pkg.ReadPackage();
					HitData hit = new HitData();
					hit.Deserialize(ref parameters);
					if (hit.m_attacker == sender.m_characterID)
					{
						ActivityLog.Hit(sender, target, hit);
						return;
					}
					// a hit on a player's character from a game that is not the player's: a creature it simulates, or a thing of its own
					ZNetPeer victim = PeerOfCharacter(target);
					if (victim == null || victim == sender || SessionOf(victim) == null)
					{
						return;
					}
					if (hit.m_attacker.IsNone())
					{
						Hurt(victim, hit, hit.m_hitType.ToString(), -1, Peers.CleanName(sender.m_playerName));
						return;
					}
					ZDO attacker = ZDOMan.instance.GetZDO(hit.m_attacker);
					if (attacker != null && s_creatures != null && s_creatures.TryGetValue(attacker.GetPrefab(), out CreatureInfo creature))
					{
						Hurt(victim, hit, creature.name, attacker.GetInt(ZDOVars.s_level, 1), Peers.CleanName(sender.m_playerName));
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
				finally
				{
					pkg.SetPos(start);
				}
			}
		}
	}
}
