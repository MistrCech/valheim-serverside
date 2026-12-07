using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class PortalLock
	{
		/*
			ZDOMan.SendZDOs sets who the next ZDO.Serialize calls are for. A portal a player may not use is
			serialized with its connection set to none, and put back in the finalizer.
		*/
		[HarmonyPatch(typeof(ZDOMan), "SendZDOs")]
		public static class ZDOMan_SendZDOs_Patch
		{
			static void Prefix(ZDOMan.ZDOPeer peer)
			{
				s_sendingTo = peer != null ? peer.m_peer : null;
			}

			static void Finalizer()
			{
				s_sendingTo = null;
			}
		}

		public struct Swapped
		{
			public bool swapped;
			public ZDOID target;
		}

		[HarmonyPatch(typeof(ZDO), nameof(ZDO.Serialize), new[] { typeof(ZPackage) })]
		public static class ZDO_Serialize_Patch
		{
			static void Prefix(ZDO __instance, out Swapped __state)
			{
				__state = default(Swapped);
				ZNetPeer peer = s_sendingTo;
				if (peer == null || !Configuration.portalLockEnabled.Value)
				{
					return;
				}
				try
				{
					if (!Ready() || !s_portalPrefabs.Contains(__instance.GetPrefab()))
					{
						return;
					}
					ZDOID target = __instance.GetConnectionZDOID(ZDOExtraData.ConnectionType.Portal);
					bool hide = !target.IsNone() && !MayUse(__instance, peer);
					s_sent[new KeyValuePair<long, ZDOID>(peer.m_uid, __instance.m_uid)] = new Sent { hidden = hide, revision = __instance.DataRevision };
					if (hide)
					{
						ZDOExtraData.SetConnection(__instance.m_uid, ZDOExtraData.ConnectionType.Portal, ZDOID.None);
						__state = new Swapped { swapped = true, target = target };
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}

			static void Finalizer(ZDO __instance, Swapped __state)
			{
				if (__state.swapped)
				{
					ZDOExtraData.SetConnection(__instance.m_uid, ZDOExtraData.ConnectionType.Portal, __state.target);
				}
			}
		}

		// Pairing: only portals with a person in common are connected.
		[HarmonyPatch(typeof(Game), "FindRandomUnconnectedPortal")]
		public static class Game_FindRandomUnconnectedPortal_Patch
		{
			static bool Prefix(Game __instance, List<ZDO> portals, ZDO skip, string tag, ref ZDO __result)
			{
				if (!Configuration.portalLockEnabled.Value || !ZNet.instance || !ZNet.instance.IsServer())
				{
					return true;
				}
				try
				{
					if (!Ready())
					{
						return true;
					}
					List<ZDO> candidates = new List<ZDO>();
					bool refused = false;
					foreach (ZDO portal in portals)
					{
						if (portal == skip || portal.GetString(ZDOVars.s_tag) != tag
							|| portal.GetConnectionZDOID(ZDOExtraData.ConnectionType.Portal) != ZDOID.None
							|| (s_isConnecting != null && (bool)s_isConnecting.Invoke(__instance, new object[] { portal })))
						{
							continue;
						}
						if (!Compatible(skip, portal))
						{
							refused = true;
							if (s_logged.Add($"pair/{skip.m_uid}/{portal.m_uid}"))
							{
								ServersidePlugin.logger.LogInfo($"Portal lock: the portals named '{tag}' at {Where(skip)} and {Where(portal)} have no person in common (builder or ward list); not connected");
							}
							continue;
						}
						candidates.Add(portal);
					}
					if (refused && candidates.Count == 0)
					{
						s_unlinked[skip.m_uid] = Time.time;
					}
					__result = candidates.Count == 0 ? null : candidates[UnityEngine.Random.Range(0, candidates.Count)];
					return false;
				}
				catch (Exception e)
				{
					Fault(e);
					return true;
				}
			}
		}

		// Changing a portal's name when the server owns the portal: the request is handled here, not routed.
		[HarmonyPatch(typeof(TeleportWorld), "RPC_SetTag")]
		public static class TeleportWorld_RPC_SetTag_Patch
		{
			static bool Prefix(TeleportWorld __instance, long sender, string tag)
			{
				if (!Configuration.portalLockEnabled.Value || !ZNet.instance || !ZNet.instance.IsServer())
				{
					return true;
				}
				try
				{
					ZNetView view = __instance.m_nview;
					ZDO zdo = view && view.IsValid() ? view.GetZDO() : null;
					ZNetPeer peer = ZNet.instance.GetPeer(sender);
					if (!Ready() || zdo == null || peer == null)
					{
						return true;
					}
					if (!MayManage(zdo, peer))
					{
						Refuse(peer, zdo, "change its name");
						return false;
					}
					return !RefuseKeepClear(peer, zdo, tag);
				}
				catch (Exception e)
				{
					Fault(e);
					return true;
				}
			}
		}

		/*
			Changing a portal's name when a player's game owns the portal: not passed on to that game, unless the sender may manage it.
			Protect: nor a hit or a hammer's removal from someone who may not take the portal down.
		*/
		[HarmonyPatch(typeof(ZRoutedRpc), "RouteRPC")]
		public static class ZRoutedRpc_RouteRPC_Patch
		{
			static bool Prefix(ZRoutedRpc.RoutedRPCData rpcData)
			{
				int method = rpcData.m_methodHash;
				if ((method != s_setTag && method != s_damage && method != s_remove) || rpcData.m_targetZDO.IsNone() || ZDOMan.instance == null
					|| !ZNet.instance || !ZNet.instance.IsServer() || !Configuration.portalLockEnabled.Value
					|| (method != s_setTag && !Configuration.portalLockProtect.Value))
				{
					return true;
				}
				try
				{
					ZDO zdo = ZDOMan.instance.GetZDO(rpcData.m_targetZDO);
					ZNetPeer peer = ZNet.instance.GetPeer(rpcData.m_senderPeerID);
					if (!Ready() || !IsPortal(zdo) || peer == null)
					{
						return true;
					}
					if (method != s_setTag)
					{
						HitData hit = null;
						if (method == s_damage)
						{
							ZPackage parameters = new ZPackage(rpcData.m_parameters.GetArray());
							hit = new HitData();
							hit.Deserialize(ref parameters);
						}
						return MayTakeDown(zdo, peer, hit);
					}
					if (!MayManage(zdo, peer))
					{
						Refuse(peer, zdo, "change its name");
						return false;
					}
					return !RefuseKeepClear(peer, zdo, new ZPackage(rpcData.m_parameters.GetArray()).ReadString());
				}
				catch (Exception e)
				{
					Fault(e);
					return true;
				}
			}
		}

		// Protect, where the server owns the portal: a player's hit or hammer is handled here, not routed. The server's own hits are not judged.
		[HarmonyPatch(typeof(WearNTear), "RPC_Damage")]
		public static class WearNTear_RPC_Damage_Patch
		{
			static bool Prefix(WearNTear __instance, long sender, HitData hit)
			{
				return ServerOwnedTakeDown(__instance, sender, hit ?? new HitData());
			}
		}

		[HarmonyPatch(typeof(WearNTear), "RPC_Remove")]
		public static class WearNTear_RPC_Remove_Patch
		{
			static bool Prefix(WearNTear __instance, long sender)
			{
				return ServerOwnedTakeDown(__instance, sender, null);
			}
		}

		private static bool ServerOwnedTakeDown(WearNTear piece, long sender, HitData hit)
		{
			if (!Configuration.portalLockEnabled.Value || !Configuration.portalLockProtect.Value || !ZNet.instance || !ZNet.instance.IsServer()
				|| ZDOMan.instance == null || sender == ZDOMan.GetSessionID())
			{
				return true;
			}
			try
			{
				ZNetView view = piece.m_nview;
				ZDO zdo = view && view.IsValid() && view.IsOwner() ? view.GetZDO() : null;
				ZNetPeer peer = zdo != null ? ZNet.instance.GetPeer(sender) : null;
				if (peer == null || !Ready() || !IsPortal(zdo))
				{
					return true;
				}
				return MayTakeDown(zdo, peer, hit);
			}
			catch (Exception e)
			{
				Fault(e);
				return true;
			}
		}

		// Who the data being read came from.
		[HarmonyPatch(typeof(ZDOMan), "RPC_ZDOData")]
		public static class ZDOMan_RPC_ZDOData_Patch
		{
			static void Prefix(ZDOMan __instance, ZRpc rpc)
			{
				s_receivingFrom = ZNet.instance && ZNet.instance.IsServer() && Configuration.portalLockEnabled.Value ? __instance.FindPeer(rpc)?.m_peer : null;
			}

			static void Finalizer()
			{
				s_receivingFrom = null;
			}
		}

		[HarmonyPatch(typeof(ZDO), "Deserialize")]
		public static class ZDO_Deserialize_Patch
		{
			static bool Prefix(ZDO __instance)
			{
				ZNetPeer from = s_receivingFrom;
				if (from == null || !IsPortal(__instance))
				{
					return true;
				}
				try
				{
					if (MayManage(__instance, from))
					{
						return true;
					}
					// RPC_ZDOData has already taken the sender's owner and revisions: the server takes the portal
					// back and raises the revision, so every game gets the server's copy again.
					__instance.SetOwner(ZDOMan.GetSessionID());
					__instance.IncreaseDataRevision();
					if (s_logged.Add($"data/{from.m_uid}/{__instance.m_uid}"))
					{
						ServersidePlugin.logger.LogWarning($"Portal lock: {from.m_playerName} sent data for the portal at {Where(__instance)}, which they may not manage; not taken");
					}
					return false;
				}
				catch (Exception e)
				{
					Fault(e);
					return true;
				}
			}
		}

		// Nobody who may not manage a portal is given it.
		[HarmonyPatch(typeof(ZDO), nameof(ZDO.SetOwner))]
		public static class ZDO_SetOwner_Patch
		{
			static bool Prefix(ZDO __instance, long uid)
			{
				if (uid == 0L || s_portalPrefabs == null || !Configuration.portalLockEnabled.Value || !ZNet.instance || !ZNet.instance.IsServer()
					|| uid == ZDOMan.GetSessionID() || !s_portalPrefabs.Contains(__instance.GetPrefab()))
				{
					return true;
				}
				try
				{
					ZNetPeer peer = ZNet.instance.GetPeer(uid);
					return peer == null || !Ready() || MayManage(__instance, peer);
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
