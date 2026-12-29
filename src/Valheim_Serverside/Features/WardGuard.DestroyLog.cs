using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class WardGuard
	{
		/*
			DestroyLog. A piece with a creator destroyed by someone but its builder: WearNTear.Destroy is where a hit that takes the last
			health, the hammer's take-down (RPC_Remove) and a collapse all end. Who did it is the hit's attacker (a player, or a creature
			and the player it is after) or, where the hit names none, the game that sent the RPC; a collapse has no one. The log has one
			line a minute per destroyer and builder.
		*/
		private static bool s_inDamage, s_inRemove;
		private static long s_damageSender, s_removeSender;

		private class Destroyed
		{
			public string how, builderName, at, health, first;
			public long builder;
			public float lastWrite = -1000f;
			public int count;
			public readonly Dictionary<string, int> prefabs = new Dictionary<string, int>();
		}

		private static readonly Dictionary<string, Destroyed> s_destroyed = new Dictionary<string, Destroyed>();

		private static void NoteDestroyed(long builder, string prefab, Vector3 at, string key, string how, string health)
		{
			string full = key + "/" + builder;
			if (s_destroyed.Count > 2000)
			{
				s_destroyed.Clear();
			}
			if (!s_destroyed.TryGetValue(full, out Destroyed d))
			{
				s_destroyed[full] = d = new Destroyed { builder = builder, how = how };
			}
			if (d.count == 0)
			{
				d.at = $"{at.x:0},{at.z:0}";
				d.health = health;
				d.first = prefab;
				d.builderName = PlayerName(builder);
			}
			d.how = how;
			d.count++;
			d.prefabs[prefab] = d.prefabs.TryGetValue(prefab, out int n) ? n + 1 : 1;
			if (Time.time - d.lastWrite >= 60f)
			{
				WriteDestroyed(d);
			}
		}

		private static void WriteDestroyed(Destroyed d)
		{
			string pieces = d.count == 1 ? d.first : $"{d.count} pieces ({string.Join(", ", d.prefabs.OrderByDescending(kv => kv.Value).Take(8).Select(kv => kv.Key + " x" + kv.Value))})";
			string line = $"{d.builderName} ({d.builder})'s {pieces} at {d.at}{(d.count > 1 ? " (the first)" : "")}{(d.health != null && d.count == 1 ? $" (health {d.health})" : "")}: {d.how.Replace("{it}", d.count == 1 ? "it" : "them")}";
			ServersidePlugin.logger.LogInfo("Ward guard: destroyed: " + line);
			GuardLog.Write("ward guard: destroyed: " + line);
			d.count = 0;
			d.prefabs.Clear();
			d.lastWrite = Time.time;
		}

		// What was not written yet is written a minute after the last line.
		private static void FlushDestroyed()
		{
			if (s_destroyed.Count == 0)
			{
				return;
			}
			foreach (string key in s_destroyed.Keys.ToList())
			{
				Destroyed d = s_destroyed[key];
				if (d.count > 0 && Time.time - d.lastWrite >= 60f)
				{
					WriteDestroyed(d);
				}
				else if (d.count == 0 && Time.time - d.lastWrite > 300f)
				{
					s_destroyed.Remove(key);
				}
			}
		}

		private static ZNetPeer PeerOfCharacter(ZDOID character)
		{
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (peer.m_characterID == character)
				{
					return peer;
				}
			}
			return null;
		}

		private static string Label(ZNetPeer peer)
		{
			return $"{Peers.CleanName(peer.m_playerName)} ({PlayerId(peer)})";
		}

		[HarmonyPatch(typeof(WearNTear), "RPC_Damage")]
		public static class WearNTear_RPC_Damage_Patch
		{
			static void Prefix(long sender)
			{
				s_inDamage = true;
				s_damageSender = sender;
			}

			static void Finalizer()
			{
				s_inDamage = false;
				s_damageSender = 0L;
			}
		}

		[HarmonyPatch(typeof(WearNTear), "RPC_Remove")]
		public static class WearNTear_RPC_Remove_Patch
		{
			static void Prefix(long sender)
			{
				s_inRemove = true;
				s_removeSender = sender;
			}

			static void Finalizer()
			{
				s_inRemove = false;
				s_removeSender = 0L;
			}
		}

		[HarmonyPatch(typeof(WearNTear), "Destroy", new[] { typeof(HitData), typeof(bool) })]
		public static class WearNTear_Destroy_Patch
		{
			static void Prefix(WearNTear __instance, HitData hitData)
			{
				if (!Configuration.wardGuardDestroyLog.Value || !Configuration.wardGuardEnabled.Value || !ZNet.instance || !ZNet.instance.IsServer() || ZDOMan.instance == null)
				{
					return;
				}
				try
				{
					ZNetView view = __instance.m_nview;
					ZDO zdo = view && view.IsValid() ? view.GetZDO() : null;
					long builder = zdo != null ? zdo.GetLong(ZDOVars.s_creator, 0L) : 0L;
					if (builder == 0L)
					{
						return;
					}
					string key;
					string how;
					long session = ZDOMan.GetSessionID();
					if (hitData != null && !hitData.m_attacker.IsNone())
					{
						ZDO attacker = ZDOMan.instance.GetZDO(hitData.m_attacker);
						ZNetPeer by = PeerOfCharacter(hitData.m_attacker);
						if (by != null || (attacker != null && attacker.GetPrefab() == s_player))
						{
							long id = by != null ? PlayerId(by) : attacker.GetLong(ZDOVars.s_playerID, 0L);
							if (id == builder)
							{
								return;
							}
							key = "player/" + id;
							how = $"hit by {(by != null ? Label(by) : Peers.CleanName(attacker.GetString(ZDOVars.s_playerName, "?")) + " (" + id + ")")}";
						}
						else if (attacker != null)
						{
							ZNetView attackerView = ZNetScene.instance.FindInstance(attacker);
							BaseAI ai = attackerView ? attackerView.GetComponent<BaseAI>() : null;
							Player chased = ai ? ai.GetTargetCreature() as Player : null;
							string name = NameOf(attacker);
							key = "creature/" + name + "/" + (chased ? chased.GetPlayerID() : 0L);
							how = $"hit by a {name}" + (chased ? $" that was after {Peers.CleanName(chased.GetPlayerName())} ({chased.GetPlayerID()})" : "");
						}
						else
						{
							key = "attacker/unknown";
							how = "hit by an attacker that is not in the world any more";
						}
					}
					else if (hitData != null)
					{
						// no attacker: fire, a falling object, a catapult, a cart, a boat, a felled tree -- or a modified game
						string type = hitData.m_hitType.ToString();
						if (s_inDamage && s_damageSender != 0L && s_damageSender != session)
						{
							ZNetPeer sent = ZNet.instance.GetPeer(s_damageSender);
							if (sent != null && PlayerId(sent) == builder)
							{
								return;
							}
							key = "hit/" + type + "/" + s_damageSender;
							how = $"hit of type {type} with no attacker, sent by {(sent != null ? Label(sent) : "the game " + s_damageSender)}";
						}
						else
						{
							key = "hit/" + type;
							how = $"hit of type {type} with no attacker, made by the server";
						}
					}
					else if (s_inRemove && s_removeSender != 0L && s_removeSender != session)
					{
						ZNetPeer sent = ZNet.instance.GetPeer(s_removeSender);
						if (sent != null && PlayerId(sent) == builder)
						{
							return;
						}
						key = "removed/" + s_removeSender;
						how = $"{(sent != null ? Label(sent) : "the game " + s_removeSender)} took {{it}} down";
					}
					else
					{
						key = "server";
						how = "collapsed or removed by the server";
					}
					NoteDestroyed(builder, NameOf(zdo), zdo.GetPosition(), key, how, null);
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		/*
			One refusal: written to <world>.guard.log (once a minute per player, kind and ward, with how many there were since the last line),
			and with `enforced` the ward flashes and the player is told (the message at most every 15 s, the flash every 3 s).
		*/
		private static void Report(ZNetPeer peer, ZDO target, ZDO ward, string kind, string what, bool enforced, long builder = 0L, ZDO beside = null, string detail = null, bool tell = true, string subject = null)
		{
			// one line a minute per player and ward; a builder's builds and a tombstone per player and builder, so a run along a wall is one line
			bool byBuilder = kind == "build" || kind == "use" || kind == "tombstone";
			string key = byBuilder || kind == "vehicle" || kind == "claim" ? $"{peer.m_uid}/{kind}/{builder}"
				: $"{peer.m_uid}/{kind}/{(subject ?? (ward != null ? ward.m_uid.ToString() : target != null ? target.m_uid.ToString() : "-"))}";
			if (s_counts.Count > 4000)
			{
				s_counts.Clear();
			}
			int seen = (s_counts.TryGetValue(key, out int before) ? before : 0) + 1;
			s_counts[key] = seen;
			if (Rate("log/" + key, 60f))
			{
				s_counts[key] = 0;
				string who = $"{Peers.CleanName(peer.m_playerName)} ({PlayerId(peer)})";
				string owner = detail != null ? detail
					: ward != null ? $"; ward of {Peers.CleanName(ward.GetString(ZDOVars.s_creatorName, "?"))} at {Where(ward)}"
					: kind == "tombstone" ? $"; tombstone of {Peers.CleanName(target.GetString(ZDOVars.s_ownerName, "?"))} ({builder})"
					: byBuilder ? BuilderText(builder, beside)
					: kind == "vehicle" || kind == "claim" ? $"; built by {PlayerName(builder)} ({builder})"
					: "";
				string outcome = enforced ? (kind == "spoofing" ? "dropped" : "refused") : "LogOnly: let through";
				string line;
				if (target == null)
				{
					line = $"{who} {what} [{seen}x since the last line] -- {outcome}";
				}
				else if (kind == "spoofing")
				{
					line = $"{who} {what}: {NameOf(target)} at {Where(target)} [{seen}x since the last line] -- {outcome}";
				}
				else
				{
					line = $"{who} tried to {what} {NameOf(target)} at {Where(target)}{owner} [{seen}x since the last line] -- {outcome}";
				}
				ServersidePlugin.logger.LogInfo("Ward guard: " + line);
				GuardLog.Write("ward guard: " + line);
			}
			if (!enforced || kind == "spoofing" || !tell)
			{
				return;
			}
			if (Configuration.wardGuardFlash.Value && ward != null && Rate("flash/" + ward.m_uid, 3f))
			{
				ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, ward.m_uid, "FlashShield");
			}
			string message = kind == "tombstone" ? Configuration.wardGuardTombstonesMessage.Value
				: kind == "terrain" && ward == null ? Configuration.wardGuardTerrainMessage.Value
				: byBuilder || kind == "vehicle" || (kind == "claim" && ward == null) ? Configuration.wardGuardOutsideWardsMessage.Value : Configuration.wardGuardMessage.Value;
			if (!string.IsNullOrEmpty(message) && Rate("say/" + peer.m_uid, 15f))
			{
				PlayerMessages.Show(peer.m_uid, MessageHud.MessageType.Center, message);
			}
		}
	}
}
