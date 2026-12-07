using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class PortalLock
	{
		// Called from ServersidePlugin.Update while the mod is installed.
		public static void Tick()
		{
			if (!Configuration.portalLockEnabled.Value || Time.time < s_nextTick || !ZNet.instance || !ZNet.instance.IsServer() || ZDOMan.instance == null)
			{
				return;
			}
			s_nextTick = Time.time + 2f;
			if (!Ready())
			{
				return;
			}
			if (Time.time >= s_nextScan)
			{
				Scan();
			}
			Dictionary<long, ZNetPeer> peers = new Dictionary<long, ZNetPeer>();
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				peers[peer.m_uid] = peer;
			}
			foreach (KeyValuePair<long, ZDOID> gone in s_sent.Keys.Where(k => !peers.ContainsKey(k.Key)).ToList())
			{
				s_sent.Remove(gone);
			}
			foreach (string key in s_told.Keys.Where(k => !peers.ContainsKey(long.Parse(k.Substring(0, k.IndexOf('/'))))).ToList())
			{
				s_told.Remove(key);
			}
			foreach (string key in s_refusals.Keys.Where(k => !peers.ContainsKey(long.Parse(k.Substring(0, k.IndexOf('/'))))).ToList())
			{
				if (s_refusals[key].count > 0)
				{
					WriteRefusals(s_refusals[key]);
				}
				s_refusals.Remove(key);
			}
			s_logged.RemoveWhere(k => !k.StartsWith("pair/") && !peers.ContainsKey(long.Parse(k.Split('/')[1])));
			long server = ZDOMan.GetSessionID();

			// Who may use a portal has changed since its copy went out to a player: send it again, once.
			foreach (KeyValuePair<KeyValuePair<long, ZDOID>, Sent> sent in s_sent.ToList())
			{
				ZDO zdo = ZDOMan.instance.GetZDO(sent.Key.Value);
				if (zdo == null || !peers.TryGetValue(sent.Key.Key, out ZNetPeer peer))
				{
					s_sent.Remove(sent.Key);
					continue;
				}
				if (!peer.IsReady() || zdo.DataRevision > sent.Value.revision)
				{
					continue;
				}
				bool hide = !zdo.GetConnectionZDOID(ZDOExtraData.ConnectionType.Portal).IsNone() && !MayUse(zdo, peer);
				if (hide == sent.Value.hidden)
				{
					continue;
				}
				if (zdo.HasOwner() && zdo.GetOwner() != server)
				{
					zdo.SetOwner(server);
				}
				zdo.IncreaseDataRevision();
				if (s_logged.Add($"resend/{sent.Key.Key}/{zdo.m_uid}/{hide}"))
				{
					ServersidePlugin.logger.LogInfo($"Portal lock: the portal at {Where(zdo)} is sent again to {peer.m_playerName}: now {(hide ? "unconnected" : "connected")}");
				}
			}

			// A portal a player's game owns and that player may not manage goes back to the server.
			foreach (ZDOID id in WorldIndex.Portals)
			{
				ZDO zdo = ZDOMan.instance.GetZDO(id);
				if (zdo == null || !zdo.HasOwner() || zdo.GetOwner() == server)
				{
					continue;
				}
				if (peers.TryGetValue(zdo.GetOwner(), out ZNetPeer owner) && owner.IsReady() && !MayManage(zdo, owner))
				{
					zdo.SetOwner(server);
					zdo.IncreaseDataRevision();
					ServersidePlugin.logger.LogInfo($"Portal lock: the portal at {Where(zdo)} is the server's again ({owner.m_playerName} may not manage it)");
				}
			}

			// A player standing at a portal that they see unconnected for want of a place on a ward is told why.
			foreach (ZNetPeer peer in peers.Values)
			{
				ZDO character = peer.IsReady() && !peer.m_characterID.IsNone() ? ZDOMan.instance.GetZDO(peer.m_characterID) : null;
				if (character == null)
				{
					continue;
				}
				Vector3 at = character.GetPosition();
				foreach (KeyValuePair<KeyValuePair<long, ZDOID>, Sent> sent in s_sent.Where(s => s.Key.Key == peer.m_uid && s.Value.hidden).ToList())
				{
					ZDO zdo = ZDOMan.instance.GetZDO(sent.Key.Value);
					if (zdo != null && Near(zdo, at))
					{
						Say(peer, zdo, "private", Configuration.portalLockMessage.Value);
					}
				}
				foreach (KeyValuePair<ZDOID, float> unlinked in s_unlinked.Where(u => Time.time - u.Value < 20f).ToList())
				{
					ZDO zdo = ZDOMan.instance.GetZDO(unlinked.Key);
					if (zdo != null && Near(zdo, at) && Manages(zdo, PlayerId(peer)))
					{
						Say(peer, zdo, "unlinked", Configuration.portalLockPairingMessage.Value);
					}
				}
			}
			foreach (ZDOID gone in s_unlinked.Where(u => Time.time - u.Value > 60f).Select(u => u.Key).ToList())
			{
				s_unlinked.Remove(gone);
			}
		}

		private static bool Near(ZDO portal, Vector3 at)
		{
			Vector3 p = portal.GetPosition();
			float dx = p.x - at.x;
			float dz = p.z - at.z;
			return dx * dx + dz * dz <= 16f && Mathf.Abs(p.y - at.y) < 8f;
		}

		// At most once a quarter of an hour per player and portal.
		private static void Say(ZNetPeer peer, ZDO portal, string kind, string message)
		{
			string key = $"{peer.m_uid}/{portal.m_uid}/{kind}";
			if (string.IsNullOrEmpty(message) || (s_told.TryGetValue(key, out float last) && Time.time - last < 900f))
			{
				return;
			}
			s_told[key] = Time.time;
			PlayerMessages.Show(peer.m_uid, MessageHud.MessageType.Center, message);
			if (s_logged.Add($"told/{key}"))
			{
				ServersidePlugin.logger.LogInfo($"Portal lock: {peer.m_playerName} is told at the portal at {Where(portal)} ({kind})");
			}
		}

		// A player-built portal in a keep-clear place is not given a public name.
		private static bool RefuseKeepClear(ZNetPeer peer, ZDO portal, string tag)
		{
			if (!IsPublicName(tag) || portal.GetLong(ZDOVars.s_creator, 0L) == 0L)
			{
				return false;
			}
			string near = KeepClearNear(portal.GetPosition());
			if (near == null)
			{
				return false;
			}
			if (s_logged.Add($"rpc/{peer.m_uid}/{portal.m_uid}/keepclear"))
			{
				ServersidePlugin.logger.LogInfo($"Portal lock: {peer.m_playerName} may not give the portal at {Where(portal)} a public name ('{tag}'): it stands within {KeepClearRadius:0.#} m of {near}; not passed on");
			}
			string message = Configuration.portalLockKeepClearMessage.Value ?? "";
			try
			{
				message = string.Format(message, KeepClearRadius.ToString("0.#"));
			}
			catch (FormatException)
			{
				// a stray brace in the configured text: show it as written
			}
			Say(peer, portal, "keepclear", message);
			return true;
		}

		private static void Refuse(ZNetPeer peer, ZDO portal, string what)
		{
			if (s_logged.Add($"rpc/{peer.m_uid}/{portal.m_uid}"))
			{
				ServersidePlugin.logger.LogInfo($"Portal lock: {peer.m_playerName} may not {what} of the portal at {Where(portal)}; not passed on");
			}
			Say(peer, portal, "private", Configuration.portalLockMessage.Value);
		}

		private class Refusals
		{
			public string line;
			public float last = float.MinValue;
			public int count;
		}

		/*
			Protect: a refused hit or removal. The log and <world>.guard.log get a line at most once a minute per player, portal and kind,
			with how many there were since the last one (the rest when the player leaves); the player is told as at a private portal.
		*/
		private static void RefuseTakeDown(ZNetPeer peer, ZDO portal, ZDO holder, string what)
		{
			string key = $"{peer.m_uid}/{portal.m_uid}/{what}";
			if (!s_refusals.TryGetValue(key, out Refusals r))
			{
				string by = holder == portal ? "the ward over it" : $"the ward over its other end at {Where(holder)}";
				s_refusals[key] = r = new Refusals { line = $"{Clean(peer.m_playerName)} ({PlayerId(peer)}) tried to {what} {NameOf(portal)} at {Where(portal)}, which {by} protects" };
			}
			r.count++;
			if (Time.time - r.last >= 60f)
			{
				WriteRefusals(r);
			}
			Say(peer, portal, "protected", Configuration.portalLockProtectMessage.Value);
		}

		private static void WriteRefusals(Refusals r)
		{
			string line = $"{r.line} [{r.count}x since the last line] -- refused";
			r.count = 0;
			r.last = Time.time;
			ServersidePlugin.logger.LogInfo("Portal lock: " + line);
			GuardLog.Write("portal lock: " + line);
		}

		// A player's name goes into a log line: no line breaks or other control characters, or a name could forge a line.
		private static string Clean(string name)
		{
			if (string.IsNullOrEmpty(name))
			{
				return "?";
			}
			char[] c = name.ToCharArray();
			for (int i = 0; i < c.Length; i++)
			{
				if (char.IsControl(c[i]))
				{
					c[i] = ' ';
				}
			}
			return new string(c);
		}

		private static string NameOf(ZDO zdo)
		{
			return ZNetScene.instance.GetPrefab(zdo.GetPrefab())?.name ?? "#" + zdo.GetPrefab();
		}

		private static string Where(ZDO zdo)
		{
			Vector3 p = zdo.GetPosition();
			return $"{p.x:0},{p.z:0}";
		}

		private static void Fault(Exception e)
		{
			if (s_errors++ < 20)
			{
				ServersidePlugin.logger.LogWarning($"Portal lock: {e}");
			}
		}
	}
}
