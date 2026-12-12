using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	/*
		A server-side check on the characters players join with.

		Valheim keeps a character on the player's own computer, and a vanilla client never sends its
		inventory to the server, so the server can neither read nor replace what a character carries.
		What it does see:
		- the character's id (the player ZDO's "playerID"), the same for that character on every world;
		- what the character wears and holds (VisEquipment: both hands, both back slots, chest, legs,
		  helmet, shoulders, utility, trinket), with the upgrade level of weapons;
		- the raids the character is ready for ("possibleEvents", which every client sends): the game
		  decides that from the items the character knows and the bosses it has beaten
		  (RandEventSystem.PlayerIsReadyForEvent), so it shows how far the character has come.

		Two checks follow from that:
		- a character this world has not seen before must be fresh: still ready for Eikthyr's raid
		  (it knows none of the Eikthyr-tier items) and wearing nothing beyond what a level 1 workbench
		  makes. A character brought in with progress from another world is kicked, or only logged.
		- a known character that comes back wearing something new past a level 1 workbench, or with other
		  progress than it had when it left, played somewhere else in between; that is logged, or kicked.
		  What it wears is noted every minute, at every save and at shutdown, so a restart is not a leave
		  the guard misses.

		"Known" is every character in this world's list, plus -- so that switching this on does not lock
		anyone out -- every character that has built something or owns a bed or a tombstone here. An
		admin can let a character in with the console command `allow <name>`.

		What a character carries in its inventory without wearing it stays invisible. This stops
		characters being imported with their progress; it cannot stop a known character from bringing
		materials in its bags.
	*/
	public partial class CharacterGuard : IFeature
	{
		public enum NewCharacterPolicy { Allow, RequireFresh }
		public enum Action { Ignore, Log, Kick }

		public bool FeatureEnabled()
		{
			return Configuration.characterGuardEnabled.Value;
		}

		private class Record
		{
			public long id;
			public string name = "";
			public string account = "";
			public string reason = "";
			public DateTime firstSeen, lastSeen;
			// What the character wore and which raids it was ready for when it last left; null if never seen leaving.
			public string[] wearing;
			public string[] progress;
		}

		private class Session
		{
			public float since;
			public float zdoSince = -1f;
			public bool decided;
			public long id;
			public float kickAt = -1f;
			public bool kicked;
			public float welcomeAt = -1f;
			// the forbidden-name check was made (once for a session)
			public bool nameChecked;
		}

		private static readonly Dictionary<long, Record> s_records = new Dictionary<long, Record>();
		private static readonly Dictionary<ZNetPeer, Session> s_sessions = new Dictionary<ZNetPeer, Session>();
		// Characters turned away this session, for `allow`: name -> record (not saved until allowed).
		private static readonly Dictionary<string, Record> s_rejected = new Dictionary<string, Record>(StringComparer.OrdinalIgnoreCase);
		private static HashSet<long> s_footprint;
		private static bool s_footprintStarted;
		private static string s_path;
		private static Dictionary<int, bool> s_advanced;
		private static HashSet<string> s_progressEvents;
		private static float s_nextTick;
		private static float s_nextSnapshot;
		// The known list could not be read: the guard stays off until the server restarts, and the file is left alone.
		private static bool s_failed;
		// At most 20 in a quarter of an hour, so a fault that repeats stays visible without flooding the log.
		private static readonly FaultLog s_faults = new FaultLog("Character guard");

		private const float SettleSeconds = 3f;
		private const float EventsWaitSeconds = 20f;
		private const float KickDelaySeconds = 8f;
		// After a new character is let in: its HUD is up by then and the guard's own decision is done.
		private const float WelcomeDelaySeconds = 6f;
		// How often what an online character wears and knows is taken as the reference for its return: a server
		// shutdown never calls ZNet.Disconnect, so the leave itself is not always seen.
		private const float SnapshotSeconds = 60f;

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

		// The item ledger needs the world's footprint and the known list even with the guard itself off.
		public static void EnsureFootprint()
		{
			if (s_failed)
			{
				return;
			}
			if (s_path == null)
			{
				try
				{
					Load();
				}
				catch (Exception e)
				{
					s_failed = true;
					ServersidePlugin.logger.LogError($"Character guard: could not read the known characters, so it stays off until the server restarts: {e}");
					GuardLog.Write($"Character guard: could not read the known characters ({e.GetType().Name}: {e.Message}), so it stays off until the server restarts");
					return;
				}
			}
			if (!s_footprintStarted)
			{
				s_footprintStarted = true;
				ServersidePlugin.instance.StartCoroutine(CollectFootprint());
			}
		}

		/*
			A character the world has not seen before and that is fresh: no builds, bed or tombstone here,
			not on the known list, still ready for Eikthyr's raid and wearing nothing advanced. What it
			carries then counts as nothing worth tracking. Anything unknown (the footprint still being
			collected, no raid list from the client yet) answers no.
		*/
		public static bool IsBrandNew(ZNetPeer peer, ZDO character, long id)
		{
			if (s_failed || s_footprint == null || s_footprint.Contains(id) || (s_records.TryGetValue(id, out Record known) && known.reason != "new and fresh")
				|| !peer.m_serverSyncedPlayerData.TryGetValue(RandEventSystem.PossibleEventsKey, out string events))
			{
				return false;
			}
			if (known != null && (DateTime.UtcNow - known.firstSeen).TotalMinutes > 10)
			{
				// Fresh when it was first seen, but it has been played here since: its bag is not empty any more.
				return false;
			}
			return FreshnessProblems(Wearing(character), events, true).Count == 0;
		}

		// The account (the connection's host name, as the admin list spells it) a character was last seen with, or null.
		internal static string NameOfCharacter(long id)
		{
			return s_records.TryGetValue(id, out Record record) && !string.IsNullOrEmpty(record.name) ? record.name : null;
		}

		internal static string AccountOf(long id)
		{
			return s_records.TryGetValue(id, out Record record) && !string.IsNullOrEmpty(record.account) ? record.account : null;
		}
	}
}
