using FeaturesLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class Decay
	{
		// ---- what the world's prefabs say -------------------------------------------------------------------------------

		private static bool Ready()
		{
			if (s_wardRadius == null && ZNetScene.instance && ZNetScene.instance.m_prefabs != null && ZNetScene.instance.m_prefabs.Count > 0)
			{
				Dictionary<int, float> wards = new Dictionary<int, float>();
				HashSet<int> bench = new HashSet<int>(), holders = new HashSet<int>(), portals = new HashSet<int>(), ships = new HashSet<int>(), containers = new HashSet<int>();
				HashSet<int> notPieces = new HashSet<int>();
				Dictionary<int, bool> tameable = new Dictionary<int, bool>();
				HashSet<int> crops = new HashSet<int>();
				foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
				{
					if (!prefab || !prefab.GetComponent<ZNetView>())
					{
						continue;
					}
					int hash = prefab.name.GetStableHashCode();
					if (!prefab.GetComponentInChildren<global::Piece>(true))
					{
						notPieces.Add(hash);
					}
					PrivateArea area = prefab.GetComponent<PrivateArea>();
					if (area && area.m_ownerFaction == Character.Faction.Players)
					{
						wards[hash] = area.m_radius;
					}
					if (prefab.name == "piece_workbench")
					{
						bench.Add(hash);
					}
					if (prefab.GetComponent<Container>())
					{
						containers.Add(hash);
					}
					if (prefab.GetComponent<Container>() || prefab.GetComponent<Bed>() || prefab.GetComponent<CraftingStation>())
					{
						holders.Add(hash);
					}
					if (prefab.GetComponent<TeleportWorld>())
					{
						portals.Add(hash);
					}
					if (prefab.GetComponent<Ship>() || prefab.GetComponent<Vagon>())
					{
						ships.Add(hash);
					}
					if (prefab.GetComponent<Tameable>())
					{
						Character character = prefab.GetComponent<Character>();
						tameable[hash] = character && character.m_tamed;
					}
					if (WorldIndex.IsCrop(prefab))
					{
						crops.Add(hash);
					}
				}
				s_tameable = tameable;
				s_crops = crops;
				s_holders = holders;
				s_bench = bench;
				s_portals = portals;
				s_ships = ships;
				s_containers = containers;
				s_notPieces = notPieces;
				s_wardRadius = wards;
			}
			return s_wardRadius != null && ZDOMan.instance != null && ZNet.World != null;
		}

		private static long PlayerId(ZNetPeer peer)
		{
			return Peers.PlayerId(peer);
		}

		private static int PermittedKey(int i)
		{
			while (s_permittedKeys.Count <= i)
			{
				s_permittedKeys.Add(("pu_id" + s_permittedKeys.Count).GetStableHashCode());
			}
			return s_permittedKeys[i];
		}

		// A piece's full health as its game reckons it: the prefab's, raised by the world level.
		internal static float MaxHealthOf(int prefab)
		{
			return MaxHealth(prefab);
		}

		private static float MaxHealth(int prefab)
		{
			if (!s_maxHealth.TryGetValue(prefab, out float health))
			{
				WearNTear wnt = ZNetScene.instance.GetPrefab(prefab)?.GetComponent<WearNTear>();
				health = wnt ? wnt.m_health : 0f;
				if (health > 0f && Game.m_worldLevel > 0 && Game.instance != null)
				{
					health += Game.m_worldLevel * Game.instance.m_worldLevelPieceHPMultiplier * health;
				}
				s_maxHealth[prefab] = health;
			}
			return health;
		}

		// ---- activity ---------------------------------------------------------------------------------------------------

		// A player the server has not seen: the clock starts now, so nothing is taken down because decay was switched on.
		private static Person Known(long id)
		{
			if (!s_people.TryGetValue(id, out Person person))
			{
				s_people[id] = person = new Person { id = id, lastActive = Now() };
				s_dirty = true;
			}
			return person;
		}

		private static bool IsExempt(long id)
		{
			return s_exempt.Contains(id) || (Configuration.decayExemptAdmins.Value && s_people.TryGetValue(id, out Person person) && person.admin);
		}

		// When the player was last active, as far as their own things go. For one who is exempt: a time so far ahead that
		// nothing they built ever starts to decay.
		private static DateTime Activity(long id)
		{
			return IsExempt(id) ? Now().AddYears(100) : Known(id).lastActive;
		}

		// When the player was last really active, whoever they are (an exempt guest on someone else's ward counts as the guest they are).
		private static DateTime RealActivity(long id)
		{
			return Known(id).lastActive;
		}

		// The builder's own exemption holds for their ward, workbench and pieces; a guest on a ward's list counts for what they do.
		private static DateTime KeeperActivity(long creator, long keeper)
		{
			return keeper == creator ? Activity(keeper) : RealActivity(keeper);
		}

		private static void Track()
		{
			s_nextTrack = Time.time + TrackSeconds;
			double needed = Math.Max(0f, Configuration.decayActiveMinutes.Value) * 60.0;
			DateTime now = Now();
			HashSet<ZNetPeer> present = new HashSet<ZNetPeer>();
			List<KeyValuePair<ZNetPeer, long>> toTell = new List<KeyValuePair<ZNetPeer, long>>();
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (!peer.IsReady())
				{
					continue;
				}
				// A player between two characters (dead, waiting to respawn) keeps the time they have been in the game.
				present.Add(peer);
				long id = PlayerId(peer);
				if (id == 0L)
				{
					continue;
				}
				if (!s_sessions.TryGetValue(peer, out Session session) || session.player != id)
				{
					s_sessions[peer] = session = new Session { since = Time.time, player = id };
				}
				Person person = Known(id);
				string name = Peers.CleanName(peer.m_playerName);
				if (!string.IsNullOrEmpty(peer.m_playerName) && person.name != name)
				{
					person.name = name;
					s_dirty = true;
				}
				// An admin stays one once seen: another player holding the same character id (a copied character file) must not take the exemption away.
				if (!person.admin && peer.m_socket != null && ZNet.instance.IsAdmin(peer.m_socket.GetHostName()))
				{
					person.admin = true;
					s_dirty = true;
				}
				// Active: in the game long enough in one go. An away date in the future (`decay away`) is not pulled back by a login.
				if (Time.time - session.since >= needed && person.lastActive < now.AddSeconds(-60))
				{
					person.lastActive = now;
					s_dirty = true;
				}
				if (!session.told && Time.time - session.since >= TellAfterSeconds && Configuration.decayLoginMessage.Value)
				{
					session.told = true;
					toTell.Add(new KeyValuePair<ZNetPeer, long>(peer, id));
				}
			}
			foreach (ZNetPeer gone in s_sessions.Keys.Where(p => !present.Contains(p)).ToList())
			{
				s_sessions.Remove(gone);
			}
			if (toTell.Count > 0)
			{
				// What they are told is as of the last pass: make it a fresh one if that was a while ago.
				if (Configuration.decayMode.Value != Mode.Off && Time.time - s_lastScan > FreshStatusSeconds)
				{
					Scan();
				}
				foreach (KeyValuePair<ZNetPeer, long> who in toTell)
				{
					Tell(who.Key, who.Value);
				}
			}
		}

		private static void Tell(ZNetPeer peer, long id)
		{
			if (!s_status.TryGetValue(id, out List<string> lines) || lines.Count == 0)
			{
				return;
			}
			IEnumerable<string> shown = lines.Count <= ShownToAPlayer ? lines : lines.Take(ShownToAPlayer - 1).Concat(new[] { $"... and {lines.Count - (ShownToAPlayer - 1)} more of your bases are affected." });
			foreach (string line in shown)
			{
				PlayerMessages.Show(peer.m_uid, MessageHud.MessageType.TopLeft, line);
			}
		}
	}
}
