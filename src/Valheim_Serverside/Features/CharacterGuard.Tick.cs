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
	public partial class CharacterGuard
	{
		// Called from ServersidePlugin.Update while the mod is installed.
		public static void Tick()
		{
			if (!Configuration.characterGuardEnabled.Value || !ZNet.instance || !ZNet.instance.IsServer() || ZNet.World == null
				|| ZDOMan.instance == null || !ObjectDB.instance || !RandEventSystem.instance || Time.time < s_nextTick)
			{
				return;
			}
			s_nextTick = Time.time + 1f;
			EnsureFootprint();
			if (s_failed)
			{
				return;
			}
			foreach (ZNetPeer peer in ZNet.instance.GetPeers().ToList())
			{
				try
				{
					if (!peer.IsReady())
					{
						continue;
					}
					if (!s_sessions.TryGetValue(peer, out Session session))
					{
						s_sessions[peer] = session = new Session { since = Time.time };
					}
					if (session.kickAt >= 0f && Time.time >= session.kickAt)
					{
						session.kickAt = -1f;
						session.kicked = true;
						ServersidePlugin.logger.LogInfo($"Character guard: kicking {peer.m_playerName}");
						ZNet.instance.InternalKick(peer);
					}
					if (!session.decided && s_footprint != null)
					{
						TryDecide(peer, session);
					}
					if (session.welcomeAt >= 0f && Time.time >= session.welcomeAt)
					{
						session.welcomeAt = -1f;
						Welcome(peer);
					}
				}
				catch (Exception e)
				{
					s_faults.Warn($"could not check {peer.m_playerName}", e);
				}
			}
			foreach (ZNetPeer gone in s_sessions.Keys.Where(p => !ZNet.instance.GetPeers().Contains(p)).ToList())
			{
				s_sessions.Remove(gone);
			}
			if (Time.time >= s_nextSnapshot)
			{
				SnapshotAll();
			}
		}

		// Every online character's reference for its return, written down if it changed.
		private static void SnapshotAll()
		{
			s_nextSnapshot = Time.time + SnapshotSeconds;
			bool changed = false;
			foreach (KeyValuePair<ZNetPeer, Session> kv in s_sessions)
			{
				try
				{
					changed |= Snapshot(kv.Key, kv.Value);
				}
				catch (Exception e)
				{
					s_faults.Warn($"could not note what {kv.Key.m_playerName} wears", e);
				}
			}
			if (changed)
			{
				Save();
			}
		}

		// What the character wears and knows now, as the reference for its return. True if that changed.
		private static bool Snapshot(ZNetPeer peer, Session session)
		{
			if (!session.decided || session.kicked || session.kickAt >= 0f || !s_records.TryGetValue(session.id, out Record record))
			{
				return false;
			}
			ZDO character = Peers.Character(peer);
			if (character == null || character.GetLong(ZDOVars.s_playerID, 0L) != session.id)
			{
				return false;
			}
			string[] wearing = Wearing(character);
			string[] progress = peer.m_serverSyncedPlayerData.TryGetValue(RandEventSystem.PossibleEventsKey, out string events) ? Progress(events) : record.progress;
			bool changed = record.wearing == null || !record.wearing.SequenceEqual(wearing)
				|| (progress != null && (record.progress == null || !record.progress.SequenceEqual(progress)));
			record.wearing = wearing;
			record.progress = progress;
			record.lastSeen = DateTime.UtcNow;
			return changed;
		}

		private static void TryDecide(ZNetPeer peer, Session session)
		{
			ZDO character = Peers.Character(peer);
			long id = character != null ? character.GetLong(ZDOVars.s_playerID, 0L) : 0L;
			if (id == 0L)
			{
				return;
			}
			// A name this server does not allow: before anything about what the character wears or knows.
			if (!session.nameChecked)
			{
				session.nameChecked = true;
				if (NameTurnsAway(peer, session, id))
				{
					return;
				}
			}
			// The client fills in what the character wears right after it spawns; give it a moment.
			if (session.zdoSince < 0f)
			{
				session.zdoSince = Time.time;
			}
			bool haveEvents = peer.m_serverSyncedPlayerData.TryGetValue(RandEventSystem.PossibleEventsKey, out string events);
			if (Time.time - session.zdoSince < SettleSeconds || (!haveEvents && Time.time - session.zdoSince < EventsWaitSeconds))
			{
				return;
			}
			session.decided = true;
			session.id = id;

			string account = peer.m_socket.GetHostName();
			string[] wearing = Wearing(character);
			string[] progress = haveEvents ? Progress(events) : null;
			string name = peer.m_playerName;
			DateTime now = DateTime.UtcNow;

			if (Configuration.characterGuardExemptAdmins.Value && ZNet.instance.IsAdmin(account))
			{
				Remember(id, name, account, "admin", now);
				return;
			}

			if (!haveEvents)
			{
				// Every game sends the list within seconds of its character. Without it what the character has done cannot be compared.
				Action missing = Configuration.characterGuardMissingProgress.Value;
				Act(peer, session, missing,
					$"{name} ({account}) sent no list of the raids its character is ready for within {EventsWaitSeconds:0} s, which every game sends: its progress cannot be checked",
					Configuration.characterGuardNewMessage.Value);
				if (missing == Action.Kick)
				{
					return;
				}
			}

			if (s_records.TryGetValue(id, out Record known))
			{
				List<string> changes = Changes(known, wearing, progress);
				// The id is the game's own word. A character file moved to another account is honest; an id borrowed to pass
				// for its owner (wards and beds go by it) looks the same, so it is written down and nothing more.
				if (!string.IsNullOrEmpty(known.account) && known.account != account)
				{
					string line = $"{Peers.CleanName(name)} ({account}) joined with character {id}, last seen here with another account ({known.account}) as {known.name}";
					ServersidePlugin.logger.LogInfo("Character guard: " + line);
					GuardLog.Write(line);
				}
				known.name = name;
				known.account = account;
				known.lastSeen = now;
				Save();
				if (changes.Count > 0)
				{
					if (Configuration.characterGuardChangedAway.Value == Action.Kick)
					{
						s_rejected[name] = known;
					}
					Act(peer, session, Configuration.characterGuardChangedAway.Value,
						$"{name} ({account}) came back changed since leaving this world: {string.Join("; ", changes)}",
						Configuration.characterGuardChangedMessage.Value);
				}
				return;
			}
			if (s_footprint.Contains(id))
			{
				Remember(id, name, account, "built or slept here before", now);
				return;
			}

			List<string> reasons = FreshnessProblems(wearing, events, haveEvents);
			if (reasons.Count == 0 || Configuration.characterGuardNewCharacters.Value == NewCharacterPolicy.Allow)
			{
				Remember(id, name, account, reasons.Count == 0 ? "new and fresh" : "new, allowed with progress", now);
				if (reasons.Count == 0)
				{
					ItemLedger.FoundFresh(id);
				}
				ScheduleWelcome(session);
				if (reasons.Count > 0)
				{
					ServersidePlugin.logger.LogInfo($"Character guard: new character {name} ({account}) let in with progress: {string.Join("; ", reasons)}");
				}
				return;
			}
			string what = $"new character {name} ({account}) has progress from elsewhere: {string.Join("; ", reasons)}";
			Action action = Configuration.characterGuardNewCharacterAction.Value;
			if (action == Action.Kick)
			{
				s_rejected[name] = new Record { id = id, name = name, account = account, firstSeen = now, lastSeen = now };
			}
			else
			{
				// Logged once; from now on it is a known character.
				Remember(id, name, account, "new with progress, only logged", now);
				ScheduleWelcome(session);
			}
			Act(peer, session, action, what, Configuration.characterGuardNewMessage.Value);
		}

		private static void ScheduleWelcome(Session session)
		{
			if (Configuration.welcomeEnabled.Value)
			{
				session.welcomeAt = Time.time + WelcomeDelaySeconds;
			}
		}

		// The greeting for a character new to this world; a kicked one gets its kick message instead.
		private static void Welcome(ZNetPeer peer)
		{
			string title = Configuration.welcomeTitle.Value;
			if (!string.IsNullOrWhiteSpace(title))
			{
				PlayerMessages.Show(peer.m_uid, MessageHud.MessageType.Center, title.Trim());
			}
			foreach (string line in (Configuration.welcomeLines.Value ?? "").Split('|').Select(l => l.Trim()).Where(l => l.Length > 0))
			{
				PlayerMessages.Show(peer.m_uid, MessageHud.MessageType.TopLeft, line);
			}
			ServersidePlugin.logger.LogInfo($"Character guard: welcomed {peer.m_playerName}");
		}

		private static void Act(ZNetPeer peer, Session session, Action action, string what, string message)
		{
			if (action == Action.Ignore)
			{
				return;
			}
			GuardLog.Write(what + (action == Action.Kick ? ": kicked" : ""));
			if (action == Action.Log)
			{
				ServersidePlugin.logger.LogWarning("Character guard: " + what);
				return;
			}
			// A vanilla client shows this in the middle of the screen; the kick follows when it has been held, so it can be read.
			float delay = Mathf.Max(KickDelaySeconds, PlayerMessages.Show(peer.m_uid, MessageHud.MessageType.Center, message));
			ServersidePlugin.logger.LogWarning($"Character guard: {what}. Kicking in {delay:0} s; `allow {peer.m_playerName}` in the console lets this character in.");
			session.kickAt = Time.time + delay;
		}

		private static void Remember(long id, string name, string account, string reason, DateTime now)
		{
			if (!s_records.TryGetValue(id, out Record record))
			{
				s_records[id] = record = new Record { id = id, firstSeen = now, reason = reason };
				ServersidePlugin.logger.LogInfo($"Character guard: {name} ({account}) is now known: {reason}");
				GuardLog.Write($"{name} ({account}, character {id}) is now known: {reason}");
			}
			record.name = name;
			record.account = account;
			record.lastSeen = now;
			Save();
		}
	}
}
