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
	public partial class Core : IFeature
	{
		public bool FeatureEnabled()
		{
			return true;
		}

		public static bool IsServer()
		{
			return ZNet.instance && ZNet.instance.IsServer();
		}

		public static void PrintLog(string text)
		{
			System.Diagnostics.Trace.WriteLine(text);
		}

		public static void PrintLog(object[] obj)
		{
			System.Diagnostics.Trace.WriteLine(string.Concat(obj));
		}

		/*
			Private game members are reached directly rather than through Traverse: the
			assembly is publicized at build time, so a renamed or re-typed member is a compile
			error on the next game update. Traverse returns a default value when it cannot find
			its target, which is how the 1.0 IsInPeerActiveArea signature change silently made
			the server reclaim every ground item.
		*/

		[HarmonyPatch(typeof(Pickable), "RPC_Pick")]
		public static class Pickable_RPC_Pick_Patch
		/*
			RPC_Pick throws a NullReferenceException whenever it executes on a
			headless dedicated server -- confirmed live (Exception in
			ZRpc::HandlePackage, NullReferenceException inside RPC_Pick's own
			DMD wrapper) and via IL disassembly of the real method body:
			it unconditionally does `Player.m_localPlayer.GetZDOID()` to
			attribute a pickup visual/audio effect. Player.m_localPlayer is
			always null on a dedicated server -- there's no local player
			there, ever, with or without this mod. Under vanilla peer-hosted
			play this never matters, because RPC_Pick only ever runs on
			whichever player's own client already owns the object. This mod
			moves ownership of persistent objects (including ground items)
			to the server, so a Pickable owned by the server is the one
			context where RPC_Pick actually executes headless -- and always
			crashes, silently to the player (the client just sees nothing
			happen and keeps retrying).

			Fix: a transpiler that replaces just the crashing two-instruction
			sequence (ldsfld Player::m_localPlayer; callvirt
			Character::GetZDOID()) with a call to a null-safe equivalent,
			leaving 100% of the rest of vanilla's method (item drops,
			aggravate, the RPC_SetPicked broadcast that actually removes the
			item for everyone) untouched and unduplicated.
		*/
		{
			static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
			{
				return ServerSafe.NullSafeLocalPlayer(instructions, __originalMethod, expected: 1);
			}
		}

		[HarmonyPatch(typeof(Ship), "UpdateSailSize")]
		public static class Ship_UpdateSailSize_Patch
		/*
			1.0 attributes the sail-change effect to the local player:
			`Player.m_localPlayer.GetPlayerID() == m_shipControlls.GetUser() ? Player.m_localPlayer.GetZDOID() : ZDOID.None`.

			Ship.CustomFixedUpdate calls UpdateSail before its IsOwner check, so this runs for every
			ship the server has instantiated. It throws before `m_sailWasInPosition` is updated,
			so it throws again on every physics frame until the sail stops moving, and when the
			server owns the ship the rest of that frame's ship physics is skipped.
		*/
		{
			static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
			{
				return ServerSafe.NullSafeLocalPlayer(instructions, __originalMethod, expected: 2);
			}
		}

		[HarmonyPatch(typeof(CookingStation), "SpawnItem")]
		public static class CookingStation_SpawnItem_Patch
		/*
			1.0 records the local player as the crafter of cooked items when `m_recordCrafter` is set.

			SpawnItem runs from RPC_RemoveDoneItem on the station's owner, which is often the server
			with this mod. It throws after the item has been instantiated but before
			RPC_RemoveDoneItem clears the slot, so every attempt to take the food would spawn
			another copy while the station keeps it. On the server no crafter is recorded instead.

			1.0.30 reads the local player once there (the name; the ID became ZNet.GetUID()), so one
			call is replaced from 1.0.30 on and two before it (#7).
		*/
		{
			static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
			{
				int expected = Version.CurrentVersion >= new GameVersion(1, 0, 30) ? 1 : 2;
				return ServerSafe.NullSafeLocalPlayer(instructions, __originalMethod, expected);
			}
		}

		[HarmonyPatch(typeof(Leviathan), "RPC_Left")]
		public static class Leviathan_RPC_Left_Patch
		/*
			1.0 increments a stat for the local player when a leviathan dives, reading
			Player.m_localPlayer.transform unguarded. The handler is only registered on the owner,
			which can be the server. The dive itself already happened in Leave(); only the stat
			(meaningless on a server) is skipped.
		*/
		{
			static bool Prefix()
			{
				return Player.m_localPlayer != null;
			}
		}

		[HarmonyPatch(typeof(Trap), "RPC_OnStateChanged")]
		public static class Trap_RPC_OnStateChanged_Patch
		/*
			1.0's traps (the Fuling trap, the troll trap) tell everybody when they arm or go off, and the
			handler compares the humanoid that set one off with Player.m_localPlayer.GetZDOID().ID: a
			NullReferenceException on the server for every state change of every trap it owns. Found
			by the audit of 24. 10. 2026 (a scan of the game's RPC handlers for Player.m_localPlayer),
			not in a live log yet: nobody had built a trap.
		*/
		{
			static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
			{
				return ServerSafe.NullSafeLocalPlayer(instructions, __originalMethod, expected: 1);
			}
		}

		[HarmonyPatch]
		public static class MusicVolume_RPC_PlayMusic_Patch
		/*
			A location's music trigger (MusicVolume; 1.0.20 also has a MusicLocation class, without the
			RPC) tells everybody to play its music, and the handler measures the distance from
			Player.m_localPlayer.transform. Music means nothing on the server: the handler is skipped
			there. Found by the same audit.
		*/
		{
			static MethodBase TargetMethod()
			{
				foreach (string name in new[] { "MusicVolume", "MusicLocation" })
				{
					Type type = AccessTools.TypeByName(name);
					MethodBase method = type != null ? AccessTools.Method(type, "RPC_PlayMusic") : null;
					if (method != null)
					{
						return method;
					}
				}
				return null;
			}

			static bool Prepare()
			{
				if (TargetMethod() == null)
				{
					ServersidePlugin.logger.LogWarning("MusicVolume.RPC_PlayMusic was not found; the game changed it and the patch is skipped.");
					return false;
				}
				return true;
			}

			static bool Prefix()
			{
				return !ZNet.instance || !ZNet.instance.IsDedicated();
			}
		}
	}
}
