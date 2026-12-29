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
		// ---- the tick -----------------------------------------------------------------------------------------------------

		// Called from ServersidePlugin.Update while the mod is installed.
		public static void Tick()
		{
			if (!Configuration.antiCheatEnabled.Value || ZNet.instance == null || !ZNet.instance.IsServer() || ZNet.World == null
				|| ZDOMan.instance == null || ZNetScene.instance == null || ZNetScene.instance.m_prefabs == null || ZNetScene.instance.m_prefabs.Count == 0
				|| !ObjectDB.instance || ObjectDB.instance.m_items == null || ObjectDB.instance.m_items.Count == 0)
			{
				return;
			}
			if (!s_fed)
			{
				return;
			}
			RunKicks();
			try
			{
				Characters();
				Toughened();
				Alterations();
				Rolls();
			}
			catch (Exception e)
			{
				Fault(e);
			}
			Look();
			if (Time.time >= s_nextCombat && CombatOn())
			{
				s_nextCombat = Time.time + 0.5f;
				try
				{
					CombatTick();
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
			if (Time.time >= s_nextPlayers)
			{
				s_nextPlayers = Time.time + 2f;
				try
				{
					Players();
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
			if (Time.time >= s_nextFlush)
			{
				s_nextFlush = Time.time + 5f;
				Flush(false);
			}
			if (Time.time >= s_nextPrune)
			{
				s_nextPrune = Time.time + 300f;
				Prune();
			}
		}

		private static void Look()
		{
			int budget = 400;
			System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
			while (s_born.Count > 0 && budget-- > 0 && Time.time - s_born.Peek().at >= LookAfterSeconds)
			{
				Born born = s_born.Dequeue();
				try
				{
					Judge(born);
				}
				catch (Exception e)
				{
					Fault(e);
				}
				if (watch.ElapsedMilliseconds >= 3)
				{
					break;
				}
			}
		}

		// A game that wrote to the character of another game: nothing in the game does that.
		private static void Characters()
		{
			int budget = 20;
			while (s_characterWrites.Count > 0 && budget-- > 0)
			{
				KeyValuePair<long, ZDOID> write = s_characterWrites.Dequeue();
				ZNetPeer writer = ZNet.instance.GetPeer(write.Key);
				if (writer == null || AdminOf(writer))
				{
					continue;
				}
				ZDO target = ZDOMan.instance.GetZDO(write.Value);
				Hit(Rule.Forged, write.Key, writer, null, "Player", "it wrote to the character of another game, which nothing in the game does", target != null ? target.GetPosition() : writer.m_refPos);
			}
		}

		// A character that another game has written to stays out of the rules for as long as it exists: what the other game put in it (the fly
		// switch, a position, a player id) stays in it too, because the server keeps the newest revision of an object and the one who wrote may
		// have made theirs the newest for good. The one who wrote is acted on (Forged); the one written to must not be.
		private static bool CharacterTampered(ZNetPeer peer)
		{
			return peer != null && s_characterTampered.ContainsKey(peer.m_characterID);
		}

		private static void Players()
		{
			bool fly = ModeOf(Rule.Fly) != Mode.Off;
			bool teleport = ModeOf(Rule.Teleport) != Mode.Off;
			bool speed = ModeOf(Rule.Speed) != Mode.Off;
			bool identity = ModeOf(Rule.Identity) != Mode.Off;
			bool vitals = ModeOf(Rule.Vitals) != Mode.Off;
			bool worn = ModeOf(Rule.CheatItem) != Mode.Off;
			bool ghost = ModeOf(Rule.Ghost) != Mode.Off;
			bool quality = ModeOf(Rule.Quality) != Mode.Off;
			if (!fly && !teleport && !speed && !identity && !vitals && !worn && !ghost && !quality)
			{
				return;
			}
			foreach (ZNetPeer peer in ZNet.instance.GetPeers().ToList())
			{
				if (!peer.IsReady() || peer.m_characterID.IsNone() || AdminOf(peer))
				{
					continue;
				}
				if (peer.m_characterID.UserID != peer.m_uid)
				{
					// The character of a player is made by the game that plays it, so its id carries that game's session.
					if (identity)
					{
						Hit(Rule.Identity, peer.m_uid, peer, null, "Player", $"it names the character of the game with session {peer.m_characterID.UserID} as its own", peer.m_refPos);
					}
					continue;
				}
				ZDO character = ZDOMan.instance.GetZDO(peer.m_characterID);
				if (character == null || CharacterTampered(peer))
				{
					continue;
				}
				if (fly && character.GetBool(ZDOVars.s_debugFly))
				{
					Hit(Rule.Fly, peer.m_uid, peer, null, "Player", "the debug fly of the game is switched on", character.GetPosition());
				}
				if (vitals)
				{
					Vitals(peer, character);
				}
				if (worn)
				{
					Worn(peer, character);
				}
				if (quality)
				{
					WornQuality(peer, character);
				}
				if (ghost)
				{
					Ghost(peer, character);
				}
				if (teleport || speed)
				{
					Moved(peer, character);
				}
			}
			if (s_tracks.Count > 64)
			{
				foreach (long user in s_tracks.Keys.Where(u => ZNet.instance.GetPeer(u) == null).ToList())
				{
					s_tracks.Remove(user);
				}
			}
		}

		// What is kept for players who have left: after five minutes, when nothing of theirs is waiting to be judged.
		private static void Prune()
		{
			foreach (long user in s_who.Keys.Where(u => ZNet.instance.GetPeer(u) == null && !s_waiting.ContainsKey(u)).ToList())
			{
				s_who.Remove(user);
				s_plants.Remove(user);
				s_bursts.Remove(user);
				s_tracks.Remove(user);
				s_strikes.Remove(user);
				s_adminAt.Remove(user);
			}
			PruneTraces();
			foreach (long user in s_rolling.Keys.Where(u => ZNet.instance.GetPeer(u) == null).ToList())
			{
				s_rolling.Remove(user);
			}
			foreach (long user in s_vitalLooks.Keys.Where(u => ZNet.instance.GetPeer(u) == null).ToList())
			{
				s_vitalLooks.Remove(user);
			}
			foreach (long user in s_adminAt.Keys.Where(u => ZNet.instance.GetPeer(u) == null).ToList())
			{
				s_adminAt.Remove(user);
			}
			// the stamina samples and plant groups are kept for every connection that sent object data, admins' too
			foreach (long user in s_serial.Keys.Concat(s_stamina.Keys).Concat(s_chains.Keys).Distinct().Where(u => ZNet.instance.GetPeer(u) == null && !s_waiting.ContainsKey(u)).ToList())
			{
				s_stamina.Remove(user);
				s_serial.Remove(user);
				s_chains.Remove(user);
			}
			foreach (long user in s_fighters.Keys.Where(u => ZNet.instance.GetPeer(u) == null).ToList())
			{
				s_fighters.Remove(user);
			}
			foreach (long user in s_kicked.Where(kv => Time.time - kv.Value > KickMemorySeconds).Select(kv => kv.Key).ToList())
			{
				s_kicked.Remove(user);
			}
			foreach (ZDOID id in s_characterTampered.Keys.Where(id => ZDOMan.instance.GetZDO(id) == null).ToList())
			{
				s_characterTampered.Remove(id);
			}
			if (s_rate.Count > 2000)
			{
				s_rate.Clear();
			}
		}

		// The console sent a player to `to` (AdminCommands.Teleport): for a minute, their character's moves while it is within 50 m of
		// there are not judged (Teleport, Speed). The game's own teleport puts the character there after 2 s and onto the ground after 8 to 15.
		public static void ServerMoved(long user, Vector3 to)
		{
			foreach (long gone in s_serverMoves.Keys.Where(u => s_serverMoves[u].All(m => Time.time - m.Value > ServerMoveSeconds)).ToList())
			{
				s_serverMoves.Remove(gone);
			}
			if (!s_serverMoves.TryGetValue(user, out List<KeyValuePair<Vector3, float>> sent))
			{
				s_serverMoves[user] = sent = new List<KeyValuePair<Vector3, float>>();
			}
			sent.Add(new KeyValuePair<Vector3, float>(to, Time.time));
		}

		// Where the character was two seconds ago and where it is. A jump of hundreds of metres in a moment is a teleport, which in the game
		// is a portal (in the middle of the base or at a dungeon's door), a dungeon, or a respawn (a new character object). A run that
		// is faster than anything the game offers (the fastest ship under a good wind is about 15 m/s) is only counted if it lasts.
		private static void Moved(ZNetPeer peer, ZDO character)
		{
			Vector3 now = character.GetPosition();
			long user = peer.m_uid;
			s_tracks.TryGetValue(user, out Track before);
			Track track = new Track { pos = now, at = Time.time, id = character.m_uid, fast = 0 };
			if (s_serverMoves.TryGetValue(user, out List<KeyValuePair<Vector3, float>> sent))
			{
				// The server sent this player there: the jump, and the drop onto the ground some seconds later, are not theirs.
				// Every spot sent in the last minute counts, as the game takes the first of several sent at once and refuses the rest.
				sent.RemoveAll(m => Time.time - m.Value > ServerMoveSeconds);
				if (sent.Count == 0)
				{
					s_serverMoves.Remove(user);
				}
				else if (sent.Any(m => new Vector2(now.x - m.Key.x, now.z - m.Key.z).magnitude < ServerMoveMetres))
				{
					s_tracks[user] = track;
					return;
				}
			}
			if (before.id == character.m_uid && before.at > 0f)
			{
				float seconds = Time.time - before.at;
				if (seconds >= 1f && seconds <= 8f)
				{
					float metres = Vector3.Distance(before.pos, now);
					float flat = new Vector2(now.x - before.pos.x, now.z - before.pos.z).magnitude;
					if (Character.InInterior(before.pos) || Character.InInterior(now))
					{
						// into or out of a dungeon, or inside one
					}
					else if (metres > Configuration.antiCheatTeleportMetres.Value)
					{
						if (!PortalNear(before.pos) && !PortalNear(now))
						{
							Hit(Rule.Teleport, user, peer, null, "Player", $"{metres:0} m in {seconds:0.#} s, from {At(before.pos)}, with no portal at either end", now);
						}
					}
					else if (flat / seconds > Configuration.antiCheatSpeedLimit.Value)
					{
						track.fast = before.fast + 1;
						if (track.fast >= 2)
						{
							Hit(Rule.Speed, user, peer, null, "Player", $"{flat / seconds:0} m/s for {track.fast * seconds:0} s (the limit is {Configuration.antiCheatSpeedLimit.Value:0})", now);
						}
					}
				}
			}
			s_tracks[user] = track;
		}

		private static bool PortalNear(Vector3 at)
		{
			foreach (List<ZDO> list in ZDOMan.instance.m_portalObjects.Values)
			{
				foreach (ZDO portal in list)
				{
					Vector3 p = portal.GetPosition();
					if ((p.x - at.x) * (p.x - at.x) + (p.z - at.z) * (p.z - at.z) < 20f * 20f)
					{
						return true;
					}
				}
			}
			return false;
		}
	}
}
