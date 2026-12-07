using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class WardGuard
	{
		/*
			Writes. RPC_ZDOData reads the data a game sends for any object that exists, whoever owns it: a newer data revision is all
			it asks for. The game itself writes to what it owns, and takes over first what it does not (that is a claim, and Claims
			looks at it). So data for an object that the sender did not own before the packet, and does not own after it (the packet
			names somebody else, or nobody, as the owner), is a game writing where it knows it is not the owner -- of anything: a chest,
			a ward's list, a creature, a piece's health or place.

			The owner and the place before the packet are noted when RPC_ZDOData sets the owner, which it does right before it sets the
			place and reads the data. On: the data is not read, the owner and the place go back, and the server's copy goes out again
			(the way a refused claim does). LogOnly: a line in the guard log, at most one a minute per player and kind of object.
			What a game hands over without data (the owner alone) is not looked at here.
		*/
		private static ZNetPeer s_writesFrom;
		private static ZDO s_writeTo;
		private static long s_writeOwner;
		private static Vector3 s_writeAt;
		private static bool s_writeUndo;

		// From the prefix of ZDO.SetOwnerInternal while a game's packet is read.
		private static void WriteNoted(ZDO zdo)
		{
			s_writeTo = zdo;
			s_writeOwner = zdo.GetOwner();
			s_writeAt = zdo.GetPosition();
		}

		// From the prefix of ZDO.Deserialize: false = the data is not read.
		private static bool WriteAllowed(ZNetPeer from, ZDO zdo)
		{
			if (s_writeTo != zdo)
			{
				return true;
			}
			s_writeTo = null;
			long was = s_writeOwner;
			// prefab 0: made by this packet a moment ago
			if (was == from.m_uid || zdo.GetOwner() == from.m_uid || zdo.GetPrefab() == 0)
			{
				return true;
			}
			Mode mode = Configuration.wardGuardWrites.Value;
			string name = NameOf(zdo);
			Report(from, null, null, "writes", $"sent the data of {name} at {s_writeAt.x:0},{s_writeAt.z:0}, which {OwnerText(was)} owns", mode == Mode.On, tell: false, subject: name);
			if (mode != Mode.On)
			{
				return true;
			}
			if (zdo.GetOwner() != was)
			{
				s_writeUndo = true;
				try
				{
					zdo.SetOwnerInternal(was);
				}
				finally
				{
					s_writeUndo = false;
				}
			}
			s_claimed[zdo.m_uid] = s_writeAt;
			return false;
		}

		private static string OwnerText(long owner)
		{
			if (owner == 0L)
			{
				return "no game";
			}
			if (owner == ZDOMan.GetSessionID())
			{
				return "the server";
			}
			ZNetPeer peer = ZNet.instance.GetPeer(owner);
			return peer != null ? "the game of " + Peers.CleanName(peer.m_playerName) : "a game that has left";
		}
	}
}
