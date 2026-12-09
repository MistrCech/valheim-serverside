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
		// An admin the server has not seen online yet, but the character guard has (it keeps the account of every character).
		private static void LearnAdmins()
		{
			foreach (Person person in s_people.Values)
			{
				if (!person.admin)
				{
					string account = CharacterGuard.AccountOf(person.id);
					if (account != null && ZNet.instance.IsAdmin(account))
					{
						person.admin = true;
						s_dirty = true;
					}
				}
			}
		}

		// What a base is, for a player: loose pieces have no place; the others are named by where their middle is.
		private static string Place(Base b)
		{
			if (b.candidate.tier == Tier.None)
			{
				return $"{b.pieces.Count} loose piece(s)";
			}
			float x = 0f, z = 0f;
			foreach (Piece piece in b.pieces)
			{
				x += piece.at.x;
				z += piece.at.z;
			}
			return $"{b.pieces.Count} piece(s) around {x / b.pieces.Count:0},{z / b.pieces.Count:0}";
		}

		// Where the pieces of a base are, for the console and the log: the three biggest 100 m squares.
		private static string Spread(Base b)
		{
			List<IGrouping<long, Piece>> squares = b.pieces.GroupBy(p => (long)Math.Floor(p.at.x / 100f) * 100000L + (long)Math.Floor(p.at.z / 100f)).OrderByDescending(g => g.Count()).ToList();
			string text = string.Join("; ", squares.Take(3).Select(g => $"{g.Count()} around {g.Average(p => p.at.x):0},{g.Average(p => p.at.z):0}"));
			return squares.Count > 3 ? text + $"; and {squares.Count - 3} more place(s)" : text;
		}

		// What is in a base that an operator would not want to lose unseen.
		private static string Kinds(IEnumerable<Piece> pieces)
		{
			int portals = 0, ships = 0, chests = 0, crops = 0;
			foreach (Piece p in pieces)
			{
				if (p.tended != TendedNot)
				{
					crops++;
				}
				else if (s_portals.Contains(p.prefab))
				{
					portals++;
				}
				else if (s_ships.Contains(p.prefab))
				{
					ships++;
				}
				else if (s_containers.Contains(p.prefab))
				{
					chests++;
				}
			}
			List<string> parts = new List<string>();
			if (portals > 0)
			{
				parts.Add(portals + " portal(s)");
			}
			if (ships > 0)
			{
				parts.Add(ships + " ship(s) or cart(s)");
			}
			if (chests > 0)
			{
				parts.Add(chests + " chest(s)");
			}
			if (crops > 0)
			{
				parts.Add(crops + " crop(s)");
			}
			return parts.Count == 0 ? "" : " [" + string.Join(", ", parts) + "]";
		}

		private static void AddStatus(Dictionary<long, List<string>> status, long keeper, string line)
		{
			if (!status.TryGetValue(keeper, out List<string> lines))
			{
				status[keeper] = lines = new List<string>();
			}
			if (!lines.Contains(line))
			{
				lines.Add(line);
			}
		}

		// c replaces best when it lapses later; then the one that lasts longer, the higher kind, and at last the key, so ties are not left to the order of a dictionary.
		private static bool Better(Candidate c, Candidate best)
		{
			int by = c.start.CompareTo(best.start);
			if (by != 0)
			{
				return by > 0;
			}
			by = c.end.CompareTo(best.end);
			if (by != 0)
			{
				return by > 0;
			}
			if (c.tier != best.tier)
			{
				return c.tier > best.tier;
			}
			return string.CompareOrdinal(c.key, best.key) < 0;
		}

		/*
			The claim on a piece that lapses last: a piece is protected until then (start is in the future), and when it has lapsed
			the piece belongs to that claim's base. The claims: the wards that are on and the workbenches that cover it, and its builder alone.
			A portal and the portal it is connected to are one thing: the pair lives while either end is held.
		*/
		private static Candidate Best(Piece piece, List<Protector> protectors, ProtectorGrid grid)
		{
			Candidate own = BestOne(piece, protectors, grid);
			if (!piece.partner.IsNone() && s_pieceById.TryGetValue(piece.partner, out Piece other))
			{
				Candidate theirs = BestOne(other, protectors, grid);
				if (Better(theirs, own))
				{
					return theirs;
				}
			}
			return own;
		}

		private static Candidate BestOne(Piece piece, List<Protector> protectors, ProtectorGrid grid)
		{
			Candidate best = default(Candidate);
			bool any = false;
			foreach (int index in grid.Near(piece.at))
			{
				Protector p = protectors[index];
				if (!Covers(piece.at, p.at, p.radius))
				{
					continue;
				}
				// the builder's own pieces are held by the builder's exemption; everybody else's only by what the keepers really did
				DateTime activity = piece.creator == p.creator ? p.activity : p.realActivity;
				DateTime start = activity.AddDays(DaysOf(TierGrace(p.tier)));
				Candidate c = new Candidate
				{
					key = p.key,
					tier = p.tier,
					creator = p.creator,
					keepers = p.keepers,
					activity = activity,
					start = start,
					end = start.AddDays(DaysOf(TierFade(p.tier))),
					ward = p.tier == Tier.Ward ? p.id : ZDOID.None,
					owner = p.name,
				};
				if (!any || Better(c, best))
				{
					best = c;
					any = true;
				}
			}
			if (!s_alone.TryGetValue(piece.creator, out Candidate alone))
			{
				DateTime own = Activity(piece.creator);
				DateTime ownStart = own.AddDays(DaysOf(TierGrace(Tier.None)));
				s_alone[piece.creator] = alone = new Candidate
				{
					key = "N:" + Inv(piece.creator),
					tier = Tier.None,
					creator = piece.creator,
					keepers = new HashSet<long> { piece.creator },
					activity = own,
					start = ownStart,
					end = ownStart.AddDays(DaysOf(TierFade(Tier.None))),
					ward = ZDOID.None,
					owner = Name(piece.creator),
				};
			}
			return !any || Better(alone, best) ? alone : best;
		}

		private static void Stamp(ZDOID id, long at, int episodeId)
		{
			ZDO zdo = ZDOMan.instance.GetZDO(id);
			if (zdo == null)
			{
				return;
			}
			zdo.SetOwner(ZDOMan.GetSessionID());
			zdo.Set("sgg_decay_at", at);
			zdo.Set(s_keyEpisode, episodeId);
		}

		// The base begins to decay: every piece gets its time, the ward first. A base whose episode is still on (pieces that were
		// unmarked in the meantime and have lapsed again) takes the new pieces into it.
		private static void Begin(Base b, DateTime now, List<string> did)
		{
			Candidate c = b.candidate;
			double fade = DaysOf(TierFade(c.tier)) * 86400.0;
			bool joined = s_episodes.TryGetValue(c.key, out Episode episode);
			if (!joined)
			{
				episode = new Episode { key = c.key, tier = c.tier, started = now, fadeSeconds = fade, creator = c.creator, keepers = new HashSet<long>(c.keepers), owner = Peers.CleanName(c.owner) };
				s_episodes[c.key] = episode;
			}
			s_dirty = true;
			int id = episode.Id;
			long from = Unix(now);
			long end = Math.Max(from, Unix(episode.started) + (long)episode.fadeSeconds);
			// The ward goes first, but not at once: within a day (a tenth of the fade), so that a mistake can be put right before it is gone for good.
			long wardAt = from + Math.Min(WardGraceSeconds, (end - from) / 10);
			bool hasWard = false;
			List<Piece> rest = new List<Piece>(), crops = new List<Piece>();
			foreach (Piece piece in b.pieces)
			{
				// a crop goes last, with the end of the base
				if (piece.tended != TendedNot)
				{
					crops.Add(piece);
					Stamp(piece.id, end, id);
					continue;
				}
				if (c.tier == Tier.Ward && piece.id == c.ward)
				{
					hasWard = true;
					Stamp(piece.id, wardAt, id);
					continue;
				}
				rest.Add(piece);
			}
			// the top first, what holds things after, the workbench last
			Func<Piece, int> rank = p => s_bench.Contains(p.prefab) ? 2 : s_holders.Contains(p.prefab) ? 1 : 0;
			List<Piece> order = rest.OrderBy(rank).ThenByDescending(p => p.at.y - WorldGenerator.instance.GetHeight(p.at.x, p.at.z)).ToList();
			long first = hasWard ? wardAt : from;
			for (int i = 0; i < order.Count; i++)
			{
				Stamp(order[i].id, first + (long)(Math.Max(0L, end - first) * (i + 1.0) / order.Count), id);
			}
			episode.pieces += order.Count + crops.Count + (hasWard ? 1 : 0);
			Say(did, $"the {TierName(c.tier)} of {episode.owner} ({c.key}) {(joined ? "goes on decaying" : "starts to decay")}: {string.Join(", ", c.keepers.Select(Name))} last active {c.activity:yyyy-MM-dd}; {order.Count + crops.Count + (hasWard ? 1 : 0)} piece(s){Kinds(b.pieces)} ({Spread(b)}) go {(joined ? "before the end of its fade" : $"over the next {fade / 86400.0:0.#} days")}{(hasWard ? "; its ward is the first to go" : "")}");
		}

		// The mark off a piece; one that was worn out is whole again. The mark is overwritten with zeros, not taken out: a game that holds
		// the old mark is sent the zeros (a key that is missing from what it is sent is not removed from its copy).
		private static void Unstamp(ZDO zdo, int prefab)
		{
			if (zdo == null)
			{
				return;
			}
			zdo.SetOwner(ZDOMan.GetSessionID());
			zdo.Set(s_keyAt, 0L);
			zdo.Set(s_keyEpisode, 0);
			float max = MaxHealth(prefab);
			if (max > 0f && Math.Abs(zdo.GetFloat(ZDOVars.s_health, max) - max * WornFraction) < 0.5f)
			{
				zdo.Set(ZDOVars.s_health, max);
				ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, zdo.m_uid, "RPC_HealthChanged", max);
			}
		}

		// Taken down without a trace, the way the hammer takes down a piece that is not a WearNTear (it does not ask Piece.CanBeRemoved).
		private static bool Remove(ZDOID id)
		{
			ZDO zdo = ZDOMan.instance.GetZDO(id);
			if (zdo == null)
			{
				return false;
			}
			zdo.SetOwner(ZDOMan.GetSessionID());
			ZNetView view = ZNetScene.instance.FindInstance(zdo);
			if (view)
			{
				ZNetScene.instance.Destroy(view.gameObject);
			}
			else
			{
				ZDOMan.instance.DestroyZDO(zdo);
			}
			return true;
		}

		// A piece that goes within a day is worn out: the game shows broken wood and stone below a quarter of the health.
		private static bool Wear(Piece piece)
		{
			ZDO zdo = ZDOMan.instance.GetZDO(piece.id);
			float max = MaxHealth(piece.prefab);
			if (zdo == null || max <= 0f)
			{
				return false;
			}
			float limit = max * WornFraction;
			if (zdo.GetFloat(ZDOVars.s_health, max) <= limit)
			{
				return false;
			}
			zdo.SetOwner(ZDOMan.GetSessionID());
			zdo.Set(ZDOVars.s_health, limit);
			ZRoutedRpc.instance.InvokeRoutedRPC(ZRoutedRpc.Everybody, zdo.m_uid, "RPC_HealthChanged", limit);
			return true;
		}

		private static void Say(List<string> did, string line)
		{
			did.Add(line);
			Log(line);
		}

		private static void Log(string line)
		{
			ServersidePlugin.logger.LogInfo("Decay: " + line);
			GuardLog.Write("decay: " + line);
		}

		// Every mark off, what is worn mended, the episodes forgotten: the way back from a run that should not have been.
		private static string Clear()
		{
			int cleared = 0;
			foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values.ToList())
			{
				if (zdo.GetLong(s_keyAt, 0L) != 0L || zdo.GetInt(s_keyEpisode, 0) != 0)
				{
					Unstamp(zdo, zdo.GetPrefab());
					cleared++;
				}
			}
			int episodes = s_episodes.Count;
			s_episodes.Clear();
			s_dirty = true;
			Save();
			Log($"cleared (console): {cleared} piece(s) unmarked, {episodes} episode(s) forgotten");
			return $"{cleared} piece(s) unmarked, {episodes} episode(s) forgotten";
		}
	}
}
