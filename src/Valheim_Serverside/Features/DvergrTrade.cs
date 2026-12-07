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
	/*
		The dvergr of the Mistlands are friends, and killing them for what their camps hold feels bad. This lets a player
		buy from them what they need, and have their ward switched off, for the trophies of the seekers and the other
		monsters of the same land, not coins. A vanilla game cannot show a trade window (Trader.m_items live in the
		client), so the trade is a chest: whatever the player puts into it and closes is weighed by the server, which
		takes the price and leaves the goods in its place. Nothing is installed on the players' side.

		The camps: each of eight locations (the three guard towers, the lighthouse, the two excavations and the harbour of the
		Mistlands, the charred tower of the Ashlands) holds exactly one dverger_guardstone, a ward of the dvergr's own
		(PrivateArea, radius 32, faction Dverger). When a player comes within StandRange of one, the server puts up a stand
		next to it: one dvergr chest (TreasureChest_dvergrtown) and one sign with the prices. Both are made as the game
		makes a new object (a ZDO, then the game instantiates it) and carry a marker of this mod in their data (sgg_trade:
		1 chest, 2 sign), by which they are found again after a restart (ZDOIDs are renumbered on load and are never
		stored). A stand is put up only when the camp is really loaded on the server -- the ward and every persistent object
		within 12 m of it have an instance; MaxObjectsPerFrame loads a camp over several frames and a wall that is not there
		yet must not be built through. The spot is found with physics (the server has the colliders of what is loaded): the
		first of 16 directions at 2.5 to 5 m where the ground is level and near the ward's height, and the chest and the sign
		beside it fit. A chest or a sign someone has destroyed is put up again after ten minutes. Switching the feature
		off puts up nothing new and takes nothing down.

		The trade: a chest that a player has opened belongs to that player's game until the server takes it back (the game
		gives the owner of an opened chest to the player and nothing ever returns it while he stays in the area; Core only
		releases what its owner left). So every second, for the stands near a player, a chest that is not in use (the game
		keeps InUse at 1 while it is open) is taken back by the server, and when its data revision is not the one last
		processed, what it holds is read: the offers are paid in the order of the list, each as many times as it is paid in
		full, the price taken out, the goods put in, and the result written back (a client reads it again when the revision
		changes). The chest is taken back only after it has stayed with the player's game for a moment: the game's
		"stack all" and "take all" hand the chest over without InUse, and the player's game writes into it a moment
		later, which a server that took it straight back would cut off. It is weighed a tick after it was taken back: a
		player's game that is still the owner grants itself an open without asking anyone, and if that crosses the server
		taking it back, the game's newer data wins on the server with its older owner revision while the game itself takes
		the server's; the server sees that revision go down, weighs nothing and gives the chest back to that game. After the
		server has written a chest, nobody may open it for a moment ("in use"): a game loads a chest's contents once a
		second and never while it is open, so one opened before it has loaded the server's write would show the old
		contents and save them back. Goods that do not fit undo that trade and the item offers after it (an offer of the
		ward is still weighed). The item ledger books what a player takes out of the chest in the usual way (it ignores
		the server's own writes). The chest carries s_addedDefaultItems (so the game does not fill it with the camp's
		loot) and s_cheated = 1 (Resource Regrowth's treasure chests never restock a chest whose s_cheated is not 0; the
		game marks what an object drops as cheated only at 2, so the wood of a broken chest is clean).

		The ward: "Ward:<hours>" as the goods. The ward gets a time in its data (sgg_ward_off_until, ZNet time), is switched
		off, and every dvergr near it that was angry is calmed (nothing in the game calms them again). The game switches a
		dvergr ward back on whenever its area is made (PrivateArea.Awake: enabledByDefault, on the owner), so it is kept
		off by the tick every two seconds and by a patch on that Awake, and put back on when the time is up. While it is off,
		the one thing that would anger the camp for taking what lies in it -- picking a lantern or a stein (the "thief"
		reason of BaseAI.SetAggravated) -- is not passed on to the dvergr. Hitting a dvergr still angers them (and
		paying again calms them). Damaging a thing inside a ward that is switched off angers nobody: the game's own rule.
		The ward itself takes no damage while it is off, or it could be broken without a fight (and the camp would lose its
		stand). Paid hours are added to what is left, and an offer of the ward is taken only while all its hours fit
		within seven days from now; otherwise its trophies stay in the chest and the player is told (MessageWardMax). The
		time is the server's (ZNet), which stands still while nobody is online and jumps when the players sleep, as the
		game's own timers do.

		The prices: one list for the camps of the Mistlands (Offers) and one for the charred tower of the Ashlands (OffersAshlands; empty: the same
		list), by the land the game placed the camp's location for: goods and trophies of the land the camp stands in, on its sign and in its chest.

		Not here: coins, a trade window, prices per camp, taking the stands down when the feature is switched off.
	*/
	public partial class DvergrTrade : IFeature
	{
		public bool FeatureEnabled()
		{
			return Configuration.dvergrTradeEnabled.Value;
		}

		private const string WardPrefab = "dverger_guardstone";
		private const string ChestPrefab = "TreasureChest_dvergrtown";
		private const string SignPrefab = "sign";
		// A chest that stayed with a player's game this long (seconds) while not in use goes back to the server.
		private const float SettleSeconds = 1.5f;
		// After a chest has been opened, how long the player's game has to set InUse before the server may take it back.
		private const float OpenGraceSeconds = 5f;
		private const float RetrySeconds = 600f;
		private const float WardCapDays = 7f;
		// After the server has written a chest: a player's game loads it at most a second after the data arrives.
		private const float WriteLockSeconds = 2.5f;
		private const float SignOffset = 1.3f;
		// The sign's pivot is the middle of its board (its colliders reach 0.28 m below and above it): lifted by a little less
		// than half its height it stands on the ground, where the game's support check (0.15 m around each collider) finds
		// the terrain. The chest's pivot is its bottom.
		private const float SignLift = 0.26f;

		private static readonly int s_keyTrade = "sgg_trade".GetStableHashCode();
		private static readonly int s_keyOff = "sgg_ward_off_until".GetStableHashCode();

		private class Offer
		{
			public string[] priceNames;
			public int[] priceCounts;
			public string rewardName;
			public int rewardCount;
			// More than 0: the reward is the ward switched off for this many hours.
			public double hours;
		}

		private class Stand
		{
			public ZDOID ward;
			public ZDOID chest = ZDOID.None;
			public ZDOID sign = ZDOID.None;
			public string location;
			public bool madeBefore;
			public bool noSpotLogged;
			public bool waitLogged;
			public float missingSince;
			public float retryAt;
			public float nextSearch;
			public float waitingSince;
		}

		private class ChestState
		{
			public bool hasDone;
			public uint done;
			public long lastUser;
			public float ownerSince;
			public float openUntil;
			// Nobody may open it until then (the server has just written it).
			public float lockedUntil;
			// Taken back from a player's game at this time (0: not), with this owner revision; weighed a tick later.
			public float takenAt;
			public ushort takenRevision;
		}

		private static bool s_ready;
		private static bool s_broken;
		private static int s_wardHash;
		private static int s_chestHash;
		private static int s_signHash;
		private static int s_chestWidth = 3;
		private static int s_chestHeight = 2;
		private static float s_wardRadius = 32f;
		private static float s_campRadius = 64f;
		private static readonly HashSet<int> s_dvergr = new HashSet<int>();

		// A price list as read from the config, with the text of the sign it makes.
		private class Prices
		{
			public List<Offer> offers = new List<Offer>();
			public string from;
			public int version;
			public string signKey;
			public string signText;
		}

		private static readonly Prices s_prices = new Prices();
		private static readonly Prices s_pricesAshlands = new Prices();

		private static readonly List<ZDOID> s_wardIds = new List<ZDOID>();
		private static readonly List<ZDOID> s_scanIds = new List<ZDOID>();
		private static readonly List<ZDO> s_scanList = new List<ZDO>();
		private static readonly HashSet<ZDOID> s_scanSeen = new HashSet<ZDOID>();
		private static int s_scanIndex;
		private static bool s_scanning;
		private static float s_nextScan;

		private static readonly Dictionary<ZDOID, Stand> s_stands = new Dictionary<ZDOID, Stand>();
		private static readonly Dictionary<ZDOID, ChestState> s_chests = new Dictionary<ZDOID, ChestState>();
		// The wards switched off by the key in their data: ward -> position. Read by the aggravation patch on every call.
		private static readonly Dictionary<ZDOID, Vector3> s_off = new Dictionary<ZDOID, Vector3>();
		private static readonly List<ZDOID> s_offIds = new List<ZDOID>();

		private static readonly List<Vector3> s_peerPositions = new List<Vector3>();
		private static readonly List<ZDO> s_near = new List<ZDO>();
		private static readonly List<ItemDrop.ItemData> s_items = new List<ItemDrop.ItemData>();
		private static readonly Dictionary<string, int> s_counts = new Dictionary<string, int>();
		private static readonly Dictionary<string, string> s_names = new Dictionary<string, string>();
		private static string s_namesLanguage = "";
		private static Dictionary<string, string> s_signWords;
		private static readonly HashSet<string> s_logged = new HashSet<string>();
		private static float s_nextWardTick;
		private static float s_nextStandTick;
		private static readonly FaultLog s_faults = new FaultLog("DvergrTrade");
		private static int s_rayMask = -1;
		private static int s_boxMask = -1;
		private static readonly Vector3 s_chestHalf = new Vector3(0.9f, 0.5f, 0.7f);
		private static readonly Vector3 s_signHalf = new Vector3(0.45f, 0.6f, 0.15f);
		private static readonly float[] s_distances = { 2.5f, 3f, 3.5f, 4f, 5f };

		// Called from ServersidePlugin.Update while the mod is installed.
		public static void Tick()
		{
			if (!ZNet.instance || !ZNet.instance.IsServer() || ZDOMan.instance == null)
			{
				return;
			}
			bool enabled = Configuration.dvergrTradeEnabled.Value;
			// Switched off in the configuration, the wards that are off still come back on at their time.
			if (!enabled && s_off.Count == 0)
			{
				return;
			}
			if (!Ready())
			{
				return;
			}
			if (enabled)
			{
				ScanStep();
			}
			float now = Time.time;
			if (now >= s_nextWardTick)
			{
				s_nextWardTick = now + 2f;
				WardTick();
			}
			if (enabled && now >= s_nextStandTick)
			{
				s_nextStandTick = now + 1f;
				StandTick();
			}
		}

		// What the prefabs say: the ward's radius, the chest's size, which creatures are the dvergr's.
		private static bool Ready()
		{
			if (s_broken)
			{
				return false;
			}
			if (s_ready)
			{
				return true;
			}
			if (!ZNetScene.instance || ZNetScene.instance.m_prefabs == null || ZNetScene.instance.m_prefabs.Count == 0
				|| ObjectDB.instance == null || ObjectDB.instance.m_items == null || ObjectDB.instance.m_items.Count == 0)
			{
				return false;
			}
			GameObject ward = ZNetScene.instance.GetPrefab(WardPrefab);
			GameObject chest = ZNetScene.instance.GetPrefab(ChestPrefab);
			GameObject sign = ZNetScene.instance.GetPrefab(SignPrefab);
			Container container = chest ? chest.GetComponentInChildren<Container>(true) : null;
			PrivateArea area = ward ? ward.GetComponent<PrivateArea>() : null;
			if (!ward || !chest || !sign || !container || !area || !ward.GetComponent<ZNetView>() || !chest.GetComponent<ZNetView>() || !sign.GetComponent<ZNetView>())
			{
				s_broken = true;
				ServersidePlugin.logger.LogError($"DvergrTrade: the game has no {WardPrefab}, {ChestPrefab} or {SignPrefab} as expected (ward {(bool)ward}, chest {(bool)chest}, its container {(bool)container}, sign {(bool)sign}); the feature is off");
				return false;
			}
			s_wardHash = WardPrefab.GetStableHashCode();
			s_chestHash = ChestPrefab.GetStableHashCode();
			s_signHash = SignPrefab.GetStableHashCode();
			s_chestWidth = container.m_width;
			s_chestHeight = container.m_height;
			s_wardRadius = area.m_radius;
			s_campRadius = 2f * area.m_radius;
			foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
			{
				if (!prefab)
				{
					continue;
				}
				Character character = prefab.GetComponent<Character>();
				if (character && character.m_faction == Character.Faction.Dverger)
				{
					s_dvergr.Add(prefab.name.GetStableHashCode());
				}
			}
			s_ready = true;
			ServersidePlugin.logger.LogInfo($"DvergrTrade: ward {WardPrefab} {s_wardRadius:0.#} m, chest {ChestPrefab} {s_chestWidth}x{s_chestHeight}, {s_dvergr.Count} kind(s) of dvergr creature are calmed with the ward");
			return true;
		}
	}
}
