using HarmonyLib;

namespace Valheim_Serverside.Features
{
	public partial class Core
	{
		/*
			A connection's name is whatever its game wrote in "PeerInfo", of any length and with anything in it; the server
			keeps it and writes it into its log, its console and the player list. It is cleaned once, here, as soon as the
			connection is let in: one line, no control characters, at most Peers.MaxNameLength characters. A name the game
			itself lets a player type is not changed by this.
		*/
		[HarmonyPatch(typeof(ZNet), "RPC_PeerInfo")]
		public static class ZNet_RPC_PeerInfo_Names_Patch
		{
			// First, so every other reader of the name after the connection is let in has the clean one.
			[HarmonyPriority(Priority.First)]
			static void Postfix(ZNet __instance, ZRpc rpc)
			{
				ZNetPeer peer = __instance.IsServer() ? __instance.GetPeer(rpc) : null;
				if (peer != null && peer.IsReady())
				{
					peer.m_playerName = Peers.CleanName(peer.m_playerName, "");
				}
			}
		}
	}
}
