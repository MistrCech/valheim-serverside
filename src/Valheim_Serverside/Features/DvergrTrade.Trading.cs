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
		// ---- Trading --------------------------------------------------------------------------------------------------

		private static ChestState StateOf(ZDOID chest)
		{
			if (!s_chests.TryGetValue(chest, out ChestState state))
			{
				state = new ChestState();
				s_chests[chest] = state;
			}
			return state;
		}

		// Every second, for a stand's chest near a player: take it back from the player's game once closed, and weigh what is in it.
		private static void Trade(ZDO ward, Stand stand)
		{
			if (!Exists(stand.chest, s_chestHash) || PricesOf(ward).offers.Count == 0)
			{
				return;
			}
			ZDO chest = ZDOMan.instance.GetZDO(stand.chest);
			ChestState state = StateOf(stand.chest);
			long server = ZDOMan.GetSessionID();
			float now = Time.time;
			long owner = chest.GetOwner();
			ZNetPeer peer = owner != 0L && owner != server ? ZNet.instance.GetPeer(owner) : null;
			bool taken = state.takenAt > 0f && now - state.takenAt < 5f;
			state.takenAt = 0f;
			if (peer != null && taken && chest.OwnerRevision < state.takenRevision)
			{
				// Taken back last tick, and a player's game has it again with an owner revision older than the one the server
				// gave it: the game granted itself an open as the server took the chest back, its newer data won here and it
				// took the server's owner itself. Nothing is weighed; the chest goes back to that game, with a revision above both.
				chest.SetOwner(server);
				chest.SetOwner(owner);
				state.ownerSince = 0f;
				ServersidePlugin.logger.LogInfo($"DvergrTrade: {peer.m_playerName} opened the chest at {LocationOf(ward.GetPosition(), stand)} just as the server took it back; it is theirs again");
				return;
			}
			if (chest.GetInt(ZDOVars.s_inUse, 0) != 0)
			{
				if (peer != null)
				{
					// Open in a player's game.
					state.lastUser = owner;
					state.ownerSince = 0f;
					state.openUntil = 0f;
					return;
				}
				// Left open by a game that has gone: the server's own copy of the chest resets the flag only when it sees a change.
				chest.SetOwner(server);
				chest.Set(ZDOVars.s_inUse, 0);
			}
			if (peer != null)
			{
				state.lastUser = owner;
				if (state.ownerSince == 0f)
				{
					state.ownerSince = now;
				}
				if (now < state.openUntil || now - state.ownerSince < SettleSeconds)
				{
					return;
				}
				state.ownerSince = 0f;
				// Taken back now and weighed on the next tick, by when an open that the player's game granted itself meanwhile
				// has arrived (see the top of the file).
				chest.SetOwner(server);
				state.takenAt = now;
				state.takenRevision = chest.OwnerRevision;
				return;
			}
			if (chest.GetOwner() != server)
			{
				chest.SetOwner(server);
			}
			if (state.hasDone && state.done == chest.DataRevision)
			{
				return;
			}
			Process(ward, stand, chest, state);
		}

		private static void Process(ZDO ward, Stand stand, ZDO chest, ChestState state)
		{
			state.hasDone = true;
			state.done = chest.DataRevision;
			try
			{
				Weigh(ward, stand, chest, state);
			}
			finally
			{
				// Whoever used it is told once; the next use finds out again who it is.
				state.lastUser = 0L;
			}
		}

		private static void Weigh(ZDO ward, Stand stand, ZDO chest, ChestState state)
		{
			byte[] bytes = chest.GetByteArray(ZDOVars.s_items);
			if (bytes == null || bytes.Length == 0)
			{
				return;
			}
			Inventory inventory = new Inventory("DvergrTrade", null, s_chestWidth, s_chestHeight);
			inventory.Load(new ZPackage(bytes));
			Recount(inventory);
			List<Offer> offers = PricesOf(ward).offers;
			bool anyPrice = false;
			foreach (Offer offer in offers)
			{
				foreach (string name in offer.priceNames)
				{
					if (s_counts.ContainsKey(name))
					{
						anyPrice = true;
					}
				}
			}
			if (!anyPrice)
			{
				return;
			}

			Dictionary<string, int> paid = new Dictionary<string, int>();
			Dictionary<string, int> got = new Dictionary<string, int>();
			double hours = 0d;
			int trades = 0;
			Offer unfit = null;
			bool capped = false;
			double wardHave = RemainingHours(ward);
			double capHours = WardCapDays * 24d;
			foreach (Offer offer in offers)
			{
				// After goods that did not fit, only an offer of the ward (it needs no room) is still weighed.
				while ((unfit == null || offer.hours > 0d) && trades < 500 && PaidInFull(offer))
				{
					// The ward is off for at most seven days from now: an offer whose hours do not all fit is not taken, and
					// its trophies stay in the chest.
					if (offer.hours > 0d && wardHave + hours + offer.hours > capHours + 0.001d)
					{
						capped = true;
						break;
					}
					byte[] before = null;
					if (offer.hours <= 0d)
					{
						ZPackage snapshot = new ZPackage();
						inventory.Save(snapshot);
						before = snapshot.GetArray();
					}
					for (int i = 0; i < offer.priceNames.Length; i++)
					{
						Remove(inventory, offer.priceNames[i], offer.priceCounts[i]);
					}
					if (offer.hours <= 0d && !Add(inventory, offer.rewardName, offer.rewardCount))
					{
						// No room for the goods: this trade is undone and nothing more is traded.
						inventory.Load(new ZPackage(before));
						Recount(inventory);
						unfit = offer;
						break;
					}
					for (int i = 0; i < offer.priceNames.Length; i++)
					{
						Count(paid, offer.priceNames[i], offer.priceCounts[i]);
					}
					if (offer.hours > 0d)
					{
						hours += offer.hours;
					}
					else
					{
						Count(got, offer.rewardName, offer.rewardCount);
					}
					trades++;
				}
			}

			ZNetPeer user = state.lastUser != 0L ? ZNet.instance.GetPeer(state.lastUser) : null;
			List<string> lines = new List<string>();
			if (trades > 0)
			{
				ZPackage package = new ZPackage();
				inventory.Save(package);
				chest.Set(ZDOVars.s_items, package.GetArray());
				state.done = chest.DataRevision;
				state.lockedUntil = Time.time + WriteLockSeconds;
				if (got.Count > 0)
				{
					lines.Add(Format(Configuration.dvergrTradeMessageTrade.Value, "{paid}", Listing(paid), "{got}", Listing(got)));
				}
				StringBuilder log = new StringBuilder();
				log.Append("DvergrTrade: ").Append(user != null ? user.m_playerName : "somebody").Append(" at ").Append(LocationOf(ward.GetPosition(), stand)).Append(": paid ").Append(ListingPlain(paid));
				if (got.Count > 0)
				{
					log.Append(", got ").Append(ListingPlain(got));
				}
				if (hours > 0d)
				{
					log.Append(", ward off for ").Append(Hours(hours)).Append(" h");
				}
				ServersidePlugin.logger.LogInfo(log.ToString());
			}
			if (unfit != null)
			{
				lines.Add(Format(Configuration.dvergrTradeMessageFull.Value, "{got}", Times(unfit.rewardCount, Token(unfit.rewardName))));
			}
			if (capped)
			{
				lines.Add(Format(Configuration.dvergrTradeMessageWardMax.Value, "{hours}", Hours(wardHave + hours), "{max}", Hours(capHours)));
			}
			if (unfit == null && !capped && trades == 0)
			{
				string missing = Missing(offers);
				if (missing.Length > 0)
				{
					lines.Add(Format(Configuration.dvergrTradeMessageMissing.Value, "{missing}", missing));
				}
			}
			string wardLine = null;
			if (hours > 0d)
			{
				double remaining = SwitchOff(ward, hours);
				wardLine = Format(Configuration.dvergrTradeMessageWardOff.Value, "{hours}", Hours(remaining));
				ServersidePlugin.logger.LogInfo($"DvergrTrade: the ward at {LocationOf(ward.GetPosition(), stand)} {Where(ward.GetPosition())} is off for {Hours(remaining)} h");
				Announce(ward.GetPosition(), wardLine, state.lastUser);
				if (user != null && user.IsReady() && FlatSqr(user.GetRefPos(), ward.GetPosition()) <= Configuration.dvergrTradeStandRange.Value * Configuration.dvergrTradeStandRange.Value)
				{
					lines.Add(wardLine);
				}
			}
			if (user != null && user.IsReady() && lines.Count > 0)
			{
				string message = string.Join("\n", lines.FindAll(l => !string.IsNullOrEmpty(l)));
				if (message.Length > 0)
				{
					PlayerMessages.Show(user.m_uid, MessageHud.MessageType.Center, message);
				}
			}
		}

		private static void Count(Dictionary<string, int> into, string name, int count)
		{
			into.TryGetValue(name, out int have);
			into[name] = have + count;
		}

		private static void Recount(Inventory inventory)
		{
			s_counts.Clear();
			foreach (ItemDrop.ItemData item in inventory.GetAllItems())
			{
				if (item.m_dropPrefab)
				{
					Count(s_counts, item.m_dropPrefab.name, item.m_stack);
				}
			}
		}

		private static bool PaidInFull(Offer offer)
		{
			for (int i = 0; i < offer.priceNames.Length; i++)
			{
				if (!s_counts.TryGetValue(offer.priceNames[i], out int have) || have < offer.priceCounts[i])
				{
					return false;
				}
			}
			return true;
		}

		private static void Remove(Inventory inventory, string name, int count)
		{
			s_items.Clear();
			s_items.AddRange(inventory.GetAllItems());
			foreach (ItemDrop.ItemData item in s_items)
			{
				if (count <= 0)
				{
					break;
				}
				if (item.m_dropPrefab && item.m_dropPrefab.name == name)
				{
					int take = Math.Min(item.m_stack, count);
					inventory.RemoveItem(item, take);
					count -= take;
				}
			}
			s_items.Clear();
			Recount(inventory);
		}

		// The goods into the chest, a stack at a time (the game's own AddItem, world level and quality 1). False when they do not all fit.
		private static bool Add(Inventory inventory, string name, int count)
		{
			GameObject prefab = ObjectDB.instance.GetItemPrefab(name);
			int stack = Math.Max(1, prefab.GetComponent<ItemDrop>().m_itemData.m_shared.m_maxStackSize);
			while (count > 0)
			{
				int amount = Math.Min(count, stack);
				if (!inventory.AddItem(prefab, amount))
				{
					return false;
				}
				count -= amount;
			}
			Recount(inventory);
			return true;
		}

		private static string Listing(Dictionary<string, int> items)
		{
			List<string> parts = new List<string>();
			foreach (KeyValuePair<string, int> item in items)
			{
				parts.Add(Times(item.Value, Token(item.Key)));
			}
			return string.Join(", ", parts);
		}

		private static string ListingPlain(Dictionary<string, int> items)
		{
			List<string> parts = new List<string>();
			foreach (KeyValuePair<string, int> item in items)
			{
				parts.Add(item.Value + "x " + item.Key);
			}
			return string.Join(", ", parts);
		}

		// What the first offer that has any of its price in the chest still lacks.
		private static string Missing(List<Offer> offers)
		{
			foreach (Offer offer in offers)
			{
				bool any = false;
				foreach (string name in offer.priceNames)
				{
					if (s_counts.ContainsKey(name))
					{
						any = true;
					}
				}
				if (!any)
				{
					continue;
				}
				List<string> parts = new List<string>();
				for (int i = 0; i < offer.priceNames.Length; i++)
				{
					s_counts.TryGetValue(offer.priceNames[i], out int have);
					if (have < offer.priceCounts[i])
					{
						parts.Add(Times(offer.priceCounts[i] - have, Token(offer.priceNames[i])));
					}
				}
				return string.Join(", ", parts);
			}
			return "";
		}

		private static string Format(string text, string key, string value, string key2 = null, string value2 = null)
		{
			text = (text ?? "").Replace(key, value);
			return key2 != null ? text.Replace(key2, value2) : text;
		}
	}
}
