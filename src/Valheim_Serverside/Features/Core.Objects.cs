using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using OpCode = System.Reflection.Emit.OpCode;
using OpCodes = System.Reflection.Emit.OpCodes;

namespace Valheim_Serverside.Features
{
	public partial class Core
	{
		[HarmonyPatch(typeof(ZNetScene), "CreateDestroyObjects")]
		public class CreateDestroyObjects_Patch
		/*
			The bread and butter of the mod, this patch facilitates spawning objects on the server.

			Creates and destroys ZDOs by finding all objects in each peer area.

			Some object overlap can happen if peers are close to each other, the objects are
			deduplicated by using a HashSet, see `List.Distinct`.

			This method originally works only with objects surrounding `ZNet.GetReferencePosition()` which returns some
			made-up nonsense on a dedicated server.

			DistantObjects: Are objects that have `m_distant` set to `true`, set (probably) in the prefab data;
			Distant objects are not affected by draw distance.

			CreateObjects: Makes no distinction between objects and nearby-objects except in the order
						   they are created.
		
			RemoveObjects: Marks all ZDOs for deletion by setting the current frame number on the ZDO,
						   and then checks if any of the ZDOs marked for deletion have an older/different
						   frame number.
		*/
		{
			private static readonly HashSet<ZDO> s_seen = new HashSet<ZDO>();

			private static bool Prefix(ZNetScene __instance)
			{
				// Reuses the lists vanilla uses for the same purpose instead of allocating two per call.
				List<ZDO> currentObjects = __instance.m_tempCurrentObjects;
				List<ZDO> currentDistantObjects = __instance.m_tempCurrentDistantObjects;
				currentObjects.Clear();
				currentDistantObjects.Clear();

				// 1.0: one SimulationDistance replaces m_activeArea/m_activeDistantArea. Vanilla reads
				// the synced value from ZNet here, not ZoneSystem's copy.
				SimulationDistance distance = ZNet.instance.GetSyncedSimulationDistance();
				foreach (ZNetPeer znetPeer in ZNet.instance.GetPeers())
				{
					// A peer is listed from the moment it connects, while its player is still logging in
					// (version check, password). Until then it has no position: GetRefPos() is the world
					// origin. Every per-peer loop in this mod skips such peers.
					if (!znetPeer.IsReady())
					{
						continue;
					}
					Vector2s zone = ZoneSystem.GetZone(znetPeer.GetRefPos());
					ZDOMan.instance.FindSectorObjects(zone, distance, currentObjects, currentDistantObjects);
				}

				RemoveDuplicates(currentObjects);
				RemoveDuplicates(currentDistantObjects);
				if (Compat_ValheimCommunityPatch.UnloadKept)
				{
					// ValheimCommunityPatch unloads around the reference position when these lists look as the
					// game filled them, which they do when no peers' areas overlap; a no-op edit sends it down
					// the game's own unload check instead.
					currentObjects.Reverse(0, 0);
					currentDistantObjects.Reverse(0, 0);
				}
				__instance.CreateObjects(currentObjects, currentDistantObjects);
				__instance.RemoveObjects(currentObjects, currentDistantObjects);
				return false;
			}

			// Peers' areas overlap; keeps the first occurrence like Enumerable.Distinct did.
			private static void RemoveDuplicates(List<ZDO> zdos)
			{
				s_seen.Clear();
				zdos.RemoveAll(zdo => !s_seen.Add(zdo));
			}
		}

		[HarmonyPatch(typeof(ZNetScene), "CreateObjectsSorted")]
		public static class ZNetScene_CreateObjectsSorted_Patch
		/*
			CreateObjectsSorted instantiates the objects that are not created yet, closest to
			ZNet.GetReferencePosition() first, a limited number per frame. On a dedicated server that
			position is outside the world, so the order was effectively arbitrary: after a portal or
			on entering a new area, the objects next to a player could be among the last the server
			creates and starts simulating. Sort by distance to the nearest peer instead (the idea of
			upstream PR #100 by jsza). This orders server-side creation only; clients sort their own.
		*/
		{
			private static readonly List<Vector3> s_peerPositions = new List<Vector3>();
			private static int s_peerPositionsFrame = -1;

			static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
			{
				MethodInfo distanceSqr = AccessTools.Method(typeof(Utils), nameof(Utils.DistanceSqr), new[] { typeof(Vector3), typeof(Vector3) });
				MethodInfo nearest = AccessTools.Method(typeof(ZNetScene_CreateObjectsSorted_Patch), nameof(NearestPeerDistanceSqr));
				List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
				int replaced = 0;
				foreach (CodeInstruction code in codes)
				{
					if (code.Calls(distanceSqr))
					{
						code.operand = nearest;
						replaced++;
					}
				}
				if (replaced != 1)
				{
					ServersidePlugin.logger.LogWarning($"{__originalMethod.DeclaringType.Name}.{__originalMethod.Name}: replaced {replaced} sort distance call(s), expected 1. The game changed this method; the patch needs reviewing.");
				}
				return codes;
			}

			// Same signature as the Utils.DistanceSqr call it replaces; the reference position is only a fallback.
			public static float NearestPeerDistanceSqr(Vector3 referencePosition, Vector3 position)
			{
				if (s_peerPositionsFrame != Time.frameCount)
				{
					s_peerPositionsFrame = Time.frameCount;
					s_peerPositions.Clear();
					foreach (ZNetPeer peer in ZNet.instance.GetPeers())
					{
						if (peer.IsReady())
						{
							s_peerPositions.Add(peer.GetRefPos());
						}
					}
				}
				if (s_peerPositions.Count == 0)
				{
					return Utils.DistanceSqr(referencePosition, position);
				}
				float nearest = float.MaxValue;
				foreach (Vector3 peerPosition in s_peerPositions)
				{
					nearest = Mathf.Min(nearest, Utils.DistanceSqr(peerPosition, position));
				}
				return nearest;
			}
		}

