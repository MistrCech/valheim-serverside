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
	/*
		An account, per character, of the items that lock progress: what it got on this server and what it
		put back into the world. A vanilla client never shows the server its bag, but nearly every way into
		and out of a bag passes through an object the server sees.

		In:
		- picking an item up: the player takes the item over and deletes it (DestroyZDO from that player), or, when the bag has room
		  for part of a pile only, writes the smaller stack back (DropChanged);
		- taking it out of a chest, cart, ship or tombstone: the player who has the container open sends its
		  new contents.
		Out:
		- dropping it: a new item from that player that has been in a bag before. Player.OnInventoryChanged
		  marks everything in a bag as picked up, and an item that falls out of a destroyed piece, a creature
		  or a rock does not carry the mark;
		- putting it into a container, on an item stand or an armor stand;
		- feeding it to a smelter, kiln, refinery, cooking station or fermenter, or offering it at a boss
		  altar -- those calls reach the server, which owns these objects near players;
		- building with it (a new piece the player created) and dying with it (a tombstone is the whole bag).
		Seen as it is used, not as it moves:
		- what a character wears and holds, checked every few seconds; an upgrade shows as a higher quality.
		Not seen: crafting, upgrading, eating, buying from a trader, what a caught fish brings along. A
		tracked item a character has not got here counts as crafted by it if its recipe can be paid from the
		tracked items it did get (the untracked ingredients are assumed at hand), and a craft counts as
		yielding the most it can: the crafting bonus at its luckiest, the best ingredient of a one-of recipe.
		An upgrade may have been made at Valheim 1.0's upgrade station, which takes only upgrader items, and
		an item held may have broken there and handed part of its materials back. A caught fish counts in
		the most its extra drops can bring. What traders sell is not tracked. An item the game removes
		after an hour with nobody near is no pickup.

		An item that falls out of a container, item stand or armor stand its owner destroyed or emptied has
		been in a bag, but not in this player's: drops from the same player shortly after such an event are
		matched against it first. New drops wait a moment for that.

		When a character puts more of an item into the world than it ever got here, nor could make, the rest
		came from another world. That is written to the guard log; with Mode = On it is also taken away --
		a dropped stack is cut down, a container or stand loses it once nobody is using it, a station ignores
		it, a boss altar refuses to summon with it -- and the player is told. What was built with it or is
		worn is only logged. What is unexplained is never counted as got.

		The account is exact only when what the character carried at the start is known: a new, fresh
		character that starts at zero (see CharacterGuard), or any character after its first death here,
		when the tombstone shows the whole bag. Until then its findings are logged as unverified and never
		acted on. For the first GraceHours after the ledger is switched on, no character counts as new: the
		players who are already around come back with what they had.
	*/
	public partial class ItemLedger : IFeature
	{
		public enum Mode { Off, LogOnly, On }

		public bool FeatureEnabled()
		{
			return Configuration.itemLedgerMode.Value != Mode.Off;
		}

		private class Account
		{
			public long id;
			public string name = "";
			public bool exact;
			public DateTime since;
			public readonly Dictionary<string, int> balance = new Dictionary<string, int>(StringComparer.Ordinal);
			// Highest quality the character was seen with, per item: anything above it was upgraded unseen.
			public readonly Dictionary<string, int> quality = new Dictionary<string, int>(StringComparer.Ordinal);
			// What it wears and holds now (not saved): that cannot have broken at an upgrade station.
			public HashSet<string> wornNow = new HashSet<string>(StringComparer.Ordinal);
			// Written off by Salvage as broken at an upgrade station, per item, until one is seen again.
			public readonly Dictionary<string, int> broken = new Dictionary<string, int>(StringComparer.Ordinal);
			// Written off and then seen whole (not saved): not written off again before the next start.
			public readonly HashSet<string> whole = new HashSet<string>(StringComparer.Ordinal);
			// The last movements of each item (not saved): written to the guard log next to a finding.
			public readonly Dictionary<string, Queue<string>> trail = new Dictionary<string, Queue<string>>(StringComparer.Ordinal);
		}

		private class Ingredient
		{
			public string item;
			public bool tracked;
			// Taken by Valheim 1.0's upgrade station, and only there (Piece.Requirement.m_upgraderResource).
			public bool upgrader;
			public Piece.Requirement requirement;
		}

		private class RecipeInfo
		{
			public int amount;
			// The most one craft can yield: the crafting bonus adds to a stack made at a station (see Setup).
			public int most;
			public bool anyOne;
			public int maxQuality;
			// Upgraded at the upgrade station as well, which takes only the upgrader items and goes past the top
			// quality; when it fails it breaks the item and hands this share of its materials back.
			public bool upgradeStation;
			public float breakReturns;
			public List<Ingredient> ingredients;
		}

		// What a caught fish can bring along straight into the bag (FishingFloat.Catch: one roll of its m_extraDrops).
		private struct FishExtra
		{
			public string item;
			public int most;
			public int rolls;
			public bool scales;
			public int maxStack;
		}

		private class PendingDrop
		{
			public ZDOID uid;
			public long peer;
			public string item;
			public int stack;
			public int quality;
			public float since;
		}

		private class Expected
		{
			public string item;
			public int count;
			public float until;
		}

		private enum HolderKind { Container, ItemStand, ArmorStand, Drop }

		private class Confiscation
		{
			public Account account;
			public ZDOID holder;
			public HolderKind kind;
			public string item;
			public int amount;
			public int slot;
			public long peer;
			public float since;
		}

		// What a holder (container or stand) looked like before a player's update replaced it.
		private class Snapshot
		{
			public HolderKind kind;
			public byte[] items;
			public int[] slots;
			public int count;
		}

		private struct Held
		{
			public string item;
			public int quality;
			public int count;
			public bool pickedUp;
		}

		private static readonly object NewObject = new object();
		private const float DropWait = 2.5f;
		private const float ExpectSeconds = 15f;
		private const float WornInterval = 10f;
		private const int MakeDepth = 3;

		private static bool s_ready;
		private static string s_path;
		private static bool s_dirty;
		private static float s_saveAt;
		private static DateTime s_started;
		private static long s_sender;
		private static float s_nextWorn;
		private static readonly Dictionary<long, Account> s_accounts = new Dictionary<long, Account>();
		private static readonly Dictionary<int, string> s_tracked = new Dictionary<int, string>();
		private static readonly Dictionary<string, string> s_why = new Dictionary<string, string>(StringComparer.Ordinal);
		private static readonly Dictionary<string, string> s_sharedNames = new Dictionary<string, string>(StringComparer.Ordinal);
		private static readonly Dictionary<int, Vector2i> s_containers = new Dictionary<int, Vector2i>();
		private static readonly HashSet<int> s_dumpingContainers = new HashSet<int>();
		private static readonly HashSet<int> s_itemStands = new HashSet<int>();
		private static readonly Dictionary<int, int> s_armorStands = new Dictionary<int, int>();
		private static readonly Dictionary<int, List<KeyValuePair<string, int>>> s_pieceCosts = new Dictionary<int, List<KeyValuePair<string, int>>>();
		// Smallest batch first: bronze has a recipe for one bar and one for five.
		private static readonly Dictionary<string, List<RecipeInfo>> s_recipes = new Dictionary<string, List<RecipeInfo>>(StringComparer.Ordinal);
		private static readonly Dictionary<ZDOID, PendingDrop> s_pendingDrops = new Dictionary<ZDOID, PendingDrop>();
		private static readonly Dictionary<long, List<Expected>> s_expected = new Dictionary<long, List<Expected>>();
		private static readonly List<Confiscation> s_confiscations = new List<Confiscation>();
		private static readonly HashSet<string> s_wornSeen = new HashSet<string>(StringComparer.Ordinal);
		// Fish a player takes straight into the bag (Fish.m_pickupItem, no item of its own): prefab -> item, stack.
		private static readonly Dictionary<int, KeyValuePair<string, int>> s_fishPickups = new Dictionary<int, KeyValuePair<string, int>>();
		private static readonly Dictionary<int, List<FishExtra>> s_fishExtras = new Dictionary<int, List<FishExtra>>();
		// Material -> the items an upgrade station hands part of it back from when it breaks them.
		private static readonly Dictionary<string, List<string>> s_salvage = new Dictionary<string, List<string>>(StringComparer.Ordinal);
		private static int s_tombstone;
		// Holders the game removes by itself once they are empty: a grave, a crate of cargo.
		private static readonly HashSet<int> s_goneWhenEmpty = new HashSet<int>();
		private static int s_warnings;
		private static float s_warningsSince;
		// Setup or the accounts file failed: the ledger stays off until the server restarts, and the file is left alone.
		private static bool s_failed;
		private static bool s_quiet;

		// The item stand keeps its item in "item"/"itemData", the armor stand slot i in "<i>_item"/"<i>_itemData".
		private static readonly int[] SlotItem = Enumerable.Range(0, 16).Select(i => (i + "_item").GetStableHashCode()).ToArray();
		private static readonly int[] SlotData = Enumerable.Range(0, 16).Select(i => (i + "_itemData").GetStableHashCode()).ToArray();

		private static readonly int[] Worn =
		{
			ZDOVars.s_rightItem, ZDOVars.s_leftItem, ZDOVars.s_rightBackItem, ZDOVars.s_leftBackItem,
			ZDOVars.s_chestItem, ZDOVars.s_legItem, ZDOVars.s_helmetItem, ZDOVars.s_shoulderItem,
			ZDOVars.s_utilityItem, ZDOVars.s_trinketItem,
		};
		private static readonly Dictionary<int, int> WornQuality = new Dictionary<int, int>
		{
			{ ZDOVars.s_rightItem, ZDOVars.s_rightItemQuality }, { ZDOVars.s_leftItem, ZDOVars.s_leftItemQuality },
			{ ZDOVars.s_rightBackItem, ZDOVars.s_rightBackItemQuality }, { ZDOVars.s_leftBackItem, ZDOVars.s_leftBackItemQuality },
		};

		/*
			What summons a boss, from the altars (OfferingBowl) in the game's locations and dungeon rooms,
			listed from Valheim 1.0.16: Eikthyr, the Elder, Bonemass, Yagluth, the Queen, Fader, the Deep North's
			king and its memorial. Moder takes her eggs on item stands, which are counted as such. The altars live
			in location prefabs, which are not loaded at startup, so the list is kept here; names the game does
			not know are left out.
		*/
		private static readonly string[] BossSummonItems =
		{
			"TrophyDeer", "AncientSeed", "WitheredBone", "GoblinTotem", "TrophySeekerBrute", "Bell", "HatefulBlood", "MemorialCoal",
		};

		private static bool Enforcing => Configuration.itemLedgerMode.Value == Mode.On;

		// Called from ServersidePlugin.Update while the mod is installed.
		public static void Tick()
		{
			if (Configuration.itemLedgerMode.Value == Mode.Off || !ZNet.instance || !ZNet.instance.IsServer() || ZNet.World == null
				|| ZDOMan.instance == null || !ObjectDB.instance || !ZNetScene.instance || !ZoneSystem.instance)
			{
				return;
			}
			if (!s_ready)
			{
				if (s_failed)
				{
					return;
				}
				try
				{
					Setup();
				}
				catch (Exception e)
				{
					s_failed = true;
					ServersidePlugin.logger.LogError($"Item ledger: could not start, so it stays off until the server restarts: {e}");
					GuardLog.Write($"Item ledger: could not start ({e.GetType().Name}: {e.Message}), so it stays off until the server restarts");
					return;
				}
			}
			CharacterGuard.EnsureFootprint();
			float now = Time.time;
			if (s_pendingDrops.Count > 0)
			{
				foreach (PendingDrop drop in s_pendingDrops.Values.Where(d => now - d.since >= DropWait).ToList())
				{
					Guard(() => ProcessDrop(drop, ZDOMan.instance.GetZDO(drop.uid), beingPickedUp: false));
				}
			}
			for (int i = s_confiscations.Count - 1; i >= 0; i--)
			{
				Confiscation c = s_confiscations[i];
				bool done = false;
				Guard(() => done = TryConfiscate(c));
				if (done || now - c.since > 600f)
				{
					s_confiscations.RemoveAt(i);
				}
			}
			if (now >= s_nextWorn)
			{
				s_nextWorn = now + WornInterval;
				Guard(CheckWorn);
			}
			if (s_dirty && now >= s_saveAt)
			{
				Save();
			}
		}

		private static void Guard(System.Action action)
		{
			try
			{
				action();
			}
			catch (Exception e)
			{
				Warn(e);
			}
		}

		// At most 20 in a quarter of an hour: a fault that repeats stays visible without flooding the log.
		private static void Warn(Exception e)
		{
			float now = Time.realtimeSinceStartup;
			if (now - s_warningsSince > 900f)
			{
				s_warningsSince = now;
				s_warnings = 0;
			}
			if (s_warnings++ < 20)
			{
				ServersidePlugin.logger.LogWarning($"Item ledger: {e}");
			}
		}
	}
}
