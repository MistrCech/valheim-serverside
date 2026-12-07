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
	/*
		Base decay: what players built is taken down by the server once the players it belongs to have stayed away
		long enough, so that abandoned bases do not fill the world for ever.

		A piece (anything with a creator) can be claimed three ways, and each claim has a grace (days since the last
		of the players who hold it was active) and a fade (days over which the piece then goes):
		- a ward that is switched on covers it (the game's own radius): the ward's owner and the players on its list
		  hold it. Defaults 14 + 10 days;
		- a workbench within WorkbenchRadius: its builder holds it. Defaults 7 + 10 days;
		- the piece's builder alone (all such pieces of one builder are one camp). Defaults 3 + 4 days.
		A piece is protected as long as any claim on it is still within its grace. When the last of them has lapsed it
		belongs to the base of that claim, and goes with it. (The claim that lapses last decides, not the one whose fade
		is longest: a builder who plays every day keeps their piece in a ward whose keepers are gone, and an active
		player's workbench keeps what stands within its reach.) The two halves of a portal pair are one thing: the pair
		lives while either end is held. A builder who is exempt (admins, and whoever `decay exempt` names) is always active
		for their own pieces and for the ward and workbench they built over their own pieces; over the pieces of others
		their ward or workbench holds only as long as its keepers really play, and a guest who is exempt on someone else's
		ward list counts as the guest they are. So under one ward there can be two claims at once: the builder's own pieces
		(never away, when the builder is exempt) and the pieces of others (held only by what the keepers really did); a
		base is the pieces that share a claim, by its key and the time it lapses, so they are two bases and the result
		does not depend on which piece the pass comes to first.

		The pass over the world runs in slices of some 4 ms of a frame each, the way the tick runs it,
		instead of 20 to 80 ms in one go: it takes a copy of the list of objects, works through it, and gives the frame back
		(yield) every few hundred objects when its slice is spent. Who is in the game is read again after the slices, before
		anything is judged or started. The console's `decay scan`, a login that finds the status old, and the tests run the
		whole pass at once.

		A player is active when they have been in the game ActiveMinutes in one go (a quick login is no activity). Nothing
		starts or is taken down while one of the players who hold the base is in the game, or while a player stands by a
		ship or cart that is due, or while a piece that is protected rests against it (the game would break that piece
		too), or while a player is connecting (the pass waits for the next one). A player the server has not met has their
		clock started when the server first sees their builds, so switching decay on takes down nothing at once. The clock
		counts only the time the server runs under decay: a week of maintenance takes nothing from anyone's grace.

		When the grace of a base is over an episode starts: every piece of the base gets the time at which it goes, spread
		over the fade: first the ward (within a day, so that a mistake -- a setting, an old file -- can be put right before
		it is gone for good; the ward is what keeps others from touching a base), then the top pieces (roofs, then walls,
		then floors), then what holds things (chests, beds, tables), the workbench last. At most MaxBeginsPerPass bases start
		in a pass. A piece's time is written to the piece itself (sgg_decay_at; sgg_decay_ep names the episode, which is its
		base's key and the time it started), so a base does not lose its protection level when its ward goes. The base's key
		is the kind, the builder and the place of its ward or workbench, because the game numbers its objects anew every time
		the world is loaded and a number would not outlive a restart. Pieces go without a trace (no debris; what is in a chest
		goes with it). The ones that go within a day are worn: their health is cut to a fifth, which the game shows as broken
		wood and stone, and a hammer can still repair them. Every pass the marked pieces are judged again, one by one: a piece
		whose builder (or any other claim on it) is active again is unmarked (a worn piece is whole again), and an episode
		whose pieces are all unmarked is over. What is gone is gone; a ward has to be built again.

		Mode DryRun does all of this except changing the world: it writes what it would do to the log. Mode On changes it.
		The players, when they were last active, who is exempt, the episodes in progress and the world they belong to are kept
		in <world>.decay.txt.

		Players are told shortly after they join: a base that is decaying, and one that starts to soon. The server console
		has `decay` (who is away and for how long, every base and its stage), `decay away <player|all> <days>`,
		`decay exempt <player>`, `decay unexempt <player>`, `decay clear` (unmark everything, mend what is worn, forget the
		episodes) and `decay scan`.
	*/
	public partial class Decay : IFeature
	{
		public enum Mode { Off, DryRun, On }

		public bool FeatureEnabled()
		{
			return Configuration.decayMode.Value != Mode.Off;
		}

		private enum Tier { None = 0, Bench = 1, Ward = 2 }

		private class Person
		{
			public long id;
			public string name = "";
			public DateTime lastActive;
			public bool admin;
		}

		private class Episode
		{
			public string key;
			public Tier tier;
			public DateTime started;
			public double fadeSeconds;
			public long creator;
			public HashSet<long> keepers = new HashSet<long>();
			public string owner = "";
			public int pieces;

			// What the pieces carry: the base's key and the time the episode started, so a mark left over from an earlier
			// episode of the same base (a game that held on to it) does not name this one.
			public int Id
			{
				get
				{
					int h = (key + "@" + Unix(started).ToString(CultureInfo.InvariantCulture)).GetStableHashCode();
					return h == 0 ? 1 : h;
				}
			}
		}

		private class Session
		{
			public float since;
			public long player;
			public bool told;
		}

		private struct Piece
		{
			public ZDOID id;
			public Vector3 at;
			public long creator;
			public int prefab;
			public long stampAt;
			public int stampEpisode;
			public ZDOID partner;
		}

		private struct Protector
		{
			public ZDOID id;
			public Vector3 at;
			public float radius;
			public Tier tier;
			public long creator;
			public HashSet<long> keepers;
			// For the builder's own pieces (an exempt builder is always active), and for everybody else's (what the keepers really did).
			public DateTime activity, realActivity;
			public string name;
			// KeyOf(tier, creator, at), made once a pass rather than for every piece it covers.
			public string key;
		}

		/*
			The wards and workbenches by where they stand, so that a piece looks only at those that can cover it: the ones in its cell
			of a grid a metre wider than the widest claim, and in the eight cells around it. Before, each piece looked at all of them: every
			piece of the world times every ward and workbench. They are gone through in the order of the list, as before, so where two
			claims are equally good the same one wins.
		*/
		private sealed class ProtectorGrid
		{
			private readonly Dictionary<long, List<int>> m_cells = new Dictionary<long, List<int>>();
			private readonly List<int> m_near = new List<int>();
			private readonly float m_size = 1f;

			public ProtectorGrid(List<Protector> protectors)
			{
				foreach (Protector p in protectors)
				{
					m_size = Math.Max(m_size, p.radius);
				}
				// a metre wider than the widest claim: a piece just inside a claim's edge is never two cells away by a rounding
				m_size += 1f;
				for (int i = 0; i < protectors.Count; i++)
				{
					Vector3 at = protectors[i].at;
					long cell = Key((long)Math.Floor(at.x / m_size), (long)Math.Floor(at.z / m_size));
					if (!m_cells.TryGetValue(cell, out List<int> list))
					{
						m_cells[cell] = list = new List<int>();
					}
					list.Add(i);
				}
			}

			private static long Key(long cx, long cz)
			{
				return cx * 1000003L + cz;
			}

			// The ones that may cover this place, by their place in the list. The same list is handed out again by the next call.
			public List<int> Near(Vector3 at)
			{
				m_near.Clear();
				long cx = (long)Math.Floor(at.x / m_size), cz = (long)Math.Floor(at.z / m_size);
				for (long dx = -1; dx <= 1; dx++)
				{
					for (long dz = -1; dz <= 1; dz++)
					{
						if (m_cells.TryGetValue(Key(cx + dx, cz + dz), out List<int> list))
						{
							m_near.AddRange(list);
						}
					}
				}
				m_near.Sort();
				return m_near;
			}
		}

		// A builder's own claim on a piece (no ward or workbench over it): the same for each of their pieces, made once a pass.
		private static readonly Dictionary<long, Candidate> s_alone = new Dictionary<long, Candidate>();
		// The prefabs the game knows that have no Piece, so nobody built (set in Ready), and whether a pass has seen that holds.
		private static HashSet<int> s_notPieces;
		private static bool s_notPiecesChecked;

		// One claim on a piece, and when it lapses (start) and the piece is gone (end).
		private struct Candidate
		{
			public string key;
			public Tier tier;
			public long creator;
			public HashSet<long> keepers;
			public DateTime activity, start, end;
			public ZDOID ward;
			public string owner;
		}

		private class Base
		{
			public Candidate candidate;
			public List<Piece> pieces = new List<Piece>();
		}

		private static readonly int s_keyAt = "sgg_decay_at".GetStableHashCode();
		private static readonly int s_keyEpisode = "sgg_decay_ep".GetStableHashCode();

		private static readonly Dictionary<long, Person> s_people = new Dictionary<long, Person>();
		private static readonly Dictionary<string, Episode> s_episodes = new Dictionary<string, Episode>();
		private static readonly HashSet<long> s_exempt = new HashSet<long>();
		private static readonly Dictionary<ZNetPeer, Session> s_sessions = new Dictionary<ZNetPeer, Session>();
		private static readonly Dictionary<long, List<string>> s_status = new Dictionary<long, List<string>>();
		private static readonly Dictionary<int, float> s_maxHealth = new Dictionary<int, float>();
		private static readonly List<int> s_permittedKeys = new List<int>();
		private static readonly HashSet<string> s_logged = new HashSet<string>();
		// The players who are in the game right now (by character), and where they stand, as of the start of the pass.
		private static readonly HashSet<long> s_online = new HashSet<long>();
		private static readonly List<Vector3> s_peerPositions = new List<Vector3>();
		private static readonly Dictionary<ZDOID, Piece> s_pieceById = new Dictionary<ZDOID, Piece>();
		private static List<string> s_report = new List<string>();

		private static Dictionary<int, float> s_wardRadius;
		private static HashSet<int> s_bench, s_holders, s_portals, s_ships, s_containers;

		// The decay clock counts only the time the server runs, and not while decay is off: the real time of the first run plus
		// the uptime saved in the file and since. A week of maintenance, or a host whose clock jumps, takes nothing from anyone's
		// grace. The kit replaces s_clock with its own.
		private static DateTime s_origin;
		private static double s_upBase;
		private static readonly System.Diagnostics.Stopwatch s_watch = new System.Diagnostics.Stopwatch();
		private static Func<DateTime> s_clock = Uptime;

		private static string s_path;
		private static bool s_loaded, s_dirty, s_failed, s_saveFailing;
		private static float s_nextTrack, s_nextScan, s_nextSave, s_lastScan = -1000f;
		private static string s_lastSummary = "";
		private static int s_dryDue = -1;

		// A pass is cut into slices of about s_sliceMs, one a frame, so that the server does not stand still for a whole pass (the world has
		// 100 000 objects to look at, the first pass of a run more). `Scan` runs a pass at once (the console, a login that finds the status
		// old, the tests); `Step` is what the tick does. The kit changes s_sliceMs.
		private static IEnumerator<bool> s_run;
		private static bool s_sliced;
		private static float s_sliceMs = 4f;
		private static readonly System.Diagnostics.Stopwatch s_slice = new System.Diagnostics.Stopwatch();
		private static double s_workMs, s_longestMs;
		private static int s_slices;
		private static string s_scanDid = "";

		private const float TrackSeconds = 20f;
		private const float SaveSeconds = 120f;
		private const float TellAfterSeconds = 25f;
		private const float FreshStatusSeconds = 120f;
		private const double WarnDays = 3.0;
		private const double WornHours = 24.0;
		private const float WornFraction = 0.2f;
		private const int ShownToAPlayer = 4;
		private const int MaxBeginsPerPass = 5;
		private const float TouchMetres = 3f;
		private const float ShipWatchMetres = 30f;
		private const long WardGraceSeconds = 86400L;

		private static DateTime Uptime()
		{
			return s_origin.AddSeconds(s_upBase + s_watch.Elapsed.TotalSeconds);
		}

		private static DateTime Now()
		{
			return s_clock();
		}

		private static long Unix(DateTime time)
		{
			return new DateTimeOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc)).ToUnixTimeSeconds();
		}

		private static DateTime FromUnix(long seconds)
		{
			return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
		}

		private static string Inv(long number)
		{
			return number.ToString(CultureInfo.InvariantCulture);
		}

		private static double DaysOf(float days)
		{
			return Math.Max(0f, days);
		}

		private static float TierGrace(Tier tier)
		{
			return tier == Tier.Ward ? Configuration.decayWardGraceDays.Value : tier == Tier.Bench ? Configuration.decayWorkbenchGraceDays.Value : Configuration.decayNoneGraceDays.Value;
		}

		private static float TierFade(Tier tier)
		{
			return tier == Tier.Ward ? Configuration.decayWardFadeDays.Value : tier == Tier.Bench ? Configuration.decayWorkbenchFadeDays.Value : Configuration.decayNoneFadeDays.Value;
		}

		private static string TierName(Tier tier)
		{
			return tier == Tier.Ward ? "ward base" : tier == Tier.Bench ? "workbench base" : "camp";
		}

		private static string Name(long id)
		{
			return s_people.TryGetValue(id, out Person person) && !string.IsNullOrEmpty(person.name) ? person.name : "#" + Inv(id);
		}

		// A name goes into a log line and into a file: no line breaks, tabs or other control characters.
		private static string Clean(string text)
		{
			if (string.IsNullOrEmpty(text))
			{
				return "?";
			}
			char[] c = text.ToCharArray();
			for (int i = 0; i < c.Length; i++)
			{
				if (char.IsControl(c[i]))
				{
					c[i] = ' ';
				}
			}
			return new string(c);
		}

		// The base of a ward or a workbench is named by its kind, its builder and its place, which outlive a restart (the game's object numbers do not).
		private static string KeyOf(Tier tier, long creator, Vector3 at)
		{
			return (tier == Tier.Ward ? "W:" : "B:") + Inv(creator) + ":" + Inv((long)Math.Round(at.x)) + "," + Inv((long)Math.Round(at.z));
		}
	}
}
