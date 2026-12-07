using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class ItemLedger
	{
		// ---- Patches ----------------------------------------------------------------------------------------------

		// Who sent the object data being applied: changes count for that player only.
		[HarmonyPatch(typeof(ZDOMan), "RPC_ZDOData")]
		public static class ZDOMan_RPC_ZDOData_Patch
		{
			static void Prefix(ZDOMan __instance, ZRpc rpc)
			{
				s_sender = 0L;
				if (s_ready)
				{
					ZDOMan.ZDOPeer peer = __instance.FindPeer(rpc);
					s_sender = peer?.m_peer?.m_uid ?? 0L;
				}
			}

			static void Finalizer()
			{
				s_sender = 0L;
			}
		}

		[HarmonyPatch(typeof(ZDO), "Deserialize")]
		public static class ZDO_Deserialize_Patch
		{
			static void Prefix(ZDO __instance, out object __state)
			{
				__state = null;
				try
				{
					__state = BeforeDeserialize(__instance);
				}
				catch (Exception e)
				{
					Warn(e);
				}
			}

			static void Postfix(ZDO __instance, object __state)
			{
				AfterDeserialize(__instance, __state);
			}
		}

		[HarmonyPatch(typeof(ZDOMan), "RPC_DestroyZDO")]
		public static class ZDOMan_RPC_DestroyZDO_Patch
		{
			// Read the objects before the game deletes them; the package is read again by the game.
			static void Prefix(long sender, ZPackage pkg)
			{
				if (!s_ready || Configuration.itemLedgerMode.Value == Mode.Off || sender == 0L || sender == ZDOMan.GetSessionID())
				{
					return;
				}
				Guard(() =>
				{
					ZPackage copy = new ZPackage(pkg.GetArray());
					copy.SetPos(pkg.GetPos());
					int count = copy.ReadInt();
					for (int i = 0; i < count; i++)
					{
						Destroyed(sender, ZDOMan.instance.GetZDO(copy.ReadZDOID()));
					}
				});
			}
		}

		// Accepted ore and fuel are taken back out again rather than refused, so nothing hands them back.
		[HarmonyPatch(typeof(Smelter), "RPC_AddOre")]
		public static class Smelter_RPC_AddOre_Patch
		{
			static void Prefix(Smelter __instance, out int __state)
			{
				__state = -1;
				try
				{
					__state = s_ready && __instance.m_nview && __instance.m_nview.IsOwner() ? __instance.GetQueueSize() : -1;
				}
				catch (Exception e)
				{
					Warn(e);
				}
			}

			static void Postfix(Smelter __instance, long sender, string name, int __state)
			{
				Guard(() =>
				{
					if (__state < 0 || __instance.GetQueueSize() != __state + 1)
					{
						return;
					}
					bool undo = false;
					Fed(sender, name, "put into a " + global::Utils.GetPrefabName(__instance.gameObject), ref undo);
					if (undo)
					{
						__instance.m_nview.GetZDO().Set(ZDOVars.s_queued, __state);
					}
				});
			}
		}

		[HarmonyPatch(typeof(Smelter), "RPC_AddFuel")]
		public static class Smelter_RPC_AddFuel_Patch
		{
			static void Prefix(Smelter __instance, out float __state)
			{
				__state = -1f;
				try
				{
					__state = s_ready && __instance.m_nview && __instance.m_nview.IsOwner() && __instance.m_fuelItem ? __instance.GetFuel() : -1f;
				}
				catch (Exception e)
				{
					Warn(e);
				}
			}

			static void Postfix(Smelter __instance, long sender, float __state)
			{
				Guard(() =>
				{
					if (__state < 0f || __instance.GetFuel() <= __state)
					{
						return;
					}
					bool undo = false;
					Fed(sender, __instance.m_fuelItem.gameObject.name, "fueled a " + global::Utils.GetPrefabName(__instance.gameObject) + " with", ref undo);
					if (undo)
					{
						__instance.SetFuel(__state);
					}
				});
			}
		}

		// The client has already taken the item out of the bag; these are only counted.
		[HarmonyPatch(typeof(CookingStation), "RPC_AddItem")]
		public static class CookingStation_RPC_AddItem_Patch
		{
			static void Postfix(CookingStation __instance, long sender, string itemName)
			{
				Guard(() =>
				{
					if (__instance.m_nview && __instance.m_nview.IsOwner())
					{
						bool ignored = false;
						Fed(sender, itemName, "put on a cooking station", ref ignored);
					}
				});
			}
		}

		[HarmonyPatch(typeof(Fermenter), "RPC_AddItem")]
		public static class Fermenter_RPC_AddItem_Patch
		{
			static void Postfix(Fermenter __instance, long sender, int nameHash)
			{
				Guard(() =>
				{
					if (__instance.m_nview && __instance.m_nview.IsOwner() && s_tracked.TryGetValue(nameHash, out string item))
					{
						bool ignored = false;
						Fed(sender, item, "put into a fermenter", ref ignored);
					}
				});
			}
		}

		// Summoning a boss with items from another world: with Mode = On the altar refuses.
		[HarmonyPatch(typeof(OfferingBowl), "RPC_SpawnBoss")]
		public static class OfferingBowl_RPC_SpawnBoss_Patch
		{
			static bool Prefix(OfferingBowl __instance, long senderId, bool removeItemsFromInventory, out bool __state)
			{
				__state = false;
				try
				{
					return Allows(__instance, senderId, removeItemsFromInventory, ref __state);
				}
				catch (Exception e)
				{
					Warn(e);
					__state = false;
					return true;
				}
			}

			private static bool Allows(OfferingBowl __instance, long senderId, bool removeItemsFromInventory, ref bool __state)
			{
				if (!s_ready || Configuration.itemLedgerMode.Value == Mode.Off || !removeItemsFromInventory || !__instance.m_bossItem
					|| !__instance.m_nview || !__instance.m_nview.IsOwner() || __instance.IsBossSpawnQueued())
				{
					return true;
				}
				string item = __instance.m_bossItem.gameObject.name;
				if (!s_tracked.ContainsKey(item.GetStableHashCode()))
				{
					return true;
				}
				Account account = AccountOf(senderId);
				if (account == null)
				{
					return true;
				}
				__state = true;
				if (!Enforcing || !account.exact)
				{
					return true;
				}
				int missing = Missing(account, item, __instance.m_bossItems, 1);
				if (missing <= 0)
				{
					return true;
				}
				__state = false;
				GuardLog.Write($"{account.name} ({account.id}) offered {__instance.m_bossItems} {item} at a boss altar; {missing} never got on this server: the altar refuses");
				ServersidePlugin.logger.LogWarning($"Item ledger: {account.name} tried to summon a boss with {missing} {item} from another world");
				PlayerMessages.Show(senderId, MessageHud.MessageType.Center,
					string.Format(Configuration.itemLedgerAltarMessage.Value, missing, LocalizedName(item)));
				return false;
			}

			static void Postfix(OfferingBowl __instance, long senderId, bool __state)
			{
				if (!__state)
				{
					return;
				}
				Guard(() =>
				{
					if (!__instance.IsBossSpawnQueued())
					{
						return;
					}
					Account account = AccountOf(senderId);
					string item = __instance.m_bossItem.gameObject.name;
					Report(account, senderId, Out(account, item, __instance.m_bossItems, 1, "summoned a boss"), item, 1, "summoned a boss with", canTakeAway: false);
				});
			}
		}

		[HarmonyPatch(typeof(ZNet), "Disconnect")]
		public static class ZNet_Disconnect_Patch
		{
			static void Prefix()
			{
				if (s_ready && s_dirty)
				{
					Save();
				}
			}
		}

		// The accounts are saved with the world, so after a crash both come back from the same moment.
		[HarmonyPatch(typeof(ZNet), "SaveWorld")]
		public static class ZNet_SaveWorld_Patch
		{
			static void Postfix()
			{
				if (s_ready && Configuration.itemLedgerMode.Value != Mode.Off)
				{
					Save();
				}
			}
		}
	}
}
