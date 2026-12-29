using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	/*
		StatCredit: a player's own game counts their chops and mining only when it runs the tree, log or rock
		they hit. TreeBase.RPC_Damage, TreeLog.RPC_Damage, MineRock.RPC_Hit and MineRock5.RPC_Damage each return
		at once unless the game that receives the hit owns the object, and add to the player's stats
		(TreeChops, Tree, TreeTier*, LogChops, Logs, MineHits, Mines, MineTier*) only if
		`hit.GetAttacker() == Player.m_localPlayer`. In vanilla the player who chops is usually the owner. With
		this mod the server owns them, has no local player, and nobody gets the stat: the Steam achievement
		"The Lumberjack" (Tree, 500) cannot be earned here (MistrCech/valheim-serverside#10).

		Here a player's hit on such an object the server owns hands the object to that player's game, as the
		mod already does for a ship and its driver: the server makes the player the owner and passes the hit on,
		and the player's game runs it as vanilla does, stats included. The hit is held back until the server
		has sent that game the new owner (ZDOMan.ZDOPeer.m_zdos records what each player was sent; ZDO data and
		routed RPCs go over the same connection, in order): a hit that arrived first would be dropped as one for
		an object the game does not own. While the player stays near, the object stays theirs; Core's
		ReleaseNearbyZDOS hands it back to the server once they leave, as for everything a player owns.

		A hit that arrives for an object a player's game owns -- from another player whose game has not yet
		heard of the handover -- is passed on to that owner the same way instead of being dropped. A hit whose
		owner left before it could be passed on is run on the server, as without this fix.
	*/
	public class StatCredit : IFeature
	{
		public bool FeatureEnabled()
		{
			return Configuration.fixStatCredit.Value;
		}

		private const float GiveUpSeconds = 10f;

		private class Pending
		{
			public ZDOID id;
			public long target;
			public Type component;
			public string method;   // the handler, run by reflection on the server
			public string rpc;      // the name the handler is registered under, sent to the owner
			public object[] args;   // without the sender
			public float since;
		}

		private static readonly List<Pending> s_pending = new List<Pending>();
		private static readonly HashSet<ZDOID> s_waiting = new HashSet<ZDOID>();
		private static bool s_replaying;

		// True when the hit was taken over: the caller skips the vanilla handler.
		private static bool TakeOver(long sender, ZNetView nview, Type component, string method, string rpc, HitData hit, params object[] args)
		{
			if (s_replaying || hit == null || !ZNet.instance || !ZNet.instance.IsServer() || nview == null || !nview.IsValid())
			{
				return false;
			}
			ZDO zdo = nview.GetZDO();
			long server = ZNet.GetUID();
			long owner = zdo.GetOwner();
			long target;
			if (owner == server)
			{
				// The attacker is what the hit says: it counts only when it is the character of the game that sent the hit.
				target = AttackerPeer(hit);
				if (target == 0L || target != sender)
				{
					return false;
				}
				zdo.SetOwner(target);
				if (component == typeof(MineRock) || component == typeof(MineRock5))
				{
					AntiCheat.HandedOver(zdo, target, hit);
				}
			}
			else if (owner != 0L && ZNet.instance.GetPeer(owner) != null)
			{
				target = owner;
			}
			else
			{
				return false;
			}
			ForceSend(target, zdo.m_uid);
			s_pending.Add(new Pending { id = zdo.m_uid, target = target, component = component, method = method, rpc = rpc, args = args, since = Time.time });
			return true;
		}

		// The connection of the player who made the hit, or 0 if it was not a connected player.
		private static long AttackerPeer(HitData hit)
		{
			Player player = hit.GetAttacker() as Player;
			if (!player || !player.m_nview || !player.m_nview.IsValid())
			{
				return 0L;
			}
			long peer = player.m_nview.GetZDO().GetOwner();
			return peer != ZNet.GetUID() && ZNet.instance.GetPeer(peer) != null ? peer : 0L;
		}

		private static ZDOMan.ZDOPeer FindZDOPeer(long uid)
		{
			foreach (ZDOMan.ZDOPeer peer in ZDOMan.instance.m_peers)
			{
				if (peer.m_peer != null && peer.m_peer.m_uid == uid)
				{
					return peer;
				}
			}
			return null;
		}

		private static void ForceSend(long uid, ZDOID id)
		{
			FindZDOPeer(uid)?.m_forceSend.Add(id);
		}

		// Whether the server has sent this player's game the object's current owner.
		private static bool KnowsOwner(long uid, ZDO zdo)
		{
			ZDOMan.ZDOPeer peer = FindZDOPeer(uid);
			return peer != null && peer.m_zdos.TryGetValue(zdo.m_uid, out ZDOMan.ZDOPeer.PeerZDOInfo info) && info.m_ownerRevision == zdo.OwnerRevision;
		}

		private static void Flush()
		{
			if (s_pending.Count == 0)
			{
				return;
			}
			long server = ZNet.GetUID();
			s_waiting.Clear();
			for (int i = 0; i < s_pending.Count; i++)
			{
				Pending p = s_pending[i];
				// Hits on one object stay in order: one still waiting holds back the later ones.
				if (s_waiting.Contains(p.id))
				{
					continue;
				}
				ZDO zdo = ZDOMan.instance.GetZDO(p.id);
				bool done = true;
				if (zdo == null)
				{
					// Destroyed meanwhile: there is nothing left to hit.
				}
				else if (zdo.GetOwner() == server || zdo.GetOwner() == 0L)
				{
					RunHere(zdo, p);
				}
				else
				{
					p.target = zdo.GetOwner();
					if (KnowsOwner(p.target, zdo))
					{
						object[] parameters = p.args;
						ZRoutedRpc.instance.InvokeRoutedRPC(p.target, p.id, p.rpc, parameters);
					}
					else if (ZNet.instance.GetPeer(p.target) == null || Time.time - p.since > GiveUpSeconds)
					{
						ServersidePlugin.logger.LogDebug($"StatCredit: {p.method} for {p.id} could not be passed on to {p.target}; run on the server");
						zdo.SetOwner(server);
						RunHere(zdo, p);
					}
					else
					{
						done = false;
					}
				}
				if (done)
				{
					s_pending.RemoveAt(i--);
				}
				else
				{
					s_waiting.Add(p.id);
				}
			}
		}

		private static void RunHere(ZDO zdo, Pending p)
		{
			ZNetView nview = ZNetScene.instance ? ZNetScene.instance.FindInstance(zdo) : null;
			Component target = nview ? nview.GetComponent(p.component) : null;
			MethodInfo method = AccessTools.Method(p.component, p.method);
			if (!target || method == null)
			{
				return;
			}
			// The game's handler acts only for the object's owner, and an object nobody is near has none.
			if (zdo.GetOwner() != ZNet.GetUID())
			{
				zdo.SetOwner(ZNet.GetUID());
			}
			object[] parameters = new object[p.args.Length + 1];
			parameters[0] = ZNet.GetUID();
			Array.Copy(p.args, 0, parameters, 1, p.args.Length);
			s_replaying = true;
			try
			{
				method.Invoke(target, parameters);
			}
			catch (Exception e)
			{
				// The hit is dropped, as it would be had the game's own call failed; the caller takes it off the list either way.
				s_faults.Warn($"{p.method} for {p.id}", e is TargetInvocationException && e.InnerException != null ? e.InnerException : e);
			}
			finally
			{
				s_replaying = false;
			}
		}

		private static readonly FaultLog s_faults = new FaultLog("StatCredit");

		[HarmonyPatch(typeof(ZDOMan), "Update")]
		public static class ZDOMan_Update_Patch
		{
			static void Postfix()
			{
				if (ZNet.instance && ZNet.instance.IsServer() && ZDOMan.instance != null)
				{
					// Nothing may leave this postfix: the rest of ZNet.Update, the world save among it, comes after ZDOMan.Update.
					try
					{
						Flush();
					}
					catch (Exception e)
					{
						s_pending.Clear();
						s_faults.Warn("the waiting hits were dropped", e);
					}
				}
			}
		}

		[HarmonyPatch(typeof(TreeBase), "RPC_Damage")]
		public static class TreeBase_RPC_Damage_Patch
		{
			static bool Prefix(TreeBase __instance, long sender, HitData hit)
			{
				return !TakeOver(sender, __instance.m_nview, typeof(TreeBase), "RPC_Damage", "RPC_Damage", hit, hit);
			}
		}

		[HarmonyPatch(typeof(TreeLog), "RPC_Damage")]
		public static class TreeLog_RPC_Damage_Patch
		{
			static bool Prefix(TreeLog __instance, long sender, HitData hit)
			{
				return !TakeOver(sender, __instance.m_nview, typeof(TreeLog), "RPC_Damage", "RPC_Damage", hit, hit);
			}
		}

		[HarmonyPatch(typeof(MineRock), "RPC_Hit")]
		public static class MineRock_RPC_Hit_Patch
		{
			static bool Prefix(MineRock __instance, long sender, HitData hit, int hitAreaIndex)
			{
				return !TakeOver(sender, __instance.m_nview, typeof(MineRock), "RPC_Hit", "Hit", hit, hit, hitAreaIndex);
			}
		}

		[HarmonyPatch(typeof(MineRock5), "RPC_Damage")]
		public static class MineRock5_RPC_Damage_Patch
		{
			static bool Prefix(MineRock5 __instance, long sender, HitData hit, int hitAreaIndex)
			{
				return !TakeOver(sender, __instance.m_nview, typeof(MineRock5), "RPC_Damage", "RPC_Damage", hit, hit, hitAreaIndex);
			}
		}
	}
}
