using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class DeathLog
	{
		// ---- what the server sees -----------------------------------------------------------------------------------------

		private static Sample Take(ZDO zdo)
		{
			return new Sample
			{
				t = Time.time,
				pos = zdo.GetPosition(),
				health = zdo.GetFloat(ZDOVars.s_health, -1f),
				stamina = zdo.GetFloat(ZDOVars.s_stamina, -1f),
				dead = zdo.GetBool(ZDOVars.s_dead, false)
			};
		}

		private static void Note(State state, Hit hit)
		{
			state.hits.RemoveAll(h => hit.t - h.t > KeepHits);
			state.hits.Add(hit);
		}

		// Character.Damage on the server for a player's character: the server's creatures, projectiles and objects call it (the hit is then sent on to the player's game).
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
			if (peer == null || !Own(peer) || peer.m_characterID != zdo.m_uid)
			{
				return;
			}
			Hit note = new Hit
			{
				t = Time.time,
				server = true,
				hitType = hit.m_hitType.ToString(),
				fire = hit.m_damage.m_fire,
				poison = hit.m_damage.m_poison
			};
			Character attacker = hit.HaveAttacker() ? hit.GetAttacker() : null;
			if (attacker != null)
			{
				if (hit.m_attacker == zdo.m_uid)
				{
					return;
				}
				if (attacker.IsPlayer())
				{
					note.kind = Kind.Player;
					ZNetPeer who = PeerOfCharacter(hit.m_attacker);
					note.by = who != null ? who.m_playerName : Peers.CleanName((attacker as Player)?.GetPlayerName());
					note.byId = who != null ? AccountOf(who) : null;
				}
				else
				{
					note.kind = Kind.Creature;
					note.by = global::Utils.GetPrefabName(attacker.gameObject);
					note.token = attacker.m_name;
					note.level = attacker.GetLevel();
					note.boss = attacker.IsBoss();
				}
			}
			Note(StateOf(zdo.m_uid), note);
		}

		// A reader of the routed RPCs, like AntiCheat's: compares the method by hash before it reads anything more, reads a copy of the package and puts the
		// position back, and never drops anything.
		[HarmonyPatch(typeof(ZRoutedRpc), "RPC_RoutedRPC")]
		public static class ZRoutedRpc_RPC_RoutedRPC_Patch
		{
			[HarmonyPriority(Priority.Last)]
			static void Prefix(ZRpc rpc, ZPackage pkg, bool __runOriginal)
			{
				// a hit another prefix dropped (the anti-cheat's Damage rule) never reaches the victim
				if (pkg == null || !__runOriginal || !On())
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
					if (method != s_rpcDamage && method != s_rpcOnDeath)
					{
						return;
					}
					ZNetPeer sender = ZNet.instance.GetPeer(rpc);
					if (sender == null || !Own(sender) || target.IsNone())
					{
						return;
					}
					if (method == s_rpcOnDeath)
					{
						if (sender.m_characterID == target)
						{
							Death(sender, "OnDeath");
						}
						return;
					}
					ZNetPeer victim = PeerOfCharacter(target);
					if (victim == null || victim == sender)
					{
						return;
					}
					ZPackage parameters = pkg.ReadPackage();
					HitData hit = new HitData();
					hit.Deserialize(ref parameters);
					Hit note = new Hit
					{
						t = Time.time,
						hitType = hit.m_hitType.ToString(),
						fire = hit.m_damage.m_fire,
						poison = hit.m_damage.m_poison
					};
					if (hit.m_attacker == sender.m_characterID)
					{
						note.kind = Kind.Player;
						note.by = sender.m_playerName;
						note.byId = AccountOf(sender);
					}
					else if (hit.m_attacker.IsNone())
					{
						// a thing the sender's game simulates (its cart, its boat, ...)
						note.kind = Kind.Object;
					}
					else if (!CreatureOf(hit.m_attacker, note))
					{
						// a player's hit sent in the name of another is not about the sender's game
						return;
					}
					Note(StateOf(target), note);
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

		// A creature the sender's game simulates (it owns the creature's ZDO): its hit on another player comes as that game's RPC_Damage.
		private static bool CreatureOf(ZDOID attacker, Hit note)
		{
			ZDO zdo = ZDOMan.instance != null ? ZDOMan.instance.GetZDO(attacker) : null;
			GameObject prefab = zdo != null && ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(zdo.GetPrefab()) : null;
			Character character = prefab != null ? prefab.GetComponent<Character>() : null;
			if (character == null || character is Player)
			{
				return false;
			}
			note.kind = Kind.Creature;
			note.by = prefab.name;
			note.token = character.m_name;
			note.level = zdo.GetInt(ZDOVars.s_level, 1);
			note.boss = character.IsBoss();
			return true;
		}

		// Called from ServersidePlugin.Update.
		public static void Tick()
		{
			if (!On() || Time.time < s_next || ZDOMan.instance == null)
			{
				return;
			}
			s_next = Time.time + PollSeconds;
			try
			{
				Poll();
			}
			catch (Exception e)
			{
				Fault(e);
			}
		}

		private static void Poll()
		{
			s_live.Clear();
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (!Own(peer))
				{
					continue;
				}
				ZDOID id = peer.m_characterID;
				s_live.Add(id);
				ZDO zdo = ZDOMan.instance.GetZDO(id);
				if (zdo == null)
				{
					continue;
				}
				State state = StateOf(id);
				Sample sample = Take(zdo);
				if (sample.dead && state.seen && !state.wasDead && !state.logged)
				{
					Death(peer, "dead flag");
				}
				state.wasDead = sample.dead;
				state.seen = true;
				state.samples.RemoveAll(s => sample.t - s.t > KeepSamples);
				state.samples.Add(sample);
				state.hits.RemoveAll(h => sample.t - h.t > KeepHits);
			}
			s_gone.Clear();
			foreach (ZDOID id in s_states.Keys)
			{
				if (!s_live.Contains(id))
				{
					s_gone.Add(id);
				}
			}
			foreach (ZDOID id in s_gone)
			{
				s_states.Remove(id);
			}
		}
	}
}
