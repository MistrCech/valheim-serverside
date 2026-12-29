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
		// ---- What the items in a ZDO are -------------------------------------------------------------------

		// An item drop's own data (ItemDrop.SaveToZDO): stack, quality, picked up. Falls back to the prefab.
		private static Held ReadDrop(ZDO zdo, string item, int dataKey = 0)
		{
			Held stack = new Held { item = item, quality = 1, count = 1, pickedUp = false };
			byte[] data = zdo.GetByteArray(dataKey != 0 ? dataKey : ZDOVars.s_itemData);
			if (data != null && data.Length > 2)
			{
				ZPackage package = new ZPackage(data);
				Version.Item version = (Version.Item)package.ReadByte();
				ItemDrop.ItemData itemData = new ItemDrop.ItemData();
				ItemDrop.ItemData.Load(package, itemData, version);
				stack.count = Mathf.Max(1, itemData.m_stack);
				stack.quality = Mathf.Max(1, itemData.m_quality);
				stack.pickedUp = itemData.m_pickedUp;
			}
			return stack;
		}

		// Tracked items in a saved inventory (Inventory.Save).
		/*
			Read the way Inventory.Load reads it, without its cost: Inventory.AddItem creates every item's
			prefab to fill it in. The 1.0 format is read item by item (ItemDrop.ItemData.Load), an older
			one through a temporary inventory, which keeps plain item data.
		*/
		private static List<Held> Contents(byte[] data)
		{
			List<Held> items = new List<Held>();
			if (data == null || data.Length == 0)
			{
				return items;
			}
			ZPackage package = new ZPackage(data);
			Version.Item version = (Version.Item)package.ReadInt();
			if (version >= Version.Item.Smaller)
			{
				int count = package.ReadUShort();
				for (int i = 0; i < count; i++)
				{
					(int hash, ItemDrop.ItemData item) = ItemDrop.ItemData.Load(package, version);
					if (s_tracked.TryGetValue(hash, out string name))
					{
						items.Add(new Held { item = name, quality = Mathf.Max(1, item.m_quality), count = item.m_stack, pickedUp = item.m_pickedUp });
					}
				}
				return items;
			}
			Inventory old = new Inventory(true);
			old.Load(new ZPackage(data));
			foreach (ItemDrop.ItemData item in old.GetAllItems())
			{
				string name = item.m_dropPrefab ? item.m_dropPrefab.name : null;
				if (name != null && s_tracked.ContainsKey(name.GetStableHashCode()))
				{
					items.Add(new Held { item = name, quality = Mathf.Max(1, item.m_quality), count = item.m_stack, pickedUp = item.m_pickedUp });
				}
			}
			return items;
		}

		// A ship or cart sends its unchanged cargo with every move: compared without LINQ.
		private static bool Same(byte[] a, byte[] b)
		{
			if (ReferenceEquals(a, b))
			{
				return true;
			}
			if (a.Length != b.Length)
			{
				return false;
			}
			for (int i = 0; i < a.Length; i++)
			{
				if (a[i] != b[i])
				{
					return false;
				}
			}
			return true;
		}

		private static Dictionary<(string, int), int> Totals(IEnumerable<Held> stacks)
		{
			Dictionary<(string, int), int> totals = new Dictionary<(string, int), int>();
			foreach (Held s in stacks)
			{
				totals[(s.item, s.quality)] = (totals.TryGetValue((s.item, s.quality), out int n) ? n : 0) + s.count;
			}
			return totals;
		}

		private static int[] ReadSlots(ZDO zdo, int slots)
		{
			int[] items = new int[slots];
			for (int i = 0; i < slots; i++)
			{
				items[i] = zdo.GetInt(SlotItem[i], 0);
			}
			return items;
		}

		// ---- Incoming object data from a player --------------------------------------------------------------

		public static object BeforeDeserialize(ZDO zdo)
		{
			if (!s_ready || Configuration.itemLedgerMode.Value == Mode.Off || s_sender == 0L || s_sender == ZDOMan.GetSessionID()
				|| ZDOMan.instance.m_deadZDOs.ContainsKey(zdo.m_uid))
			{
				return null;
			}
			int prefab = zdo.GetPrefab();
			if (prefab == 0)
			{
				return NewObject;
			}
			if (s_containers.ContainsKey(prefab))
			{
				return new Snapshot { kind = HolderKind.Container, items = zdo.GetByteArray(ZDOVars.s_items) ?? new byte[0] };
			}
			if (s_itemStands.Contains(prefab))
			{
				return new Snapshot { kind = HolderKind.ItemStand, slots = new[] { zdo.GetInt(ZDOVars.s_item, 0) } };
			}
			if (s_armorStands.TryGetValue(prefab, out int slots))
			{
				return new Snapshot { kind = HolderKind.ArmorStand, slots = ReadSlots(zdo, slots) };
			}
			if (s_tracked.TryGetValue(prefab, out string tracked))
			{
				return new Snapshot { kind = HolderKind.Drop, count = ReadDrop(zdo, tracked).count };
			}
			return null;
		}

		public static void AfterDeserialize(ZDO zdo, object state)
		{
			if (state == null)
			{
				return;
			}
			Guard(() =>
			{
				// Only what the sending player owns: its own new objects and the holders it has open.
				long owner = zdo.GetOwner();
				if (owner != s_sender)
				{
					return;
				}
				int prefab = zdo.GetPrefab();
				if (state == NewObject)
				{
					NewFromPlayer(zdo, prefab, owner);
					return;
				}
				Snapshot before = (Snapshot)state;
				switch (before.kind)
				{
					case HolderKind.Container:
						ContainerChanged(zdo, prefab, owner, before.items);
						break;
					case HolderKind.ItemStand:
						StandChanged(zdo, owner, HolderKind.ItemStand, 0, before.slots[0], zdo.GetInt(ZDOVars.s_item, 0), ZDOVars.s_itemData);
						break;
					case HolderKind.Drop:
						DropChanged(zdo, prefab, owner, before.count);
						break;
					case HolderKind.ArmorStand:
						int[] now = ReadSlots(zdo, before.slots.Length);
						for (int i = 0; i < now.Length; i++)
						{
							StandChanged(zdo, owner, HolderKind.ArmorStand, i, before.slots[i], now[i], SlotData[i]);
						}
						break;
				}
			});
		}

		/*
			Part of a stack picked up. When the bag has room for only some of a pile, the game merges that part into
			the bag and writes the rest back to the item on the ground (ItemDrop.Pickup saves after Humanoid.Pickup):
			a smaller stack from the player who owns it, and no DestroyZDO. A player with a full bag mining ore does
			this all the time; the part that went into the bag is counted in, if the player stands where a pickup can
			be made. The whole of a stack is a DestroyZDO, counted in Destroyed.
		*/
		private const float PickupReach = 10f;

		private static void DropChanged(ZDO zdo, int prefab, long owner, int before)
		{
			if (!s_tracked.TryGetValue(prefab, out string item))
			{
				return;
			}
			Held now = ReadDrop(zdo, item);
			if (now.count >= before)
			{
				return;
			}
			ZNetPeer peer = ZNet.instance.GetPeer(owner);
			ZDO character = Peers.Character(peer);
			Vector3 player = character != null ? character.GetPosition() : peer != null ? peer.m_refPos : zdo.GetPosition();
			if (Vector3.Distance(player, zdo.GetPosition()) > PickupReach)
			{
				NotCounted(AccountOf(owner), item, before - now.count, $"taken off a stack {Vector3.Distance(player, zdo.GetPosition()):F0} m away");
				return;
			}
			In(AccountOf(owner), item, before - now.count, now.quality, "picked up (part of a stack)");
		}

		private static void NewFromPlayer(ZDO zdo, int prefab, long owner)
		{
			if (s_tracked.TryGetValue(prefab, out string item))
			{
				Held stack = ReadDrop(zdo, item);
				// Only an item that has been in a bag: what falls out of a piece, creature or rock is new.
				if (stack.pickedUp)
				{
					s_pendingDrops[zdo.m_uid] = new PendingDrop { uid = zdo.m_uid, peer = owner, item = item, stack = stack.count, quality = stack.quality, since = Time.time };
				}
			}
			else if (prefab == s_tombstone)
			{
				Died(zdo, owner);
			}
			else if (s_pieceCosts.TryGetValue(prefab, out List<KeyValuePair<string, int>> cost) && !ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoBuildCost))
			{
				Account account = AccountOf(owner);
				if (account == null || zdo.GetLong(ZDOVars.s_creator, 0L) != account.id)
				{
					return;
				}
				foreach (KeyValuePair<string, int> c in cost)
				{
					Report(account, owner, Out(account, c.Key, c.Value, 1, "built"), c.Key, 1, "built with", canTakeAway: false);
				}
			}
		}

		private static int ProcessDrop(PendingDrop drop, ZDO zdo, bool beingPickedUp)
		{
			s_pendingDrops.Remove(drop.uid);
			int fromWorld = TakeExpected(drop.peer, drop.item, drop.stack);
			int fromBag = drop.stack - fromWorld;
			Account account = fromBag > 0 ? AccountOf(drop.peer) : null;
			if (account == null)
			{
				return 0;
			}
			int missing = Out(account, drop.item, fromBag, drop.quality, "dropped");
			// Picked up again before it was looked at, it is back in a bag: nothing to cut, it is only not counted in.
			if (Report(account, drop.peer, missing, drop.item, drop.quality, "dropped", canTakeAway: !beingPickedUp && zdo != null))
			{
				CutDrop(zdo, missing);
			}
			return missing;
		}

		private static void CutDrop(ZDO zdo, int amount)
		{
			zdo.SetOwner(ZDOMan.GetSessionID());
			GameObject instance = ZNetScene.instance.FindInstance(zdo.m_uid);
			ItemDrop drop = instance ? instance.GetComponent<ItemDrop>() : null;
			int stack = drop ? drop.m_itemData.m_stack : ReadDrop(zdo, "").count;
			if (amount >= stack)
			{
				if (instance)
				{
					ZNetScene.instance.Destroy(instance);
				}
				else
				{
					ZDOMan.instance.DestroyZDO(zdo);
				}
				return;
			}
			if (drop)
			{
				drop.m_itemData.m_stack = stack - amount;
				ItemDrop.SaveToZDO(drop.m_itemData, zdo);
				return;
			}
			ItemDrop.ItemData itemData = new ItemDrop.ItemData();
			ItemDrop.LoadFromZDO(itemData, zdo);
			itemData.m_dropPrefab = ZNetScene.instance.GetPrefab(zdo.GetPrefab());
			itemData.m_stack = stack - amount;
			ItemDrop.SaveToZDO(itemData, zdo);
		}

		private static void Expect(long peer, string item, int count)
		{
			if (count <= 0)
			{
				return;
			}
			if (!s_expected.TryGetValue(peer, out List<Expected> list))
			{
				s_expected[peer] = list = new List<Expected>();
			}
			list.Add(new Expected { item = item, count = count, until = Time.time + ExpectSeconds });
		}

		// How much of a drop the player's recent emptying of a holder explains.
		private static int TakeExpected(long peer, string item, int count)
		{
			if (!s_expected.TryGetValue(peer, out List<Expected> list))
			{
				return 0;
			}
			list.RemoveAll(e => e.until < Time.time - DropWait);
			int taken = 0;
			foreach (Expected e in list.Where(e => e.item == item))
			{
				int n = Mathf.Min(e.count, count - taken);
				e.count -= n;
				taken += n;
				if (taken >= count)
				{
					break;
				}
			}
			list.RemoveAll(e => e.count <= 0);
			return taken;
		}

		/*
			A tombstone is the whole bag. For an exact account every tracked item in it must be explained;
			afterwards the bag is empty, and taking the items back out of the tombstone counts them in again.
		*/
		private static void Died(ZDO tombstone, long owner)
		{
			Account account = AccountOf(owner);
			if (account == null || tombstone.GetLong(ZDOVars.s_owner, 0L) != account.id)
			{
				return;
			}
			List<Held> bag = Contents(tombstone.GetByteArray(ZDOVars.s_items));
			if (account.exact)
			{
				foreach (KeyValuePair<(string, int), int> stack in Totals(bag))
				{
					int missing = Out(account, stack.Key.Item1, stack.Value, stack.Key.Item2, "died carrying");
					if (Report(account, owner, missing, stack.Key.Item1, stack.Key.Item2, "died carrying"))
					{
						s_confiscations.Add(new Confiscation { account = account, holder = tombstone.m_uid, kind = HolderKind.Container, item = stack.Key.Item1, amount = missing, peer = owner, since = Time.time });
					}
				}
			}
			bool whole = !ZoneSystem.instance.GetGlobalKey(GlobalKeys.DeathKeepEquip) && !ZoneSystem.instance.GetGlobalKey(GlobalKeys.DeathKeepInventory);
			if (whole)
			{
				account.balance.Clear();
				account.broken.Clear();
				if (!account.exact)
				{
					account.exact = true;
					GuardLog.Write($"{account.name} ({account.id}) died: the tombstone showed the whole bag ({bag.Sum(s => s.count)} tracked item(s)), the account is exact from now on");
				}
				MarkDirty();
			}
		}

		private static void ContainerChanged(ZDO zdo, int prefab, long owner, byte[] before)
		{
			byte[] after = zdo.GetByteArray(ZDOVars.s_items) ?? new byte[0];
			if (Same(before, after))
			{
				return;
			}
			Dictionary<(string, int), int> was = Totals(Contents(before));
			Dictionary<(string, int), int> now = Totals(Contents(after));
			Account account = null;
			foreach ((string, int) key in was.Keys.Union(now.Keys).ToList())
			{
				int delta = (now.TryGetValue(key, out int n) ? n : 0) - (was.TryGetValue(key, out int w) ? w : 0);
				if (delta == 0)
				{
					continue;
				}
				account = account ?? AccountOf(owner);
				if (account == null)
				{
					return;
				}
				if (delta < 0)
				{
					// Taking back what was about to be taken away here gives nothing: the account never had it.
					In(account, key.Item1, -delta - TakenBack(zdo.m_uid, owner, key.Item1, -delta), key.Item2, "took from a container");
					continue;
				}
				int missing = Out(account, key.Item1, delta, key.Item2, "put into a container");
				if (Report(account, owner, missing, key.Item1, key.Item2, "put into a container"))
				{
					s_confiscations.Add(new Confiscation { account = account, holder = zdo.m_uid, kind = HolderKind.Container, item = key.Item1, amount = missing, peer = owner, since = Time.time });
				}
			}
		}

		private static void StandChanged(ZDO zdo, long owner, HolderKind kind, int slot, int was, int now, int dataKey)
		{
			if (was == now)
			{
				return;
			}
			if (was != 0 && s_tracked.TryGetValue(was, out string removed))
			{
				// Taken off: the item falls out of the stand, so a drop of it from this player follows.
				Expect(owner, removed, 1);
			}
			if (now != 0 && s_tracked.TryGetValue(now, out string put))
			{
				Account account = AccountOf(owner);
				if (account == null)
				{
					return;
				}
				int quality = ReadDrop(zdo, put, dataKey).quality;
				int missing = Out(account, put, 1, quality, kind == HolderKind.ItemStand ? "put on an item stand" : "put on an armor stand");
				if (Report(account, owner, missing, put, quality, kind == HolderKind.ItemStand ? "put on an item stand" : "put on an armor stand"))
				{
					s_confiscations.Add(new Confiscation { account = account, holder = zdo.m_uid, kind = kind, item = put, amount = 1, slot = slot, peer = owner, since = Time.time });
				}
			}
		}

		// Of an amount this player takes out of a holder, how much was put there without an account for it and still waits to be taken away.
		private static int TakenBack(ZDOID holder, long owner, string item, int amount)
		{
			int back = 0;
			foreach (Confiscation c in s_confiscations)
			{
				if (c.kind == HolderKind.Container && c.peer == owner && c.holder == holder && c.item == item && c.amount > 0 && back < amount)
				{
					int part = Mathf.Min(c.amount, amount - back);
					c.amount -= part;
					back += part;
				}
			}
			return back;
		}

		/*
			The account is looked at again right before anything is taken: what the player picked up may reach it a moment after the item was put away
			(#19). What it has by now pays for the items, and only the rest is taken.
		*/
		private static void PayLate(Confiscation c)
		{
			int paid = c.amount - Out(c.account, c.item, c.amount, 1, "looked at again");
			if (paid > 0)
			{
				c.amount -= paid;
				GuardLog.Write($"{c.account.name} ({c.account.id}): {paid} {c.item} explained after all (it reached the account late): not taken away");
			}
		}

		// Takes the items away once nobody is using the holder; the server owns it for that.
		private static bool TryConfiscate(Confiscation c)
		{
			ZDO zdo = ZDOMan.instance.GetZDO(c.holder);
			if (zdo == null)
			{
				return true;
			}
			if (c.kind == HolderKind.Container)
			{
				if (zdo.GetInt(ZDOVars.s_inUse, 0) != 0)
				{
					return false;
				}
				if (c.amount > 0)
				{
					PayLate(c);
				}
				if (c.amount <= 0)
				{
					return true;
				}
				zdo.SetOwner(ZDOMan.GetSessionID());
				Vector2i size = s_containers.TryGetValue(zdo.GetPrefab(), out Vector2i s) ? s : new Vector2i(8, 8);
				Inventory inventory = new Inventory("ledger", null, size.x, size.y);
				inventory.Load(new ZPackage(zdo.GetByteArray(ZDOVars.s_items) ?? new byte[0]));
				int had = inventory.CountItems(s_sharedNames[c.item], -1, matchWorldLevel: false);
				int taken = Mathf.Min(had, c.amount);
				inventory.RemoveItem(s_sharedNames[c.item], taken, -1, worldLevelBased: false);
				ZPackage package = new ZPackage();
				inventory.Save(package);
				zdo.Set(ZDOVars.s_items, package.GetArray());
				GuardLog.Write($"took {taken} {c.item} out of the {ZNetScene.instance.GetPrefab(zdo.GetPrefab())?.name} at {zdo.GetPosition():F0}");
				return true;
			}
			int key = c.kind == HolderKind.ItemStand ? ZDOVars.s_item : SlotItem[c.slot];
			if (zdo.GetInt(key, 0) != c.item.GetStableHashCode())
			{
				return true;
			}
			PayLate(c);
			if (c.amount <= 0)
			{
				return true;
			}
			zdo.SetOwner(ZDOMan.GetSessionID());
			zdo.Set(key, 0);
			if (c.kind == HolderKind.ItemStand)
			{
				zdo.Set(ZDOVars.s_type, 0);
				ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, zdo.m_uid, "SetVisualItem", 0, 0, 0, 0);
			}
			else
			{
				ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, zdo.m_uid, "RPC_SetVisualItem", c.slot, 0, 0);
			}
			GuardLog.Write($"took {c.item} off the stand at {zdo.GetPosition():F0}");
			return true;
		}

		/*
			ItemDrop.TimedDestruction: an item that has lain an hour with no player within 25 m is removed by
			the game that owns it, which then sends the DestroyZDO a pickup would. A pickup happens beside the player.
		*/
		private static bool Despawned(long sender, ZDO zdo)
		{
			long spawned = zdo.GetLong(ZDOVars.s_spawnTime, 0L);
			if (spawned == 0L || (ZNet.instance.GetTime() - new DateTime(spawned)).TotalSeconds < 3600.0)
			{
				return false;
			}
			ZNetPeer peer = ZNet.instance.GetPeer(sender);
			ZDO character = Peers.Character(peer);
			Vector3 player = character != null ? character.GetPosition() : peer != null ? peer.m_refPos : zdo.GetPosition();
			return Vector3.Distance(player, zdo.GetPosition()) > 25f;
		}

		// A message from the config with its two places filled in; one that is not a format is shown as it is.
		private static string Text(string format, object missing, string name)
		{
			try
			{
				return string.Format(format ?? "", missing, name);
			}
			catch (FormatException)
			{
				return format;
			}
		}

		// A pickup, a catch and a holder emptied by hand all happen within reach of the player whose game asks.
		private static bool Beside(long sender, ZDO zdo)
		{
			return Away(sender, zdo) <= PickupReach;
		}

		private static float Away(long sender, ZDO zdo)
		{
			ZNetPeer peer = ZNet.instance.GetPeer(sender);
			ZDO character = Peers.Character(peer);
			Vector3 player = character != null ? character.GetPosition() : peer != null ? peer.m_refPos : zdo.GetPosition();
			return Vector3.Distance(player, zdo.GetPosition());
		}

		// Picked up, or a holder emptied by being destroyed: a DestroyZDO from that player.
		public static void Destroyed(long sender, ZDO zdo)
		{
			if (zdo == null || sender == 0L || sender == ZDOMan.GetSessionID())
			{
				return;
			}
			int prefab = zdo.GetPrefab();
			bool beside = Beside(sender, zdo);
			// A fresh fish out of the water is a catch; what it brought along went straight into the bag.
			if (s_fishExtras.TryGetValue(prefab, out List<FishExtra> extras) && !ReadDrop(zdo, "").pickedUp && beside && !Despawned(sender, zdo))
			{
				Account angler = AccountOf(sender);
				foreach (FishExtra extra in extras)
				{
					In(angler, extra.item, CaughtWith(extra), 1, "may have come with a caught " + ZNetScene.instance.GetPrefab(prefab)?.name);
				}
			}
			if (s_tracked.TryGetValue(prefab, out string item))
			{
				int missing = s_pendingDrops.TryGetValue(zdo.m_uid, out PendingDrop pending) ? ProcessDrop(pending, zdo, beingPickedUp: true) : 0;
				Held stack = ReadDrop(zdo, item);
				if (Despawned(sender, zdo))
				{
					NotCounted(AccountOf(sender), item, stack.count, "had lain for an hour with nobody near");
					if (Configuration.itemLedgerLogAll.Value)
					{
						GuardLog.Write($"{stack.count} {Label(item, stack.quality)} lying at {zdo.GetPosition():F0} for an hour, nobody near, was removed by the game of {AccountOf(sender)?.name ?? sender.ToString()}");
					}
					return;
				}
				if (!beside)
				{
					NotCounted(AccountOf(sender), item, stack.count, $"removed {Away(sender, zdo):F0} m away");
					// Removed from afar is not a pickup (the owner's game stacking two heaps, or a game that asks for what it is not at).
					if (Configuration.itemLedgerLogAll.Value)
					{
						GuardLog.Write($"{stack.count} {Label(item, stack.quality)} at {zdo.GetPosition():F0} was removed by the game of {AccountOf(sender)?.name ?? sender.ToString()}, who is not beside it: not counted as picked up");
					}
					return;
				}
				// What could not be explained when it was dropped is not counted in again.
				In(AccountOf(sender), item, stack.count - missing, stack.quality, "picked up");
				return;
			}
			if (s_fishPickups.TryGetValue(prefab, out KeyValuePair<string, int> fished))
			{
				if (beside)
				{
					In(AccountOf(sender), fished.Key, fished.Value, 1, "caught");
				}
				return;
			}
			/*
				A grave or a crate goes once it is empty, so one that is still full here was emptied a moment ago and its last
				contents never came: the removal overtook them. The player has what was in it.
			*/
			if (s_goneWhenEmpty.Contains(prefab))
			{
				if (beside)
				{
					foreach (Held stack in Contents(zdo.GetByteArray(ZDOVars.s_items)))
					{
						In(AccountOf(sender), stack.item, stack.count - TakenBack(zdo.m_uid, sender, stack.item, stack.count), stack.quality, "emptied a grave or crate that was gone at once");
					}
				}
				return;
			}
			if (s_dumpingContainers.Contains(prefab))
			{
				foreach (Held stack in Contents(zdo.GetByteArray(ZDOVars.s_items)).Where(s => s.pickedUp))
				{
					Expect(sender, stack.item, stack.count);
				}
			}
			if (s_itemStands.Contains(prefab) && s_tracked.TryGetValue(zdo.GetInt(ZDOVars.s_item, 0), out string onStand))
			{
				Expect(sender, onStand, 1);
			}
			if (s_armorStands.TryGetValue(prefab, out int slots))
			{
				foreach (int hash in ReadSlots(zdo, slots))
				{
					if (s_tracked.TryGetValue(hash, out string worn))
					{
						Expect(sender, worn, 1);
					}
				}
			}
		}
	}
}
