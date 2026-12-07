using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class CharacterGuard
	{
		/*
			The list lives next to the world save, one line per character, tab separated:
			id, first seen, last seen, reason, account, name, what it wore when it left, raids it was ready for then.
		*/
		private static void Load()
		{
			World world = ZNet.World;
			s_path = Path.Combine(SaveSystem.GetWorldsSaveRootPath(world.m_fileSource), world.m_name + ".characters.txt");
			s_records.Clear();
			string read = File.Exists(s_path) ? s_path : File.Exists(s_path + ".tmp") ? s_path + ".tmp" : null;
			if (read == null)
			{
				return;
			}
			if (read != s_path)
			{
				ServersidePlugin.logger.LogWarning($"Character guard: {Path.GetFileName(s_path)} is missing; reading {Path.GetFileName(read)}, left by a save that was cut short");
			}
			foreach (string line in File.ReadAllLines(read))
			{
				if (line.StartsWith("#", StringComparison.Ordinal))
				{
					continue;
				}
				string[] f = line.Split('\t');
				if (f.Length < 8 || !long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id))
				{
					continue;
				}
				s_records[id] = new Record
				{
					id = id,
					firstSeen = ParseTime(f[1]),
					lastSeen = ParseTime(f[2]),
					reason = f[3],
					account = f[4],
					name = f[5],
					wearing = f[6] == "-" ? null : Split(f[6].Replace(' ', ',')),
					progress = f[7] == "-" ? null : Split(f[7]),
				};
			}
		}

		private static void Save()
		{
			if (s_path == null || s_failed)
			{
				return;
			}
			try
			{
				Write();
			}
			catch (Exception e)
			{
				ServersidePlugin.logger.LogWarning($"Character guard: could not save {s_path}: {e.Message}");
			}
		}

		private static void Write()
		{
			List<string> lines = new List<string>
			{
				"# Sarkastic.gg Dedicated Simulation: characters known on this world (character guard). Tab separated:",
				"# id, first seen, last seen (UTC), why known, account, name, worn when last leaving, raids ready for then ('-' = not seen leaving yet).",
			};
			foreach (Record r in s_records.Values.OrderBy(r => r.firstSeen))
			{
				lines.Add(string.Join("\t", new[]
				{
					r.id.ToString(CultureInfo.InvariantCulture), FormatTime(r.firstSeen), FormatTime(r.lastSeen), Clean(r.reason), Clean(r.account), Clean(r.name),
					r.wearing == null ? "-" : string.Join(" ", r.wearing), r.progress == null ? "-" : string.Join(",", r.progress),
				}));
			}
			Files.WriteAllLines(s_path, lines);
		}

		private static string Clean(string s)
		{
			return (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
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
