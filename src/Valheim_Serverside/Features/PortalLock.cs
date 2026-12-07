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
	/*
		A portal is used wholly on the player's own computer: stepping into it (TeleportWorldTrigger)
		teleports the player to the portal its ZDO is connected to (TeleportWorld.Teleport, which first
		needs TargetFound(): the connection kept in the ZDO). The server pairs portals by their name alone
		(Game.ConnectPortals: any two unconnected portals with the same tag), so a player who builds a
		portal with the name of someone's unpaired portal walks into that base, and nobody can stop a
		teleport once the game knows its target. The server does decide what each player's game knows
		about a portal, and that is used here.

		Who may use a portal -- the pair is one thing, so the answer is the same at both ends (a player
		let through one end must be able to come back through the other):
		- an admin (ExemptAdmins), and everyone at a pair whose name starts with PublicPrefix ("*"),
		  where that is the builder's own doing: a public portal inside someone else's ward counts only if
		  the owner of the ward built it;
		- where a ward holds an end -- covers it, in the ward's own radius, and has the portal's builder on
		  its list (PrivateArea, the ward's own list, "E" on it) -- the owner and the players on that list.
		  One ward at one end decides for the pair, the far end included; with a ward at both ends a player
		  has to be on both lists. The list counts whether the ward is switched off or not, so adding a
		  friend (which needs the ward off for a moment) never opens the portals. A ward put up over
		  someone's portal later, which does not have its builder on its list, holds nothing;
		- where no ward holds either end, the builders of the two ends.
		A portal nobody has built (admin-spawned, no ward) is open, as in the game.

		Where a public portal may not stand (KeepClear, KeepClearRadius): within so many metres, sideways, of the
		place of the spawn (the start temple), a boss altar or a trader (Haldor, Hildir, the Bog Witch), by default
		-- the places of every such location the world has, a trader's other possible places included. A portal a
		player built there does not count as public: it is used by its builder and the ward's list, whatever its name
		starts with; and its name cannot be changed to a public one (the request is refused and the builder told).
		A portal nobody built (admin-spawned) is not held to it, so a hub at the spawn is the admin's to make.

		How it is kept:
		- A player who may not use a pair is sent the portal's ZDO with the connection set to "none" in the
		  data of that one call (ZDOMan.SendZDOs -> ZDO.Serialize) and put back right after: to their game
		  the portal is unconnected and it does not teleport. Nothing is saved or changed on the server.
		- A client only takes data newer than its copy: when who may use a pair changes (a name added to
		  a ward, a portal built, a ward moved), the portal's data revision is raised once, with the server
		  owning it, and the right copy goes out to every game.
		- Pairing: two unconnected portals with the same name are connected only if both builders may use
		  the pair: with a ward holding an end, each builder is on its list; with none, the same player
		  built both. Otherwise they stay unconnected, and the builder is told why. Pairs that exist stay
		  as they are, usable by the builders of both ends where no ward holds either.
		- A portal's name may be changed only by those who may manage it: its builder and the ward lists
		  (not "everyone" just because it is public). The request is not passed on to the game that
		  owns the portal, and data from anyone else for it is not taken.
		- A player who may not manage a portal is never given it (ZDO.SetOwner on the server), and one
		  whose game still owns it loses it within seconds.

		Who may hit a portal or take it down with the hammer (Protect): in the game a ward only keeps the
		hammer off what stands in it, each player's game deciding for itself, and nothing at all guards a
		portal out in the open -- so the far end of a base's pair could be smashed by anyone, and the warded
		end by anyone with a weapon. Here:
		- where a ward holds the portal (as above: it covers it and has its builder on its list), the owner
		  and the players on that ward's list; an end with a ward of its own keeps its own list;
		- where no ward holds it but one holds the other end of its pair, that ward's list: the far end in
		  the open is protected as if the ward stood over it;
		- where no ward holds either end, anyone, as in the game. Admins always (ExemptAdmins).
		Both requests go to the game that owns the portal (WearNTear.Damage and Remove: RPC_Damage and
		RPC_Remove), and that is never the game of a player who may not manage the pair (above), so they pass
		the server: a request from anyone else is not passed on (ZRoutedRpc.RouteRPC), or not handled where
		the server owns the portal. A hit from a player's game counts whatever it was made with -- a weapon,
		a catapult or a battering ram (their hits name no attacker), fire, a tree they cut; only a hit by a
		creature that their game runs (a raid, a monster) is the game's own and goes through. Repairs are not
		held back. Every refusal is written to <world>.guard.log.
	*/
	public partial class PortalLock : IFeature
	{
		public bool FeatureEnabled()
		{
			return Configuration.portalLockEnabled.Value;
		}

		// Prefab hash -> true for the portals; prefab hash -> radius for the wards players own.
		private static HashSet<int> s_portalPrefabs;
		private static Dictionary<int, float> s_wardRadius;
		private static bool s_scanned;
		private static float s_nextScan;
		private static float s_nextTick;
		private static int s_errors;

		private struct Sent
		{
			public bool hidden;
			public uint revision;
		}

		// What each player's game was last sent of each portal, and at which data revision.
		private static readonly Dictionary<KeyValuePair<long, ZDOID>, Sent> s_sent = new Dictionary<KeyValuePair<long, ZDOID>, Sent>();
		private static readonly Dictionary<string, float> s_told = new Dictionary<string, float>();
		private static readonly HashSet<string> s_logged = new HashSet<string>();
		// Unconnected portals that had a partner of the same name they may not be paired with, and when.
		private static readonly Dictionary<ZDOID, float> s_unlinked = new Dictionary<ZDOID, float>();
		private static readonly List<int> s_permittedKeys = new List<int>();
		// The places where a public portal may not stand (location name, position), read from the world's locations every scan.
		private static List<KeyValuePair<string, Vector3>> s_keepClear = new List<KeyValuePair<string, Vector3>>();
		private static readonly int s_setTag = "RPC_SetTag".GetStableHashCode();
		private static readonly int s_damage = "RPC_Damage".GetStableHashCode();
		private static readonly int s_remove = "RPC_Remove".GetStableHashCode();
		// Prefab hash of every creature (a Character that is not a Player): a hit one of them makes is not a player's.
		private static HashSet<int> s_creatures;
		// Protect: the refusals of each player at each portal ("<peer>/<portal>/<what>") since the last line about them.
		private static readonly Dictionary<string, Refusals> s_refusals = new Dictionary<string, Refusals>();
		private static readonly MethodInfo s_isConnecting = AccessTools.Method(typeof(Game), "IsCurrentlyConnectingPortal");
		private static ZNetPeer s_sendingTo;
		private static ZNetPeer s_receivingFrom;

		private static bool Ready()
		{
			if (s_portalPrefabs == null && ZNetScene.instance && ZNetScene.instance.m_prefabs != null && ZNetScene.instance.m_prefabs.Count > 0)
			{
				HashSet<int> portals = new HashSet<int>();
				HashSet<int> creatures = new HashSet<int>();
				Dictionary<int, float> wards = new Dictionary<int, float>();
				foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
				{
					if (!prefab || !prefab.GetComponent<ZNetView>())
					{
						continue;
					}
					int hash = prefab.name.GetStableHashCode();
					if (prefab.GetComponent<TeleportWorld>())
					{
						portals.Add(hash);
					}
					if (prefab.GetComponent<Character>() && !prefab.GetComponent<Player>())
					{
						creatures.Add(hash);
					}
					PrivateArea area = prefab.GetComponent<PrivateArea>();
					if (area && area.m_ownerFaction == Character.Faction.Players)
					{
						wards[hash] = area.m_radius;
					}
				}
				s_creatures = creatures;
				s_wardRadius = wards;
				s_portalPrefabs = portals;
				ServersidePlugin.logger.LogInfo($"Portal lock: {portals.Count} kind(s) of portal; the lists of these wards decide who may use them: "
					+ string.Join(", ", wards.Select(kv => ZNetScene.instance.GetPrefab(kv.Key).name + " " + kv.Value.ToString("0.#") + " m"))
					+ (Configuration.portalLockProtect.Value
						? $"; and who may hit one or take it down, the far end of a pair included (Protect; {creatures.Count} kinds of creature whose hits are the game's)"
						: "; who may hit one or take it down is left to the game (Protect off)"));
			}
			if (s_portalPrefabs == null || s_portalPrefabs.Count == 0 || ZDOMan.instance == null || !WorldIndex.Ready())
			{
				return false;
			}
			if (!s_scanned)
			{
				Scan();
			}
			return true;
		}

		// The portals and the wards come from the world index (kept up to date as they are made and taken away), no longer from a
		// look through the whole world every 10 s (35-45 ms on the live world); the places to keep clear are looked up every 10 s.
		private static void Scan()
		{
			s_nextScan = Time.time + 10f;
			s_scanned = true;
			ScanKeepClear();
		}

		private static float KeepClearRadius => Mathf.Max(0f, Configuration.portalLockKeepClearRadius.Value);

		private static void ScanKeepClear()
		{
			HashSet<string> names = new HashSet<string>(Configuration.portalLockKeepClear.Value.Split(',').Select(n => n.Trim()).Where(n => n.Length > 0));
			List<KeyValuePair<string, Vector3>> places = new List<KeyValuePair<string, Vector3>>();
			if (names.Count > 0 && KeepClearRadius > 0f && ZoneSystem.instance != null)
			{
				foreach (ZoneSystem.LocationInstance location in ZoneSystem.instance.GetLocationList())
				{
					if (location.m_location != null && names.Contains(location.m_location.m_prefabName))
					{
						places.Add(new KeyValuePair<string, Vector3>(location.m_location.m_prefabName, location.m_position));
					}
				}
			}
			if (KeepClearRadius > 0f && ZoneSystem.instance != null && ZoneSystem.instance.LocationsGenerated)
			{
				// Each name once: a world generated before the location's update has none of it, and a misspelt name is only seen here.
				foreach (string name in names.Where(n => !places.Any(p => p.Key == n)).OrderBy(n => n, StringComparer.Ordinal))
				{
					if (s_logged.Add("pair/keepclear/missing/" + name))
					{
						ServersidePlugin.logger.LogWarning($"Portal lock: KeepClear names {name}, but the world has no such location; nothing is kept clear of it");
					}
				}
			}
			if (places.Count != s_keepClear.Count && s_logged.Add($"pair/keepclear/{places.Count}"))
			{
				ServersidePlugin.logger.LogInfo($"Portal lock: a public portal may not stand within {KeepClearRadius:0.#} m of {places.Count} place(s): "
					+ string.Join(", ", places.GroupBy(k => k.Key).OrderBy(g => g.Key).Select(g => g.Key + " x" + g.Count())));
			}
			s_keepClear = places;
		}

		// The name of the place a public portal at this spot may not be near, or null.
		private static string KeepClearNear(Vector3 at)
		{
			float radius = KeepClearRadius;
			if (radius <= 0f)
			{
				return null;
			}
			foreach (KeyValuePair<string, Vector3> place in s_keepClear)
			{
				float dx = place.Value.x - at.x;
				float dz = place.Value.z - at.z;
				if (dx * dx + dz * dz < radius * radius)
				{
					return place.Key;
				}
			}
			return null;
		}

		private static bool IsPublicName(string tag)
		{
			string prefix = Configuration.portalLockPublicPrefix.Value;
			return !string.IsNullOrEmpty(prefix) && !string.IsNullOrEmpty(tag) && tag.StartsWith(prefix, StringComparison.Ordinal);
		}

		private static bool IsPortal(ZDO zdo)
		{
			return zdo != null && s_portalPrefabs != null && s_portalPrefabs.Contains(zdo.GetPrefab());
		}

		private static long PlayerId(ZNetPeer peer)
		{
			if (peer == null || peer.m_characterID.IsNone())
			{
				return 0L;
			}
			ZDO character = ZDOMan.instance.GetZDO(peer.m_characterID);
			return character != null ? character.GetLong(ZDOVars.s_playerID, 0L) : 0L;
		}

		private static bool IsAdmin(ZNetPeer peer)
		{
			return Configuration.portalLockExemptAdmins.Value && peer != null && peer.m_socket != null && ZNet.instance.IsAdmin(peer.m_socket.GetHostName());
		}

		private static int PermittedKey(int i)
		{
			while (s_permittedKeys.Count <= i)
			{
				s_permittedKeys.Add(("pu_id" + s_permittedKeys.Count).GetStableHashCode());
			}
			return s_permittedKeys[i];
		}

		// The ward's owner and everyone written on it (PrivateArea.GetPermittedPlayers, read from its ZDO).
		private static HashSet<long> ListOf(ZDO ward)
		{
			HashSet<long> list = new HashSet<long>();
			long owner = ward.GetLong(ZDOVars.s_creator, 0L);
			if (owner != 0L)
			{
				list.Add(owner);
			}
			int count = Mathf.Min(ward.GetInt(ZDOVars.s_permitted, 0), 512);
			for (int i = 0; i < count; i++)
			{
				long id = ward.GetLong(PermittedKey(i), 0L);
				if (id != 0L)
				{
					list.Add(id);
				}
			}
			return list;
		}
	}
}
