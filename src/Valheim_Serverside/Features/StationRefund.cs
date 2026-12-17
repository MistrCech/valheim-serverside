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
		round trip, so pressing the use key quickly while a station fills -- or another player filling it at the
		same moment -- sends items after it is full. With this mod the server owns nearly every station near
		players, so the window is the full round trip to the server. Reported on a live server: ten bread doughs
		into an oven, nine breads out. (Smelters and kilns do not lose anything this way: their owner adds what it
		is sent without checking, which is how a smelter ends up with 21 of 20 coal.)

		Here the server drops such an item in front of the station (a cooking station: where it puts out cooked
		food, see SpawnItem; a fermenter: its output point; a fireplace: a metre towards the player), so the
		player can pick it up again. The request only names the item, and a game that is not honest can send it
		without having used anything up, so an item is given back only:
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

		private static void Drop(Component station, long sender, GameObject prefab, bool cheated, Vector3 position, Vector3 forward, float force, string what)
		{
			GameObject go = UnityEngine.Object.Instantiate(prefab, position, Quaternion.Euler(0f, UnityEngine.Random.Range(0, 360), 0f));
			ItemDrop drop = go.GetComponent<ItemDrop>();
			if (drop)
			{
				ItemDrop.OnCreateNew(drop, cheated);
			}
			Rigidbody body = go.GetComponent<Rigidbody>();
			if (body)
			{
				body.linearVelocity = forward * force;
			}
			ServersidePlugin.logger.LogInfo($"StationRefund: {prefab.name} from {sender} found {what} {(global::Utils.GetPrefabName(station.gameObject))} at {station.transform.position} full; dropped it in front of it");
		}

		// Where the player is; the reference position of a player's connection is their character's.
		private static Vector3 UserPoint(long sender, Component station)
		{
			ZNetPeer peer = ZNet.instance.GetPeer(sender);
			return peer != null ? peer.GetRefPos() : station.transform.position + station.transform.forward;
		}

		private static Vector3 Towards(Vector3 from, Vector3 to)
		{
			Vector3 dir = to - from;
			dir.y = 0f;
			return dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.forward;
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
					if (prefab == null || __instance.m_slots == null || __instance.m_slots.Length == 0 || !MayRefund(__instance.m_nview))
					{
						return;
					}
					// Where SpawnItem puts the cooked food of the last slot.
					Vector3 position;
					Vector3 forward;
					if (__instance.m_spawnPoint != null)
					{
						position = __instance.m_spawnPoint.position;
						forward = __instance.m_spawnPoint.forward;
					}
					else
					{
						Vector3 slot = __instance.m_slots[__instance.m_slots.Length - 1].position;
						forward = Towards(slot, UserPoint(sender, __instance));
						position = slot + forward * 0.5f;
					}
					bool cheated = __args.Length > 2 && __args[2] is bool b && b;
					Drop(__instance, sender, prefab, cheated, position, forward, __instance.m_spawnForce, "the cooking station");
				}
				catch (Exception e)
				{
					Warn(e);
				}
			}

			static void Postfix(CookingStation __instance, bool __state)
			{
				try
				{
					if (__state && __instance.GetFreeSlot() == -1)
					{
						Filled(__instance.m_nview);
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
					Transform output = __instance.m_outputPoint ? __instance.m_outputPoint : __instance.transform;
					Vector3 forward = Towards(output.position, UserPoint(sender, __instance));
					bool cheated = __args.Length > 2 && __args[2] is bool b && b;
					Drop(__instance, sender, prefab, cheated, output.position + forward * 0.3f, forward, 1f, "the fermenter");
				}
				catch (Exception e)
				{
					Warn(e);
				}
			}

			static void Postfix(Fermenter __instance, bool __state)
			{
				try
				{
					if (__state && __instance.GetStatus() != Fermenter.Status.Empty)
					{
						Filled(__instance.m_nview);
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
					Vector3 forward = Towards(__instance.transform.position, UserPoint(sender, __instance));
					Vector3 position = __instance.transform.position + forward * 1f + Vector3.up * 0.5f;
					Drop(__instance, sender, __instance.m_fuelItem.gameObject, false, position, forward, 1f, "the fireplace");
				}
				catch (Exception e)
				{
					Warn(e);
				}
			}

			static void Postfix(Fireplace __instance, bool __state)
			{
				try
				{
					if (__state && Full(__instance))
					{
						Filled(__instance.m_nview);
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
