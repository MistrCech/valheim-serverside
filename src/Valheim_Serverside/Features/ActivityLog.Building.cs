using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class ActivityLog
	{
		// ---- building and picking up ------------------------------------------------------------------------------------

		// Objects a player's game destroys (a routed "DestroyZDO"): read before the game deletes them; the package is read again by the game.
		[HarmonyPatch(typeof(ZDOMan), "RPC_DestroyZDO")]
		public static class ZDOMan_RPC_DestroyZDO_Patch
		{
			static void Prefix(long sender, ZPackage pkg)
			{
				if (sender == 0L || s_pieces == null || !Configuration.activityLogEnabled.Value || sender == ZDOMan.GetSessionID())
				{
					return;
				}
				int start = pkg.GetPos();
				try
				{
					Session s = On() ? SessionOf(ZNet.instance.GetPeer(sender)) : null;
					if (s == null)
					{
						return;
					}
					int count = pkg.ReadInt();
					for (int i = 0; i < count && i < 20000; i++)
					{
						ZDO zdo = ZDOMan.instance.GetZDO(pkg.ReadZDOID());
						if (zdo == null)
						{
							continue;
						}
						int prefab = zdo.GetPrefab();
						if (s_pieces.Contains(prefab))
						{
							bool own = s.pid != 0L && zdo.GetLong(ZDOVars.s_creator, 0L) == s.pid;
							Aggregate(s.unbuild, prefab, zdo.GetPosition(), 0, own);
						}
						else if (s_drops.Contains(prefab))
						{
							// The stack lives in the item blob of the ZDO (s_itemData), not in ZDOVars.s_stack.
							ItemDrop.ItemData itemData = new ItemDrop.ItemData();
							ItemDrop.LoadFromZDO(itemData, zdo);
							Aggregate(s.pickup, prefab, zdo.GetPosition(), Mathf.Max(1, itemData.m_stack), false);
						}
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
				finally
				{
					pkg.SetPos(start);
				}
			}
		}

		// ---- the guard log ----------------------------------------------------------------------------------------------

		// Called from GuardLog.Write with each line (without its timestamp).
		public static void Guard(string line)
		{
			if (!Configuration.activityLogEnabled.Value)
			{
				return;
			}
			try
			{
				if (Ready())
				{
					Str(Begin("guard"), "line", line);
					End();
				}
			}
			catch (Exception e)
			{
				Fault(e);
			}
		}

		// ---- leaving, saving, stopping ---------------------------------------------------------------------------------

		// A peer that disconnects: its session ends here, with its aggregates, before anything of it is gone.
		[HarmonyPatch(typeof(ZNet), "Disconnect")]
		public static class ZNet_Disconnect_Patch
		{
			static void Prefix(ZNetPeer peer)
			{
				if (!s_started || !Configuration.activityLogEnabled.Value)
				{
					return;
				}
				try
				{
					Session s = SessionOf(peer);
					if (s != null)
					{
						Leave(s);
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		[HarmonyPatch(typeof(ZNet), "SaveWorld")]
		public static class ZNet_SaveWorld_Patch
		{
			static void Postfix()
			{
				if (s_started && Configuration.activityLogEnabled.Value)
				{
					Flush();
				}
			}
		}

		private static void Stop()
		{
			if (!s_started || !Configuration.activityLogEnabled.Value)
			{
				return;
			}
			try
			{
				s_gone.Clear();
				s_gone.AddRange(s_sessions.Keys);
				foreach (ZNetPeer peer in s_gone)
				{
					Leave(s_sessions[peer]);
				}
			}
			catch (Exception e)
			{
				Fault(e);
			}
			Flush();
		}

		[HarmonyPatch(typeof(ZNet), nameof(ZNet.Shutdown))]
		public static class ZNet_Shutdown_Patch
		{
			static void Prefix()
			{
				Stop();
			}
		}

		[HarmonyPatch(typeof(ZNet), "OnDestroy")]
		public static class ZNet_OnDestroy_Patch
		{
			static void Prefix()
			{
				Stop();
			}
		}
	}
}
