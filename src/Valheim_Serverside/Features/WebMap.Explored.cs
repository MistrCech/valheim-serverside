using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class WebMap
	{
		// Marks the disc the game marks (Minimap.Explore); returns whether any cell was new.
		private static bool Explore(Account account, Vector3 at, int radius)
		{
			// A position that is not a number, or too far out to touch a cell, marks nothing (and the conversion below stays defined).
			float fx = at.x / PixelMetres + Grid / 2, fz = at.z / PixelMetres + Grid / 2;
			if (!(fx > -radius - 1 && fx < Grid + radius + 1 && fz > -radius - 1 && fz < Grid + radius + 1))
			{
				return false;
			}
			int px = Mathf.RoundToInt(fx), py = Mathf.RoundToInt(fz);
			bool changed = false;
			for (int y = py - radius; y <= py + radius; y++)
			{
				if (y < 0 || y >= Grid)
				{
					continue;
				}
				for (int x = px - radius; x <= px + radius; x++)
				{
					if (x < 0 || x >= Grid || (x - px) * (x - px) + (y - py) * (y - py) > radius * radius)
					{
						continue;
					}
					int bit = y * Grid + x;
					byte mask = (byte)(1 << (bit & 7));
					if ((account.bits[bit >> 3] & mask) == 0)
					{
						account.bits[bit >> 3] |= mask;
						account.cells++;
						changed = true;
					}
				}
			}
			return changed;
		}

		// Where the player's game says the player is: what the game's own map of players, and the zones sent to it, go by.
		private static Vector3 PositionOf(ZNetPeer peer)
		{
			return peer.GetRefPos();
		}

		private static void TrackPlayers()
		{
			int radius = Mathf.Max(1, (int)Mathf.Ceil(Configuration.webMapExploreRadius.Value / PixelMetres));
			s_pass++;
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (!peer.IsReady() || peer.m_characterID.IsNone())
				{
					continue;
				}
				string key = KeyOf(peer);
				if (key == null)
				{
					continue;
				}
				if (!s_accounts.TryGetValue(key, out Account account))
				{
					s_accounts[key] = account = new Account { id = key };
					s_indexDirty = true;
				}
				account.seen = s_pass;
				Ensure(account);
				string name = Peers.CleanName(peer.m_playerName, "");
				if (account.name != name)
				{
					account.name = name;
					s_indexDirty = true;
				}
				account.last = Unix();
				s_indexDirty = true;
				if (Explore(account, PositionOf(peer), radius))
				{
					account.dirty = true;
				}
			}
			// A player who left lets go of the map once it is written.
			foreach (Account a in s_accounts.Values)
			{
				if (a.bits != null && a.seen != s_pass && !a.dirty)
				{
					a.bits = null;
				}
			}
		}

		private static string IndexText()
		{
			StringBuilder text = new StringBuilder("# account\tname\tcells explored\tlast seen online (unix s)\n");
			foreach (Account a in s_accounts.Values.OrderBy(a => a.id, StringComparer.Ordinal))
			{
				text.Append(a.id).Append('\t').Append(a.name).Append('\t').Append(a.cells.ToString(Inv)).Append('\t').Append(a.last.ToString(Inv)).Append('\n');
			}
			return text.ToString();
		}

		// Hands what changed to the writer. `last` is the write before the world saves or the server stops.
		private static void SaveExplored(bool last)
		{
			List<KeyValuePair<string, byte[]>> changed = null;
			foreach (Account a in s_accounts.Values)
			{
				if (a.dirty)
				{
					(changed ?? (changed = new List<KeyValuePair<string, byte[]>>())).Add(new KeyValuePair<string, byte[]>(a.id, (byte[])a.bits.Clone()));
					a.dirty = false;
				}
			}
			if (changed == null && !s_indexDirty)
			{
				return;
			}
			s_indexDirty = false;
			string folder = Path.Combine(s_dir, "explored"), index = IndexText();
			Enqueue(() =>
			{
				if (changed != null)
				{
					foreach (KeyValuePair<string, byte[]> job in changed)
					{
						try
						{
							WriteBitset(Path.Combine(folder, job.Key + ".bin"), job.Value);
						}
						catch (Exception e)
						{
							s_unwritten.Enqueue(job);
							s_messages.Enqueue($"could not write the map of an account ({e.Message}); tried again at the next write");
						}
					}
				}
				WriteText(Path.Combine(folder, "index.tsv"), index);
			});
			if (last)
			{
				Drain(10f);
				if (changed != null)
				{
					ServersidePlugin.logger.LogInfo($"Web map: written before the world is saved or the server stops: {changed.Count} explored map(s) that had changed");
				}
			}
		}
	}
}
