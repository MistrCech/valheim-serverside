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
		[HarmonyPatch(typeof(ZRoutedRpc), "RouteRPC")]
		public static class ZRoutedRpc_RouteRPC_Patch
		/*
			When a client requests to be the "user" (driver) of a ship this RPC method
			is sent from the current ship owner when they accept the request.
			We set the owner of the ship to the new ship driver.

			Allows players to drive ships with no roundtrip latency.

			The answer counts only as the game sends it: from the object's owner (the server, for what it runs itself; for an
			answer that came in from a game, that game), about a ship or a mount, to a player who is connected.
		*/
		{
			private static readonly int s_requestRespons = "RequestRespons".GetStableHashCode();
			private static readonly Dictionary<int, bool> s_handedOver = new Dictionary<int, bool>();

			static void Prefix(ZRoutedRpc.RoutedRPCData rpcData)
			{
				if (rpcData.m_methodHash != s_requestRespons)
				{
					return;
				}
				ZDO zdo = ZDOMan.instance.GetZDO(rpcData.m_targetZDO);
				if (zdo == null || !Granted(rpcData.m_parameters))
				{
					return;
				}
				// The server's own call, or a game's packet being passed on. A call the server makes while it handles a packet is its own.
				long from = s_invoking > 0 || !s_routing ? ZNet.GetUID() : s_routedFrom != null ? s_routedFrom.m_uid : 0L;
				if (from == 0L || zdo.GetOwner() != from || !HandedOver(zdo.GetPrefab()) || ZNet.instance.GetPeer(rpcData.m_targetPeerID) == null)
				{
					return;
				}
				ServersidePlugin.logger.LogDebug($"RequestRespons: Setting ship's owner to {rpcData.m_targetPeerID}");
				zdo.SetOwner(rpcData.m_targetPeerID);
			}

			// The answer's one parameter, read without moving the packet on (it is passed on as it is).
			private static bool Granted(ZPackage parameters)
			{
				int pos = parameters.GetPos();
				try
				{
					return parameters.ReadBool();
				}
				catch (Exception)
				{
					return false;
				}
				finally
				{
					parameters.SetPos(pos);
				}
			}

			// Ships (ShipControlls) and mounts (Sadle) are what the game hands to the player who steers them.
			private static bool HandedOver(int prefab)
			{
				if (!s_handedOver.TryGetValue(prefab, out bool yes))
				{
					GameObject go = ZNetScene.instance ? ZNetScene.instance.GetPrefab(prefab) : null;
					if (!go)
					{
						return false;
					}
					s_handedOver[prefab] = yes = go.GetComponentInChildren<ShipControlls>(true) || go.GetComponentInChildren<Sadle>(true);
				}
				return yes;
			}
		}

		// Whose packet ZRoutedRpc is passing on right now, and how deep the server is in calls of its own: RouteRPC runs for both.
		private static bool s_routing;
		private static ZNetPeer s_routedFrom;
		private static int s_invoking;

		[HarmonyPatch(typeof(ZRoutedRpc), "InvokeRoutedRPC", new Type[] { typeof(long), typeof(ZDOID), typeof(string), typeof(object[]) })]
		public static class ZRoutedRpc_InvokeRoutedRPC_Patch
		{
			static void Prefix()
			{
				s_invoking++;
			}

			static void Finalizer()
			{
				s_invoking--;
			}
		}

		[HarmonyPatch(typeof(ZRoutedRpc), "RPC_RoutedRPC")]
		public static class ZRoutedRpc_RPC_RoutedRPC_Patch
		{
			static void Prefix(ZRpc rpc)
			{
				s_routedFrom = ZNet.instance ? ZNet.instance.GetPeer(rpc) : null;
				s_routing = true;
			}

			static void Finalizer()
			{
				s_routing = false;
				s_routedFrom = null;
				s_invoking = 0;
			}
		}
	}
}
