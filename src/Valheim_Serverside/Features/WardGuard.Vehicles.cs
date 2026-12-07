using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class WardGuard
	{
		/*
			TamedAnimals: a tamed creature (a Tameable whose ZDO says tamed) standing in a switched-on ward is held to the ward's list. Its
			RPCs are the ones the game's client sends for hitting it, ordering it, naming it, saddling it and riding it.
		*/
		private static bool TamedDecision(ZNetPeer peer, Header h, ZPackage pkg, ZDO target)
		{
			Mode mode = Configuration.wardGuardTamedAnimals.Value;
			if (IsAdmin(peer))
			{
				return true;
			}
			if (Allowed(target.GetPosition(), PlayerId(peer), out ZDO ward))
			{
				return true;
			}
			string what = s_tamedNames[h.method];
			if (h.method == s_damage)
			{
				HitInfo hit = ReadHit(peer, pkg);
				if (hit.indirect)
				{
					// not a player's own hit: as under Structures
					Mode indirect = Configuration.wardGuardIndirectHits.Value;
					if (indirect == Mode.Off)
					{
						return true;
					}
					what = "hit (" + hit.text + ")";
					if (indirect == Mode.LogOnly)
					{
						Report(peer, target, ward, "indirect", what, false);
						return true;
					}
				}
			}
			Report(peer, target, ward, "tamed", what, mode == Mode.On);
			if (mode != Mode.On)
			{
				return true;
			}
			if (h.method == s_requestControl)
			{
				Answer(peer, h.zdo, "RequestRespons", false);
			}
			return false;
		}

		/*
			Vehicles: a ship or a cart somebody built is used by its builder, the players on the list of one of the builder's wards, and
			admins. The ship's helm and sails (ShipControlls and Ship RPCs), the cart's RPC_RequestOwn, and the storage if it is on the
			vehicle's own object (Build() looks).
		*/
		private static bool MayUseVehicle(ZNetPeer peer, ZDO vehicle, out long builder)
		{
			builder = Builder(vehicle);
			return builder == 0L || IsAdmin(peer) || BuildersSide(builder, PlayerId(peer));
		}

		/*
			A catapult is a cart (Vagon) with a Catapult on the same object. The player's game loads it (RPC_SetLoadedVisual), asks to own
			it (RPC_RequestOwn) and fires it a second later (RPC_Shoot, to everybody); only the owner's game shoots. When the request was
			refused or slow, the server owns it when RPC_Shoot arrives and shoots itself: its hits are the server's own and no routed RPC
			passes here. So a shot sent to a catapult the server owns is dropped, whatever the player is (admins excepted), as long as
			Vehicles or IndirectHits is not Off (the stricter of the two decides: LogOnly only logs). Structures and OutsideWards alone do
			not do it: a server that switched on only those keeps the game's catapult as it was.
			Under Vehicles a player who may not use the catapult has loading, shooting and the leg dropped as well.
		*/
		private static bool CatapultAllowed(ZNetPeer peer, Header h, ZDO target)
		{
			if (IsAdmin(peer))
			{
				return true;
			}
			Mode vehicles = Configuration.wardGuardVehicles.Value;
			long builder = 0L;
			bool may = vehicles == Mode.Off || MayUseVehicle(peer, target, out builder);
			if (!may && vehicles == Mode.On)
			{
				Report(peer, target, null, "vehicle", s_vehicleNames[h.method], true, builder);
				return false;
			}
			if (h.method == s_shoot && target.GetOwner() == ZDOMan.GetSessionID())
			{
				Mode strictest = (Mode)Math.Max((int)vehicles, (int)Configuration.wardGuardIndirectHits.Value);
				if (strictest != Mode.Off)
				{
					Report(peer, target, null, "vehicle", "fire (the server owns it, so the shot would be the server's own)", strictest == Mode.On, builder != 0L ? builder : Builder(target));
					return strictest != Mode.On;
				}
			}
			if (!may)
			{
				Report(peer, target, null, "vehicle", s_vehicleNames[h.method], false, builder);
			}
			return true;
		}

		private static bool VehicleDecision(ZNetPeer peer, Header h, ZDO target)
		{
			Mode mode = Configuration.wardGuardVehicles.Value;
			if (MayUseVehicle(peer, target, out long builder))
			{
				return true;
			}
			Report(peer, target, null, "vehicle", s_vehicleNames[h.method], mode == Mode.On, builder);
			if (mode != Mode.On)
			{
				return true;
			}
			if (h.method == s_requestControl)
			{
				Answer(peer, h.zdo, "RequestRespons", false);
				return false;
			}
			if (h.method == s_requestOwn)
			{
				Answer(peer, h.zdo, "RPC_RequestDenied");
				return false;
			}
			return Refuse(peer, h);
		}

		/*
			The mod gives a ship to the game of whoever is at its helm (Ship_UpdateOwner in Core), and the game itself hands objects near
			a player to that player's game (ZDOMan.ReleaseNearbyZDOS). A ship or a cart is not handed to the game of a player who may
			not use it: it stays with the server.
		*/
		[HarmonyPatch(typeof(ZDO), nameof(ZDO.SetOwner))]
		public static class ZDO_SetOwner_Vehicles_Patch
		{
			static bool Prefix(ZDO __instance, long uid)
			{
				if (uid == 0L || s_vehicles.Count == 0 || Configuration.wardGuardVehicles.Value == Mode.Off || !Configuration.wardGuardEnabled.Value
					|| !ZNet.instance || !ZNet.instance.IsServer() || uid == ZDOMan.GetSessionID() || !s_vehicles.ContainsKey(__instance.GetPrefab()))
				{
					return true;
				}
				try
				{
					ZNetPeer peer = ZNet.instance.GetPeer(uid);
					if (peer == null || !Ready() || MayUseVehicle(peer, __instance, out long builder))
					{
						return true;
					}
					Mode mode = Configuration.wardGuardVehicles.Value;
					Report(peer, __instance, null, "vehicle", "be given", mode == Mode.On, builder, null, null, false);
					if (mode != Mode.On)
					{
						return true;
					}
					// the server keeps it (nobody owning a ship would leave it unsimulated)
					if (__instance.GetOwner() != ZDOMan.GetSessionID())
					{
						__instance.SetOwner(ZDOMan.GetSessionID());
					}
					return false;
				}
				catch (Exception e)
				{
					Fault(e);
					return true;
				}
			}
		}
	}
}
