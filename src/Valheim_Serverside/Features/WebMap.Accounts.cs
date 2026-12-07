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
		// The file name of an account: its socket's host name, letters and digits only.
		private static string KeyOf(ZNetPeer peer)
		{
			string host = peer.m_socket != null ? peer.m_socket.GetHostName() : null;
			if (string.IsNullOrEmpty(host))
			{
				return null;
			}
			StringBuilder key = new StringBuilder();
			foreach (char c in host)
			{
				key.Append(c < 128 && (char.IsLetterOrDigit(c) || c == '_' || c == '-') ? c : '_');
				if (key.Length >= 64)
				{
					break;
				}
			}
			return key.ToString();
		}

		private static int Count(byte[] bits)
		{
			int n = 0;
			for (int i = 0; i < bits.Length; i++)
			{
				for (byte b = bits[i]; b != 0; b &= (byte)(b - 1))
				{
					n++;
				}
			}
			return n;
		}

		private static bool SafeKey(string key)
		{
			if (string.IsNullOrEmpty(key) || key.Length > 64)
			{
				return false;
			}
			foreach (char c in key)
			{
				if (!(c < 128 && (char.IsLetterOrDigit(c) || c == '_' || c == '-')))
				{
					return false;
				}
			}
			return true;
		}

		private static byte[] ReadBitset(string file)
		{
			byte[] bits = new byte[BitsetBytes];
			using (FileStream stream = File.OpenRead(file))
			using (GZipStream zip = new GZipStream(stream, CompressionMode.Decompress))
			{
				int got = 0, n;
				while (got < BitsetBytes && (n = zip.Read(bits, got, BitsetBytes - got)) > 0)
				{
					got += n;
				}
				if (got != BitsetBytes || zip.ReadByte() != -1)
				{
					throw new InvalidDataException($"not {BitsetBytes} bytes");
				}
			}
			return bits;
		}

		// What the accounts are, from the index and the folder. A map is read when it is needed (its player is online), so the memory
		// held is that of the players online, not of everyone who ever came.
		private static void Load()
		{
			if (s_loaded)
			{
				return;
			}
			s_loaded = true;
			string folder = Path.Combine(s_dir, "explored");
			string index = Path.Combine(folder, "index.tsv");
			if (File.Exists(index))
			{
				foreach (string line in File.ReadAllLines(index))
				{
					string[] f = line.Split('\t');
					if (f.Length >= 4 && !line.StartsWith("#") && SafeKey(f[0]) && File.Exists(Path.Combine(folder, f[0] + ".bin"))
						&& int.TryParse(f[2], NumberStyles.Integer, Inv, out int cells) && long.TryParse(f[3], NumberStyles.Integer, Inv, out long last))
					{
						s_accounts[f[0]] = new Account { id = f[0], name = f[1], cells = cells, last = last };
					}
				}
			}
			foreach (string file in Directory.GetFiles(folder, "*.bin"))
			{
				// A map the index does not list (the index was lost): counted once, and let go again.
				string id = Path.GetFileNameWithoutExtension(file);
				if (s_accounts.ContainsKey(id) || !SafeKey(id))
				{
					continue;
				}
				Account account = new Account { id = id, last = new DateTimeOffset(File.GetLastWriteTimeUtc(file)).ToUnixTimeSeconds() };
				s_accounts[id] = account;
				Ensure(account);
				account.bits = null;
				s_indexDirty = true;
			}
		}

		// Has the map of an account in memory: read from its file. A file that cannot be read is kept as .bad and the account starts again.
		private static void Ensure(Account account)
		{
			if (account.bits != null)
			{
				return;
			}
			string file = Path.Combine(s_dir, "explored", account.id + ".bin");
			byte[] bits = null;
			if (File.Exists(file))
			{
				try
				{
					bits = ReadBitset(file);
				}
				catch (Exception e)
				{
					try
					{
						File.Delete(file + ".bad");
						File.Move(file, file + ".bad");
					}
					catch (Exception)
					{
						// Left where it is; the next write replaces it.
					}
					ServersidePlugin.logger.LogWarning($"Web map: {Path.GetFileName(file)} cannot be read ({e.Message}); that account starts again, the file is kept as .bad");
				}
			}
			if (bits == null)
			{
				bits = new byte[BitsetBytes];
				account.cells = 0;
				s_indexDirty = true;
			}
			else
			{
				account.cells = Count(bits);
			}
			account.bits = bits;
		}
	}
}
