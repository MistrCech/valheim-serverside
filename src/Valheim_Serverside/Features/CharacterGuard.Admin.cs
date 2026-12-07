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
		// The console's `allow <name>`: lets in a character that was turned away (or is online and unknown).
		public static string Allow(string name)
		{
			if (!Configuration.characterGuardEnabled.Value || s_path == null)
			{
				return "the character guard is off";
			}
			// Still online (e.g. waiting for the kick): let it stay.
			ZNetPeer peer = AdminCommands.FindPlayer(name, out string problem);
			if (peer != null && s_sessions.TryGetValue(peer, out Session session) && session.id != 0L && !session.kicked)
			{
				session.kickAt = -1f;
				s_rejected.Remove(peer.m_playerName);
				Remember(session.id, peer.m_playerName, peer.m_socket.GetHostName(), "allowed by an admin", DateTime.UtcNow);
				AllowAsItIsNow(s_records[session.id]);
				return $"{peer.m_playerName} is allowed";
			}
			if (s_rejected.TryGetValue(name, out Record rejected))
			{
				s_rejected.Remove(name);
				s_records[rejected.id] = rejected;
				AllowAsItIsNow(rejected);
				ServersidePlugin.logger.LogInfo($"Character guard: {rejected.name} ({rejected.account}) allowed by an admin");
				return $"{rejected.name} is allowed; they can join again";
			}
			if (peer == null)
			{
				return problem + (s_rejected.Count > 0 ? $". Turned away this session: {string.Join(", ", s_rejected.Keys)}" : "");
			}
			return $"{peer.m_playerName} has not been checked yet; try again in a few seconds";
		}

		// A character an admin let in counts as it is now: what it wears and knows when it next leaves is the new reference.
		private static void AllowAsItIsNow(Record record)
		{
			record.reason = "allowed by an admin";
			record.wearing = null;
			record.progress = null;
			Save();
		}

		// The console's `characters`: who is online and how the guard sees them.
		public static string Describe()
		{
			if (!Configuration.characterGuardEnabled.Value || s_path == null)
			{
				return "the character guard is off";
			}
			List<string> parts = new List<string>();
			foreach (KeyValuePair<ZNetPeer, Session> kv in s_sessions)
			{
				string state = !kv.Value.decided ? "not checked yet"
					: kv.Value.kickAt >= 0f || kv.Value.kicked ? "being kicked"
					: s_records.TryGetValue(kv.Value.id, out Record r) ? "known: " + r.reason : "unknown";
				parts.Add($"{kv.Key.m_playerName}: {state}");
			}
			return $"{s_records.Count} known character(s) in {Path.GetFileName(s_path)}. Online: {(parts.Count > 0 ? string.Join("; ", parts) : "nobody")}"
				+ (s_rejected.Count > 0 ? $". Turned away: {string.Join(", ", s_rejected.Keys)}" : "");
		}

		// A restart is a save and then a stop that never calls Disconnect: note what everyone wears at every save
		// and at shutdown, so a change in the last minute before it is not taken for play elsewhere.
		[HarmonyPatch(typeof(ZNet), nameof(ZNet.Save))]
		public static class ZNet_Save_Patch
		{
			static void Prefix()
			{
				SnapshotOnServer("save");
			}
		}

		[HarmonyPatch(typeof(ZNet), nameof(ZNet.Shutdown))]
		public static class ZNet_Shutdown_Patch
		{
			static void Prefix()
			{
				SnapshotOnServer("shutdown");
			}
		}

		private static void SnapshotOnServer(string when)
		{
			try
			{
				if (!Configuration.characterGuardEnabled.Value || s_path == null || !ZNet.instance || !ZNet.instance.IsServer()
					|| ZDOMan.instance == null || !ObjectDB.instance || !RandEventSystem.instance)
				{
					return;
				}
				SnapshotAll();
			}
			catch (Exception e)
			{
				s_faults.Warn($"could not note what everyone wears at {when}", e);
			}
		}

		[HarmonyPatch(typeof(ZNet), "Disconnect")]
		public static class ZNet_Disconnect_Patch
		{
			// What the character wears and knows as it leaves; a different state on its return means it was played elsewhere.
			static void Prefix(ZNetPeer peer)
			{
				try
				{
					if (!ZNet.instance || !ZNet.instance.IsServer() || ZDOMan.instance == null || !ObjectDB.instance || !RandEventSystem.instance
						|| peer == null || !s_sessions.TryGetValue(peer, out Session session))
					{
						return;
					}
					if (session.decided && !session.kicked && s_records.ContainsKey(session.id))
					{
						Snapshot(peer, session);
						Save();
					}
				}
				catch (Exception e)
				{
					s_faults.Warn($"could not note what {peer?.m_playerName} wore when leaving", e);
				}
			}
		}
	}
}
