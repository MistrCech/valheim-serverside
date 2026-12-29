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
		private static bool InGrace()
		{
			return (DateTime.UtcNow - s_started).TotalHours < Configuration.itemLedgerGraceHours.Value;
		}

		// The account of the character this peer plays; opened on the first thing it does.
		private static Account AccountOf(long peerUid)
		{
			if (peerUid == 0L || peerUid == ZDOMan.GetSessionID())
			{
				return null;
			}
			ZNetPeer peer = ZNet.instance.GetPeer(peerUid);
			if (peer == null || !peer.IsReady() || peer.m_characterID.IsNone())
			{
				return null;
			}
			if (Configuration.itemLedgerExemptAdmins.Value && ZNet.instance.IsAdmin(peer.m_socket.GetHostName()))
			{
				return null;
			}
			ZDO character = Peers.Character(peer);
			long id = character != null ? character.GetLong(ZDOVars.s_playerID, 0L) : 0L;
			if (id == 0L)
			{
				return null;
			}
			if (!s_accounts.TryGetValue(id, out Account account))
			{
				bool fresh = !InGrace() && CharacterGuard.IsBrandNew(peer, character, id);
				s_accounts[id] = account = new Account { id = id, name = peer.m_playerName, exact = fresh, since = DateTime.UtcNow };
				GuardLog.Write($"{peer.m_playerName} ({id}): account opened, "
					+ (fresh ? "exact from zero (a new, fresh character)" : "what it carries now is unknown; exact from its first death here"));
				MarkDirty();
			}
			account.name = peer.m_playerName;
			return account;
		}

		// How long after its account was opened a character can still turn out to be new: the guard decides within half a minute of the spawn.
		private const double UndecidedMinutes = 2.0;

		/*
			The character guard has just found a character new and fresh. Its account may have been opened before that, by the first thing its game
			sent (a stone picked up in the first seconds), when nobody could say yet what the character was: such an account was taken for one of a
			character that carries something unknown, and stayed so until its first death. It is exact from zero after all.
		*/
		internal static void FoundFresh(long id)
		{
			if (Configuration.itemLedgerMode.Value == Mode.Off || !s_accounts.TryGetValue(id, out Account account) || account.exact || InGrace()
				|| (DateTime.UtcNow - account.since).TotalMinutes > UndecidedMinutes)
			{
				return;
			}
			account.exact = true;
			GuardLog.Write($"{account.name} ({id}): account is exact from zero after all (the character is new and fresh)");
			MarkDirty();
		}

		private static int Have(Account account, string item)
		{
			return account.balance.TryGetValue(item, out int n) ? n : 0;
		}

		private static void Add(Account account, string item, int amount)
		{
			account.balance[item] = Have(account, item) + amount;
			if (account.balance[item] <= 0)
			{
				account.balance.Remove(item);
			}
			MarkDirty();
		}

		private static void SeenQuality(Account account, string item, int quality)
		{
			if (quality > 1 && (!account.quality.TryGetValue(item, out int q) || q < quality))
			{
				account.quality[item] = quality;
				MarkDirty();
			}
		}

		private static void In(Account account, string item, int amount, int quality, string how)
		{
			if (account == null || amount <= 0)
			{
				return;
			}
			Add(account, item, amount);
			SeenQuality(account, item, quality);
			Trail(account, item, $"+{amount} {how}");
			if (Configuration.itemLedgerLogAll.Value && !s_quiet)
			{
				GuardLog.Write($"{account.name}: +{amount} {Label(item, quality)} ({how}), has {Have(account, item)}");
			}
		}

		/*
			Takes an amount out of the account and returns how much of it the character never got here nor could
			make. What can be made is made first (its tracked ingredients paid). The account never goes below zero.
		*/
		private static int Out(Account account, string item, int amount, int quality, string how)
		{
			int have = Have(account, item);
			if (have < amount)
			{
				Unbreak(account, item, amount - have);
				have = Have(account, item);
			}
			if (have < amount)
			{
				Make(account, item, amount - have, quality, 0);
				have = Have(account, item);
			}
			if (have < amount)
			{
				Salvage(account, item, amount - have);
				have = Have(account, item);
			}
			int taken = Mathf.Min(have, amount);
			Add(account, item, -taken);
			SeenQuality(account, item, quality);
			int missing = amount - taken;
			Trail(account, item, $"-{amount} {how}{(missing > 0 ? $", {missing} unexplained" : "")}");
			if (Configuration.itemLedgerLogAll.Value && !s_quiet)
			{
				GuardLog.Write($"{account.name}: -{amount} {Label(item, quality)} ({how}), has {Have(account, item)}{(missing > 0 ? $", {missing} unexplained" : "")}");
			}
			return missing;
		}

		// How much of an item the account cannot explain, without changing the account.
		private static int Missing(Account account, string item, int amount, int quality)
		{
			Dictionary<string, int> balance = new Dictionary<string, int>(account.balance, StringComparer.Ordinal);
			Dictionary<string, int> qualities = new Dictionary<string, int>(account.quality, StringComparer.Ordinal);
			Dictionary<string, int> broken = new Dictionary<string, int>(account.broken, StringComparer.Ordinal);
			List<string> whole = account.whole.ToList();
			bool dirty = s_dirty;
			try
			{
				s_quiet = true;
				return Out(account, item, amount, quality, "check");
			}
			finally
			{
				s_quiet = false;
				account.balance.Clear();
				foreach (KeyValuePair<string, int> kv in balance)
				{
					account.balance[kv.Key] = kv.Value;
				}
				account.quality.Clear();
				foreach (KeyValuePair<string, int> kv in qualities)
				{
					account.quality[kv.Key] = kv.Value;
				}
				account.broken.Clear();
				foreach (KeyValuePair<string, int> kv in broken)
				{
					account.broken[kv.Key] = kv.Value;
				}
				account.whole.IntersectWith(whole);
				s_dirty = dirty;
			}
		}

		/*
			Makes up to count of an item (at a quality: an upgraded item costs its upgrades too) from what the
			account holds, the way a crafting station would, and adds what was made. Returns how many. A craft
			counts as yielding the most it can (Setup), and a recipe is paid in full or not at all.
		*/
		private static int Make(Account account, string item, int count, int quality, int depth)
		{
			if (count <= 0 || !s_recipes.TryGetValue(item, out List<RecipeInfo> recipes))
			{
				return 0;
			}
			if (ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoCraftCost))
			{
				Add(account, item, count);
				return count;
			}
			int made = 0;
			int crafts = 0;
			Dictionary<string, int> paid = new Dictionary<string, int>(StringComparer.Ordinal);
			foreach (RecipeInfo recipe in recipes)
			{
				while (made < count && TryCraft(account, recipe, quality, depth, paid))
				{
					made += quality > 1 ? 1 : recipe.most;
					crafts++;
				}
				if (made >= count)
				{
					break;
				}
			}
			if (made > 0)
			{
				Add(account, item, made);
				Trail(account, item, $"+{made} crafted");
				if (Configuration.itemLedgerLogAll.Value && !s_quiet)
				{
					GuardLog.Write($"{account.name}: crafted {Label(item, quality)} {crafts}x, at most {made}"
						+ (paid.Count > 0 ? $", from {string.Join(", ", paid.Select(p => $"{p.Value} {p.Key}"))}" : "") + $", has {Have(account, item)}");
				}
			}
			return made;
		}

		private static int Cost(Ingredient ingredient, int quality)
		{
			int total = 0;
			for (int q = 1; q <= Mathf.Max(1, quality); q++)
			{
				total += ingredient.requirement.GetAmount(q);
			}
			return total;
		}

		/*
			What levels from..to of a recipe take from the tracked items. Level 1 is the craft itself: every
			ingredient but the upgrader items. Each further level takes its share of the same ingredients at a
			crafting station, or only the upgrader items at the upgrade station -- the only way past the top
			quality. Upgrader items that are not tracked make an upgrade there free as far as the account goes.
		*/
		private static Dictionary<string, int> Needs(RecipeInfo recipe, int from, int to, bool atUpgradeStation)
		{
			Dictionary<string, int> needs = new Dictionary<string, int>(StringComparer.Ordinal);
			for (int level = Mathf.Max(1, from); level <= to; level++)
			{
				bool upgrader = level > 1 && (level > recipe.maxQuality || (atUpgradeStation && recipe.upgradeStation));
				foreach (Ingredient ingredient in recipe.ingredients.Where(i => i.tracked && i.upgrader == upgrader))
				{
					int amount = ingredient.requirement.GetAmount(level);
					if (amount > 0)
					{
						needs[ingredient.item] = (needs.TryGetValue(ingredient.item, out int n) ? n : 0) + amount;
					}
				}
			}
			return needs;
		}

		// The cheaper way first: free upgrades at the upgrade station, else the station's materials, else the upgrader items.
		private static bool TryCraft(Account account, RecipeInfo recipe, int quality, int depth, Dictionary<string, int> paid)
		{
			if (recipe.anyOne)
			{
				List<Ingredient> options = recipe.ingredients.Where(i => !i.upgrader).ToList();
				if (options.Any(i => !i.tracked))
				{
					return true;
				}
				foreach (Ingredient ingredient in options)
				{
					if (Pay(account, new Dictionary<string, int>(StringComparer.Ordinal) { { ingredient.item, Cost(ingredient, quality) } }, depth, paid))
					{
						return true;
					}
				}
				return false;
			}
			Dictionary<string, int> craft = Needs(recipe, 1, 1, false);
			Dictionary<string, int> station = Needs(recipe, 2, quality, false);
			Dictionary<string, int> upgrade = Needs(recipe, 2, quality, true);
			if (quality <= 1 || !recipe.upgradeStation)
			{
				return Pay(account, Merge(craft, station), depth, paid);
			}
			if (upgrade.Count == 0)
			{
				return Pay(account, craft, depth, paid);
			}
			return Pay(account, Merge(craft, station), depth, paid) || Pay(account, Merge(craft, upgrade), depth, paid);
		}

		private static Dictionary<string, int> Merge(Dictionary<string, int> a, Dictionary<string, int> b)
		{
			Dictionary<string, int> sum = new Dictionary<string, int>(a, StringComparer.Ordinal);
			foreach (KeyValuePair<string, int> n in b)
			{
				sum[n.Key] = (sum.TryGetValue(n.Key, out int m) ? m : 0) + n.Value;
			}
			return sum;
		}

		/*
			Pays all of it, making what is short, or leaves the account as it was: a part paid would turn
			materials the character still has into things it never made. Tried quietly first, so the log only
			shows crafts that happened.
		*/
		private static bool Pay(Account account, Dictionary<string, int> needs, int depth, Dictionary<string, int> paid)
		{
			Dictionary<string, int> before = new Dictionary<string, int>(account.balance, StringComparer.Ordinal);
			bool quiet = s_quiet;
			bool can;
			s_quiet = true;
			try
			{
				can = needs.All(need => Ensure(account, need.Key, need.Value, depth));
			}
			finally
			{
				s_quiet = quiet;
				account.balance.Clear();
				foreach (KeyValuePair<string, int> kv in before)
				{
					account.balance[kv.Key] = kv.Value;
				}
			}
			if (!can)
			{
				return false;
			}
			foreach (KeyValuePair<string, int> need in needs)
			{
				Ensure(account, need.Key, need.Value, depth);
			}
			foreach (KeyValuePair<string, int> need in needs)
			{
				Add(account, need.Key, -need.Value);
				paid[need.Key] = (paid.TryGetValue(need.Key, out int n) ? n : 0) + need.Value;
			}
			return true;
		}

		private static bool Ensure(Account account, string item, int need, int depth)
		{
			int have = Have(account, item);
			if (have < need && depth + 1 < MakeDepth)
			{
				Make(account, item, need - have, 1, depth + 1);
			}
			return Have(account, item) >= need;
		}

		/*
			Valheim 1.0's upgrade station breaks what it fails to upgrade and hands part of its materials back
			(InventoryGui.DoCrafting): ceil((first + current level's amount) * m_breakReturnIngreientsAmount) of
			every recoverable ingredient. An item the account holds may have gone that way.
		*/
		private static void Salvage(Account account, string item, int need)
		{
			if (!s_salvage.TryGetValue(item, out List<string> sources) || ZoneSystem.instance.GetGlobalKey(GlobalKeys.NoCraftCost))
			{
				return;
			}
			int got = 0;
			foreach (string source in sources.Where(s => !account.whole.Contains(s)))
			{
				RecipeInfo recipe = s_recipes[source].FirstOrDefault(r => r.breakReturns > 0f);
				int quality = account.quality.TryGetValue(source, out int seen) ? seen : 1;
				while (recipe != null && got < need && Have(account, source) > (account.wornNow.Contains(source) ? 1 : 0))
				{
					Add(account, source, -1);
					account.broken[source] = (account.broken.TryGetValue(source, out int n) ? n : 0) + 1;
					Trail(account, source, $"-1 taken for broken at an upgrade station ({item} was short)");
					List<string> back = new List<string>();
					foreach (Ingredient ingredient in recipe.ingredients.Where(i => i.tracked && !i.upgrader && i.requirement.m_recover))
					{
						int amount = Mathf.CeilToInt((ingredient.requirement.GetAmount(1) + ingredient.requirement.GetAmount(quality)) * recipe.breakReturns);
						if (amount > 0)
						{
							Add(account, ingredient.item, amount);
							back.Add($"{amount} {ingredient.item}");
							got += ingredient.item == item ? amount : 0;
						}
					}
					if (Configuration.itemLedgerLogAll.Value && !s_quiet)
					{
						GuardLog.Write($"{account.name}: -1 {Label(source, quality)} (may have broken at an upgrade station), got back {string.Join(", ", back)}");
					}
				}
			}
		}

		/*
			Salvage only supposes. An item it wrote off that the character still has was never broken: what was short came
			some other way, and the item goes back on the account instead of counting as one from another world.
		*/
		private static void Unbreak(Account account, string item, int need)
		{
			if (need <= 0 || !account.broken.TryGetValue(item, out int broken))
			{
				return;
			}
			int back = Mathf.Min(broken, need);
			Add(account, item, back);
			account.whole.Add(item);
			if (back == broken)
			{
				account.broken.Remove(item);
			}
			else
			{
				account.broken[item] = broken - back;
			}
			Trail(account, item, $"+{back} not broken after all");
			if (Configuration.itemLedgerLogAll.Value && !s_quiet)
			{
				GuardLog.Write($"{account.name}: +{back} {item} (not broken after all), has {Have(account, item)}");
			}
		}

		private const int TrailLength = 8;

		private static void Trail(Account account, string item, string what)
		{
			if (s_quiet)
			{
				return;
			}
			if (!account.trail.TryGetValue(item, out Queue<string> trail))
			{
				account.trail[item] = trail = new Queue<string>();
			}
			trail.Enqueue($"{DateTime.UtcNow.ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} {what}, has {Have(account, item)}");
			while (trail.Count > TrailLength)
			{
				trail.Dequeue();
			}
		}

		// What the player's game did to an item that is no pickup by the rules above: a finding later on shows whether that was right.
		private static void NotCounted(Account account, string item, int amount, string why)
		{
			if (account != null)
			{
				Trail(account, item, $"({amount} not counted: {why})");
			}
		}

		// Next to a finding: what the account last counted of the item, and what it has of the things it is made from.
		private static void WriteTrail(Account account, string item)
		{
			string moves = account.trail.TryGetValue(item, out Queue<string> trail) ? string.Join("; ", trail) : "nothing since the server started";
			string made = s_recipes.TryGetValue(item, out List<RecipeInfo> recipes)
				? " | made from: " + string.Join(", ", recipes[0].ingredients.Where(i => i.tracked && !i.upgrader).Select(i => $"{i.requirement.GetAmount(1)} {i.item} (has {Have(account, i.item)})"))
				: "";
			GuardLog.Write($"  last counted of {item} for {account.name}: {moves}{made}");
			account.trail.Remove(item);
		}

		// The most of an extra drop one catch can bring (DropTable.GetDropListItems, with Game.ScaleDrops).
		private static int CaughtWith(FishExtra extra)
		{
			int most = extra.most;
			if (extra.scales && Game.m_resourceRate != 1f)
			{
				most = Mathf.Max(most, Mathf.CeilToInt((extra.most + 1) * Game.m_resourceRate));
				most = extra.maxStack > 1 ? Mathf.Min(most, extra.maxStack) : most;
			}
			return most * extra.rolls;
		}

		private static string Label(string item, int quality)
		{
			return quality > 1 ? $"{item}@{quality}" : item;
		}

		// Logs what cannot be explained; returns whether it is to be taken away.
		private static bool Report(Account account, long peerUid, int missing, string item, int quality, string how, bool canTakeAway = true)
		{
			if (account == null || missing <= 0)
			{
				return false;
			}
			bool act = Enforcing && account.exact && canTakeAway;
			// KickMinutes: worn or dropped by an exact account in its first minutes here (see the setting). Asked before the line is written.
			float kickMinutes = Configuration.itemLedgerKickMinutes.Value;
			double age = (DateTime.UtcNow - account.since).TotalMinutes;
			bool kicked = kickMinutes > 0f && account.exact && peerUid != 0L && (how == "wears" || how == "dropped") && age <= kickMinutes
				&& AntiCheat.KickFor(peerUid, "an item from another world");
			string what = $"{account.name} ({account.id}) {how} {missing} {Label(item, quality)} it never got on this server"
				+ (account.exact ? "" : " (unverified: what it carried before counting began is unknown)")
				+ (act ? ": taken away" : "")
				+ (kicked ? $"; kicked ({age:0} min after its account was opened)" : "");
			GuardLog.Write(what);
			// Unverified findings are expected for every character that played before counting began: guard log only.
			if (account.exact)
			{
				WriteTrail(account, item);
				ServersidePlugin.logger.LogWarning("Item ledger: " + what);
			}
			if (act && peerUid != 0L)
			{
				PlayerMessages.Show(peerUid, MessageHud.MessageType.Center,
					Text(Configuration.itemLedgerMessage.Value, missing, LocalizedName(item)));
			}
			return act;
		}

		// The item's name token ($item_copper): the client's message display translates it.
		private static string LocalizedName(string item)
		{
			return s_sharedNames.TryGetValue(item, out string name) ? name : item;
		}
	}
}
