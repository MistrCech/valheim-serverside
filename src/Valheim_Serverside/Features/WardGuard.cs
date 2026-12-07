using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	/*
		What the game's ward (guard stone) protects, and where that is decided. Every check of a ward is made
		in the acting player's own game (PrivateArea.CheckAccess reads Player.m_localPlayer): building, taking a
		piece down with the hammer, opening a chest or a door, changing a sign or a portal's name. The server
		believes whatever the owner of an object is told, so a game that skips a check is not stopped by
		anything -- and nothing in the game checks the ward when a piece is hit: a weapon, an arrow or an
		explosion goes through WearNTear.RPC_Damage, which only makes the ward flash. A player with a sword
		can take down a warded wall, a chest, or the ward itself (the game's ward has 1000 health), and the
		PvP switch is no help: it concerns players, not what they build. Smelters, kilns, cooking stations,
		fireplaces, crops, beds and item stands have no ward check at all.

		This feature makes the server the one that decides, for players' builds inside a ward that is switched
		on, with the game's own rule (PrivateArea.CheckAccess): a player may act where no enabled ward covers
		the place (the ward's radius, measured sideways, as the game does), or where one of the covering wards
		has them on its list -- the owner (its creator) or a player who put their name on it with E. All of it
		is done on the server, for every game that talks to it, so the clients stay vanilla.

		How: every routed RPC a client sends for an object that is not its own passes ZRoutedRpc.RPC_RoutedRPC on
		the server (the server's own handler, or forwarded to the game of the player who owns the object). It is
		looked at there, before anything is done with it, and judged by the player the connection belongs to --
		the sender id written in the packet is the client's own claim. What a game owns itself it handles itself
		(ZRoutedRpc.InvokeRoutedRPC calls its own handler and routes nothing): this mod's Core patch makes the
		server the owner of what stands near players, so the builds of others are not a thief's to own, but a
		piece a player has just placed stays with their game while they are in the area (the limit on switched-on
		wards below is therefore also kept on the state of the wards).
		- Structures (the build pieces players made -- anything with a creator -- and the ward itself):
		  RPC_Damage, RPC_Remove, RPC_Repair of a player who may not act there are dropped. A hit with no attacker
		  (fire, a falling object) or one by a creature that the sender's game owns (a raid, a monster they
		  lured) is not a player's and is not touched: monsters still do what they do in the game. The ward
		  flashes, as it does for a hit, and the player is told.
		- Outside wards (OutsideWards, Off by default): a player's build that no ward of the builder's own people covers --
		  no enabled ward there, or only wards whose list does not have the builder on it -- is the builder's: RPC_Damage,
		  RPC_Remove and the interactions below are dropped unless the sender built it, is on the list of one of the
		  builder's wards (switched on or not: the people the builder lets into their base) or is an admin. A ward put up
		  beside someone's build therefore gives its owner nothing over it. Repairing and putting things in stay open, and
		  the same hits as above (no attacker, a creature) are let through. Where the builder's own ward covers the build,
		  that ward's list decides. A crop has no builder in the game (Plant.Grow makes it a new object): the sapling's
		  creator is written into it as it grows (s_planter), so a crop is its planter's.
		- Own pieces (OwnPieces, off by default): the builder may always act on their piece, inside anyone's ward too.
		- Tombstones (Tombstones, Off by default): opening a tombstone or taking from it (RPC_RequestOpen, RPC_RequestStack,
		  RPC_RequestTakeAll) is for the player who died, the players on the list of one of their wards and admins, anywhere.
		- Interactions: what the game's own client checks refuse (chests with the guard stone flag, doors, item and armour
		  stands, fermenters, beehives, sap collectors, incinerators, the map table's writing) is refused by the server
		  too, and what has no check: taking the product out of a smelter or a cooking station, switching a fireplace
		  off, claiming a bed, picking crops of the Plant kind. Putting something in -- ore, fuel, food, ammo -- is left
		  alone: it is a gift, and the player's game has already taken the item from their inventory when it sends
		  the request, so a refusal would only destroy it. Traps are left alone too: the same request is sent when
		  something steps on one. A chest asked to open answers the player no, as it does when it is in use.
		- Spoofing: a packet whose sender id is not the connection it came in on is dropped; the ward's
		  ToggleEnabled and TogglePermitted RPCs take the player's id as a parameter, and a player's game may
		  only send its own (the game does).
		- Destroy requests (RPC DestroyZDO): the game asks the server to destroy objects its own game owns, so a request for
		  objects that another game or the server owns is what a modified game sends. But the game also claims an
		  object and destroys it in the same frame (the hammer on a piece that is not a WearNTear, picking up, harvesting)
		  and the claim can reach the server after the request, so an honest client shows up in this count too. LogOnly
		  (the default) counts them and writes a summary to the log; On takes them out of the request. Leave it in
		  LogOnly until the log shows what the honest clients do.

		DS 1.33.0, six more rules, all Off by default:
		- Claims: a game that takes over (SetOwnerInternal, from ZDOMan.RPC_ZDOData) a player's build, without a new object,
		  from a server or another game that owns it, and that by the rules above may not act on it, is the first step of
		  destroying (DestroyZDO has no owner check) or rewriting it. On leaves the owner where it was and drops the data
		  in the packet; LogOnly writes a line ("take over"). An object nobody owns, and a player's own, are let alone.
		- IndirectHits: the hits let through above (no attacker, a creature the sender's game owns) are what a catapult,
		  fire and a falling object send, but also what a modified game sends. On treats them as the sender's own hit;
		  LogOnly writes the line with the kind of hit.
		- TamedAnimals: a tamed creature in an enabled ward whose list the player is not on: hit (as IndirectHits says),
		  Tameable Command / SetName / AddSaddle / SetSaddle, Sadle RequestControl (answered no) / RemoveSaddle / Controls.
		- Vehicles: a ship or cart with a builder, anywhere, is for the builder, the players on the list of one of the
		  builder's wards and admins: RequestControl is answered no, steering is dropped, a cart's RPC_RequestOwn is
		  answered RPC_RequestDenied, a ship's chest RPCs are answered no, and ZDO.SetOwner does not hand such a ship
		  or cart to a game that may not use it (the server keeps it). A catapult (a cart with a Catapult on the same
		  object) has RPC_SetLoadedVisual, RPC_Shoot and RPC_OnLegUse dropped for a player who may not use it, and an
		  RPC_Shoot to a catapult that the server owns is dropped for anyone but an admin when Vehicles, IndirectHits,
		  Structures or OutsideWards is not Off (the strictest decides): the owner's game shoots, so the server would
		  shoot itself, and its hits are its own and never pass the guard. The cart's chest is answered like a ship's.
		- Terrain: RPC_ApplyOperation on a terrain compiler is dropped when the operation reaches (its radius) into an
		  enabled ward whose list the player is not on (Structures needed), or comes within TerrainMargin of a build of a
		  player whose side the player is not on (OutsideWards needed). The builder with OwnPieces and admins are exempt.
		- DestroyLog: a line when a player's build is destroyed by someone other than its builder, from the game's own
		  WearNTear.Destroy, with who (a player, a creature and the player it was after, a kind of hit and the game that
		  sent it, "took it down", "collapsed or removed by the server"), at most one line a minute per destroyer and
		  builder; a request to destroy what another game owns is logged as well, whatever DestroyRequests says. Nothing
		  is stopped.

		Not covered here: ground items, tombstones unless Tombstones is on (in the game anyone may open them), a ship or
		cart moved by physics, the sign's text written by the game of whoever owns the sign (Claims covers the takeover,
		not a game writing into its own object), fire and falling objects with no player behind them (IndirectHits covers
		only what a player's game sends), a terrain compiler whose owner is a player's game, a creature the server runs
		hitting a build (a raid), an object whose ownership a player's game takes without asking its owner and then
		hits itself (Claims On stops the takeover of a player's build, not of a trophy turret), and anything a modified
		game does: it can write an object's data directly, name another player's character as its own, or name a
		creature as the attacker of a hit. Each is named in the README.

		Every refusal is written to <world>.guard.log (the character guard's and the item ledger's file): who,
		what, where, whose ward. With LogOnly the line ends "LogOnly: let through" and nothing is stopped.
	*/
	public partial class WardGuard : IFeature
	{
		public enum Mode { Off, LogOnly, On }

		public bool FeatureEnabled()
		{
			return Configuration.wardGuardEnabled.Value;
		}

		private static readonly int s_damage = "RPC_Damage".GetStableHashCode();
		private static readonly int s_remove = "RPC_Remove".GetStableHashCode();
		private static readonly int s_repair = "RPC_Repair".GetStableHashCode();
		private static readonly int s_toggleEnabled = "ToggleEnabled".GetStableHashCode();
		private static readonly int s_togglePermitted = "TogglePermitted".GetStableHashCode();
		private static readonly int s_destroy = "DestroyZDO".GetStableHashCode();
		private static readonly int s_player = "Player".GetStableHashCode();
		// 1.33.0: tamed animals, vehicles, terrain
		private static readonly int s_requestControl = "RequestControl".GetStableHashCode();
		private static readonly int s_requestOwn = "RPC_RequestOwn".GetStableHashCode();
		private static readonly int s_shoot = "RPC_Shoot".GetStableHashCode();
		private static readonly HashSet<int> s_catapultCalls = new HashSet<int> { s_shoot, "RPC_SetLoadedVisual".GetStableHashCode(), "RPC_OnLegUse".GetStableHashCode() };
		private static readonly int s_applyOperation = "RPC_ApplyOperation".GetStableHashCode();
		// the requests for a tamed animal that are held to the ward's list, and what to call them in the log
		private static readonly Dictionary<int, string> s_tamedNames = new Dictionary<int, string>
		{
			{ "RPC_Damage".GetStableHashCode(), "hit" },
			{ "Command".GetStableHashCode(), "give orders to" },
			{ "SetName".GetStableHashCode(), "rename" },
			{ "AddSaddle".GetStableHashCode(), "saddle" },
			{ "SetSaddle".GetStableHashCode(), "saddle" },
			{ "RequestControl".GetStableHashCode(), "ride" },
			{ "RemoveSaddle".GetStableHashCode(), "unsaddle" },
			{ "Controls".GetStableHashCode(), "ride" },
		};
		// the requests that use a ship or a cart, and what to call them in the log
		private static readonly Dictionary<int, string> s_vehicleNames = new Dictionary<int, string>
		{
			{ "RequestControl".GetStableHashCode(), "take the helm of" },
			{ "Forward".GetStableHashCode(), "set the sail of" },
			{ "Backward".GetStableHashCode(), "set the sail of" },
			{ "Stop".GetStableHashCode(), "set the sail of" },
			{ "Rudder".GetStableHashCode(), "steer" },
			{ "RPC_RequestOwn".GetStableHashCode(), "take" },
			{ "RPC_Shoot".GetStableHashCode(), "fire" },
			{ "RPC_SetLoadedVisual".GetStableHashCode(), "load" },
			{ "RPC_OnLegUse".GetStableHashCode(), "use the leg of" },
			{ "RPC_RequestOpen".GetStableHashCode(), "open the storage of" },
			{ "RPC_RequestStack".GetStableHashCode(), "put into the storage of" },
			{ "RPC_RequestTakeAll".GetStableHashCode(), "take everything from the storage of" },
		};
		private static readonly HashSet<int> s_shipControls = new HashSet<int> { "RequestControl".GetStableHashCode(), "Forward".GetStableHashCode(), "Backward".GetStableHashCode(), "Stop".GetStableHashCode(), "Rudder".GetStableHashCode() };
		// prefabs with a Tameable, with a TerrainComp, and the ships and carts (storage: its Container is part of the vehicle's own object)
		private static readonly HashSet<int> s_tameable = new HashSet<int>();
		private static readonly HashSet<int> s_terrainComps = new HashSet<int>();
		private static readonly HashSet<int> s_catapults = new HashSet<int>();
		private struct Vehicle { public bool ship, storage; }
		private static readonly Dictionary<int, Vehicle> s_vehicles = new Dictionary<int, Vehicle>();

		// Ward prefab hash -> radius, for the wards players own.
		private static Dictionary<int, float> s_wardRadius;
		// RPC method hash -> the prefabs (hash) a ward guards that RPC for.
		private static readonly Dictionary<int, HashSet<int>> s_gate = new Dictionary<int, HashSet<int>>();
		// A request for a chest, and what the chest answers when it says no.
		private static readonly Dictionary<int, string> s_answer = new Dictionary<int, string>();
		private static readonly Dictionary<int, string> s_names = new Dictionary<int, string>();
		// Tombstones (TombStone) and the container requests that open one or take from it.
		private static readonly HashSet<int> s_tombstones = new HashSet<int>();
		private static readonly HashSet<int> s_tombRequests = new HashSet<int> { "RPC_RequestOpen".GetStableHashCode(), "RPC_RequestStack".GetStableHashCode(), "RPC_RequestTakeAll".GetStableHashCode() };
		/*
			Who planted a crop. The game grows a crop as a new object where the sapling stood and destroys the sapling (Plant.Grow), and
			the crop has no builder: the planter (the sapling's creator) is written into the crop under this key. Whichever game grew it,
			the server sees the crop being made and the sapling taken away a moment apart, in either order; each waits a minute for the
			other. Crops that grew before this came in carry nobody.
		*/
		internal static readonly int s_planter = "SarkasticGG_planter".GetStableHashCode();
		// sapling prefab -> how far from it its crop may stand (a plant that grows against something: its attach distance)
		private static readonly Dictionary<int, float> s_saplings = new Dictionary<int, float>();
		private static readonly HashSet<int> s_crops = new HashSet<int>();
		private struct Pending { public ZDOID id; public Vector3 at; public long planter; public float reach; public float time; }
		private static readonly List<Pending> s_goneSaplings = new List<Pending>();
		private static readonly List<Pending> s_newCrops = new List<Pending>();
		private static int s_cropErrors;
		private static readonly FaultLog s_faults = new FaultLog("Ward guard");
		private static readonly List<int> s_permittedKeys = new List<int>();
		private static readonly Dictionary<string, float> s_rate = new Dictionary<string, float>();
		private static readonly Dictionary<string, int> s_counts = new Dictionary<string, int>();
		private static readonly Dictionary<long, DestroyTally> s_destroyTally = new Dictionary<long, DestroyTally>();

		private class DestroyTally
		{
			public string name;
			public float since;
			public int requests;
			public int foreign;
			public int unowned;
			public int cut;
			public readonly Dictionary<string, int> prefabs = new Dictionary<string, int>();
		}

		private struct Header
		{
			public long msg, sender, target;
			public ZDOID zdo;
			public int method;
		}

		private static void Gate(int prefab, params string[] methods)
		{
			foreach (string method in methods)
			{
				int hash = method.GetStableHashCode();
				if (!s_gate.TryGetValue(hash, out HashSet<int> set))
				{
					s_gate[hash] = set = new HashSet<int>();
				}
				set.Add(prefab);
				s_names[hash] = method;
			}
		}

		private static bool Ready()
		{
			if (s_wardRadius == null && ZNetScene.instance && ZNetScene.instance.m_prefabs != null && ZNetScene.instance.m_prefabs.Count > 0)
			{
				Build();
			}
			if (s_wardRadius == null || ZDOMan.instance == null)
			{
				return false;
			}
			// The wards come from the world index (kept up to date as wards are made and taken away), no longer from a look through
			// the whole world every 5 s (35-45 ms on the live world).
			return WorldIndex.Ready();
		}

		// What the game's own client checks, and the pieces that have none, as the prefabs say.
		private static void Build()
		{
			Dictionary<int, float> wards = new Dictionary<int, float>();
			int guarded = 0;
			foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
			{
				if (!prefab || !prefab.GetComponent<ZNetView>())
				{
					continue;
				}
				int hash = prefab.name.GetStableHashCode();
				PrivateArea area = prefab.GetComponent<PrivateArea>();
				if (area && area.m_ownerFaction == Character.Faction.Players)
				{
					wards[hash] = area.m_radius;
				}
				Container container = prefab.GetComponent<Container>();
				if (container && container.m_checkGuardStone)
				{
					Gate(hash, "RPC_RequestOpen", "RPC_RequestStack", "RPC_RequestTakeAll");
					guarded++;
				}
				Door door = prefab.GetComponent<Door>();
				if (door && door.m_checkGuardStone)
				{
					Gate(hash, "UseDoor");
					guarded++;
				}
				Plant plant = prefab.GetComponent<Plant>();
				if (plant && plant.m_grownPrefabs != null)
				{
					foreach (GameObject grown in plant.m_grownPrefabs)
					{
						if (grown && grown.GetComponent<Pickable>())
						{
							Gate(grown.name.GetStableHashCode(), "RPC_Pick");
							s_crops.Add(grown.name.GetStableHashCode());
							s_saplings[hash] = Mathf.Max(0.3f, plant.m_attachDistance + 0.5f);
						}
					}
				}
				if (prefab.GetComponent<TombStone>())
				{
					s_tombstones.Add(hash);
				}
				if (prefab.GetComponent<Tameable>())
				{
					s_tameable.Add(hash);
				}
				if (prefab.GetComponent<TerrainComp>())
				{
					s_terrainComps.Add(hash);
				}
				if (prefab.GetComponent<Catapult>())
				{
					s_catapults.Add(hash);
				}
				bool isShip = prefab.GetComponent<Ship>() != null;
				if (isShip || prefab.GetComponent<Vagon>())
				{
					ZNetView root = prefab.GetComponent<ZNetView>();
					bool storage = false;
					foreach (Container c in prefab.GetComponentsInChildren<Container>(true))
					{
						storage |= c.GetComponentInParent<ZNetView>(true) == root;
					}
					s_vehicles[hash] = new Vehicle { ship = isShip, storage = storage };
				}
				if (!prefab.GetComponent<Piece>())
				{
					continue;
				}
				// Taking things out and changing things. Putting something in (ore, fuel, food, ammo) is not guarded: the player's game has
				// already taken the item from their inventory when it sends the request, so a refusal would only destroy it.
				if (prefab.GetComponent<Smelter>()) { Gate(hash, "RPC_EmptyProcessed"); guarded++; }
				if (prefab.GetComponent<CookingStation>()) { Gate(hash, "RPC_RemoveDoneItem"); guarded++; }
				if (prefab.GetComponent<Fireplace>()) { Gate(hash, "RPC_ToggleOn"); guarded++; }
				if (prefab.GetComponent<Fermenter>()) { Gate(hash, "RPC_Tap"); guarded++; }
				if (prefab.GetComponent<Beehive>() || prefab.GetComponent<SapCollector>()) { Gate(hash, "RPC_Extract"); guarded++; }
				if (prefab.GetComponent<Incinerator>()) { Gate(hash, "RPC_RequestIncinerate"); guarded++; }
				if (prefab.GetComponent<ItemStand>()) { Gate(hash, "RPC_DropItem", "RPC_DestroyAttachment", "RPC_RequestOwn"); guarded++; }
				if (prefab.GetComponent<ArmorStand>()) { Gate(hash, "RPC_DropItem", "RPC_DropItemByName", "RPC_DestroyAttachment", "RPC_SetPose", "RPC_RequestOwn"); guarded++; }
				if (prefab.GetComponent<Bed>()) { Gate(hash, "SetOwner"); guarded++; }
				if (prefab.GetComponent<MapTable>()) { Gate(hash, "MapData"); guarded++; }
			}
			s_answer["RPC_RequestOpen".GetStableHashCode()] = "RPC_OpenResponse";
			s_answer["RPC_RequestStack".GetStableHashCode()] = "RPC_StackResponse";
			s_answer["RPC_RequestTakeAll".GetStableHashCode()] = "RPC_TakeAllResponse";
			WorldIndex.OnMade -= CropMade;
			WorldIndex.OnMade += CropMade;
			WorldIndex.OnGone -= SaplingGone;
			WorldIndex.OnGone += SaplingGone;
			s_wardRadius = wards;
			ServersidePlugin.logger.LogInfo($"Ward guard: structures {Configuration.wardGuardStructures.Value}, outside wards {Configuration.wardGuardOutsideWards.Value}, own pieces {Configuration.wardGuardOwnPieces.Value}, "
				+ $"tombstones {Configuration.wardGuardTombstones.Value} ({s_tombstones.Count} prefab(s)), crops of {s_saplings.Count} sapling(s) carry their planter, interactions {Configuration.wardGuardInteractions.Value}, "
				+ $"spoofing {Configuration.wardGuardSpoofing.Value}, destroy requests {Configuration.wardGuardDestroyRequests.Value}. "
				+ $"destroy log {Configuration.wardGuardDestroyLog.Value}, claims {Configuration.wardGuardClaims.Value}, indirect hits {Configuration.wardGuardIndirectHits.Value}, tamed animals {Configuration.wardGuardTamedAnimals.Value} ({s_tameable.Count} prefab(s)), "
				+ $"vehicles {Configuration.wardGuardVehicles.Value} ({string.Join(", ", s_vehicles.Select(kv => ZNetScene.instance.GetPrefab(kv.Key).name + (kv.Value.storage ? " +storage" : "")))}), terrain {Configuration.wardGuardTerrain.Value} ({s_terrainComps.Count} prefab(s)). "
				+ $"Wards: {string.Join(", ", wards.Select(kv => ZNetScene.instance.GetPrefab(kv.Key).name + " " + kv.Value.ToString("0.#") + " m"))}; "
				+ $"{s_gate.Count} kinds of request on {s_gate.Values.SelectMany(s => s).Distinct().Count()} prefab(s) ({guarded} component(s)) are held to the ward's list.");
		}
	}
}
