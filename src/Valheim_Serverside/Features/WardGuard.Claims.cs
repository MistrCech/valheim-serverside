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
			Claims. RPC_ZDOData takes an object over for the sender's game when the packet names the sender as the owner: the owner-only
			bump (same data revision) and the data path (then Deserialize). A claim is when the object is not new (it has a creator), has an
			owner who is not the sender, the sender is not handing it on, and the sender may not act on it. On: the owner stays, the data
			is not read (Deserialize skips it), and when RPC_ZDOData is done the server raises both revisions so every game, the sender's
			too, gets the server's copy again.
		*/
		private static ZNetPeer s_claimsFrom;
		private static readonly Dictionary<ZDOID, Vector3> s_claimed = new Dictionary<ZDOID, Vector3>();

		// May this player act on this build by the rules of the ward guard (the test RPC_Remove gets), and if not, which ward is the reason.
		private static bool MayActOn(ZNetPeer peer, ZDO zdo, long builder, out ZDO denying, out ZDO beside)
		{
			denying = null;
			beside = null;
			if (IsAdmin(peer))
			{
				return true;
			}
			long player = PlayerId(peer);
			if (player != 0L && player == builder && Configuration.wardGuardOwnPieces.Value)
			{
				return true;
			}
			Vector3 at = zdo.GetPosition();
			if (Configuration.wardGuardOutsideWards.Value != Mode.Off && !BuildersSide(builder, player) && BuildersOwn(at, builder, out beside))
			{
				return false;
			}
			if (Configuration.wardGuardStructures.Value != Mode.Off && !Allowed(at, player, out denying))
			{
				return false;
			}
			if (Configuration.wardGuardVehicles.Value != Mode.Off && s_vehicles.ContainsKey(zdo.GetPrefab()) && !BuildersSide(builder, player))
			{
				return false;
			}
			return true;
		}

		[HarmonyPatch(typeof(ZDOMan), "RPC_ZDOData")]
		public static class ZDOMan_RPC_ZDOData_Claims_Patch
		{
			static void Prefix(ZDOMan __instance, ZRpc rpc)
			{
				s_claimsFrom = null;
				s_terrainFrom = null;
				s_writesFrom = null;
				s_writeTo = null;
				s_made.Clear();
				try
				{
					bool server = Configuration.wardGuardEnabled.Value && ZNet.instance && ZNet.instance.IsServer();
					ZNetPeer from = server && (Configuration.wardGuardClaims.Value != Mode.Off || Configuration.wardGuardTerrain.Value != Mode.Off || Configuration.wardGuardWrites.Value != Mode.Off) ? __instance.FindPeer(rpc)?.m_peer : null;
					s_claimsFrom = Configuration.wardGuardClaims.Value != Mode.Off ? from : null;
					s_terrainFrom = Configuration.wardGuardTerrain.Value != Mode.Off && from != null && !IsAdmin(from) ? from : null;
					s_writesFrom = Configuration.wardGuardWrites.Value != Mode.Off && from != null && !IsAdmin(from) ? from : null;
				}
				catch (Exception e)
				{
					// The packet is still the game's to read.
					Fault(e);
				}
			}

			static void Finalizer()
			{
				ZNetPeer terrain = s_terrainFrom;
				s_claimsFrom = null;
				s_terrainFrom = null;
				s_writesFrom = null;
				s_writeTo = null;
				if (terrain != null && s_made.Count > 0)
				{
					try
					{
						TerrainMade(terrain);
					}
					catch (Exception e)
					{
						Fault(e);
					}
				}
				s_made.Clear();
				if (s_claimed.Count == 0)
				{
					return;
				}
				try
				{
					foreach (KeyValuePair<ZDOID, Vector3> kv in s_claimed)
					{
						ZDO zdo = ZDOMan.instance.GetZDO(kv.Key);
						if (zdo == null)
						{
							continue;
						}
						// RPC_ZDOData has written the sender's revisions (and its position): above both, with the position back, every game gets the server's copy.
						zdo.OwnerRevision++;
						zdo.InternalSetPosition(kv.Value);
						zdo.IncreaseDataRevision();
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
				s_claimed.Clear();
			}
		}

		[HarmonyPatch(typeof(ZDO), nameof(ZDO.SetOwnerInternal))]
		public static class ZDO_SetOwnerInternal_Claims_Patch
		{
			static bool Prefix(ZDO __instance, long uid)
			{
				if (s_writeUndo)
				{
					return true;
				}
				if (s_writesFrom != null)
				{
					WriteNoted(__instance);
				}
				ZNetPeer terrain = s_terrainFrom;
				if (terrain != null && uid == terrain.m_uid && __instance.GetOwner() != uid && !s_made.Contains(__instance))
				{
					try
					{
						if (!TerrainTakeOver(terrain, __instance))
						{
							return false;
						}
					}
					catch (Exception e)
					{
						Fault(e);
					}
				}
				ZNetPeer from = s_claimsFrom;
				if (from == null)
				{
					return true;
				}
				try
				{
					long old = __instance.GetOwner();
					if (old == 0L || old == from.m_uid || old == uid)
					{
						return true;
					}
					long builder = __instance.GetLong(ZDOVars.s_creator, 0L);
					if (builder == 0L || !Ready() || MayActOn(from, __instance, builder, out ZDO denying, out ZDO beside))
					{
						return true;
					}
					Mode mode = Configuration.wardGuardClaims.Value;
					Report(from, __instance, denying, "claim", "take over", mode == Mode.On, builder, beside, denying == null && beside != null ? BuilderText(builder, beside) : null);
					if (mode != Mode.On)
					{
						return true;
					}
					s_claimed[__instance.m_uid] = __instance.GetPosition();
					return false;
				}
				catch (Exception e)
				{
					Fault(e);
					return true;
				}
			}
		}

		// A player's game says it owns a terrain compiler that exists already: false = refused (On), the way a refused claim is.
		private static bool TerrainTakeOver(ZNetPeer from, ZDO zdo)
		{
			if (!s_terrainComps.Contains(zdo.GetPrefab()) || !Ready())
			{
				return true;
			}
			Mode mode = Configuration.wardGuardTerrain.Value;
			Vector3 at = zdo.GetPosition();
			Report(from, null, null, "terrain", $"tried to take over the terrain compiler at {at.x:0},{at.z:0}", mode == Mode.On, subject: "takeover");
			if (mode != Mode.On)
			{
				return true;
			}
			s_claimed[zdo.m_uid] = at;
			return false;
		}

		// The data that came with a refused claim is not read. Terrain: a player's game that sends the data of an existing terrain compiler it does
		// not own (the packet names the server or someone else as the owner, so it is no take-over) writes ground it has no right to: no game does
		// that, a compiler's data is written by its owner only (ApplyOperation is routed to the owner). On: refused like a claim; LogOnly: logged.
		[HarmonyPatch(typeof(ZDO), "Deserialize")]
		public static class ZDO_Deserialize_Claims_Patch
		{
			static bool Prefix(ZDO __instance)
			{
				if (s_claimed.Count > 0 && s_claimed.ContainsKey(__instance.m_uid))
				{
					return false;
				}
				ZNetPeer writer = s_writesFrom;
				if (writer != null && s_writeTo != null)
				{
					try
					{
						if (!WriteAllowed(writer, __instance))
						{
							return false;
						}
					}
					catch (Exception e)
					{
						Fault(e);
					}
				}
				ZNetPeer terrain = s_terrainFrom;
				if (terrain == null || __instance.GetOwner() == terrain.m_uid || s_made.Contains(__instance))
				{
					return true;
				}
				try
				{
					if (!s_terrainComps.Contains(__instance.GetPrefab()) || !Ready())
					{
						return true;
					}
					Mode mode = Configuration.wardGuardTerrain.Value;
					Vector3 at = __instance.GetPosition();
					Report(terrain, null, null, "terrain", $"sent the ground data of the terrain compiler at {at.x:0},{at.z:0}, which it does not own", mode == Mode.On, subject: "write");
					if (mode != Mode.On)
					{
						return true;
					}
					s_claimed[__instance.m_uid] = at;
					return false;
				}
				catch (Exception e)
				{
					Fault(e);
					return true;
				}
			}
		}
	}
}
