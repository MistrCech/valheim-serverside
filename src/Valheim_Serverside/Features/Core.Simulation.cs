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
		[HarmonyPatch(typeof(ZDOMan), "ReleaseNearbyZDOS")]
		public static class ZDOMan_ReleaseNearbyZDOS_Patch
		/*
			Releases nearby ZDOs for a player if no other peers are nearby that player.
			If instead the nearby ZDO has no owner, set owner to server so that it simulates on the server.

			Original method:
			If ZDO is no longer near the peer, release ownership. If no owner set, change ownership to said peer.
		*/
		{
			private static readonly List<Vector2s> s_playerZones = new List<Vector2s>();

			static bool Prefix(ZDOMan __instance, Vector3 refPosition, long uid)
			{
				Vector2s zone = ZoneSystem.GetZone(refPosition);
				// Where the players are, once for all the objects below.
				s_playerZones.Clear();
				foreach (ZNetPeer peer in ZNet.instance.GetPeers())
				{
					if (peer.IsReady())
					{
						s_playerZones.Add(ZoneSystem.GetZone(peer.GetRefPos()));
					}
				}
				List<ZDO> nearObjects = __instance.m_tempNearObjects;
				nearObjects.Clear();

				// 1.0: a far distance of 0 replaces the old separate `activeDistantArea = 0` argument,
				// i.e. near objects only, as in vanilla.
				SimulationDistance synced = ZNet.instance.GetSyncedSimulationDistance();
				__instance.FindSectorObjects(zone, new SimulationDistance(synced.NearSimulationDistance, 0, synced.IsClassic), nearObjects);

				long serverUID = ZNet.GetUID();
				foreach (ZDO zdo in nearObjects)
				{
					if (!zdo.Persistent)
					{
						continue;
					}
					// 1.0: active-area checks take a position instead of a sector.
					Vector3 position = zdo.GetPosition();
					bool anyPlayerInArea = false;
					foreach (Vector2s playerZone in s_playerZones)
					{
						if (ZNetScene.InActiveArea(position, playerZone))
						{
							anyPlayerInArea = true;
							break;
						}
					}
					long zdoOwner = zdo.GetOwner();
					if (zdoOwner == uid || zdoOwner == serverUID)
					{
						if (!anyPlayerInArea)
						{
							zdo.SetOwner(0L);
						}
					}
					else if ((zdoOwner == 0L || !__instance.IsInPeerActiveArea(position, zdoOwner)) && anyPlayerInArea)
					{
						zdo.SetOwner(serverUID);
					}
				}
				return false;
			}
		}

		[HarmonyPatch(typeof(RandEventSystem), "FixedUpdate")]
		public static class RandEventSystem_FixedUpdate_Patch
		/*
			A random event only becomes active where the game sees a player inside its area:

				else if (m_randomEvent != null && (bool)Player.m_localPlayer)
				{
					if (IsInsideRandomEventArea(m_randomEvent, Player.m_localPlayer.transform.position))
						SetActiveEvent(m_randomEvent);
					...

			A dedicated server has no local player, so the event never became active on it and the
			server-owned spawners around players never spawned the raid. This reverses the local-player
			check and, instead of the local player's position, uses `playerInArea`, the result of
			IsAnyPlayerInEventArea(m_randomEvent) that FixedUpdate computes a few lines earlier on the
			server.

			All three sites are found by the field and method they use. If any of them is missing the
			method is left as it is and a warning says which: reversing the check without replacing the
			local player's position would throw on every fixed step of an event.
		*/
		{
			static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
			{
				MethodInfo isAnyPlayerInEventArea = AccessTools.Method(typeof(RandEventSystem), "IsAnyPlayerInEventArea");
				MethodInfo isInsideRandomEventArea = AccessTools.Method(typeof(RandEventSystem), "IsInsideRandomEventArea");
				MethodInfo opImplicit = AccessTools.Method(typeof(UnityEngine.Object), "op_Implicit");
				MethodInfo getTransform = AccessTools.PropertyGetter(typeof(Component), nameof(Component.transform));
				MethodInfo getPosition = AccessTools.PropertyGetter(typeof(Transform), nameof(Transform.position));
				FieldInfo localPlayer = AccessTools.Field(typeof(Player), nameof(Player.m_localPlayer));
				FieldInfo randomEvent = AccessTools.Field(typeof(RandEventSystem), "m_randomEvent");
				List<CodeInstruction> codes = instructions.ToList();

				// bool playerInArea = IsAnyPlayerInEventArea(m_randomEvent);
				int anyPlayer = codes.FindIndex(code => code.Calls(isAnyPlayerInEventArea));
				CodeInstruction loadPlayerInArea = anyPlayer >= 0 && anyPlayer + 1 < codes.Count ? LoadOf(codes[anyPlayer + 1]) : null;

				// (bool)Player.m_localPlayer, the condition of the block that activates the event
				int check = -1;
				for (int i = Math.Max(anyPlayer, 0); i + 2 < codes.Count && loadPlayerInArea != null; i++)
				{
					if (codes[i].LoadsField(localPlayer) && codes[i + 1].Calls(opImplicit)
						&& (codes[i + 2].opcode == OpCodes.Brfalse || codes[i + 2].opcode == OpCodes.Brfalse_S))
					{
						check = i + 2;
						break;
					}
				}

				// IsInsideRandomEventArea(m_randomEvent, Player.m_localPlayer.transform.position)
				int inside = check >= 0 ? codes.FindIndex(check, code => code.Calls(isInsideRandomEventArea)) : -1;
				int first = inside - 6;
				bool insideMatches = first > check
					&& codes[first].IsLdarg(0) && codes[first + 1].IsLdarg(0) && codes[first + 2].LoadsField(randomEvent)
					&& codes[first + 3].LoadsField(localPlayer) && codes[first + 4].Calls(getTransform) && codes[first + 5].Calls(getPosition);

				if (loadPlayerInArea == null || check < 0 || !insideMatches)
				{
					string missing = loadPlayerInArea == null ? "the IsAnyPlayerInEventArea result"
						: check < 0 ? "the local player check" : "the IsInsideRandomEventArea call for the local player";
					ServersidePlugin.logger.LogWarning($"{__originalMethod.DeclaringType.Name}.{__originalMethod.Name}: {missing} not found; left unchanged, so random events will not become active on the server. The game changed this method; the patch needs reviewing.");
					return codes;
				}

				codes[check].opcode = codes[check].opcode == OpCodes.Brfalse_S ? OpCodes.Brtrue_S : OpCodes.Brtrue;
				for (int i = first; i <= inside; i++)
				{
					loadPlayerInArea.labels.AddRange(codes[i].labels);
					loadPlayerInArea.blocks.AddRange(codes[i].blocks);
				}
				codes.RemoveRange(first, inside - first + 1);
				codes.Insert(first, loadPlayerInArea);
				return codes;
			}

			// ldloc for the local a stloc stores to; null if the instruction is not a stloc.
			private static CodeInstruction LoadOf(CodeInstruction store)
			{
				if (store.opcode == OpCodes.Stloc_0) return new CodeInstruction(OpCodes.Ldloc_0);
				if (store.opcode == OpCodes.Stloc_1) return new CodeInstruction(OpCodes.Ldloc_1);
				if (store.opcode == OpCodes.Stloc_2) return new CodeInstruction(OpCodes.Ldloc_2);
				if (store.opcode == OpCodes.Stloc_3) return new CodeInstruction(OpCodes.Ldloc_3);
				if (store.opcode == OpCodes.Stloc_S) return new CodeInstruction(OpCodes.Ldloc_S, store.operand);
				if (store.opcode == OpCodes.Stloc) return new CodeInstruction(OpCodes.Ldloc, store.operand);
				return null;
			}
		}

		public static List<SpawnSystem.SpawnData> GetCurrentSpawners(RandEventSystem instance, SpawnSystem spawnSystem)
		/*
			Return spawners if there are nearby players in the event area.
		*/
		{
			RandomEvent activeEvent = instance.m_activeEvent;
			if (activeEvent == null)
			{
				return null;
			}

			Vector3 spawnSystemPosition = spawnSystem.m_nview.GetZDO().GetPosition();
			foreach (Player player in Player.GetAllPlayers())
			{
				if (ZNetScene.InActiveArea(spawnSystemPosition, ZoneSystem.GetZone(player.transform.position))
					&& instance.IsInsideRandomEventArea(activeEvent, player.transform.position))
				{
					return instance.GetCurrentSpawners();
				}
			}
			return null;
		}

		[HarmonyPatch(typeof(SpawnSystem), "UpdateSpawning")]
		public static class SpawnSystem_UpdateSpawning_Patch
		/*
			UpdateSpawning returns at once when there is no local player, so on a dedicated server
			the spawners it owns -- all of them around players with this mod -- never spawned. The
			check is reversed, and the event's spawners come from Core.GetCurrentSpawners, which
			looks at every player instead of the local one.

			Both sites or neither: if one is missing the method is left as it is, with a warning.
		*/
		{
			static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
			{
				List<CodeInstruction> original = instructions.ToList();
				CodeMatcher matcher = new CodeMatcher(original)
					.MatchForward(true,
						new CodeMatch(OpCodes.Ldsfld, AccessTools.Field(typeof(Player), nameof(Player.m_localPlayer))),
						new CodeMatch(OpCodes.Ldnull),
						new CodeMatch(OpCodes.Call, AccessTools.Method(typeof(UnityEngine.Object), "op_Equality")),
						new CodeMatch(instruction => instruction.opcode == OpCodes.Brfalse || instruction.opcode == OpCodes.Brfalse_S)
					);
				bool check = matcher.IsValid;
				if (check)
				{
					// if (Player.m_localPlayer == null) return;  ->  if (Player.m_localPlayer != null) return;
					matcher.Opcode = matcher.Opcode == OpCodes.Brfalse_S ? OpCodes.Brtrue_S : OpCodes.Brtrue;
					matcher.MatchForward(false,
						new CodeMatch(OpCodes.Callvirt, AccessTools.Method(typeof(RandEventSystem), nameof(RandEventSystem.GetCurrentSpawners)))
					);
				}
				if (!check || !matcher.IsValid)
				{
					string missing = !check ? "the local player check" : "the RandEventSystem.GetCurrentSpawners call";
					ServersidePlugin.logger.LogWarning($"{__originalMethod.DeclaringType.Name}.{__originalMethod.Name}: {missing} not found; left unchanged, so the server will not spawn creatures. The game changed this method; the patch needs reviewing.");
					return original;
				}
				// RandEventSystem.instance.GetCurrentSpawners()  ->  Core.GetCurrentSpawners(RandEventSystem.instance, this)
				matcher.Opcode = OpCodes.Call;
				matcher.Operand = AccessTools.Method(typeof(Core), nameof(Core.GetCurrentSpawners));
				matcher.Insert(new CodeInstruction(OpCodes.Ldarg_0));
				return matcher.InstructionEnumeration();
			}
		}

		[HarmonyPatch(typeof(ZNetScene), "OutsideActiveArea", new Type[] { typeof(Vector3) })]
		public static class ZNetScene_OutsideActiveArea_Patch
		/*
			Originally uses `ZNet.GetReferencePosition` to determine active area but with the server 
			handling all areas, it must check if the `Vector3` is within any of the peers' active areas.

			Returns `false` if the point is within *any* of the peers' active areas and `true` otherwise.

			SpawnArea (e.g BonePileSpawner) uses `OutsideActiveArea` to determine if it should be simulated.
		*/
		{
			static bool Prefix(ref bool __result, ZNetScene __instance, Vector3 point)
			{
				__result = true;
				foreach (ZNetPeer znetPeer in ZNet.instance.GetPeers())
				{
					// OutsideActiveArea(Vector3, Vector3) is gone in 1.0 -- only
					// (Vector3) and (Vector3, Vector2s) remain, so pass the peer's
					// zone instead of their raw position.
					if (znetPeer.IsReady() && !ZNetScene.OutsideActiveArea(point, ZoneSystem.GetZone(znetPeer.GetRefPos())))
					{
						__result = false;
					}
				}
				return false;
			}
		}
	}
}