		[HarmonyPatch(typeof(ZoneSystem), "IsActiveAreaLoaded")]
		public static class ZoneSystem_IsActiveAreaLoaded_Patch
		/*
			Vanilla checks the zones around the server's reference position; this checks them
			around every peer, since those are the zones the server now creates.

			1.0: unless the simulation distance is "classic" (the default, or `-simulationdistance`
			0 or 2), CreateLocalZones only creates zones within a radius, not the whole square.
			The square's corners never load in that mode, so they must be skipped here too or this
			never returns true and the server never creates any objects.
		*/
		{
			private static bool Prefix(ZoneSystem __instance, ref bool __result)
			{
				SimulationDistance distance = __instance.m_simulationDistance;
				int near = distance.NearSimulationDistance;
				foreach (ZNetPeer peer in ZNet.instance.GetPeers())
				{
					if (!peer.IsReady())
					{
						continue;
					}
					Vector2s zone = ZoneSystem.GetZone(peer.GetRefPos());
					for (int i = zone.y - near; i <= zone.y + near; i++)
					{
						for (int j = zone.x - near; j <= zone.x + near; j++)
						{
							Vector2s candidate = new Vector2s(j, i);
							if ((distance.IsClassic || __instance.ZonesWithinRadius(zone, candidate, near))
								&& !__instance.m_zones.ContainsKey(candidate))
							{
								__result = false;
								return false;
							}
						}
					}
				}
				__result = true;
				return false;
			}
		}

		[HarmonyPatch(typeof(ZoneSystem), "Update")]
		public static class ZoneSystem_Update_Patch
		/*
			Creates Local-Zones for each peer position. Enabling simulation to be handled by the server.

			Original method: tries to create a Local-Zone for the position the player is standing in,
			if this is a server then a Ghost-Zone is created for the current reference position as well
			as for each peer's position.

			Local-Zone: Created on every player's client, container for things like terrain and vegetation.
			Ghost-Zone: Created only on the server, unsimulated (associated GameObjects are destroyed), used
						only to send associated information to clients.

			Vanilla also does three things this replacement used to drop:
			- keeps m_lastFixedTime current (ZoneSystem.TimeSinceStart);
			- while the server is still generating locations, creates no zones at all -- a zone
			  generated early would permanently miss the locations meant for it;
			- releases location prefabs whose lifetime has run out (UpdatePrefabLifetimes). Without
			  it every location prefab the server ever loaded stayed in memory.
			The first two frames are left to vanilla; the rest is replicated below.

			Ghost zones: vanilla also generates ghost zones around every peer, out to the full
			simulation distance (near + far), whenever no local zone was created that tick. The
			replacement created local zones instead, which only reach the near distance, so in
			unexplored land nothing existed in the far ring and clients could not show distant
			objects there (large trees, cliffs, the Mistlands mist) until they were much closer.
			Ghost zones are generated around peers again, as in vanilla.
		*/
		{
			static bool Prefix(ZoneSystem __instance)
			{
				if (ZNet.GetConnectionStatus() != ZNet.ConnectionStatus.Connected
					|| (ZNet.instance.IsServer() && !__instance.LocationsGenerated))
				{
					return true;
				}

				__instance.m_lastFixedTime = Time.fixedTime;
				__instance.m_updateTimer += Time.deltaTime;
				if (__instance.m_updateTimer > 0.1f)
				{
					__instance.m_updateTimer = 0f;
					// Vanilla's CreateLocalZones/CreateGhostZones for ZNet.GetReferencePosition() are left out:
					// on a dedicated server that position is outside the world.
					__instance.UpdateTTL(0.1f);
					if (ZNet.instance.IsServer())
					{
						long started = System.Diagnostics.Stopwatch.GetTimestamp();
						List<ZNetPeer> peers = ZNet.instance.GetPeers();
						int local = SpawnZones(__instance, peers, ghost: false);
						int ghosts = local == 0 ? SpawnZones(__instance, peers, ghost: true) : 0;
						PerformanceStats.Zones(local, ghosts, started);
					}
					__instance.UpdatePrefabLifetimes();
				}
				return false;
			}

			private static int s_nextPeer;

			/*
				Each call generates at most one zone, for that peer. A new zone is generated in full
				in one frame (terrain, vegetation, locations), so one zone per exploring player in the
				same tick was a spike. At most MaxZonesPerTick are generated per tick, the peers taking
				turns from the one after the last served. A peer skipped for a tick loses nothing: its
				zones live 4 s without a refresh (m_zoneTTL) and it comes up at least every N ticks.
			*/
			private static int SpawnZones(ZoneSystem zoneSystem, List<ZNetPeer> peers, bool ghost)
			{
				int budget = Configuration.maxZonesPerTick.Value > 0 ? Configuration.maxZonesPerTick.Value : int.MaxValue;
				int count = peers.Count;
				int spawned = 0;
				for (int n = 0; n < count && spawned < budget; n++)
				{
					int index = (s_nextPeer + n) % count;
					if (!peers[index].IsReady())
					{
						continue;
					}
					Vector3 position = peers[index].GetRefPos();
					if (ghost ? zoneSystem.CreateGhostZones(position) : zoneSystem.CreateLocalZones(position))
					{
						spawned++;
						s_nextPeer = (index + 1) % count;
					}
				}
				return spawned;
			}
		}
	}
}
