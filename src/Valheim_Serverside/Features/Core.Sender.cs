using HarmonyLib;
using PluginConfiguration;
using System;

namespace Valheim_Serverside.Features
{
	public partial class Core
	{
		/*
			A routed RPC says in its header which game sent it, and the game that receives it believes that. The game writes its
			own id there and nothing else; a header that names another sender than the connection it came in on is a game passing
			for another. The ward guard has a rule for it (Spoofing: Off, LogOnly or On) and decides when it is enabled. Without the
			ward guard such an RPC is dropped here, because other features (the portal lock, the item ledger) go by that sender.
		*/
		private static readonly FaultLog s_senderFaults = new FaultLog("Core");

		[HarmonyPatch(typeof(ZRoutedRpc), "RPC_RoutedRPC")]
		public static class ZRoutedRpc_RPC_RoutedRPC_Sender_Patch
		{
			[HarmonyPriority(Priority.First)]
			static bool Prefix(ZRpc rpc, ZPackage pkg)
			{
				if (Configuration.wardGuardEnabled.Value || !ZNet.instance || !ZNet.instance.IsServer())
				{
					return true;
				}
				int start = pkg.GetPos();
				try
				{
					ZNetPeer peer = ZNet.instance.GetPeer(rpc);
					if (peer == null || peer.m_uid == 0L)
					{
						return true;
					}
					pkg.ReadLong();
					long sender = pkg.ReadLong();
					if (sender == peer.m_uid)
					{
						return true;
					}
					s_senderFaults.Warn($"{Peers.CleanName(peer.m_playerName)} sent an RPC as {sender} on the connection of {peer.m_uid}; dropped");
					return false;
				}
				catch (Exception e)
				{
					s_senderFaults.Warn(e);
					return true;
				}
				finally
				{
					pkg.SetPos(start);
				}
			}
		}
	}
}
