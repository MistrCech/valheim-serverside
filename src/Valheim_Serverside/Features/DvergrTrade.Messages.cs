using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class DvergrTrade
	{
		// ---- Messages -------------------------------------------------------------------------------------------------

		// The players within StandRange of a place are told, in the middle of the screen; `except` is told in another way.
		private static void Announce(Vector3 at, string text, long except)
		{
			if (string.IsNullOrEmpty(text))
			{
				return;
			}
			float range = Configuration.dvergrTradeStandRange.Value;
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (peer.IsReady() && peer.m_uid != except && FlatSqr(peer.GetRefPos(), at) <= range * range)
				{
					PlayerMessages.Show(peer.m_uid, MessageHud.MessageType.Center, text);
				}
			}
		}

		private static void OnOpened(ZDO chest, long uid)
		{
			ChestState state = StateOf(chest.m_uid);
			state.lastUser = uid;
			state.ownerSince = 0f;
			state.openUntil = Time.time + OpenGraceSeconds;
			ZDO ward = null;
			foreach (Stand stand in s_stands.Values)
			{
				if (stand.chest == chest.m_uid)
				{
					ward = ZDOMan.instance.GetZDO(stand.ward);
					break;
				}
			}
			StringBuilder offers = new StringBuilder();
			foreach (Offer offer in (ward != null ? PricesOf(ward) : s_prices).offers)
			{
				offers.Append(offers.Length > 0 ? "\n" : "").Append(DescribeToken(offer));
			}
			string text = Format(Configuration.dvergrTradeMessageOpen.Value, "{offers}", offers.ToString(), "{ward}", WardState(ward));
			if (!string.IsNullOrEmpty(text))
			{
				PlayerMessages.Show(uid, MessageHud.MessageType.TopLeft, text);
			}
		}

		// ---- Helpers --------------------------------------------------------------------------------------------------

		// Every object of the sectors that a circle touches; the caller measures the distance.
		private static void Nearby(Vector3 centre, float radius, List<ZDO> into)
		{
			into.Clear();
			Vector2s low = ZoneSystem.GetZone(new Vector3(centre.x - radius, 0f, centre.z - radius));
			Vector2s high = ZoneSystem.GetZone(new Vector3(centre.x + radius, 0f, centre.z + radius));
			SimulationDistance none = new SimulationDistance(0, 0);
			for (int x = low.x; x <= high.x; x++)
			{
				for (int y = low.y; y <= high.y; y++)
				{
					ZDOMan.instance.FindSectorObjects(new Vector2s(x, y), none, into);
				}
			}
		}

		private static float FlatSqr(Vector3 a, Vector3 b)
		{
			float dx = a.x - b.x;
			float dz = a.z - b.z;
			return dx * dx + dz * dz;
		}

		private static string Where(Vector3 at)
		{
			return $"{at.x:0},{at.z:0}";
		}

		private static string Offset(Vector3 d)
		{
			return $"{d.x:0.0},{d.y:0.0},{d.z:0.0}";
		}

		// The location a camp belongs to, by the nearest one the world has (for the log); kept with the stand.
		private static string LocationOf(Vector3 at, Stand stand)
		{
			if (stand != null && stand.location != null)
			{
				return stand.location;
			}
			string name = "?";
			float best = 100f * 100f;
			if (ZoneSystem.instance != null)
			{
				foreach (ZoneSystem.LocationInstance location in ZoneSystem.instance.GetLocationList())
				{
					float d = FlatSqr(location.m_position, at);
					if (location.m_location != null && d < best)
					{
						best = d;
						name = location.m_location.m_prefabName;
					}
				}
			}
			if (stand != null)
			{
				stand.location = name;
			}
			return name;
		}

		private static void WarnOnce(string key, string message)
		{
			if (s_logged.Add(key))
			{
				ServersidePlugin.logger.LogWarning(message);
			}
		}

		private static void Fault(Exception e)
		{
			if (Time.realtimeSinceStartup - s_errorsSince > 900f)
			{
				s_errorsSince = Time.realtimeSinceStartup;
				s_errors = 0;
			}
			if (s_errors++ < 20)
			{
				ServersidePlugin.logger.LogWarning($"DvergrTrade: {e}");
			}
		}

		// ---- Patches --------------------------------------------------------------------------------------------------

		// The chest was opened by a player (the server gave it to his game): he is told the prices and the state of the ward.
		[HarmonyPatch(typeof(Container), "RPC_RequestOpen")]
		public static class Container_RPC_RequestOpen_Patch
		{
			// Just after the server has written a trade chest, an open is answered "in use" (see the top of the file).
			static bool Prefix(Container __instance, long uid)
			{
				if (!Configuration.dvergrTradeEnabled.Value || !s_ready || !ZNet.instance || !ZNet.instance.IsServer())
				{
					return true;
				}
				try
				{
					ZNetView view = __instance.GetComponent<ZNetView>();
					ZDO zdo = view && view.IsValid() ? view.GetZDO() : null;
					if (zdo != null && view.IsOwner() && zdo.GetInt(s_keyTrade, 0) == 1 && s_chests.TryGetValue(zdo.m_uid, out ChestState state) && Time.time < state.lockedUntil)
					{
						view.InvokeRPC(uid, "RPC_OpenResponse", false);
						return false;
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
				return true;
			}

			static void Postfix(Container __instance, long uid)
			{
				if (!Configuration.dvergrTradeEnabled.Value || !s_ready || !ZNet.instance || !ZNet.instance.IsServer())
				{
					return;
				}
				try
				{
					ZNetView view = __instance.GetComponent<ZNetView>();
					ZDO zdo = view ? view.GetZDO() : null;
					if (zdo != null && zdo.GetInt(s_keyTrade, 0) == 1 && zdo.GetOwner() == uid)
					{
						OnOpened(zdo, uid);
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		// The game switches a dvergr ward on whenever its area is made (enabledByDefault, on the owner): one that the key says is off is switched straight off again.
		[HarmonyPatch(typeof(PrivateArea), "Awake")]
		public static class PrivateArea_Awake_Patch
		{
			static void Postfix(PrivateArea __instance)
			{
				if (!ZNet.instance || !ZNet.instance.IsServer())
				{
					return;
				}
				try
				{
					ZNetView view = __instance.GetComponent<ZNetView>();
					ZDO zdo = view && view.IsValid() ? view.GetZDO() : null;
					if (zdo == null || zdo.GetLong(s_keyOff, 0L) == 0L)
					{
						return;
					}
					s_off[zdo.m_uid] = zdo.GetPosition();
					if (view.IsOwner() && zdo.GetLong(s_keyOff, 0L) > ZNet.instance.GetTime().Ticks)
					{
						zdo.Set(ZDOVars.s_enabled, false);
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		// A dvergr ward that is switched off takes no damage: off, it passes no damage on to the camp's anger, so it could be
		// broken without a fight, and the camp would lose its stand.
		[HarmonyPatch(typeof(WearNTear), "RPC_Damage")]
		public static class WearNTear_RPC_Damage_Patch
		{
			static bool Prefix(WearNTear __instance)
			{
				if (s_off.Count == 0 || !ZNet.instance || !ZNet.instance.IsServer())
				{
					return true;
				}
				try
				{
					ZNetView view = __instance.GetComponent<ZNetView>();
					ZDO zdo = view && view.IsValid() ? view.GetZDO() : null;
					return zdo == null || !s_off.ContainsKey(zdo.m_uid) || zdo.GetLong(s_keyOff, 0L) <= ZNet.instance.GetTime().Ticks;
				}
				catch (Exception e)
				{
					Fault(e);
					return true;
				}
			}
		}

		// While the ward is off, taking what lies in the camp (a lantern, a stein) does not anger the dvergr; hitting one still does.
		[HarmonyPatch(typeof(BaseAI), "RPC_SetAggravated")]
		public static class BaseAI_RPC_SetAggravated_Patch
		{
			static bool Prefix(BaseAI __instance, bool aggro, int reason)
			{
				if (!aggro || reason != (int)BaseAI.AggravatedReason.Theif || s_off.Count == 0 || !ZNet.instance || !ZNet.instance.IsServer())
				{
					return true;
				}
				try
				{
					Vector3 at = __instance.transform.position;
					foreach (Vector3 ward in s_off.Values)
					{
						if (FlatSqr(at, ward) <= s_campRadius * s_campRadius)
						{
							return false;
						}
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
				return true;
			}
		}
	}
}
