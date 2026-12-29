using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class AntiCheat
	{
		// ---- the combat rules -----------------------------------------------------------------------------------------------
		// Unhurt, Stamina, Damage and Skills (all Off by default), and the Items rule for the weapon in the hand. The game keeps none of it
		// where the server can see: health, stamina and skills are kept by the player's own game. What the server sees is what the game
		// sends: the character's data (health, stamina, what it holds and wears), the hits it sends to what it hits (a routed RPC with the
		// HitData: the damage, the skill and its level, the weapon's quality) and the hits the server's creatures land on it (Character.Damage
		// runs on the server for a player's character; the player's game applies them). Nothing here runs while all four rules and Items are Off.

		private static bool CombatOn()
		{
			return ModeOf(Rule.Unhurt) != Mode.Off || ModeOf(Rule.Stamina) != Mode.Off || ModeOf(Rule.Damage) != Mode.Off || ModeOf(Rule.Skills) != Mode.Off
				|| ModeOf(Rule.Hits) != Mode.Off || ModeOf(Rule.Armor) != Mode.Off;
		}

		private static readonly int s_rpcDamage = "RPC_Damage".GetStableHashCode();
		private static readonly int s_rpcHit = "Hit".GetStableHashCode();
		private static readonly int s_rpcApplyOperation = "RPC_ApplyOperation".GetStableHashCode();

		// A hit the server's creature landed on a player's character, kept for the evidence line (the health after it is filled in when it is judged).
		private class Taken
		{
			public float at;
			public string attacker;
			public float raw;
			public float expected;
			public float before;
			public float after = -1f;
			public bool blocked;
			public bool dodging;
		}

		// A hit the player's game sent to what it hit.
		private class Dealt
		{
			public float at;
			public string target;
			public Skills.SkillType skill;
			public float level;
			public int itemLevel;
			public float damage;
			public float stamina;
		}

		// A hit on a character waiting for the character's own data to come: judged when the data has come (Unhurt).
		private class Pending
		{
			public float at;
			public uint revision;
			public float before;
			public float max;
			public float raw;
			public float expected;
			public float least;
			public bool blocked;
			public bool dodging;
			public Taken entry;
		}

		private class Beat
		{
			public float at;
			public float stamina;
			public uint revision;
		}

		private class Fighter
		{
			public long user;
			public float seen;
			public readonly List<Pending> pending = new List<Pending>();
			public int streak;
			public float streakTotal;
			public readonly Queue<KeyValuePair<float, float>> armored = new Queue<KeyValuePair<float, float>>();
			public readonly List<float> clamps = new List<float>();
			public readonly List<Beat> attacks = new List<Beat>();
			public readonly List<Beat> ticks = new List<Beat>();
			public float lastAttack = -99f;
			public readonly Queue<Taken> taken = new Queue<Taken>();
			public readonly Queue<Dealt> dealt = new Queue<Dealt>();
			public readonly Dictionary<int, float> skillFound = new Dictionary<int, float>();
		}

		private static readonly Dictionary<long, Fighter> s_fighters = new Dictionary<long, Fighter>();
		private const int EvidenceKept = 24;
		private const int EvidenceShown = 8;
		private const int MaxPending = 32;
		private const float JudgeAfterSeconds = 1.5f;
		private const float JudgeUntilSeconds = 6f;
		private const float StaminaWindowSeconds = 20f;
		private const int MinTickSamples = 3;
		private const float SameAttackSeconds = 0.25f;
		private static float s_nextCombat;
		private static float s_nextCombatPlayers;

		private static Fighter FighterOf(ZNetPeer peer)
		{
			if (!s_fighters.TryGetValue(peer.m_uid, out Fighter f))
			{
				s_fighters[peer.m_uid] = f = new Fighter { user = peer.m_uid, seen = Time.time };
			}
			return f;
		}

		// A player the combat rules look at: ready, with a character of its own (made by its own game), not an admin, and a character that no other
		// game has written to.
		private static ZDO Fighting(ZNetPeer peer)
		{
			if (peer == null || !peer.IsReady() || peer.m_characterID.IsNone() || peer.m_characterID.UserID != peer.m_uid || AdminOf(peer) || CharacterTampered(peer))
			{
				return null;
			}
			return ZDOMan.instance.GetZDO(peer.m_characterID);
		}
	}
}
