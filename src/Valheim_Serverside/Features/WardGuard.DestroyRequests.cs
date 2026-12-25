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
		// What a hit is: indirect = not a player's own: it has no attacker (fire, a falling object, a catapult, a cart), or a creature
		// made it in the game of the player who sent it (a raid, a monster they lured). A player's own hit, or one whose attacker is not
		// known, is not. text says what it is, for the log ("Catapult, no attacker").
		private struct HitInfo
		{
			public bool indirect;
			public string text;
		}

		// Reads the hit out of the packet (pkg just past the header: it moves it on, so read once).
		private static HitInfo ReadHit(ZNetPeer peer, ZPackage pkg)
		{
			HitInfo info = new HitInfo { text = "?" };
			try
			{
				ZPackage parameters = pkg.ReadPackage();
				HitData hit = new HitData();
				hit.Deserialize(ref parameters);
				if (hit.m_attacker.IsNone())
				{
					info.indirect = true;
					info.text = hit.m_hitType + ", no attacker";
					return info;
				}
				ZDO attacker = ZDOMan.instance.GetZDO(hit.m_attacker);
				info.indirect = attacker != null && attacker.GetPrefab() != s_player && attacker.GetOwner() == peer.m_uid;
				info.text = hit.m_hitType + ", " + (attacker == null ? "an attacker that is not known" : attacker.GetPrefab() == s_player ? "a player" : NameOf(attacker) + (info.indirect ? " run by the sender's own game" : " run by another game"));
				return info;
			}
			catch (Exception e)
			{
				Fault(e);
				return default(HitInfo);
			}
		}

		/*
			RPC DestroyZDO: a count and that many ids. The game sends it only for what it owns (ZDOMan.DestroyZDO
			queues nothing else), so the ones that another game or the server owns are what a modified game does.
			So are the ones that no game owns -- the server takes what is near a player, so those are where nobody
			is -- when they are out of the sender's sight, or a build the sender may not act on.
			LogOnly counts them; On takes them out of the request. With Claims On, a build that the sender may not act on
			and does not own is taken out whatever this setting says.
		*/
		private static bool DestroyRequest(ZNetPeer peer, Header h, ZPackage pkg, out ZPackage replacement)
		{
			replacement = null;
			Mode mode = Configuration.wardGuardDestroyRequests.Value;
			bool log = Configuration.wardGuardDestroyLog.Value;
			if (mode == Mode.Off && !log && Configuration.wardGuardClaims.Value != Mode.On)
			{
				return true;
			}
			// The request's one parameter is a package of its own: the parameters hold it length-prefixed.
			ZPackage parameters = pkg.ReadPackage().ReadPackage();
			int count = parameters.ReadInt();
			// The count is the client's own. The game destroys id after id as it reads them and stops at the first that is missing,
			// so of a request that says more than it holds, what it holds is read here; On then passes on the right count.
			long held = (parameters.m_stream.Length - parameters.GetPos()) / 12L;
			bool cut = count > held;
			if (cut)
			{
				count = (int)held;
			}
			if (count <= 0)
			{
				return !cut || mode != Mode.On;
			}
			List<ZDOID> keep = new List<ZDOID>(Math.Min(count, 4096));
			int unowned = 0;
			int barred = 0;
			bool claims = Configuration.wardGuardClaims.Value == Mode.On;
			List<ZDO> foreign = new List<ZDO>();
			long sender = log ? PlayerId(peer) : 0L;
			for (int i = 0; i < count; i++)
			{
				ZDOID id = parameters.ReadZDOID();
				ZDO zdo = ZDOMan.instance.GetZDO(id);
				long owner = zdo != null ? zdo.GetOwner() : 0L;
				bool taken = false;
				if (zdo != null && owner == 0L && (OutOfSight(peer, zdo.GetPosition()) || NotTheirs(peer, zdo)))
				{
					foreign.Add(zdo);
					unowned++;
					taken = mode == Mode.On;
				}
				else if (zdo != null && owner != 0L && owner != peer.m_uid)
				{
					foreign.Add(zdo);
					taken = mode == Mode.On;
				}
				// Claims does not let the sender's game take over a build that the sender may not act on; it cannot have it destroyed without owning it either.
				if (claims && !taken && zdo != null && owner != peer.m_uid && NotTheirs(peer, zdo))
				{
					taken = true;
					barred++;
					Report(peer, zdo, null, "claim", "destroy without owning", true, zdo.GetLong(ZDOVars.s_creator, 0L));
				}
				if (!taken)
				{
					keep.Add(id);
				}
				if (log && zdo != null && !taken)
				{
					// DestroyLog: somebody's build, asked for by somebody else's game (what On takes out of the request stands, and is not noted)
					long builder = zdo.GetLong(ZDOVars.s_creator, 0L);
					if (builder != 0L && builder != sender)
					{
						bool theirs = owner == peer.m_uid;
						float health = zdo.GetFloat(ZDOVars.s_health, -1f);
						NoteDestroyed(builder, NameOf(zdo), zdo.GetPosition(), "request/" + peer.m_uid + (theirs ? "/own" : "/other"),
							$"{Peers.CleanName(peer.m_playerName)} ({sender}) ({(theirs ? "whose game owns it" : owner == 0L ? "which no game owns" : owner == ZDOMan.GetSessionID() ? "which the server owns" : "which another game owns")}) asked for {{it}} to be destroyed",
							health >= 0f ? health.ToString("0.#") : null);
					}
				}
			}
			if (mode != Mode.Off)
			{
				if (!s_destroyTally.TryGetValue(peer.m_uid, out DestroyTally tally))
				{
					s_destroyTally[peer.m_uid] = tally = new DestroyTally { since = Time.time, name = Peers.CleanName(peer.m_playerName) };
				}
				tally.requests++;
				tally.foreign += foreign.Count;
				tally.unowned += unowned;
				tally.cut += cut ? 1 : 0;
				foreach (ZDO zdo in foreign)
				{
					string name = NameOf(zdo);
					tally.prefabs[name] = tally.prefabs.TryGetValue(name, out int n) ? n + 1 : 1;
				}
				FlushTallies(mode);
			}
			if (barred == 0 && (mode != Mode.On || (foreign.Count == 0 && !cut)))
			{
				return true;
			}
			if (keep.Count == 0)
			{
				return false;
			}
			ZPackage list = new ZPackage();
			list.Write(keep.Count);
			foreach (ZDOID id in keep)
			{
				list.Write(id);
			}
			ZPackage rebuilt = new ZPackage();
			rebuilt.Write(list);
			rebuilt.SetPos(0);
			ZRoutedRpc.RoutedRPCData data = new ZRoutedRpc.RoutedRPCData
			{
				m_msgID = h.msg,
				m_senderPeerID = h.sender,
				m_targetPeerID = h.target,
				m_targetZDO = h.zdo,
				m_methodHash = h.method,
				m_parameters = rebuilt,
			};
			ZPackage wire = new ZPackage();
			data.Serialize(wire);
			wire.SetPos(0);
			replacement = wire;
			return true;
		}

		// Farther from where the game says it is than anything the server sends it: its game has no copy of what is there.
		private static bool OutOfSight(ZNetPeer peer, Vector3 at)
		{
			Vector2s a = ZoneSystem.GetZone(at);
			Vector2s b = ZoneSystem.GetZone(peer.GetRefPos());
			int reach = ZNet.instance.GetSyncedSimulationDistance().TotalSimulationDistance + 1;
			return Math.Abs(a.x - b.x) > reach || Math.Abs(a.y - b.y) > reach;
		}

		// Somebody's build that the rules of the ward guard do not let this player act on.
		private static bool NotTheirs(ZNetPeer peer, ZDO zdo)
		{
			long builder = zdo.GetLong(ZDOVars.s_creator, 0L);
			return builder != 0L && !MayActOn(peer, zdo, builder, out _, out _);
		}

		// What the destroy requests of a player came to, written out once the first was five minutes ago or the player has left.
		private static void FlushTallies(Mode mode)
		{
			foreach (long uid in s_destroyTally.Keys.ToList())
			{
				DestroyTally tally = s_destroyTally[uid];
				bool gone = ZNet.instance.GetPeer(uid) == null;
				if (!gone && Time.time - tally.since <= 300f)
				{
					continue;
				}
				s_destroyTally.Remove(uid);
				if (tally.foreign == 0 && tally.cut == 0)
				{
					continue;
				}
				string line = $"{tally.name} asked in {tally.requests} request(s) for {tally.foreign} object(s) that it does not own to be destroyed"
					+ (tally.unowned > 0 ? $" ({tally.unowned} of them no game's: out of its sight, or another's build)" : "")
					+ (tally.cut > 0 ? $"; {tally.cut} request(s) said more ids than they held" : "")
					+ (tally.prefabs.Count > 0 ? ": " + string.Join(", ", tally.prefabs.OrderByDescending(kv => kv.Value).Take(8).Select(kv => kv.Key + " x" + kv.Value)) : "")
					+ (mode == Mode.On ? " -- taken out" : " -- LogOnly: left in");
				ServersidePlugin.logger.LogInfo("Ward guard: " + line);
				GuardLog.Write("ward guard: " + line);
			}
		}

		// Where a build stands, for the log: whose, and the ward of others beside it that gives them nothing.
		private static string BuilderText(long builder, ZDO beside)
		{
			return $"; built by {PlayerName(builder)} ({builder}), " + (beside != null ? $"in the ward of {Peers.CleanName(beside.GetString(ZDOVars.s_creatorName, "?"))} at {Where(beside)}, whose list does not have them" : "no ward there");
		}

		// An answer to a request that is refused: sent to the player who asked, as the object would send it.
		private static void Answer(ZNetPeer peer, ZDOID zdo, string method, params object[] parameters)
		{
			ZRoutedRpc.instance.InvokeRoutedRPC(peer.m_uid, zdo, method, parameters);
		}
	}
}
