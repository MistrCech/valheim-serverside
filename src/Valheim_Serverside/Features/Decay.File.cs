using FeaturesLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class Decay
	{
		// ---- the file -----------------------------------------------------------------------------------------------------

		private static void Load()
		{
			s_loaded = true;
			s_people.Clear();
			s_episodes.Clear();
			s_exempt.Clear();
			World world = ZNet.World;
			s_path = Path.Combine(SaveSystem.GetWorldsSaveRootPath(world.m_fileSource), world.m_name + ".decay.txt");
			string read = File.Exists(s_path) ? s_path : File.Exists(s_path + ".tmp") ? s_path + ".tmp" : null;
			bool hasOrigin = false;
			long fileWorld = 0L;
			if (read != null)
			{
				try
				{
					foreach (string line in File.ReadAllLines(read))
					{
						if (line.Length == 0 || line[0] == '#')
						{
							continue;
						}
						string[] f = line.Split('\t');
						switch (f[0])
						{
							case "firstrun":
								s_origin = FromUnix(long.Parse(f[1], CultureInfo.InvariantCulture));
								hasOrigin = true;
								break;
							case "uptime":
								s_upBase = double.Parse(f[1], CultureInfo.InvariantCulture);
								break;
							case "world":
								fileWorld = long.Parse(f[1], CultureInfo.InvariantCulture);
								break;
							case "person":
								long pid = long.Parse(f[1], CultureInfo.InvariantCulture);
								s_people[pid] = new Person
								{
									id = pid,
									lastActive = FromUnix(long.Parse(f[2], CultureInfo.InvariantCulture)),
									name = f.Length > 3 ? f[3] : "",
									admin = f.Length > 4 && f[4] == "1",
								};
								break;
							case "exempt":
								s_exempt.Add(long.Parse(f[1], CultureInfo.InvariantCulture));
								break;
							case "episode":
								s_episodes[f[1]] = new Episode
								{
									key = f[1],
									tier = (Tier)int.Parse(f[2], CultureInfo.InvariantCulture),
									started = FromUnix(long.Parse(f[3], CultureInfo.InvariantCulture)),
									fadeSeconds = double.Parse(f[4], CultureInfo.InvariantCulture),
									creator = long.Parse(f[5], CultureInfo.InvariantCulture),
									keepers = new HashSet<long>(f[6].Split(',').Where(x => x.Length > 0).Select(x => long.Parse(x, CultureInfo.InvariantCulture))),
									owner = f.Length > 7 ? f[7] : "",
								};
								break;
						}
					}
					if (!hasOrigin && (s_people.Count > 0 || s_episodes.Count > 0))
					{
						throw new InvalidDataException("the first line ('firstrun') is missing, so the times in it mean nothing");
					}
				}
				catch (Exception e)
				{
					// What cannot be read must not be written over: decay stays off until the server restarts.
					s_failed = true;
					ServersidePlugin.logger.LogError($"Decay: cannot read {s_path} ({e.Message}); decay stays off until it is fixed or removed and the server restarted");
					return;
				}
				if (fileWorld != 0L && fileWorld != world.m_uid)
				{
					// The file belongs to another world of the same name (wiped and made anew): its times and its players say nothing about this one.
					string other = s_path + ".other-world";
					try
					{
						File.Copy(read, other, true);
					}
					catch (Exception e)
					{
						ServersidePlugin.logger.LogWarning($"Decay: could not keep a copy of the file of another world: {e.Message}");
					}
					ServersidePlugin.logger.LogWarning($"Decay: {Path.GetFileName(read)} belongs to another world of the name {world.m_name} (a copy is kept as {Path.GetFileName(other)}); decay starts from nothing");
					s_people.Clear();
					s_episodes.Clear();
					s_exempt.Clear();
					hasOrigin = false;
					read = null;
				}
			}
			if (!hasOrigin)
			{
				// A new file: the server's own clock starts now, and nobody is behind on it.
				s_origin = DateTime.UtcNow;
				s_upBase = 0.0;
				s_dirty = true;
			}
			s_watch.Restart();
			ServersidePlugin.logger.LogInfo($"Decay: {s_people.Count} player(s) and {s_episodes.Count} base(s) decaying in {Path.GetFileName(s_path)}; the server has run {TimeSpan.FromSeconds(s_upBase).TotalDays:0.#} days under decay");
		}

		private static void Save()
		{
			if (s_path == null || s_failed || !s_loaded)
			{
				return;
			}
			s_dirty = false;
			try
			{
				List<string> lines = new List<string>
				{
					"# Sarkastic.gg Dedicated Simulation: base decay. Tab separated (firstrun, uptime, world / person id lastActive name admin / exempt id / episode key tier started fadeSeconds creator keepers owner). Times are Unix seconds on the server's own clock: the first run plus the time the server has run under decay. Edit only while the server is stopped.",
					"firstrun\t" + Inv(Unix(s_origin)),
					"uptime\t" + Inv((long)Math.Max(0.0, (Now() - s_origin).TotalSeconds)),
					"world\t" + Inv(ZNet.World.m_uid),
				};
				lines.AddRange(s_people.Values.OrderBy(p => p.id).Select(p => string.Join("\t", new[] { "person", Inv(p.id), Inv(Unix(p.lastActive)), p.name, p.admin ? "1" : "0" })));
				lines.AddRange(s_exempt.OrderBy(i => i).Select(i => "exempt\t" + Inv(i)));
				lines.AddRange(s_episodes.Values.OrderBy(e => e.key, StringComparer.Ordinal).Select(e => string.Join("\t", new[]
				{
					"episode", e.key, Inv((int)e.tier), Inv(Unix(e.started)), Inv((long)e.fadeSeconds), Inv(e.creator), string.Join(",", e.keepers.Select(Inv)), e.owner,
				})));
				string temp = s_path + ".tmp";
				File.WriteAllLines(temp, lines);
				if (File.Exists(s_path))
				{
					File.Delete(s_path);
				}
				File.Move(temp, s_path);
				if (s_saveFailing)
				{
					s_saveFailing = false;
					ServersidePlugin.logger.LogInfo($"Decay: {Path.GetFileName(s_path)} can be written again");
				}
			}
			catch (Exception e)
			{
				s_dirty = true;
				s_saveFailing = true;
				ServersidePlugin.logger.LogWarning($"Decay: could not save {s_path}: {e.Message}");
			}
		}

		// ---- the tick and the console -------------------------------------------------------------------------------------

		public static void Tick()
		{
			if (!ZNet.instance || !ZNet.instance.IsServer())
			{
				return;
			}
			if (Configuration.decayMode.Value == Mode.Off)
			{
				// The decay clock stands still while decay is off, and a pass in slices is dropped.
				s_run = null;
				s_sliced = false;
				if (s_watch.IsRunning)
				{
					s_watch.Stop();
				}
				return;
			}
			if (s_failed || !Ready())
			{
				return;
			}
			if (!s_loaded)
			{
				Load();
				if (s_failed)
				{
					return;
				}
				ServersidePlugin.logger.LogInfo($"Decay: {Configuration.decayMode.Value}. Wards {Configuration.decayWardGraceDays.Value:0.#} + {Configuration.decayWardFadeDays.Value:0.#} days, workbench (within {Configuration.decayWorkbenchRadius.Value:0.#} m) {Configuration.decayWorkbenchGraceDays.Value:0.#} + {Configuration.decayWorkbenchFadeDays.Value:0.#}, nothing {Configuration.decayNoneGraceDays.Value:0.#} + {Configuration.decayNoneFadeDays.Value:0.#}; "
					+ $"a player is active after {Configuration.decayActiveMinutes.Value:0.#} minutes in the game; {s_exempt.Count} player(s) exempt");
				s_nextScan = Time.time + 60f;
			}
			else if (!s_watch.IsRunning)
			{
				s_watch.Start();
			}
			if (Time.time >= s_nextTrack)
			{
				Track();
			}
			if (s_run != null || Time.time >= s_nextScan)
			{
				Step();
			}
			if (Time.time >= s_nextSave)
			{
				// The file also keeps the uptime, which moves on whatever else changes.
				s_nextSave = Time.time + SaveSeconds;
				Save();
			}
		}

		private static List<string> BuildReport(List<Base> bases, DateTime now)
		{
			List<string> lines = new List<string>();
			foreach (Base b in bases.OrderBy(x => x.candidate.start))
			{
				Candidate c = b.candidate;
				double days = (c.start - now).TotalDays;
				string when = days > 36500 ? "never (a keeper is exempt)" : days <= 0 ? "starts to decay at the next pass" : $"starts to decay in {days:0.#} days, gone {days + TierFade(c.tier):0.#} days from now";
				string last = days > 36500 ? "" : $" (last active {c.activity:yyyy-MM-dd})";
				lines.Add($"  {TierName(c.tier)} of {Peers.CleanName(c.owner)}, {b.pieces.Count} piece(s){Kinds(b.pieces)}: {Spread(b)}, kept by {string.Join(", ", c.keepers.Select(Name))}{last}: {when}");
			}
			foreach (Episode e in s_episodes.Values.OrderBy(x => x.started))
			{
				lines.Add($"  {TierName(e.tier)} of {Peers.CleanName(e.owner)}: DECAYING since {e.started:yyyy-MM-dd HH:mm}, gone {(e.started + TimeSpan.FromSeconds(e.fadeSeconds) - now).TotalDays:0.#} days from now, {e.pieces} piece(s) left; held again if its builder, or another claim on a piece, is active");
			}
			return lines;
		}

		private static string Find(string who, out long id)
		{
			id = 0L;
			if (long.TryParse(who, NumberStyles.Integer, CultureInfo.InvariantCulture, out long numeric))
			{
				id = numeric;
				return null;
			}
			List<Person> found = s_people.Values.Where(p => string.Equals(p.name, who, StringComparison.OrdinalIgnoreCase)).ToList();
			if (found.Count == 1)
			{
				id = found[0].id;
				return null;
			}
			return found.Count == 0 ? $"no player called '{who}' is known (a player id works too)" : $"'{who}' is more than one player: use the id";
		}

		public static string Console(string[] words)
		{
			if (Configuration.decayMode.Value == Mode.Off)
			{
				return "decay is off ([Decay] Mode)";
			}
			if (s_failed)
			{
				return "decay is stopped: its file could not be read (see the log)";
			}
			if (!s_loaded)
			{
				return "decay has not started yet";
			}
			string sub = words.Length > 1 ? words[1].ToLowerInvariant() : "";
			if (sub == "away" || sub == "exempt" || sub == "unexempt")
			{
				int need = sub == "away" ? 4 : 3;
				if (words.Length < need)
				{
					return sub == "away" ? "usage: decay away <player|all> <days>" : $"usage: decay {sub} <player>";
				}
				string who = string.Join(" ", words, 2, words.Length - (sub == "away" ? 3 : 2));
				double days = 0.0;
				if (sub == "away" && (!double.TryParse(words[words.Length - 1], NumberStyles.Float, CultureInfo.InvariantCulture, out days) || double.IsNaN(days) || days < 0 || days > 365))
				{
					return "days must be a number between 0 and 365";
				}
				if (sub == "away" && who.ToLowerInvariant() == "all")
				{
					// only ever later: a longer holiday somebody has is not cut short
					DateTime until = Now().AddDays(days);
					foreach (Person person in s_people.Values)
					{
						if (person.lastActive < until)
						{
							person.lastActive = until;
						}
					}
					s_dirty = true;
					Save();
					Log($"everybody known ({s_people.Count}) is away for {days:0.#} days (console)");
					return $"{s_people.Count} player(s) count as active until {until:yyyy-MM-dd HH:mm} at least; a player the server meets later is not covered";
				}
				string problem = Find(who, out long id);
				if (problem != null)
				{
					return problem;
				}
				if (sub == "away")
				{
					Person person = Known(id);
					person.lastActive = Now().AddDays(days);
					s_dirty = true;
					Save();
					Log($"{Name(id)} is away for {days:0.#} days (console)");
					return $"{Name(id)} counts as active until {person.lastActive:yyyy-MM-dd HH:mm}";
				}
				if (sub == "exempt")
				{
					s_exempt.Add(id);
				}
				else
				{
					s_exempt.Remove(id);
					if (s_people.TryGetValue(id, out Person person))
					{
						person.admin = false;
					}
				}
				s_dirty = true;
				Save();
				Log($"{Name(id)} is {(sub == "exempt" ? "left out of" : "put back under")} decay (console)");
				return $"{Name(id)} is {(sub == "exempt" ? "exempt from" : "under")} decay" + (sub == "unexempt" && Configuration.decayExemptAdmins.Value ? " (until the server sees them online as an admin again)" : "");
			}
			if (sub == "clear")
			{
				return Clear();
			}
			if (sub == "scan")
			{
				string did = Scan();
				return (did.Length > 0 ? did + "\n" : "") + Describe();
			}
			return Describe();
		}

		public static string Describe()
		{
			DateTime now = Now();
			List<string> lines = new List<string>
			{
				$"decay {Configuration.decayMode.Value}: {s_people.Count} player(s) known, {s_exempt.Count} exempt, {s_episodes.Count} base(s) decaying; the decay clock reads {now:yyyy-MM-dd HH:mm} (it counts only the time the server runs under decay, so dates here and in the log are on it, not on the calendar)",
			};
			foreach (Person p in s_people.Values.OrderBy(x => x.lastActive))
			{
				double idle = (now - p.lastActive).TotalDays;
				lines.Add($"  {Name(p.id)} ({p.id}): " + (idle < 0 ? $"away for {-idle:0.#} more days" : $"{idle:0.#} days since last active") + (IsExempt(p.id) ? (s_exempt.Contains(p.id) ? ", exempt" : ", exempt (admin)") : ""));
			}
			lines.AddRange(s_report);
			return string.Join("\n", lines);
		}
	}
}
