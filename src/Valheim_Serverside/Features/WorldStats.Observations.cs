using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class WorldStats
	{
		private static bool PrefabKey(string[] parts) => parts.Length == 1 && Name(parts[0]);

		private static Dataset Aggregate(Func<bool> enabled, string prefix) => new Dataset
		{
			enabled = enabled, valid = PrefabKey, read = key => Read(prefix + key + ",1", false)
		};

		private static Dataset Restricted(Func<bool> enabled, Func<string, string> read, Func<string[], bool> valid)
			=> new Dataset { enabled = enabled, sensitive = true, read = read, valid = valid };

		private static void Record(string prefix, string prefab)
		{
			if (!Name(prefab)) return;
			try
			{
				Add(prefix + prefab, "1", null, 1, 0);
				s_dirty = true;
			}
			catch (Exception e) { Fail(e); }
		}

		private static HashSet<string> s_recipes;

		private static void RecordCraft(ZNetPeer peer, string request)
		{
			if (!Configuration.worldStatsCrafts.Value || !request.StartsWith("1|", StringComparison.Ordinal)
				|| !Name(request.Substring(2)) || Peers.Character(peer) == null || !ObjectDB.instance) return;
			if (s_recipes == null)
			{
				s_recipes = new HashSet<string>();
				foreach (var recipe in ObjectDB.instance.m_recipes)
					if (recipe && recipe.m_enabled && recipe.m_item) s_recipes.Add(recipe.m_item.name);
			}
			string item = request.Substring(2);
			if (s_recipes.Contains(item)) Record("@", item);
		}

		private static bool PeerKey(string[] parts) => parts.Length == 1
			&& long.TryParse(parts[0], NumberStyles.AllowLeadingSign, Inv, out long id)
			&& id != 0 && id.ToString(Inv) == parts[0];

		private static ZNetPeer FindPeer(string key)
		{
			var peer = ZNet.instance.GetPeer(long.Parse(key, Inv));
			return peer != null && peer.IsReady() ? peer : null;
		}

		private static string Point(Vector3 p) => Mathf.RoundToInt(p.x).ToString(Inv) + ","
			+ Mathf.RoundToInt(p.y).ToString(Inv) + "," + Mathf.RoundToInt(p.z).ToString(Inv);

		private static string Positions(string key)
		{
			var peer = FindPeer(key);
			return peer == null ? "-" : Point(peer.m_refPos);
		}

		private static readonly int[] Slots = { ZDOVars.s_rightItem, ZDOVars.s_leftItem, ZDOVars.s_chestItem,
			ZDOVars.s_legItem, ZDOVars.s_helmetItem, ZDOVars.s_shoulderItem, ZDOVars.s_utilityItem };

		private static string Equipment(string key)
		{
			var zdo = Peers.Character(FindPeer(key));
			if (zdo == null) return "-";
			int occupied = 0;
			foreach (int slot in Slots) if (zdo.GetInt(slot) != 0) occupied++;
			return occupied.ToString(Inv);
		}

		private static string Sessions(string key)
		{
			var peer = FindPeer(key);
			if (peer == null) return "-";
			var stats = s_clients.GetOrCreateValue(peer);
			return stats.kills.ToString(Inv) + "," + stats.deaths.ToString(Inv);
		}

		private static readonly Dictionary<string, Vector3> s_locations = new Dictionary<string, Vector3>();
		private static int s_locationCount = -1;
		private static string Locations(string key)
		{
			if (!ZoneSystem.instance) return "-";
			var instances = ZoneSystem.instance.m_locationInstances;
			if (instances.Count != s_locationCount)
			{
				s_locations.Clear();
				foreach (var site in instances.Values)
				{
					string name = site.m_location?.m_prefabName;
					if (Name(name) && (!s_locations.TryGetValue(name, out Vector3 previous)
						|| site.m_position.sqrMagnitude < previous.sqrMagnitude)) s_locations[name] = site.m_position;
				}
				s_locationCount = instances.Count;
			}
			return s_locations.TryGetValue(key, out Vector3 pos) ? Point(pos) : "-";
		}

		private static ZNetPeer s_sender;
		private static ZDO s_newObject;

		[HarmonyPatch(typeof(ZDOMan), "RPC_ZDOData")]
		public static class Incoming_Patch
		{
			static void Prefix(ZRpc rpc)
			{
				if ((Configuration.worldStatsBuilt.Value || Configuration.worldStatsSessions.Value) && Ready())
					s_sender = ZNet.instance.GetPeer(rpc);
			}

			static void Finalizer()
			{
				s_sender = null;
				s_newObject = null;
			}
		}

		[HarmonyPatch(typeof(ZDOMan), "CreateNewZDO", typeof(ZDOID), typeof(Vector3), typeof(int))]
		public static class Created_Patch
		{
			static void Postfix(ZDO __result)
			{
				if (s_sender != null) s_newObject = __result;
			}
		}

		[HarmonyPatch(typeof(ZDO), "Deserialize", typeof(ZPackage))]
		public static class Received_Patch
		{
			static void Prefix(ZDO __instance, out bool __state)
			{
				__state = s_sender != null && Configuration.worldStatsSessions.Value && Peers.OwnsCharacter(s_sender)
					&& s_sender.m_characterID == __instance.m_uid && !__instance.GetBool(ZDOVars.s_dead);
			}

			static void Postfix(ZDO __instance, bool __state)
			{
				if (s_sender == null || s_failed) return;
				try
				{
					if (__state && __instance.GetBool(ZDOVars.s_dead)) s_clients.GetOrCreateValue(s_sender).deaths++;
					if (s_newObject != __instance || !Configuration.worldStatsBuilt.Value
						|| __instance.m_uid.UserID != s_sender.m_uid || __instance.GetLong(ZDOVars.s_creator) == 0
						|| ZDOMan.instance.m_deadZDOs.ContainsKey(__instance.m_uid)) return;
					var prefab = ZNetScene.instance.GetPrefab(__instance.GetPrefab());
					if (prefab && prefab.GetComponent<Piece>()) Record("$", prefab.name);
				}
				catch (Exception e) { s_faults.Warn(e); }
				finally { s_newObject = null; }
			}
		}

		[HarmonyPatch(typeof(ZDOMan), "HandleDestroyedZDO")]
		public static class Removed_Patch
		{
			static void Prefix(ZDOID uid)
			{
				try
				{
					if ((!Configuration.worldStatsDestroyed.Value && !Configuration.worldStatsPickups.Value) || !Ready()) return;
					var zdo = ZDOMan.instance.GetZDO(uid);
					if (zdo == null || !ZNetScene.instance) return;
					var prefab = ZNetScene.instance.GetPrefab(zdo.GetPrefab());
					if (!prefab) return;
					if (Configuration.worldStatsDestroyed.Value && zdo.GetLong(ZDOVars.s_creator) != 0 && prefab.GetComponent<Piece>())
						Record("%", prefab.name);
					if (!Configuration.worldStatsPickups.Value || !prefab.GetComponent<ItemDrop>()) return;
					var owner = ZNet.instance.GetPeer(zdo.GetOwner());
					if (owner != null && owner.IsReady() && (owner.m_refPos - zdo.GetPosition()).sqrMagnitude <= 25f)
						Record("&", prefab.name);
				}
				catch (Exception e) { s_faults.Warn(e); }
			}
		}
	}
}
