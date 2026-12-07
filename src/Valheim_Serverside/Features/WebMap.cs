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
	/*
		What a web map of the world needs, written as files for a program that serves them (nothing here talks to the network):

		live.json (public, every Interval seconds): who is online and where (all of them, or those who show their position), the
		portals whose tag begins with PortalPrefix, and with Bases the player-built pieces counted in squares of BaseCellMetres --
		no builders, no exact places; the world's id, not its seed (the seed makes the whole world, the places of its secrets
		included). places.json (private, every 5 minutes): the seed, every location of the world (what the game placed, and what
		it has not placed yet) and which bosses are beaten. explored/<account>.bin (private): the part of the map each account
		has been through, kept the way the game keeps its own map.

		A player's explored map lives in their game only (Minimap.m_explored is saved in the character and never sent), so here it
		is made again from where the character is: every 2 s a disc of the same size as the game's -- ceil(ExploreRadius / 12)
		cells of a 2048 x 2048 grid of 12 m cells, centred on (x / 12 + 1024, z / 12 + 1024), rounded -- is marked, exactly as
		Minimap.Explore marks it. What a player's game knew before this was on, and what a cartography table gave it, is not
		known here; the map starts when the feature does. The account is the one the player connects with (the host name of
		their socket, the Steam id on Steam), not the character.

		The files are written by one background thread (a copy of the data is handed over; the game's thread never waits for a
		disk, except in the last write when the world is saved or the server stops), each through a temporary file that then
		replaces the old one.
	*/
	public partial class WebMap : IFeature
	{
		public bool FeatureEnabled()
		{
			return Configuration.webMapEnabled.Value;
		}

		private const int Grid = 2048;
		private const float PixelMetres = 12f;
		private const int BitsetBytes = Grid * Grid / 8;
		private const float ExploreEvery = 2f;
		private const float SaveEvery = 60f;
		private const float PlacesEvery = 300f;
		private const float BasesEvery = 300f;
		private const int BasesPerFrame = 20000;

		private sealed class Account
		{
			public string id;
			public string name = "";
			public byte[] bits;	// null while the account is not online: its map is in its file only
			public int cells;
			public long last;
			public bool dirty;
			public int seen;	// the pass of TrackPlayers that found the account online last
		}

		private static readonly Dictionary<string, Account> s_accounts = new Dictionary<string, Account>();
		private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
		private static string s_dir, s_publicDir;
		private static bool s_failed, s_loaded, s_announced, s_indexDirty;
		private static float s_nextExplore, s_nextLive, s_nextPlaces, s_nextSave, s_nextBases;
		private static int s_pass;
		private static readonly FaultLog s_faults = new FaultLog("Web map", 5);

		// The squares of pieces: the last complete count, and the one being made.
		private static Dictionary<long, int> s_bases;
		private static List<ZDOID> s_scanList;
		private static int s_scanPos;
		private static Dictionary<long, int> s_scanCells;
		private static readonly System.Diagnostics.Stopwatch s_scanWatch = new System.Diagnostics.Stopwatch();
		private static double s_scanWorstMs, s_scanTotalMs;
		private static bool s_scanLogged;

		// The writer: one thread, jobs in order; what it could not do is reported back through these.
		private static BlockingCollection<Action> s_jobs;
		private static readonly ConcurrentQueue<KeyValuePair<string, byte[]>> s_unwritten = new ConcurrentQueue<KeyValuePair<string, byte[]>>();
		private static readonly ConcurrentQueue<string> s_messages = new ConcurrentQueue<string>();

		private static void Enqueue(Action job)
		{
			if (s_jobs == null)
			{
				s_jobs = new BlockingCollection<Action>(256);
				Thread writer = new Thread(() =>
				{
					foreach (Action next in s_jobs.GetConsumingEnumerable())
					{
						try
						{
							next();
						}
						catch (Exception e)
						{
							s_messages.Enqueue($"{e.GetType().Name}: {e.Message}");
						}
					}
				});
				writer.IsBackground = true;
				writer.Name = "Web map writer";
				writer.Start();
			}
			if (!s_jobs.TryAdd(job))
			{
				s_messages.Enqueue("the writer is behind (256 jobs waiting); this one is dropped");
			}
		}

		// Waits until what has been handed to the writer is written (at most `seconds`).
		private static void Drain(float seconds)
		{
			if (s_jobs == null)
			{
				return;
			}
			using (ManualResetEvent done = new ManualResetEvent(false))
			{
				if (s_jobs.TryAdd(() => done.Set()))
				{
					done.WaitOne(TimeSpan.FromSeconds(seconds));
				}
			}
		}

		private static void Report()
		{
			while (s_messages.TryDequeue(out string message))
			{
				s_faults.Warn(message);
			}
			// A map the writer could not write comes back, to be written again with whatever the account has done since (the account may
			// have let go of it, or read the old file again, in the meantime).
			while (s_unwritten.TryDequeue(out KeyValuePair<string, byte[]> back))
			{
				if (!s_accounts.TryGetValue(back.Key, out Account account))
				{
					continue;
				}
				if (account.bits == null)
				{
					account.bits = back.Value;
				}
				else
				{
					for (int i = 0; i < BitsetBytes; i++)
					{
						account.bits[i] |= back.Value[i];
					}
				}
				account.cells = Count(account.bits);
				account.dirty = true;
			}
		}

		private static void WriteText(string path, string text)
		{
			string temporary = path + ".tmp";
			File.WriteAllBytes(temporary, new UTF8Encoding(false).GetBytes(text));
			Files.Replace(temporary, path);
		}

		private static void WriteBitset(string path, byte[] bits)
		{
			string temporary = path + ".tmp";
			using (FileStream stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
			using (GZipStream zip = new GZipStream(stream, System.IO.Compression.CompressionLevel.Fastest))
			{
				zip.Write(bits, 0, bits.Length);
			}
			Files.Replace(temporary, path);
		}

		private static long Unix()
		{
			return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		}

		private static bool Resolve()
		{
			if (s_dir != null)
			{
				return true;
			}
			if (s_failed || ZNet.World == null)
			{
				return false;
			}
			try
			{
				string dir = Configuration.webMapDirectory.Value;
				if (string.IsNullOrWhiteSpace(dir))
				{
					dir = Path.Combine(SaveSystem.GetWorldsSaveRootPath(ZNet.World.m_fileSource), ZNet.World.m_name + ".webmap");
				}
				string pub = Configuration.webMapPublicDirectory.Value;
				if (string.IsNullOrWhiteSpace(pub))
				{
					pub = Path.Combine(dir, "public");
				}
				Directory.CreateDirectory(Path.Combine(dir, "explored"));
				Directory.CreateDirectory(pub);
				s_dir = dir;
				s_publicDir = pub;
				return true;
			}
			catch (Exception e)
			{
				s_failed = true;
				ServersidePlugin.logger.LogWarning($"Web map: the folders cannot be used ({e.Message}); nothing is written until the next start.");
				return false;
			}
		}
	}
}
