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
		[HarmonyPatch(typeof(ZRoutedRpc), "RPC_RoutedRPC")]
		public static class ZRoutedRpc_RPC_RoutedRPC_Patch
		{
			static bool Prefix(ZRpc rpc, ref ZPackage pkg)
			{
				if (!Configuration.wardGuardEnabled.Value || !ZNet.instance || !ZNet.instance.IsServer())
				{
					return true;
				}
				int start = pkg.GetPos();
				ZPackage replacement = null;
				bool pass = true;
				try
				{
					Header h = new Header();
					h.msg = pkg.ReadLong();
					h.sender = pkg.ReadLong();
					h.target = pkg.ReadLong();
					h.zdo = pkg.ReadZDOID();
					h.method = pkg.ReadInt();
					ZNetPeer peer = ZNet.instance.GetPeer(rpc);
					if (peer != null && Ready())
					{
						pass = Decide(peer, h, pkg, out replacement);
					}
				}
				catch (Exception e)
				{
					Fault(e);
					pass = true;
					replacement = null;
				}
				if (pass)
				{
					// What the game reads next is the packet from its first byte, or the one rebuilt for it.
					if (replacement != null)
					{
						pkg = replacement;
					}
					else
					{
						pkg.SetPos(start);
					}
				}
				return pass;
			}
		}

		// pkg is just past the header; false drops the RPC; a replacement is the rebuilt packet to hand on instead.
		private static bool Decide(ZNetPeer peer, Header h, ZPackage pkg, out ZPackage replacement)
		{
			replacement = null;
			Mode spoofing = Configuration.wardGuardSpoofing.Value;
			if (spoofing != Mode.Off && h.sender != peer.m_uid)
			{
				Report(peer, null, null, "spoofing", $"sent an RPC as {h.sender} on the connection of {peer.m_uid}", spoofing == Mode.On);
				if (spoofing == Mode.On)
				{
					return false;
				}
			}
			if (h.method == s_destroy)
			{
				return DestroyRequest(peer, h, pkg, out replacement);
			}
			if (h.zdo.IsNone())
			{
				return true;
			}
			ZDO target = ZDOMan.instance.GetZDO(h.zdo);
			if (target == null)
			{
				return true;
			}
			int prefab = target.GetPrefab();
			if (s_tamedNames.ContainsKey(h.method) && Configuration.wardGuardTamedAnimals.Value != Mode.Off && s_tameable.Contains(prefab) && target.GetBool(ZDOVars.s_tamed))
			{
				return TamedDecision(peer, h, pkg, target);
			}
			if (s_vehicleNames.ContainsKey(h.method) && Configuration.wardGuardVehicles.Value != Mode.Off && s_vehicles.TryGetValue(prefab, out Vehicle vehicle)
				&& ((vehicle.ship && s_shipControls.Contains(h.method)) || (!vehicle.ship && h.method == s_requestOwn) || (vehicle.storage && s_tombRequests.Contains(h.method))))
			{
				return VehicleDecision(peer, h, target);
			}
			if (s_catapultCalls.Contains(h.method) && s_catapults.Contains(prefab) && !CatapultAllowed(peer, h, target))
			{
				return false;
			}
			if (h.method == s_applyOperation && Configuration.wardGuardTerrain.Value != Mode.Off && s_terrainComps.Contains(prefab))
			{
				return TerrainDecision(peer, pkg);
			}
			if (h.method == s_toggleEnabled || h.method == s_togglePermitted)
			{
				int limit = h.method == s_toggleEnabled ? Configuration.wardGuardMaxActiveWards.Value : 0;
				if (!s_wardRadius.ContainsKey(prefab) || (spoofing == Mode.Off && limit <= 0))
				{
					return true;
				}
				long claimed = pkg.ReadPackage().ReadLong();
				long actual = PlayerId(peer);
				if (actual == 0L || claimed != actual)
				{
					if (spoofing == Mode.Off)
					{
						return true;
					}
					Report(peer, target, null, "spoofing", $"asked a ward to {(h.method == s_toggleEnabled ? "switch itself" : "change its list")} as player {claimed}, theirs is {actual}", spoofing == Mode.On);
					return spoofing != Mode.On;
				}
				return limit <= 0 || IsAdmin(peer) || WithinWardLimit(peer, target, actual, limit);
			}
			if (h.method == s_damage || h.method == s_remove || h.method == s_repair)
			{
				Mode structures = Configuration.wardGuardStructures.Value;
				Mode outside = Configuration.wardGuardOutsideWards.Value;
				long builder = target.GetLong(ZDOVars.s_creator, 0L);
				if ((structures == Mode.Off && outside == Mode.Off) || (builder == 0L && !s_wardRadius.ContainsKey(prefab)) || IsAdmin(peer))
				{
					return true;
				}
				long player = PlayerId(peer);
				if (player != 0L && player == builder && Configuration.wardGuardOwnPieces.Value)
				{
					return true;
				}
				Vector3 at = target.GetPosition();
				// the hit, read once (the package is read through): is it a player's own, and what to call it
				bool hitRead = false;
				HitInfo hit = default(HitInfo);
				// OutsideWards: a build no ward of its builder's people covers is the builder's and their friends' (a ward of others beside it gives nothing).
				if (outside != Mode.Off && builder != 0L && h.method != s_repair && !BuildersSide(builder, player) && BuildersOwn(at, builder, out ZDO beside))
				{
					string verb = h.method == s_damage ? "hit" : "take down";
					if (h.method == s_damage)
					{
						hit = ReadHit(peer, pkg);
						hitRead = true;
						if (hit.indirect)
						{
							// not a player's own hit: let through as before, unless IndirectHits says it is the sender's doing
							Mode indirect = Configuration.wardGuardIndirectHits.Value;
							if (indirect == Mode.Off)
							{
								return true;
							}
							verb = "hit (" + hit.text + ")";
							if (indirect == Mode.LogOnly)
							{
								Report(peer, target, null, "indirect", verb, false, builder, beside, BuilderText(builder, beside));
								return true;
							}
						}
					}
					Report(peer, target, null, "build", verb, outside == Mode.On, builder, beside);
					if (outside == Mode.On)
					{
						return false;
					}
				}
				if (structures == Mode.Off || Allowed(at, player, out ZDO denying))
				{
					return true;
				}
				string what = h.method == s_damage ? "hit" : h.method == s_remove ? "take down" : "repair";
				if (h.method == s_damage)
				{
					if (!hitRead)
					{
						hit = ReadHit(peer, pkg);
					}
					if (hit.indirect)
					{
						Mode indirect = Configuration.wardGuardIndirectHits.Value;
						if (indirect == Mode.Off)
						{
							return true;
						}
						what = "hit (" + hit.text + ")";
						if (indirect == Mode.LogOnly)
						{
							Report(peer, target, denying, "indirect", what, false);
							return true;
						}
					}
				}
				Report(peer, target, denying, "structure", what, structures == Mode.On);
				return structures != Mode.On;
			}
			if (s_tombstones.Contains(prefab) && s_tombRequests.Contains(h.method))
			{
				// Tombstones: the player who died and their friends, anywhere; no ward plays a part.
				Mode tombs = Configuration.wardGuardTombstones.Value;
				long dead = target.GetLong(ZDOVars.s_owner, 0L);
				if (tombs == Mode.Off || dead == 0L || IsAdmin(peer) || BuildersSide(dead, PlayerId(peer)))
				{
					return true;
				}
				Report(peer, target, null, "tombstone", s_names.TryGetValue(h.method, out string verb) ? verb : "open", tombs == Mode.On, dead);
				return tombs == Mode.On ? Refuse(peer, h) : true;
			}
			if (s_gate.TryGetValue(h.method, out HashSet<int> prefabs) && prefabs.Contains(prefab))
			{
				Mode interactions = Configuration.wardGuardInteractions.Value;
				Mode outside = Configuration.wardGuardOutsideWards.Value;
				if ((interactions == Mode.Off && outside == Mode.Off) || IsAdmin(peer))
				{
					return true;
				}
				long player = PlayerId(peer);
				long builder = Builder(target);
				if (player != 0L && player == builder && Configuration.wardGuardOwnPieces.Value)
				{
					return true;
				}
				Vector3 at = target.GetPosition();
				if (outside != Mode.Off && builder != 0L && !BuildersSide(builder, player) && BuildersOwn(at, builder, out ZDO beside))
				{
					Report(peer, target, null, "use", s_names[h.method], outside == Mode.On, builder, beside);
					if (outside == Mode.On)
					{
						return Refuse(peer, h);
					}
				}
				if (interactions == Mode.Off || Allowed(at, player, out ZDO denying))
				{
					return true;
				}
				Report(peer, target, denying, "interaction", s_names[h.method], interactions == Mode.On);
				return interactions == Mode.On ? Refuse(peer, h) : true;
			}
			return true;
		}

		/*
			A ward is switched on by its creator pressing E on it (RPC ToggleEnabled; the game does nothing for anyone else). A creator
			who already has `limit` wards on is refused: the request is dropped and they are told. Switching a ward off is never held back.
			The scan that finds the wards runs every 5 seconds, so a ward the creator switched on a moment ago is remembered here
			for ten seconds, or three quick presses on three wards would all pass.
		*/
		private static readonly Dictionary<ZDOID, float> s_switchedOn = new Dictionary<ZDOID, float>();

		private static bool WithinWardLimit(ZNetPeer peer, ZDO ward, long player, int limit)
		{
			// A ward switched on a moment ago is on, whatever the copy of it here says yet: asking again is asking for it to go off.
			if (s_switchedOn.Remove(ward.m_uid) || ward.GetLong(ZDOVars.s_creator, 0L) != player || ward.GetBool(ZDOVars.s_enabled))
			{
				return true;
			}
			foreach (ZDOID id in s_switchedOn.Where(kv => Time.time - kv.Value > 10f).Select(kv => kv.Key).ToList())
			{
				s_switchedOn.Remove(id);
			}
			HashSet<ZDOID> on = new HashSet<ZDOID>();
			foreach (ZDOID id in WorldIndex.Wards)
			{
				ZDO other = ZDOMan.instance.GetZDO(id);
				if (other != null && id != ward.m_uid && other.GetLong(ZDOVars.s_creator, 0L) == player && other.GetBool(ZDOVars.s_enabled))
				{
					on.Add(id);
				}
			}
			foreach (ZDOID id in s_switchedOn.Keys)
			{
				ZDO other = ZDOMan.instance.GetZDO(id);
				if (id != ward.m_uid && other != null && other.GetLong(ZDOVars.s_creator, 0L) == player)
				{
					on.Add(id);
				}
			}
			if (on.Count < limit)
			{
				s_switchedOn[ward.m_uid] = Time.time;
				return true;
			}
			if (Rate($"log/limit/{peer.m_uid}", 60f))
			{
				string line = $"{Peers.CleanName(peer.m_playerName)} ({player}) tried to switch on a ward at {Where(ward)} with {on.Count} of {limit} already on -- refused";
				ServersidePlugin.logger.LogInfo("Ward guard: " + line);
				GuardLog.Write("ward guard: " + line);
			}
			string message = Configuration.wardGuardMaxActiveWardsMessage.Value;
			if (!string.IsNullOrEmpty(message) && Rate($"say/limit/{peer.m_uid}", 3f))
			{
				string text;
				try
				{
					text = string.Format(message, limit);
				}
				catch (FormatException)
				{
					text = message;
				}
				PlayerMessages.Show(peer.m_uid, MessageHud.MessageType.Center, text);
			}
			return false;
		}

		/*
			The same limit on what is, not on what is asked. A ward a player has just placed is owned by that player's game (it stays with
			the game that placed it while that player is in the area), so pressing E on it is handled there and the request never passes
			the server. The switched-on ward shows up in the data the game sends the server within a moment, and the pass that looks for
			wards counts them: a creator with more switched on than the limit has the newest switched off by the server (it takes the ward
			over, writes `enabled` off and tells them). The wards that are on when the server starts stay on whatever the limit is.
		*/
		private static readonly Dictionary<ZDOID, float> s_firstOn = new Dictionary<ZDOID, float>();
		private static readonly HashSet<ZDOID> s_standing = new HashSet<ZDOID>();
		private static bool s_limitSeeded;
		private static int s_lastLimit = -1;
		private static float s_nextLimit;

		public static void Tick()
		{
			if (!Configuration.wardGuardEnabled.Value || Time.time < s_nextLimit || !ZNet.instance || !ZNet.instance.IsServer() || ZDOMan.instance == null)
			{
				return;
			}
			s_nextLimit = Time.time + 5f;
			if (!Ready())
			{
				return;
			}
			FlushDestroyed();
			EnforceWardLimit();
		}

		private static void EnforceWardLimit()
		{
			int limit = Configuration.wardGuardMaxActiveWards.Value;
			Dictionary<long, List<ZDO>> on = new Dictionary<long, List<ZDO>>();
			foreach (ZDOID id in WorldIndex.Wards)
			{
				ZDO ward = ZDOMan.instance.GetZDO(id);
				if (ward == null || !ward.GetBool(ZDOVars.s_enabled))
				{
					s_firstOn.Remove(id);
					continue;
				}
				if (!s_firstOn.ContainsKey(id))
				{
					s_firstOn[id] = Time.time;
				}
				long creator = ward.GetLong(ZDOVars.s_creator, 0L);
				if (!on.TryGetValue(creator, out List<ZDO> list))
				{
					on[creator] = list = new List<ZDO>();
				}
				list.Add(ward);
			}
			if (!s_limitSeeded || limit != s_lastLimit)
			{
				// The first look, and every time the limit is changed: what is on now was let on (or came before the rule) and stays.
				bool first = !s_limitSeeded;
				s_limitSeeded = true;
				s_lastLimit = limit;
				foreach (List<ZDO> list in on.Values)
				{
					foreach (ZDO ward in list)
					{
						s_standing.Add(ward.m_uid);
					}
				}
				if (first)
				{
					string above = string.Join(", ", on.Where(kv => limit > 0 && kv.Value.Count > limit).Select(kv => kv.Key + " has " + kv.Value.Count));
					ServersidePlugin.logger.LogInfo($"Ward guard: {s_standing.Count} ward(s) are switched on at the start; they stay on whatever MaxActiveWards is" + (above.Length > 0 ? $" (above the limit of {limit}: {above})" : ""));
				}
				else
				{
					ServersidePlugin.logger.LogInfo($"Ward guard: MaxActiveWards is {limit} now; the {s_standing.Count} ward(s) that are on stay on");
				}
				return;
			}
			if (limit <= 0)
			{
				return;
			}
			Dictionary<long, ZNetPeer> peers = new Dictionary<long, ZNetPeer>();
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				long player = peer.IsReady() ? PlayerId(peer) : 0L;
				if (player != 0L)
				{
					peers[player] = peer;
				}
			}
			foreach (KeyValuePair<long, List<ZDO>> creator in on)
			{
				// Only while the creator is in the game: that is when a ward is switched on, and they can be told.
				if (creator.Key == 0L || !peers.TryGetValue(creator.Key, out ZNetPeer owner))
				{
					continue;
				}
				if (IsAdmin(owner))
				{
					continue;
				}
				int room = limit - creator.Value.Count(w => s_standing.Contains(w.m_uid));
				foreach (ZDO ward in creator.Value.Where(w => !s_standing.Contains(w.m_uid)).OrderBy(w => s_firstOn[w.m_uid]).ThenBy(w => w.m_uid).Skip(Math.Max(0, room)))
				{
					ward.SetOwner(ZDOMan.GetSessionID());
					ward.Set(ZDOVars.s_enabled, false);
					s_firstOn.Remove(ward.m_uid);
					s_switchedOn.Remove(ward.m_uid);
					if (Rate($"log/limit/{creator.Key}/{ward.m_uid}", 60f))
					{
						string line = $"{Peers.CleanName(owner.m_playerName)} ({creator.Key}) has more than {limit} ward(s) switched on: the ward at {Where(ward)} was switched off";
						ServersidePlugin.logger.LogInfo("Ward guard: " + line);
						GuardLog.Write("ward guard: " + line);
					}
					string message = Configuration.wardGuardMaxActiveWardsMessage.Value;
					if (!string.IsNullOrEmpty(message) && Rate($"say/limit/{owner.m_uid}", 3f))
					{
						string text;
						try
						{
							text = string.Format(message, limit);
						}
						catch (FormatException)
						{
							text = message;
						}
						PlayerMessages.Show(owner.m_uid, MessageHud.MessageType.Center, text);
					}
				}
			}
		}
	}
}
