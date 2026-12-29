using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class ItemLedger
	{
		// ---- Stations and altars (their calls run on the server, which owns them near players) ---------------

		private static void Fed(long sender, string item, string how, ref bool undo)
		{
			if (!s_ready || Configuration.itemLedgerMode.Value == Mode.Off || item == null || !s_tracked.ContainsKey(item.GetStableHashCode()))
			{
				return;
			}
			Account account = AccountOf(sender);
			if (account == null)
			{
				return;
			}
			int missing = Out(account, item, 1, 1, how);
			undo = Report(account, sender, missing, item, 1, how);
		}

		// The wearing check: what each player wears and holds must be explained, and so must its upgrades.
		private static void CheckWorn()
		{
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (!peer.IsReady() || peer.m_characterID.IsNone())
				{
					continue;
				}
				ZDO character = Peers.Character(peer);
				Account account = character != null ? AccountOf(peer.m_uid) : null;
				if (account == null)
				{
					continue;
				}
				account.wornNow = new HashSet<string>(Worn.Select(slot => s_tracked.TryGetValue(character.GetInt(slot, 0), out string item) ? item : null).Where(item => item != null), StringComparer.Ordinal);
				foreach (int slot in Worn)
				{
					if (!s_tracked.TryGetValue(character.GetInt(slot, 0), out string item))
					{
						continue;
					}
					int quality = WornQuality.TryGetValue(slot, out int qualitySlot) ? Mathf.Max(1, character.GetInt(qualitySlot, 1)) : 1;
					if (s_wornSeen.Add($"{account.id}|{item}|{quality}"))
					{
						Wears(account, peer.m_uid, item, quality);
					}
				}
			}
		}

		private static void Wears(Account account, long peer, string item, int quality)
		{
			int known = account.quality.TryGetValue(item, out int q) ? q : 1;
			Unbreak(account, item, 1 - Have(account, item));
			if (Have(account, item) >= 1)
			{
				/*
					Upgraded since it was last seen, at a crafting station with its materials or at the upgrade
					station with upgrader items (free here while those are not tracked). Only reported when
					neither way can be explained; the account is left as it is.
				*/
				if (quality > known && s_recipes.TryGetValue(item, out List<RecipeInfo> recipes))
				{
					List<KeyValuePair<string, int>> MissingFor(Dictionary<string, int> needs)
					{
						return needs.Select(n => new KeyValuePair<string, int>(n.Key, Missing(account, n.Key, n.Value, 1))).Where(m => m.Value > 0).ToList();
					}
					List<KeyValuePair<string, int>> missing = MissingFor(Needs(recipes[0], known + 1, quality, false));
					if (missing.Count > 0 && recipes[0].upgradeStation)
					{
						List<KeyValuePair<string, int>> other = MissingFor(Needs(recipes[0], known + 1, quality, true));
						missing = other.Sum(m => m.Value) < missing.Sum(m => m.Value) ? other : missing;
					}
					foreach (KeyValuePair<string, int> m in missing)
					{
						Report(account, peer, m.Value, m.Key, 1, $"upgraded {item} to quality {quality} with", canTakeAway: false);
					}
				}
				SeenQuality(account, item, quality);
				return;
			}
			if (Make(account, item, 1, quality, 0) >= 1)
			{
				SeenQuality(account, item, quality);
				return;
			}
			Report(account, peer, 1, item, quality, "wears", canTakeAway: false);
			SeenQuality(account, item, quality);
		}

		// ---- Keeping the accounts ------------------------------------------------------------------------------

		private static void MarkDirty()
		{
			if (!s_dirty)
			{
				s_dirty = true;
				s_saveAt = Time.time + 30f;
			}
		}

		/*
			<world>.items.txt next to the world save. A "started" line, then one line per character, tab
			separated: id, exact or unknown, counting since, name, item=amount,..., item@quality,...,
			item=supposed broken,...
		*/
		private static void Load()
		{
			World world = ZNet.World;
			s_path = Path.Combine(SaveSystem.GetWorldsSaveRootPath(world.m_fileSource), world.m_name + ".items.txt");
			s_started = DateTime.UtcNow;
			string read = File.Exists(s_path) ? s_path : File.Exists(s_path + ".tmp") ? s_path + ".tmp" : null;
			if (read == null)
			{
				MarkDirty();
				return;
			}
			if (read != s_path)
			{
				ServersidePlugin.logger.LogWarning($"Item ledger: {Path.GetFileName(s_path)} is missing; reading {Path.GetFileName(read)}, left by a save that was cut short");
			}
			foreach (string line in File.ReadAllLines(read))
			{
				string[] f = line.Split('\t');
				if (f[0] == "started" && f.Length > 1)
				{
					s_started = ParseTime(f[1]);
					continue;
				}
				if (line.StartsWith("#", StringComparison.Ordinal) || f.Length < 5 || !long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id))
				{
					continue;
				}
				Account account = new Account { id = id, exact = f[1] == "exact", since = ParseTime(f[2]), name = f[3] };
				foreach (string pair in f[4].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
				{
					string[] kv = pair.Split('=');
					if (kv.Length == 2 && int.TryParse(kv[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
					{
						account.balance[kv[0]] = n;
					}
				}
				if (f.Length > 5)
				{
					foreach (string pair in f[5].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
					{
						string[] kv = pair.Split('@');
						if (kv.Length == 2 && int.TryParse(kv[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
						{
							account.quality[kv[0]] = n;
						}
					}
				}
				if (f.Length > 6)
				{
					foreach (string pair in f[6].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
					{
						string[] kv = pair.Split('=');
						if (kv.Length == 2 && int.TryParse(kv[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n))
						{
							account.broken[kv[0]] = n;
						}
					}
				}
				s_accounts[id] = account;
			}
		}

		public static void Save()
		{
			if (s_path == null || !s_ready)
			{
				return;
			}
			s_dirty = false;
			try
			{
				Write();
			}
			catch (Exception e)
			{
				ServersidePlugin.logger.LogWarning($"Item ledger: could not save {s_path}: {e.Message}");
			}
		}

		private static void Write()
		{
			List<string> lines = new List<string>
			{
				"# Sarkastic.gg Dedicated Simulation: item ledger -- what each character got on this world and still has by the count. Tab separated:",
				"# id, exact/unknown (unknown = what it carried when counting began is not known), counting since (UTC), name, item=amount,..., item@highest quality seen,..., item=supposed broken at an upgrade station,...",
				"started\t" + FormatTime(s_started),
			};
			foreach (Account a in s_accounts.Values.OrderBy(a => a.since))
			{
				lines.Add(string.Join("\t", new[]
				{
					a.id.ToString(CultureInfo.InvariantCulture), a.exact ? "exact" : "unknown", FormatTime(a.since), (a.name ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '),
					string.Join(",", a.balance.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value.ToString(CultureInfo.InvariantCulture)}")),
					string.Join(",", a.quality.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}@{kv.Value.ToString(CultureInfo.InvariantCulture)}")),
					string.Join(",", a.broken.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value.ToString(CultureInfo.InvariantCulture)}")),
				}));
			}
			Files.WriteAllLines(s_path, lines);
		}

		private static string FormatTime(DateTime t)
		{
			return t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
		}

		private static DateTime ParseTime(string s)
		{
			return DateTime.TryParseExact(s, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
				DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime t) ? t : DateTime.UtcNow;
		}
	}
}
