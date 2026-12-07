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
		// One end of a pair: who built it, which ward lists cover it (null: none), whether it is public.
		private struct End
		{
			public long creator;
			public HashSet<long> list;
			public bool publicTag;
			public bool ownerless;
		}

		private static End Describe(ZDO portal)
		{
			End end = new End { creator = portal.GetLong(ZDOVars.s_creator, 0L) };
			string prefix = Configuration.portalLockPublicPrefix.Value;
			bool star = !string.IsNullOrEmpty(prefix) && portal.GetString(ZDOVars.s_tag, "").StartsWith(prefix, StringComparison.Ordinal);
			float extra = Mathf.Max(0f, Configuration.portalLockExtraReach.Value);
			Vector3 at = portal.GetPosition();
			bool builtByWardOwners = true;
			foreach (ZDOID id in WorldIndex.Wards)
			{
				ZDO ward = ZDOMan.instance.GetZDO(id);
				if (ward == null || !s_wardRadius.TryGetValue(ward.GetPrefab(), out float radius))
				{
					continue;
				}
				Vector3 p = ward.GetPosition();
				float reach = radius + extra;
				float dx = p.x - at.x;
				float dz = p.z - at.z;
				if (dx * dx + dz * dz >= reach * reach)
				{
					continue;
				}
				// A ward holds a portal only with its builder on the list: one put up over someone's portal later is not theirs.
				HashSet<long> list = ListOf(ward);
				if (end.creator == 0L || !list.Contains(end.creator))
				{
					continue;
				}
				// Every ward over the place has to agree, as the game asks for building there.
				if (end.list == null)
				{
					end.list = list;
				}
				else
				{
					end.list.IntersectWith(list);
				}
				if (ward.GetLong(ZDOVars.s_creator, 0L) != end.creator)
				{
					builtByWardOwners = false;
				}
			}
			end.publicTag = star && (end.list == null || builtByWardOwners);
			if (end.publicTag && end.creator != 0L && KeepClearNear(at) != null)
			{
				end.publicTag = false;
				if (s_logged.Add($"pair/keepclear/portal/{portal.m_uid}"))
				{
					ServersidePlugin.logger.LogInfo($"Portal lock: the portal named '{portal.GetString(ZDOVars.s_tag, "")}' at {Where(portal)} (built by {end.creator}) stands within {KeepClearRadius:0.#} m of {KeepClearNear(at)}; it does not count as public");
				}
			}
			end.ownerless = end.creator == 0L && end.list == null;
			return end;
		}

		private static ZDO Partner(ZDO portal)
		{
			ZDOID id = portal.GetConnectionZDOID(ZDOExtraData.ConnectionType.Portal);
			return id.IsNone() ? null : ZDOMan.instance.GetZDO(id);
		}

		// On the list of the ward that holds each end that has one; with none, the builder of either end.
		private static bool Manages(ZDO portal, long who)
		{
			if (who == 0L)
			{
				return false;
			}
			End a = Describe(portal);
			ZDO partner = Partner(portal);
			End b = partner != null ? Describe(partner) : default(End);
			bool wardedA = a.list != null;
			bool wardedB = partner != null && b.list != null;
			if (!wardedA && !wardedB)
			{
				return a.creator == who || (partner != null && b.creator == who);
			}
			return (!wardedA || a.list.Contains(who)) && (!wardedB || b.list.Contains(who));
		}

		// May this player's game be sent the portal connected / may it be given the portal.
		private static bool MayManage(ZDO portal, ZNetPeer peer)
		{
			if (IsAdmin(peer))
			{
				return true;
			}
			End a = Describe(portal);
			ZDO partner = Partner(portal);
			if (a.ownerless && (partner == null || Describe(partner).ownerless))
			{
				return true;
			}
			return Manages(portal, PlayerId(peer));
		}

		private static bool MayUse(ZDO portal, ZNetPeer peer)
		{
			if (IsAdmin(peer))
			{
				return true;
			}
			End a = Describe(portal);
			ZDO partner = Partner(portal);
			if (partner == null)
			{
				if (a.ownerless || a.publicTag)
				{
					return true;
				}
			}
			else
			{
				End b = Describe(partner);
				if ((a.ownerless && b.ownerless) || (a.publicTag && b.publicTag))
				{
					return true;
				}
			}
			return Manages(portal, PlayerId(peer));
		}

		// Two unconnected portals of one name: would both builders be let use the pair? Without a ward holding
		// either end, only if one player built both: two names alike are no consent.
		private static bool Compatible(ZDO a, ZDO b)
		{
			End ea = Describe(a);
			End eb = Describe(b);
			if ((ea.publicTag && eb.publicTag) || ea.creator == 0L || eb.creator == 0L)
			{
				return true;
			}
			if (ea.list == null && eb.list == null)
			{
				return ea.creator == eb.creator;
			}
			return (ea.list == null || ea.list.Contains(eb.creator)) && (eb.list == null || eb.list.Contains(ea.creator));
		}

		// Protect: the list of the ward that holds the portal; where none does, the list of the ward that holds the other end of its pair.
		// Null where no ward holds either end. holder: the end whose ward it is.
		private static HashSet<long> Protectors(ZDO portal, out ZDO holder)
		{
			holder = portal;
			HashSet<long> list = Describe(portal).list;
			if (list != null)
			{
				return list;
			}
			ZDO partner = Partner(portal);
			if (partner == null)
			{
				return null;
			}
			holder = partner;
			return Describe(partner).list;
		}

		// A hit by a creature that the sender's game runs (a raid, a monster): the game's own, not the player's.
		private static bool CreatureHit(ZNetPeer peer, HitData hit)
		{
			if (hit.m_attacker.IsNone())
			{
				return false;
			}
			ZDO attacker = ZDOMan.instance.GetZDO(hit.m_attacker);
			return attacker != null && s_creatures.Contains(attacker.GetPrefab()) && attacker.GetOwner() == peer.m_uid;
		}

		// Protect: may this player's hit (hit) or hammer (hit null) go to the portal? False: refused, logged, and the player told.
		private static bool MayTakeDown(ZDO portal, ZNetPeer peer, HitData hit)
		{
			if ((hit != null && CreatureHit(peer, hit)) || IsAdmin(peer))
			{
				return true;
			}
			HashSet<long> list = Protectors(portal, out ZDO holder);
			long who = PlayerId(peer);
			if (list == null || (who != 0L && list.Contains(who)))
			{
				return true;
			}
			RefuseTakeDown(peer, portal, holder, hit != null ? "hit" : "take down");
			return false;
		}
	}
}
