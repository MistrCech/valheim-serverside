using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	/*
		StationRefund: an item put into a station that has just filled up is lost. For cooking stations (the
		cooking station, the iron cooking station, the oven), fermenters and fireplaces (campfires, hearths,
		torches, sconces ...) the player's game checks its own copy of the station, takes the item out of the bag
		and then sends the request to the station's owner:

		- CookingStation.CookItem: GetFreeSlot, RemoveOneItem, RPC_AddItem(itemName, cheated);
		- Fermenter.AddItem: GetStatus() == Empty, RemoveOneItem, RPC_AddItem(nameHash, cheated);
		- Fireplace.Interact / UseItem: fuel below m_maxFuel, RemoveItem, RPC_AddFuel.

		The owner checks again and, when the station is full (no free slot, already fermenting, fuel at the
		maximum), does nothing: the item is neither added nor given back. The player's copy lags the owner's by a
		round trip plus the wait for the next send to that player (SendIntervalMs), so pressing the use key
		quickly while a station fills -- or another player filling it at the same moment -- sends items after it
		is full. With this mod the server owns nearly every station near players, so this is the usual case.
		Reported on a live server: ten bread doughs into an oven, nine breads out. (Smelters and kilns do not lose
		anything this way: their owner adds what it is sent without checking, which is how a smelter ends up with
		21 of 20 coal.)

		Two parts, neither of which a player should notice:

		- After every request a player makes to a station, the station is sent at once to that player and to
		  every other player whose game has it, instead of with the next round of sends. Their copy is then behind
		  by one trip, not a round trip plus up to SendIntervalMs, and the game's own check ("no room", "can't add
		  more") catches nearly every press that would have been lost, before the item leaves the bag.
		- An item that is lost anyway is given back to the player who sent it: it is made at their character's
		  feet and handed to their game straight away, so their game picks it up into the bag as it would any item
		  at their feet (they see the usual "+1" line). If they have turned auto-pickup off, or the bag is full or
		  too heavy, it waits at their feet.

		The request only names the item, and a game that is not honest can send it without having used anything
		up, so an item is given back only:
		- if the station could have taken it (a cooking station's or fermenter's input, a fireplace's fuel);
		- if the request comes from a player, not from the server itself;
		- within RefundWindowSeconds of the station filling up, and at most MaxRefundsPerFill times per filling.
		That covers the race, and an empty station is refilled with items that exist before anything more is
		given back. The game's own checks and the item ledger (which counts the item as put in, and its pickup
		as picked up) are left as they are.
	*/
	public class StationRefund : IFeature
	{
		public bool FeatureEnabled()
		{
			return Configuration.fixStationRefund.Value;
		}

		public const float RefundWindowSeconds = 5f;
		public const int MaxRefundsPerFill = 5;

		private class Fill
		{
			public float time;
			public int refunds;
		}

		// When each station (by its ZDO) last filled up, and how much has been given back since.
		private static readonly Dictionary<ZDOID, Fill> s_filled = new Dictionary<ZDOID, Fill>();

		private static bool Active(ZNetView nview, long sender)
		{
			return Configuration.fixStationRefund.Value && ZNet.instance && ZNet.instance.IsServer()
				&& nview && nview.IsValid() && nview.IsOwner() && sender != 0L && sender != ZDOMan.GetSessionID();
		}

		private static void Filled(ZNetView nview)
		{
			float now = Time.time;
			if (s_filled.Count > 512)
			{
				List<ZDOID> old = new List<ZDOID>();
				foreach (KeyValuePair<ZDOID, Fill> e in s_filled)
				{
					if (now - e.Value.time > RefundWindowSeconds)
					{
						old.Add(e.Key);
					}
				}
				foreach (ZDOID id in old)
				{
					s_filled.Remove(id);
				}
			}
			s_filled[nview.GetZDO().m_uid] = new Fill { time = now };
		}

		// True when an item for this full station may be given back; counts it.
		private static bool MayRefund(ZNetView nview)
		{
			if (!s_filled.TryGetValue(nview.GetZDO().m_uid, out Fill fill) || Time.time - fill.time > RefundWindowSeconds
				|| fill.refunds >= MaxRefundsPerFill)
			{
				return false;
			}
			fill.refunds++;
			return true;
		}

		/*
			Sends the object now, instead of with the next round, to the player who sent the request and to every
			other player near it whose game already has it. SendZDOs sends that player everything that is due, this
			object first; what it sends is not sent again by the next round, so this adds sends, not data. A game
			that floods the server with requests gets at most one such send per MinSendGapSeconds; within the gap
			the object is still sent first, with the next round.
		*/
		public const float MinSendGapSeconds = 0.03f;

		// When each player (by connection) was last sent to from here.
		private static readonly Dictionary<long, float> s_lastSend = new Dictionary<long, float>();

		private static void SendNow(ZDOID id, long sender)
		{
			ZDOMan zdoman = ZDOMan.instance;
			ZDO zdo = zdoman != null && !id.IsNone() ? zdoman.GetZDO(id) : null;
			if (zdo == null)
			{
				return;
			}
			float now = Time.time;
			if (s_lastSend.Count > 256)
			{
				s_lastSend.Clear();
			}
			foreach (ZDOMan.ZDOPeer peer in zdoman.m_peers)
			{
				long uid = peer.m_peer.m_uid;
				if (uid != sender && !(peer.m_zdos.ContainsKey(id) && ZNetScene.InActiveArea(zdo.GetPosition(), ZoneSystem.GetZone(peer.m_peer.GetRefPos()))))
				{
					continue;
				}
				peer.ForceSendZDO(id);
				if (!s_lastSend.TryGetValue(uid, out float last) || now - last >= MinSendGapSeconds || now < last)
				{
					s_lastSend[uid] = now;
					zdoman.SendZDOs(peer, flush: false);
				}
			}
		}

		private static void GiveBack(Component station, long sender, GameObject prefab, bool cheated, string what)
		{
			ZNetPeer peer = ZNet.instance.GetPeer(sender);
			ZDO character = Peers.Character(peer);
			Vector3 position = character != null ? character.GetPosition()
				: peer != null ? peer.GetRefPos()
				: station.transform.position;
			position += Vector3.up;   // where the game looks for items to pick up (Player.AutoPickup)
			GameObject go = UnityEngine.Object.Instantiate(prefab, position, Quaternion.Euler(0f, UnityEngine.Random.Range(0, 360), 0f));
			ItemDrop drop = go.GetComponent<ItemDrop>();
			if (drop)
			{
				ItemDrop.OnCreateNew(drop, cheated);
				drop.Save();   // while the server still owns it; Start would save only as its owner
			}
			ZNetView nview = go.GetComponent<ZNetView>();
			bool handed = false;
			if (peer != null && nview && nview.IsValid())
			{
				// The player's game picks up only what it owns; owning it from the start saves asking for it.
				nview.GetZDO().SetOwner(sender);
				SendNow(nview.GetZDO().m_uid, sender);
				handed = true;
			}
			ServersidePlugin.logger.LogInfo($"StationRefund: {prefab.name} from {sender} found {what} {(global::Utils.GetPrefabName(station.gameObject))} at {station.transform.position} full; gave it back at {position}{(handed ? "" : " (not handed over)")}");
		}

		private static void Warn(Exception e)
		{
			ServersidePlugin.logger.LogWarning($"StationRefund: {e}");
		}

		[HarmonyPatch(typeof(CookingStation), "RPC_AddItem")]
		public static class CookingStation_RPC_AddItem_Patch
		{
			[HarmonyPriority(Priority.First)]
			static void Prefix(CookingStation __instance, long sender, string itemName, object[] __args, out bool __state)
			{
				__state = false;
				try
				{
					if (!Active(__instance.m_nview, sender) || string.IsNullOrEmpty(itemName) || !__instance.IsItemAllowed(itemName))
					{
						return;
					}
					if (__instance.GetFreeSlot() != -1)
					{
						__state = true;   // may fill up now
						return;
					}
					GameObject prefab = ObjectDB.instance ? ObjectDB.instance.GetItemPrefab(itemName) : null;
					if (prefab == null || !MayRefund(__instance.m_nview))
					{
						return;
					}
					bool cheated = __args.Length > 2 && __args[2] is bool b && b;
					GiveBack(__instance, sender, prefab, cheated, "the cooking station");
				}
				catch (Exception e)
				{
					Warn(e);
				}
			}

			static void Postfix(CookingStation __instance, long sender, bool __state)
			{
				try
				{
					if (__state && __instance.GetFreeSlot() == -1)
					{
						Filled(__instance.m_nview);
					}
					if (Active(__instance.m_nview, sender))
					{
						SendNow(__instance.m_nview.GetZDO().m_uid, sender);
					}
				}
				catch (Exception e)
				{
					Warn(e);
				}
			}
		}

		[HarmonyPatch(typeof(Fermenter), "RPC_AddItem")]
		public static class Fermenter_RPC_AddItem_Patch
		{
			[HarmonyPriority(Priority.First)]
			static void Prefix(Fermenter __instance, long sender, int nameHash, object[] __args, out bool __state)
			{
				__state = false;
				try
				{
					if (!Active(__instance.m_nview, sender) || !__instance.IsItemAllowed(nameHash))
					{
						return;
					}
					if (__instance.GetStatus() == Fermenter.Status.Empty)
					{
						__state = true;
						return;
					}
					GameObject prefab = ObjectDB.instance ? ObjectDB.instance.GetItemPrefab(nameHash) : null;
					if (prefab == null || !MayRefund(__instance.m_nview))
					{
						return;
					}
					bool cheated = __args.Length > 2 && __args[2] is bool b && b;
					GiveBack(__instance, sender, prefab, cheated, "the fermenter");
				}
				catch (Exception e)
				{
					Warn(e);
				}
			}

			static void Postfix(Fermenter __instance, long sender, bool __state)
			{
				try
				{
					if (__state && __instance.GetStatus() != Fermenter.Status.Empty)
					{
						Filled(__instance.m_nview);
					}
					if (Active(__instance.m_nview, sender))
					{
						SendNow(__instance.m_nview.GetZDO().m_uid, sender);
					}
				}
				catch (Exception e)
				{
					Warn(e);
				}
			}
		}

		[HarmonyPatch(typeof(Fireplace), "RPC_AddFuel")]
		public static class Fireplace_RPC_AddFuel_Patch
		{
			private static bool Full(Fireplace fire)
			{
				return (float)Mathf.CeilToInt(fire.m_nview.GetZDO().GetFloat(ZDOVars.s_fuel)) >= fire.m_maxFuel;
			}

			[HarmonyPriority(Priority.First)]
			static void Prefix(Fireplace __instance, long sender, out bool __state)
			{
				__state = false;
				try
				{
					if (!Active(__instance.m_nview, sender) || !__instance.m_canRefill || __instance.m_infiniteFuel || !__instance.m_fuelItem)
					{
						return;
					}
					if (!Full(__instance))
					{
						__state = true;
						return;
					}
					if (!MayRefund(__instance.m_nview))
					{
						return;
					}
					GiveBack(__instance, sender, __instance.m_fuelItem.gameObject, false, "the fireplace");
				}
				catch (Exception e)
				{
					Warn(e);
				}
			}

			static void Postfix(Fireplace __instance, long sender, bool __state)
			{
				try
				{
					if (__state && Full(__instance))
					{
						Filled(__instance.m_nview);
					}
					if (Active(__instance.m_nview, sender))
					{
						SendNow(__instance.m_nview.GetZDO().m_uid, sender);
					}
				}
				catch (Exception e)
				{
					Warn(e);
				}
			}
		}
	}
}
