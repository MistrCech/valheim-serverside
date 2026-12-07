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
			return Configuration.wardGuardExemptAdmins.Value && peer != null && peer.m_socket != null && ZNet.instance.IsAdmin(peer.m_socket.GetHostName());
		}

		private static int PermittedKey(int i)
		{
			while (s_permittedKeys.Count <= i)
			{
				s_permittedKeys.Add(("pu_id" + s_permittedKeys.Count).GetStableHashCode());
			}
			return s_permittedKeys[i];
		}

		// On the ward's list: its creator, or a player who put their name on it (PrivateArea.HaveLocalAccess).
		private static bool OnList(ZDO ward, long player)
		{
			if (ward.GetLong(ZDOVars.s_creator, 0L) == player)
			{
				return true;
			}
			int count = Mathf.Min(ward.GetInt(ZDOVars.s_permitted, 0), 512);
			for (int i = 0; i < count; i++)
			{
				if (ward.GetLong(PermittedKey(i), 0L) == player)
				{
					return true;
				}
			}
			return false;
		}

		/*
			The game's rule (PrivateArea.CheckAccess, not the ward-placing form): nothing in the way where no enabled
			ward covers the place; otherwise one covering ward with the player on its list is enough. A player whose
			game has not told the server who they are yet (no character) is nobody: let in only where no ward is.
			denying is the first covering ward that does not have the player on its list.
		*/
		private static bool Allowed(Vector3 at, long player, out ZDO denying)
		{
			return Allowed(at, player, out denying, out _);
		}

		// covered: an enabled ward covers the place (allowed then means the player is on the list of one of them).
		private static bool Allowed(Vector3 at, long player, out ZDO denying, out bool covered)
		{
			denying = null;
			covered = false;
			foreach (ZDOID id in WorldIndex.Wards)
			{
				ZDO ward = ZDOMan.instance.GetZDO(id);
				if (ward == null || !s_wardRadius.TryGetValue(ward.GetPrefab(), out float radius) || !ward.GetBool(ZDOVars.s_enabled))
				{
					continue;
				}
				Vector3 p = ward.GetPosition();
				float dx = p.x - at.x;
				float dz = p.z - at.z;
				if (dx * dx + dz * dz >= radius * radius)
				{
					continue;
				}
				covered = true;
				if (player != 0L && OnList(ward, player))
				{
					denying = null;
					return true;
				}
				if (denying == null)
				{
					denying = ward;
				}
			}
			return denying == null;
		}

		// On the list of one of the builder's wards, switched on or not: the people the builder lets into their base.
		private static bool FriendOf(long builder, long player)
		{
			foreach (ZDOID id in WorldIndex.Wards)
			{
				ZDO ward = ZDOMan.instance.GetZDO(id);
				if (ward != null && s_wardRadius.ContainsKey(ward.GetPrefab()) && ward.GetLong(ZDOVars.s_creator, 0L) == builder && OnList(ward, player))
				{
					return true;
				}
			}
			return false;
		}

		// Where OutsideWards rules: the builder and the people on the list of one of the builder's wards.
		private static bool BuildersSide(long builder, long player)
		{
			return player != 0L && (player == builder || FriendOf(builder, player));
		}

		// OutsideWards: is this build left to its builder? Yes where no enabled ward covers it, and where only wards cover it whose
		// list does not have the builder on it (someone else's ward beside it). covering: then the first such ward.
		private static bool BuildersOwn(Vector3 at, long builder, out ZDO covering)
		{
			bool mine = Allowed(at, builder, out ZDO notTheirs, out bool covered);
			covering = mine ? null : notTheirs;
			return !covered || !mine;
		}

		// The builder of a build: its creator, or for a crop the one who planted it.
		private static long Builder(ZDO zdo)
		{
			long creator = zdo.GetLong(ZDOVars.s_creator, 0L);
			return creator != 0L ? creator : zdo.GetLong(s_planter, 0L);
		}

		// A request refused: a chest's question gets its no, the rest is dropped.
		private static bool Refuse(ZNetPeer peer, Header h)
		{
			if (s_answer.TryGetValue(h.method, out string answer))
			{
				ZRoutedRpc.instance.InvokeRoutedRPC(peer.m_uid, h.zdo, answer, false);
			}
			return false;
		}

		private static void Prune(List<Pending> list, float now)
		{
			list.RemoveAll(p => now - p.time > 60f || now < p.time);
			if (list.Count > 2000)
			{
				list.RemoveRange(0, list.Count - 2000);
			}
		}

		// A crop made (or updated) without a planter: the sapling it grew from may be gone already, else it is waited for.
		private static void CropMade(ZDO zdo, int prefab)
		{
			try
			{
				if (!s_crops.Contains(prefab) || zdo.GetLong(s_planter, 0L) != 0L)
				{
					return;
				}
				float now = Time.time;
				Prune(s_goneSaplings, now);
				Vector3 at = zdo.GetPosition();
				int best = -1;
				float bestD = float.MaxValue;
				for (int i = 0; i < s_goneSaplings.Count; i++)
				{
					float d = (s_goneSaplings[i].at - at).sqrMagnitude;
					if (d <= s_goneSaplings[i].reach * s_goneSaplings[i].reach && d < bestD)
					{
						best = i;
						bestD = d;
					}
				}
				if (best >= 0)
				{
					zdo.Set(s_planter, s_goneSaplings[best].planter);
					s_goneSaplings.RemoveAt(best);
					return;
				}
				Prune(s_newCrops, now);
				if (!s_newCrops.Exists(p => p.id == zdo.m_uid))
				{
					s_newCrops.Add(new Pending { id = zdo.m_uid, at = at, time = now });
				}
			}
			catch (Exception e)
			{
				if (s_cropErrors++ < 5)
				{
					ServersidePlugin.logger.LogWarning($"Ward guard: crop planter: {e.Message}");
				}
			}
		}

		// A sapling taken away (inside the game's HandleDestroyedZDO: never throws): the crop it grew into, made a moment ago, gets its
		// planter; else the planter waits a minute for the crop.
		private static void SaplingGone(ZDO zdo)
		{
			try
			{
				if (!s_saplings.TryGetValue(zdo.GetPrefab(), out float reach))
				{
					return;
				}
				long planter = zdo.GetLong(ZDOVars.s_creator, 0L);
				if (planter == 0L)
				{
					return;
				}
				float now = Time.time;
				Prune(s_newCrops, now);
				Vector3 at = zdo.GetPosition();
				int best = -1;
				float bestD = float.MaxValue;
				for (int i = 0; i < s_newCrops.Count; i++)
				{
					float d = (s_newCrops[i].at - at).sqrMagnitude;
					if (d <= reach * reach && d < bestD)
					{
						best = i;
						bestD = d;
					}
				}
				if (best >= 0)
				{
					ZDO crop = ZDOMan.instance.GetZDO(s_newCrops[best].id);
					s_newCrops.RemoveAt(best);
					if (crop != null && crop.GetLong(s_planter, 0L) == 0L)
					{
						crop.Set(s_planter, planter);
						return;
					}
				}
				Prune(s_goneSaplings, now);
				s_goneSaplings.Add(new Pending { at = at, planter = planter, reach = reach, time = now });
			}
			catch (Exception e)
			{
				if (s_cropErrors++ < 5)
				{
					ServersidePlugin.logger.LogWarning($"Ward guard: crop planter: {e.Message}");
				}
			}
		}

		// A player's name for the guard log: from their connection while they are online, else from a ward they built.
		private static string PlayerName(long player)
		{
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (PlayerId(peer) == player)
				{
					return Clean(peer.m_playerName);
				}
			}
			foreach (ZDOID id in WorldIndex.Wards)
			{
				ZDO ward = ZDOMan.instance.GetZDO(id);
				string name = ward != null && ward.GetLong(ZDOVars.s_creator, 0L) == player ? ward.GetString(ZDOVars.s_creatorName, "") : "";
				if (name.Length > 0)
				{
					return Clean(name);
				}
			}
			return "?";
		}

		// For the anti-cheat: may this player build at this place by the ward rule? True where no ward is known to say otherwise (the wards
		// cannot be read yet). denying is the first ward that covers the place and does not have the player on its list.
		internal static bool MayBuildAt(Vector3 at, long player, out ZDO denying)
		{
			denying = null;
			return !Ready() || Allowed(at, player, out denying);
		}

		private static string NameOf(ZDO zdo)
		{
			return zdo == null ? "?" : ZNetScene.instance.GetPrefab(zdo.GetPrefab())?.name ?? "#" + zdo.GetPrefab();
		}

		private static string Where(ZDO zdo)
		{
			Vector3 p = zdo.GetPosition();
			return $"{p.x:0},{p.z:0}";
		}

		// True if this key has not been answered for the last `seconds`.
		private static bool Rate(string key, float seconds)
		{
			if (s_rate.Count > 4000)
			{
				s_rate.Clear();
			}
			if (s_rate.TryGetValue(key, out float last) && Time.time - last < seconds)
			{
				return false;
			}
			s_rate[key] = Time.time;
			return true;
		}

		private static float s_errorsSince;

		private static void Fault(Exception e)
		{
			if (Time.realtimeSinceStartup - s_errorsSince > 900f)
			{
				s_errorsSince = Time.realtimeSinceStartup;
				s_errors = 0;
			}
			if (s_errors++ < 20)
			{
				ServersidePlugin.logger.LogWarning($"Ward guard: {e}");
			}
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
	}
}
