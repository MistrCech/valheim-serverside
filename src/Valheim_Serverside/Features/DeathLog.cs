using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	/*
		One line per player death in <world>.deaths.log, with the cause the server can tell (docs/DEATHLOG.md has the rules).

		The player's game does not say why it died: Player.OnDeath sets "dead" in the character's ZDO and sends the routed RPC "OnDeath" to everybody;
		the cause (m_lastHit.m_hitType) goes only into the player's own stats. So the server reads it from what it does see:

		- the hits of its own things on the character (Character.Damage on the player's instance: creatures' attacks, projectiles, falling trees, ballistas),
		- the hits another player's game sends (the routed RPC_Damage from its connection to the victim's: PvP, a creature or a cart that game simulates)
		  and the death itself (the routed RPC "OnDeath"),
		- the character's ZDO, polled four times a second: where it is, its stamina and health, whether it is dead.

		A reader only: nothing is dropped, nothing is changed. Off, nothing of this runs (no patch is applied, no tick does anything).
	*/
	public partial class DeathLog : IFeature
	{
		public bool FeatureEnabled()
		{
			return Configuration.deathLogEnabled.Value;
		}

		private sealed class Sample
		{
			public float t;
			public Vector3 pos;
			public float health, stamina;
			public bool dead;
		}

		private enum Kind { Object, Creature, Player }

		private sealed class Hit
		{
			public float t;
			public Kind kind;
			public bool server;             // seen as Character.Damage on the server (not a player's RPC_Damage)
			public string by, byId, token;  // prefab or player name, account of a player, the creature's m_name
			public int level;
			public bool boss;
			public string hitType;
			public float fire, poison;
		}

		private sealed class State
		{
			public readonly List<Sample> samples = new List<Sample>();
			public readonly List<Hit> hits = new List<Hit>();
			public bool seen, wasDead, logged;
		}

		private const float PollSeconds = 0.25f;
		private const float KeepSamples = 6f, KeepHits = 30f;
		private const float DirectSeconds = 3f, FireSeconds = 8f, PoisonSeconds = 30f, RecentSeconds = 10f, FallWindow = 4f;
		private const float FallMetres = 6f, EdgeMetres = 10420f;

		private static readonly int s_rpcDamage = "RPC_Damage".GetStableHashCode();
		private static readonly int s_rpcOnDeath = "OnDeath".GetStableHashCode();
		private static readonly Dictionary<ZDOID, State> s_states = new Dictionary<ZDOID, State>();
		private static readonly HashSet<ZDOID> s_live = new HashSet<ZDOID>();
		private static readonly List<ZDOID> s_gone = new List<ZDOID>();
		private static float s_next;
		private static string s_path;
		private static readonly FaultLog s_faults = new FaultLog("Death log");

		private static bool On()
		{
			return Configuration.deathLogEnabled.Value && ZNet.instance != null && ZNet.instance.IsServer();
		}

		private static void Fault(Exception e)
		{
			s_faults.Warn(e);
		}

		// ---- people -------------------------------------------------------------------------------------------------------

		// The account id as the guard log writes it (AntiCheat.Who: <name> (<id>, character <n>)).
		private static string AccountOf(ZNetPeer peer)
		{
			return peer != null && peer.m_socket != null ? peer.m_socket.GetHostName() : "?";
		}

		// The peer's own character: the id carries the session of the game that plays it (what another game made says nothing about this one).
		private static bool Own(ZNetPeer peer)
		{
			return Peers.OwnsCharacter(peer);
		}

		private static ZNetPeer PeerOfCharacter(ZDOID id)
		{
			if (id.IsNone())
			{
				return null;
			}
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (peer != null && Own(peer) && peer.m_characterID == id)
				{
					return peer;
				}
			}
			return null;
		}

		private static State StateOf(ZDOID id)
		{
			if (!s_states.TryGetValue(id, out State state))
			{
				s_states[id] = state = new State();
			}
			return state;
		}
	}
}
