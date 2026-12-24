using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class WorldStats
	{
		private static readonly int Craft = "VSS_WorldStats_Craft".GetStableHashCode();
		private static readonly int Discover = "VSS_WorldStats_Discover".GetStableHashCode();
		private static readonly int Query = "VSS_WorldStats_Query".GetStableHashCode();
		private const string Reply = "VSS_WorldStats_Reply";
		private static readonly int ReplyHash = Reply.GetStableHashCode();

		private class Dataset
		{
			public Func<bool> enabled;
			public bool item, sensitive;
			public Func<string[], bool> valid;
			public Func<string, string> read;
		}

		private static readonly Dictionary<string, Dataset> s_datasets = new Dictionary<string, Dataset>
		{
			{ "crafts", Aggregate(() => Configuration.worldStatsCrafts.Value, "@") },
			{ "built", Aggregate(() => Configuration.worldStatsBuilt.Value, "$") },
			{ "destroyed", Aggregate(() => Configuration.worldStatsDestroyed.Value, "%") },
			{ "pickups", Aggregate(() => Configuration.worldStatsPickups.Value, "&") },
			{ "positions", Restricted(() => Configuration.worldStatsPositions.Value, Positions, PeerKey) },
			{ "equipment", Restricted(() => Configuration.worldStatsEquipment.Value, Equipment, PeerKey) },
			{ "sessions", Restricted(() => Configuration.worldStatsSessions.Value, Sessions, PeerKey) },
			{ "locations", Restricted(() => Configuration.worldStatsLocations.Value, Locations, PrefabKey) },
			{ "causes", new Dataset { enabled = () => Configuration.worldStatsCauses.Value, read = key => Read("#" + key, false) } },
			{ "day", new Dataset { enabled = () => Configuration.worldStatsDay.Value, valid = k => k.Length == 1 && k[0] == "",
				read = key => EnvMan.instance.GetDay().ToString(Inv) } },
			{ "bosses", new Dataset { enabled = () => Configuration.worldStatsBosses.Value, read = key => Read("!" + key, false) } },
			{ "players", new Dataset { enabled = () => Configuration.worldStatsPlayers.Value, valid = k => k.Length == 1 && k[0] == "",
				read = key => ZNet.instance.GetNrOfPlayers().ToString(Inv) } },
			{ "clock", new Dataset { enabled = () => Configuration.worldStatsClock.Value, valid = k => k.Length == 1 && k[0] == "",
				read = key => ((long)ZNet.instance.GetTimeSeconds()).ToString(Inv) } },
			{ "keys", new Dataset { enabled = () => Configuration.worldStatsKeys.Value, valid = k => k.Length == 1 && Name(k[0]),
				read = key => ZoneSystem.instance.GetGlobalKey(key) ? "1" : "0" } },
			{ "regions", new Dataset { enabled = () => Configuration.worldStatsRegions.Value, sensitive = true,
				valid = k => k.Length == 2 && Coordinate(k[0]) && Coordinate(k[1]), read = Region } },
			{ "kills", new Dataset { enabled = () => Kills, read = key => Read(key, false) } },
			{ "drops", new Dataset { enabled = () => Drops, item = true, read = key => Read(key, false) } },
			{ "yield", new Dataset { enabled = () => Paired, item = true,
				read = key => Read(key.Substring(0, key.LastIndexOf(',')), true) + "," + Read(key, true) } }
		};

		private static string Read(string key, bool paired)
		{
			return s_counts.TryGetValue(key, out Count count) ? (paired ? count.paired : count.total).ToString(Inv) : "0";
		}

		private static bool Name(string value)
		{
			if (string.IsNullOrEmpty(value) || value.Length > 64)
			{
				return false;
			}
			foreach (char c in value)
			{
				if (!(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_' || c == '-'))
				{
					return false;
				}
			}
			return true;
		}

		private static bool ValidKey(string[] key, bool item)
		{
			return key.Length == (item ? 3 : 2) && Name(key[0]) && (!item || Name(key[2]))
				&& int.TryParse(key[1], NumberStyles.None, Inv, out int level) && level <= 100 && key[1] == level.ToString(Inv);
		}

		private static readonly int Subscribe = "VSS_WorldStats_Subscribe".GetStableHashCode();
		private static readonly int Cancel = "VSS_WorldStats_Cancel".GetStableHashCode();

		private static bool Allowed(ZNetPeer peer, Dataset table)
		{
			if (!table.enabled()) return false;
			if (!table.sensitive || !Configuration.worldStatsAdminsOnly.Value) return true;
			string host = peer.m_rpc?.GetSocket()?.GetHostName();
			return !string.IsNullOrEmpty(host) && ZNet.instance.IsAdmin(host);
		}

		private static bool Coordinate(string value)
		{
			return int.TryParse(value, NumberStyles.AllowLeadingSign, Inv, out int n)
				&& n >= -200 && n <= 200 && value == n.ToString(Inv);
		}

		private static string Region(string key)
		{
			int count = 0;
			foreach (var peer in ZNet.instance.GetPeers())
			{
				if (peer.IsReady() && Mathf.FloorToInt(peer.m_refPos.x / 100).ToString(Inv) + ","
					+ Mathf.FloorToInt(peer.m_refPos.z / 100).ToString(Inv) == key) count++;
			}
			return count.ToString(Inv);
		}

		private class Subscription
		{
			public Dataset table;
			public string topic;
			public string[] keys, values;
		}

		private static string Answer(ZNetPeer peer, int method, string request)
		{
			bool discovery = method == Discover;
			string[] fields = request.Split('|');
			if (fields.Length != (discovery || method == Cancel ? 2 : 4) || fields[0] != "1" || !Name(fields[1]) || fields[1].Length > 32)
				return null;

			var subscriptions = s_clients.GetOrCreateValue(peer).subscriptions;
			string id = fields[1];
			string prefix = "1|" + id + "|";
			if (method == Cancel)
			{
				subscriptions.Remove(id);
				return null;
			}
			if (discovery)
			{
				List<string> names = new List<string>();
				foreach (var dataset in s_datasets)
					if (Allowed(peer, dataset.Value)) names.Add(dataset.Key);
				return prefix + "VSS|" + string.Join(",", names);
			}
			string topic = fields[2];
			if (!s_datasets.TryGetValue(topic, out Dataset table) || !Allowed(peer, table)) return null;
			if (method == Subscribe && subscriptions.Count >= 16 && !subscriptions.ContainsKey(id)) return null;
			string[] keys = fields[3].Split(';');
			if (keys.Length > 16) return null;
			string[] values = new string[keys.Length];
			for (int i = 0; i < keys.Length; i++)
			{
				string[] parts = keys[i].Split(',');
				if (!(table.valid != null ? table.valid(parts) : ValidKey(parts, table.item))) return null;
				values[i] = table.read(keys[i]);
			}
			if (method == Subscribe)
				subscriptions[id] = new Subscription { table = table, topic = topic, keys = keys, values = values };
			return prefix + topic + "|" + string.Join(";", values);
		}

		private static float s_next;
		[HarmonyPatch(typeof(ZNet), "Update")]
		public static class Flush_Patch
		{
			static void Postfix()
			{
				float now = Time.realtimeSinceStartup;
				if (now < s_next) return;
				s_next = now + Mathf.Clamp(Configuration.worldStatsFlushSeconds.Value, 2, 60);
				if (!Ready()) return;
				var cache = new Dictionary<string, string>();
				foreach (var peer in ZNet.instance.GetPeers())
				{
					if (!peer.IsReady() || !s_clients.TryGetValue(peer, out Budget client)) continue;
					try
					{
						foreach (var pair in client.subscriptions)
						{
							var sub = pair.Value;
							if (!Allowed(peer, sub.table)) continue;
							List<string> changes = null;
							for (int i = 0; i < sub.keys.Length; i++)
							{
								string key = sub.topic + "|" + sub.keys[i];
								if (!cache.TryGetValue(key, out string value))
									cache[key] = value = sub.table.read(sub.keys[i]);
								if (value == sub.values[i]) continue;
								if (changes == null) changes = new List<string>();
								changes.Add(i.ToString(Inv) + "," + value);
							}
							if (changes == null) continue;
							string message = "1|" + pair.Key + "|" + sub.topic + "|+" + string.Join(";", changes);
							ZRoutedRpc.instance.InvokeRoutedRPC(peer.m_uid, Reply, message);
							for (int i = 0; i < sub.keys.Length; i++)
								sub.values[i] = cache[sub.topic + "|" + sub.keys[i]];
						}
					}
					catch (Exception e) { s_faults.Warn(e); }
				}
			}
		}

		[HarmonyPatch(typeof(ZNet), "Disconnect")]
		public static class Disconnect_Patch
		{
			static void Prefix(ZNetPeer peer) => s_clients.Remove(peer);
		}

		private class Budget
		{
			public long kills, deaths;
			public readonly Dictionary<string, Subscription> subscriptions = new Dictionary<string, Subscription>();
			private float m_until;
			private int m_used;

			public bool Take()
			{
				float now = Time.realtimeSinceStartup;
				if (now >= m_until)
				{
					m_until = now + 10f;
					m_used = 0;
				}
				if (m_used >= 12)
				{
					return false;
				}
				m_used++;
				return true;
			}
		}

		private static ConditionalWeakTable<ZNetPeer, Budget> s_clients = new ConditionalWeakTable<ZNetPeer, Budget>();

		// At Register<T> the connection is already lost, the sender is just a field of the
		// incoming packet and the parameters have been deserialized. Check all three here.
		[HarmonyPatch(typeof(ZRoutedRpc), "RPC_RoutedRPC")]
		public static class RoutedRPC_Patch
		{
			[HarmonyPriority(Priority.First)]
			static bool Prefix(ZRpc rpc, ZPackage pkg)
			{
				int start = pkg.GetPos();
				bool ours = false;
				try
				{
					pkg.ReadLong();
					long sender = pkg.ReadLong();
					long target = pkg.ReadLong();
					ZDOID zdo = pkg.ReadZDOID();
					int method = pkg.ReadInt();
					if (!zdo.IsNone() || (method != Craft && method != Discover && method != Query && method != Subscribe && method != Cancel && method != ReplyHash))
					{
						return true;
					}
					ours = true;
					if (method == ReplyHash || !ZNet.instance || !ZNet.instance.IsServer() || target == 0 || target != ZNet.GetUID())
					{
						return false;
					}
					ZNetPeer peer = ZNet.instance.GetPeer(rpc);
					if (peer == null || !peer.IsReady() || peer.m_uid != sender || sender == target
						|| !s_clients.GetOrCreateValue(peer).Take())
					{
						return false;
					}
					int size = pkg.ReadInt();
					if (size < 1 || size > 2048 || size != pkg.Size() - pkg.GetPos())
					{
						return false;
					}
					string request = pkg.ReadString();
					if (pkg.GetPos() == pkg.Size() && Ready())
					{
						if (method == Craft)
						{
							RecordCraft(peer, request);
							return false;
						}
						string answer = Answer(peer, method, request);
						if (answer != null && answer.Length <= 1024)
						{
							ZRoutedRpc.instance.InvokeRoutedRPC(sender, Reply, answer);
						}
					}
					return false;
				}
				catch (Exception e)
				{
					if (ours && !(e is System.IO.IOException || e is FormatException || e is ArgumentException))
					{
						s_faults.Warn(e);
					}
					return !ours;
				}
				finally
				{
					pkg.SetPos(start);
				}
			}
		}
	}
}
