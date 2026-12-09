using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class Decay
	{
		// ---- what lives in a base and nobody built: tamed animals and crops ------------------------------------------------

		/*
			A grown crop is a new object the game makes where the sapling stood (Plant.Grow), and a tamed animal was never built: neither
			has a creator, so the pass over the pieces does not see them, and a base that decayed left its pens and fields behind.

			- A crop whose planter is known (the ward guard writes the sapling's creator into the crop, WardGuard.s_planter) is a piece
			  of its planter: claimed by a ward, a workbench or the planter alone like anything else, marked when its base starts and
			  gone at the end of the fade. It rests on nothing: it neither holds a marked piece next to it nor is held by one.
			- A tamed animal, and a crop of nobody (grown before the planter was recorded, or with the ward guard off), goes with the
			  piece nearest to it, within TendedMetres: when that piece is marked, it is marked with the same episode and goes at the
			  end of that episode's fade. Its mark comes off when the episode is not known, when an unmarked piece stands within
			  AdoptMetres of it (somebody built by it, or the base is held again), when the piece nearest to it is not marked and no
			  piece of its episode is within TendedMetres (it was taken to another base), when the base was held again and has no
			  marked piece left, or when the animal follows a player who is in the game. It is not taken while a keeper of the base
			  is in the game, nor, for an animal, while a player stands within ShipWatchMetres of it.
			- Left alone: an animal that is not tamed, a crop of nobody of a kind that also grows wild, and a crop of nobody inside one
			  of the world's own locations (the fields of a village).

			What stands where a base decayed before this was written has no marked piece near it: `decay strays` lists it and
			`decay strays remove` takes it.
		*/
		private const int TendedNot = 0, TendedPlanted = 1, TendedCrop = 2, TendedAnimal = 3;
		private const float TendedMetres = 30f;
		private const float AdoptMetres = 5f;
		private const float StrayWatchMetres = 64f;

		// prefab -> whether the animal is tamed without its data saying so
		private static Dictionary<int, bool> s_tameable;
		private static HashSet<int> s_crops, s_wildCrops;
		private static readonly HashSet<string> s_onlineNames = new HashSet<string>();

		// The crop prefabs of kinds the world also grows by itself.
		private static bool WildCrop(int prefab)
		{
			if (s_wildCrops == null)
			{
				if (!ZoneSystem.instance)
				{
					// cannot tell yet: left alone
					return true;
				}
				HashSet<int> wild = new HashSet<int>();
				foreach (ZoneSystem.ZoneVegetation vegetation in ZoneSystem.instance.m_vegetation)
				{
					if (vegetation != null && vegetation.m_prefab)
					{
						int hash = vegetation.m_prefab.name.GetStableHashCode();
						if (s_crops.Contains(hash))
						{
							wild.Add(hash);
						}
					}
				}
				s_wildCrops = wild;
			}
			return s_wildCrops.Contains(prefab);
		}

		// A crop nobody is known to have planted that the world may have put there itself.
		private static bool Natural(Vector3 at, int prefab)
		{
			if (WildCrop(prefab))
			{
				return true;
			}
			Vector2s zone = ZoneSystem.GetZone(at);
			for (int dx = -1; dx <= 1; dx++)
			{
				for (int dz = -1; dz <= 1; dz++)
				{
					if (ZoneSystem.instance.m_locationInstances.TryGetValue(new Vector2s(zone.x + dx, zone.y + dz), out ZoneSystem.LocationInstance location) && location.m_location != null)
					{
						float reach = Mathf.Max(location.m_location.m_exteriorRadius, location.m_location.m_interiorRadius) + 5f;
						if (Covers(at, location.m_position, reach))
						{
							return true;
						}
					}
				}
			}
			return false;
		}

		// A tamed animal or a crop, as the pass reads it. False for anything else (and for what is built: that is a piece already).
		private static bool AsTended(ZDO zdo, int prefab, out Piece piece)
		{
			piece = default(Piece);
			bool crop = s_crops.Contains(prefab);
			bool tamedByDefault = false;
			if (!crop && !s_tameable.TryGetValue(prefab, out tamedByDefault))
			{
				return false;
			}
			if (zdo.GetLong(ZDOVars.s_creator, 0L) != 0L)
			{
				return false;
			}
			Vector3 at = zdo.GetPosition();
			long planter = 0L;
			string follows = null;
			if (crop)
			{
				planter = zdo.GetLong(WardGuard.s_planter, 0L);
				if (planter == 0L && Natural(at, prefab))
				{
					return false;
				}
			}
			else
			{
				if (!zdo.GetBool(ZDOVars.s_tamed, tamedByDefault))
				{
					return false;
				}
				follows = zdo.GetString(ZDOVars.s_follow, "");
			}
			piece = new Piece
			{
				id = zdo.m_uid, at = at, creator = planter, prefab = prefab,
				stampAt = zdo.GetLong(s_keyAt, 0L), stampEpisode = zdo.GetInt(s_keyEpisode, 0), partner = ZDOID.None,
				tended = crop ? (planter != 0L ? TendedPlanted : TendedCrop) : TendedAnimal, follows = follows,
			};
			return true;
		}

		// The animal follows a player who is in the game.
		private static bool Led(Piece animal)
		{
			return !string.IsNullOrEmpty(animal.follows) && s_onlineNames.Contains(animal.follows);
		}

		private static long TendedCell(long cx, long cz)
		{
			return cx * 1000003L + cz;
		}

		/*
			The pieces around the animals and crops of nobody, by a grid of TendedMetres: only the cells one of them can look into are kept.
			A piece that is not marked is kept with no episode, whatever its data still says.
		*/
		private sealed class Surroundings
		{
			private readonly HashSet<long> m_wanted = new HashSet<long>();
			private readonly Dictionary<long, List<Piece>> m_cells = new Dictionary<long, List<Piece>>();

			public void Want(Vector3 at)
			{
				long cx = (long)Math.Floor(at.x / TendedMetres), cz = (long)Math.Floor(at.z / TendedMetres);
				for (long dx = -1; dx <= 1; dx++)
				{
					for (long dz = -1; dz <= 1; dz++)
					{
						m_wanted.Add(TendedCell(cx + dx, cz + dz));
					}
				}
			}

			public void Add(Piece piece, bool marked)
			{
				if (piece.tended != TendedNot)
				{
					return;
				}
				long cell = TendedCell((long)Math.Floor(piece.at.x / TendedMetres), (long)Math.Floor(piece.at.z / TendedMetres));
				if (!m_wanted.Contains(cell))
				{
					return;
				}
				if (!m_cells.TryGetValue(cell, out List<Piece> list))
				{
					m_cells[cell] = list = new List<Piece>();
				}
				if (!marked)
				{
					piece.stampEpisode = 0;
				}
				list.Add(piece);
			}

			// The episode of the nearest piece within TendedMetres (0: it is not marked, or there is none), whether there is one at all,
			// whether a piece that is not marked stands within AdoptMetres, and whether a piece marked with the episode `own` is within
			// TendedMetres.
			public int Nearest(Vector3 at, int own, out bool any, out bool adopted, out bool ownNear)
			{
				any = adopted = ownNear = false;
				int episode = 0;
				float best = TendedMetres * TendedMetres;
				long cx = (long)Math.Floor(at.x / TendedMetres), cz = (long)Math.Floor(at.z / TendedMetres);
				for (long dx = -1; dx <= 1; dx++)
				{
					for (long dz = -1; dz <= 1; dz++)
					{
						if (!m_cells.TryGetValue(TendedCell(cx + dx, cz + dz), out List<Piece> list))
						{
							continue;
						}
						for (int i = 0; i < list.Count; i++)
						{
							float sqr = (list[i].at - at).sqrMagnitude;
							if (list[i].stampEpisode == 0 && sqr < AdoptMetres * AdoptMetres)
							{
								adopted = true;
							}
							if (own != 0 && list[i].stampEpisode == own && sqr < TendedMetres * TendedMetres)
							{
								ownNear = true;
							}
							if (sqr < best)
							{
								best = sqr;
								episode = list[i].stampEpisode;
								any = true;
							}
						}
					}
				}
				return episode;
			}
		}

		// Every tamed animal and crop the pass has to look at, as of now.
		private static List<Piece> ReadTended()
		{
			List<Piece> found = new List<Piece>();
			if (!WorldIndex.Ready())
			{
				return found;
			}
			foreach (ZDOID id in WorldIndex.Tended.ToArray())
			{
				ZDO zdo = ZDOMan.instance.GetZDO(id);
				if (zdo != null && AsTended(zdo, zdo.GetPrefab(), out Piece one))
				{
					found.Add(one);
				}
			}
			return found;
		}

		/*
			`decay strays [remove] [<x> <z> <radius>]`: the tamed animals and the crops of nobody that have no piece of a player within
			TendedMetres and no mark, so no base they could go with: what a base that decayed earlier left behind, and also an animal a
			player keeps away from anything built (the server cannot tell whose it is: look at the list before `remove`). With a place,
			only those within the radius of it. `remove` leaves alone what a player stands within StrayWatchMetres of, and an animal that
			follows a player who is in the game.
		*/
		private static string Strays(string[] words)
		{
			if (!Configuration.decayTended.Value)
			{
				return "animals and crops are left alone ([Decay] AnimalsAndCrops)";
			}
			bool remove = words.Length > 2 && words[2].ToLowerInvariant() == "remove";
			int from = remove ? 3 : 2;
			bool within = false;
			Vector3 centre = Vector3.zero;
			float radius = 0f;
			if (words.Length != from)
			{
				if (words.Length != from + 3
					|| !float.TryParse(words[from], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
					|| !float.TryParse(words[from + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float z)
					|| !float.TryParse(words[from + 2], NumberStyles.Float, CultureInfo.InvariantCulture, out radius) || !(radius > 0f))
				{
					return "usage: decay strays [remove] [<x> <z> <radius>]";
				}
				within = true;
				centre = new Vector3(x, 0f, z);
			}
			if (remove && Configuration.decayMode.Value != Mode.On)
			{
				return "decay strays remove changes the world: it needs [Decay] Mode = On";
			}
			// a pass now: the pieces as they are, and what goes with a decaying base marked
			Scan();
			List<Piece> tended = ReadTended().Where(t => t.tended != TendedPlanted && t.stampEpisode == 0 && (!within || Covers(t.at, centre, radius))).ToList();
			Surroundings around = new Surroundings();
			foreach (Piece t in tended)
			{
				around.Want(t.at);
			}
			foreach (Piece piece in s_pieceById.Values)
			{
				around.Add(piece, false);
			}
			List<Piece> strays = new List<Piece>();
			foreach (Piece t in tended)
			{
				around.Nearest(t.at, 0, out bool any, out bool _, out bool _);
				if (!any)
				{
					strays.Add(t);
				}
			}
			int taken = 0, watched = 0;
			if (remove)
			{
				List<Piece> left = new List<Piece>();
				foreach (Piece t in strays)
				{
					if (Led(t) || s_peerPositions.Any(p => Covers(t.at, p, StrayWatchMetres)))
					{
						watched++;
						left.Add(t);
					}
					else if (Remove(t.id))
					{
						taken++;
					}
				}
				Log($"strays (console): {taken} tamed animal(s) and crop(s) with no piece of a player within {TendedMetres:0} m taken"
					+ (within ? $", within {radius:0} m of {centre.x:0},{centre.z:0}" : "") + (watched > 0 ? $"; {watched} left, a player is by them" : ""));
				strays = left;
			}
			List<string> lines = new List<string>();
			if (remove)
			{
				lines.Add($"{taken} taken" + (watched > 0 ? $", {watched} left because a player is by them:" : ""));
			}
			else
			{
				lines.Add($"{strays.Count} tamed animal(s) and crop(s) of nobody with no piece of a player within {TendedMetres:0} m" + (within ? $", within {radius:0} m of {centre.x:0},{centre.z:0}" : "") + (strays.Count > 0 ? ":" : ""));
			}
			var places = strays.GroupBy(t => new { square = (long)Math.Floor(t.at.x / 100f) * 100000L + (long)Math.Floor(t.at.z / 100f), t.prefab })
				.OrderByDescending(g => g.Count()).ToList();
			foreach (var place in places.Take(40))
			{
				lines.Add($"  {place.Count()} {ZNetScene.instance.GetPrefab(place.Key.prefab)?.name ?? Inv(place.Key.prefab)} around {place.Average(t => t.at.x):0},{place.Average(t => t.at.z):0}");
			}
			if (places.Count > 40)
			{
				lines.Add($"  ... and {places.Count - 40} more place(s)");
			}
			return string.Join("\n", lines);
		}
	}
}
