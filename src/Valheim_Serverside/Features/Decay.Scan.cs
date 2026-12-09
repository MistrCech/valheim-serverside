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
		// ---- the world's bases -------------------------------------------------------------------------------------------

		private static bool Covers(Vector3 at, Vector3 centre, float radius)
		{
			float dx = centre.x - at.x;
			float dz = centre.z - at.z;
			return dx * dx + dz * dz < radius * radius;
		}

		// A cell of the grid the neighbours are looked up in.
		private static long CellOf(Vector3 p)
		{
			return (long)Math.Floor(p.x / TouchMetres) * 1000003L + (long)Math.Floor(p.z / TouchMetres);
		}

		/*
			One pass: the bases and where each stands, marks cleared, episodes begun and carried out. Returns what it did, for the
			console and the test.
		*/
		private static string Scan()
		{
			// a pass in slices that is not finished is dropped: this one reads the world afresh
			s_run = null;
			s_sliced = false;
			s_workMs = s_longestMs = 0.0;
			s_slices = 0;
			s_slice.Restart();
			IEnumerator<bool> pass = ScanSteps();
			while (pass.MoveNext())
			{
			}
			return s_scanDid;
		}

		// The tick: a slice of the pass in progress, or the start of a new one.
		private static void Step()
		{
			if (s_run == null)
			{
				s_run = ScanSteps();
				s_sliced = true;
				s_workMs = s_longestMs = 0.0;
				s_slices = 0;
			}
			s_slice.Restart();
			bool more = false;
			try
			{
				more = s_run.MoveNext();
			}
			finally
			{
				double took = s_slice.Elapsed.TotalMilliseconds;
				s_workMs += took;
				s_longestMs = Math.Max(s_longestMs, took);
				s_slices++;
				if (!more)
				{
					s_run = null;
					s_sliced = false;
				}
			}
		}

		// This slice has had its time (only a pass the tick runs is cut up).
		private static bool Spent()
		{
			return s_sliced && s_slice.Elapsed.TotalMilliseconds >= s_sliceMs;
		}

		// Who is in the game: by the character, or by the last character a connected player had (between two characters). True when a
		// player is still connecting (we do not know who they are yet).
		private static bool CollectOnline()
		{
			s_online.Clear();
			s_onlineNames.Clear();
			s_peerPositions.Clear();
			bool someoneLoading = false;
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (!peer.IsReady())
				{
					continue;
				}
				long online = PlayerId(peer);
				if (online == 0L && s_sessions.TryGetValue(peer, out Session session))
				{
					online = session.player;
				}
				if (online != 0L)
				{
					s_online.Add(online);
				}
				else
				{
					someoneLoading = true;
				}
				s_peerPositions.Add(peer.GetRefPos());
				if (!string.IsNullOrEmpty(peer.m_playerName))
				{
					s_onlineNames.Add(peer.m_playerName);
				}
			}
			return someoneLoading;
		}

		private static IEnumerator<bool> ScanSteps()
		{
			s_scanDid = "";
			if (s_failed || !s_loaded || s_wardRadius == null)
			{
				yield break;
			}
			s_lastScan = Time.time;
			s_nextScan = Time.time + Math.Max(1f, Configuration.decayScanMinutes.Value) * 60f;
			Mode mode = Configuration.decayMode.Value;
			DateTime now = Now();
			long nowUnix = Unix(now);

			bool someoneLoading = CollectOnline();
			// What is undone is always done; what destroys waits while a player is connecting (we do not know who they are yet) and while the file cannot be written.
			bool write = mode == Mode.On;
			bool strike = write && !someoneLoading && !s_saveFailing;
			if (write && !strike && s_logged.Add("defer/" + Inv((long)(Time.time / 600f))))
			{
				ServersidePlugin.logger.LogInfo(s_saveFailing
					? $"Decay: {s_path} cannot be written, so nothing is taken down until it can"
					: "Decay: a player is connecting; nothing is taken down in this pass");
			}
			if (s_logged.Count > 5000)
			{
				s_logged.Clear();
			}

			// 1. wards, workbenches, pieces
			// Only a piece has a builder (the game sets s_creator in Piece.SetCreator alone), so an object of a prefab the game knows
			// without a Piece is passed over before its data is read (most of the world: trees, rocks, plants, creatures). The first
			// pass after a start reads them all the same, and should one of them have a builder, every object is read from then on.
			// Once that has been checked, only the objects the world index has as able to have a builder are looked at (the pieces
			// and what the game does not know), not all 891 000 objects of the live world (45 ms a pass on the test machine).
			List<Protector> protectors = new List<Protector>();
			List<Piece> pieces = new List<Piece>();
			HashSet<int> skip = s_notPieces;
			Dictionary<int, int> builtButSkipped = s_notPiecesChecked ? null : new Dictionary<int, int>();
			// The objects as they are when the pass starts, a copy: the world goes on between two slices (an object that is gone by the time
			// it is read is read all the same, and a piece built since is for the next pass).
			List<ZDO> objects;
			if (skip != null && builtButSkipped == null && WorldIndex.Ready())
			{
				ZDOID[] built = WorldIndex.Built.ToArray();
				objects = new List<ZDO>(built.Length);
				for (int i = 0; i < built.Length; i++)
				{
					ZDO found = ZDOMan.instance.GetZDO(built[i]);
					if (found != null)
					{
						objects.Add(found);
					}
					if ((i & 255) == 255 && Spent())
					{
						yield return true;
					}
				}
			}
			else
			{
				objects = new List<ZDO>(ZDOMan.instance.m_objectsByID.Values);
			}
			for (int oi = 0; oi < objects.Count; oi++)
			{
				if ((oi & 255) == 255 && Spent())
				{
					yield return true;
				}
				ZDO zdo = objects[oi];
				int prefab = zdo.GetPrefab();
				if (skip != null && skip.Contains(prefab))
				{
					if (builtButSkipped != null && zdo.GetLong(ZDOVars.s_creator, 0L) != 0L)
					{
						builtButSkipped[prefab] = (builtButSkipped.TryGetValue(prefab, out int seen) ? seen : 0) + 1;
					}
					else
					{
						continue;
					}
				}
				long creator = zdo.GetLong(ZDOVars.s_creator, 0L);
				if (creator == 0L)
				{
					continue;
				}
				Vector3 at = zdo.GetPosition();
				pieces.Add(new Piece
				{
					id = zdo.m_uid, at = at, creator = creator, prefab = prefab,
					stampAt = zdo.GetLong(s_keyAt, 0L), stampEpisode = zdo.GetInt(s_keyEpisode, 0),
					partner = s_portals.Contains(prefab) ? zdo.GetConnectionZDOID(ZDOExtraData.ConnectionType.Portal) : ZDOID.None,
				});
				if (s_wardRadius.TryGetValue(prefab, out float radius) && zdo.GetBool(ZDOVars.s_enabled))
				{
					HashSet<long> keepers = new HashSet<long> { creator };
					int count = Mathf.Min(zdo.GetInt(ZDOVars.s_permitted, 0), 512);
					for (int i = 0; i < count; i++)
					{
						long id = zdo.GetLong(PermittedKey(i), 0L);
						if (id != 0L)
						{
							keepers.Add(id);
						}
					}
					// The ward knows its owner's name: use it for a player the server has not met.
					Person owner = Known(creator);
					string wardOwner = zdo.GetString(ZDOVars.s_creatorName, "");
					if (string.IsNullOrEmpty(owner.name) && !string.IsNullOrEmpty(wardOwner))
					{
						owner.name = Peers.CleanName(wardOwner);
						s_dirty = true;
					}
					protectors.Add(new Protector
					{
						id = zdo.m_uid, at = at, radius = radius, tier = Tier.Ward, creator = creator, keepers = keepers, name = Name(creator), key = KeyOf(Tier.Ward, creator, at),
						activity = keepers.Select(k => KeeperActivity(creator, k)).Max(), realActivity = keepers.Select(RealActivity).Max(),
					});
				}
				else if (s_bench.Contains(prefab))
				{
					protectors.Add(new Protector
					{
						id = zdo.m_uid, at = at, radius = Math.Max(1f, Configuration.decayWorkbenchRadius.Value), tier = Tier.Bench, creator = creator,
						keepers = new HashSet<long> { creator }, name = Name(creator), activity = Activity(creator), realActivity = RealActivity(creator),
						key = KeyOf(Tier.Bench, creator, at),
					});
				}
			}
			// The crops and the tamed animals: nobody built them, so the pass above went by them. A crop whose planter is known is a piece
			// of its planter from here on; the others are told below which base they go with.
			List<Piece> tended = new List<Piece>();
			if (Configuration.decayTended.Value && WorldIndex.Ready())
			{
				ZDOID[] living = WorldIndex.Tended.ToArray();
				for (int i = 0; i < living.Length; i++)
				{
					if ((i & 255) == 255 && Spent())
					{
						yield return true;
					}
					ZDO zdo = ZDOMan.instance.GetZDO(living[i]);
					if (zdo == null || !AsTended(zdo, zdo.GetPrefab(), out Piece one))
					{
						continue;
					}
					if (one.tended == TendedPlanted)
					{
						pieces.Add(one);
					}
					else
					{
						tended.Add(one);
					}
				}
			}
			if (builtButSkipped != null)
			{
				s_notPiecesChecked = true;
				if (builtButSkipped.Count > 0)
				{
					s_notPieces = null;
					ServersidePlugin.logger.LogWarning("Decay: objects of prefabs with no Piece have a builder ("
						+ string.Join(", ", builtButSkipped.OrderBy(kv => kv.Key).Select(kv => (ZNetScene.instance.GetPrefab(kv.Key)?.name ?? Inv(kv.Key)) + " x" + kv.Value))
						+ "), something other than the game sets one: every object is read in each pass from now on");
				}
			}
			s_pieceById.Clear();
			int turn = 0;
			foreach (Piece piece in pieces)
			{
				s_pieceById[piece.id] = piece;
				if ((++turn & 255) == 0 && Spent())
				{
					yield return true;
				}
			}
			ProtectorGrid grid = new ProtectorGrid(protectors);
			s_alone.Clear();
			LearnAdmins();

			List<string> did = new List<string>();
			Dictionary<int, Episode> byId = new Dictionary<int, Episode>();
			foreach (Episode e in s_episodes.Values)
			{
				byId[e.Id] = e;
			}

			// 2. the marked pieces: each judged again (a piece someone who holds it is active for is unmarked), then the rest told apart
			List<Piece> unmarked = new List<Piece>();
			List<Piece> marked = new List<Piece>();
			Dictionary<int, int> remaining = new Dictionary<int, int>(), heldAgain = new Dictionary<int, int>();
			Dictionary<ZDOID, Candidate> bestOf = new Dictionary<ZDOID, Candidate>();
			foreach (Piece piece in pieces)
			{
				if ((++turn & 255) == 0 && Spent())
				{
					yield return true;
				}
				if (piece.stampEpisode == 0 || piece.stampAt == 0L)
				{
					// A mark that has lost its time (a game handed back half of it) is no mark: the piece is judged as any other.
					if (piece.stampEpisode != 0 && write)
					{
						Unstamp(ZDOMan.instance.GetZDO(piece.id), piece.prefab);
					}
					unmarked.Add(piece);
					continue;
				}
				if (!byId.TryGetValue(piece.stampEpisode, out Episode episode) || !s_episodes.ContainsKey(episode.key))
				{
					// A mark of no episode we know (the file was lost, or a game gave back an old mark): the piece is an ordinary one again.
					if (write)
					{
						Unstamp(ZDOMan.instance.GetZDO(piece.id), piece.prefab);
					}
					unmarked.Add(piece);
					continue;
				}
				if (Best(piece, protectors, grid).start > now)
				{
					// Someone who holds this piece is active (its builder, say, in the ward of players who are gone): it stays.
					if (write)
					{
						Unstamp(ZDOMan.instance.GetZDO(piece.id), piece.prefab);
					}
					heldAgain[piece.stampEpisode] = (heldAgain.TryGetValue(piece.stampEpisode, out int again) ? again : 0) + 1;
					unmarked.Add(piece);
					continue;
				}
				remaining[piece.stampEpisode] = (remaining.TryGetValue(piece.stampEpisode, out int n) ? n : 0) + 1;
				marked.Add(piece);
			}
			foreach (KeyValuePair<int, int> again in heldAgain)
			{
				if (byId.TryGetValue(again.Key, out Episode e))
				{
					string text = $"{again.Value} piece(s) of the {TierName(e.tier)} of {Peers.CleanName(e.owner)} ({e.key}) are no longer marked: their builder, or another claim on them, is active again";
					if (write)
					{
						Say(did, text);
					}
					else if (s_logged.Add($"dryheld/{e.key}/{nowUnix / 86400}"))
					{
						Say(did, "(dry run) " + text.Replace("are no longer", "would no longer be"));
					}
				}
			}

			// what is protected and stands against a marked piece holds it (the game would break the one that rests on it)
			Dictionary<long, List<Vector3>> shelter = new Dictionary<long, List<Vector3>>();
			foreach (Piece piece in unmarked)
			{
				if ((++turn & 255) == 0 && Spent())
				{
					yield return true;
				}
				Candidate best = Best(piece, protectors, grid);
				bestOf[piece.id] = best;
				// a crop rests on nothing: it holds no piece next to it
				if (best.start > now && piece.tended == TendedNot)
				{
					long cell = CellOf(piece.at);
					if (!shelter.TryGetValue(cell, out List<Vector3> list))
					{
						shelter[cell] = list = new List<Vector3>();
					}
					list.Add(piece.at);
				}
			}
			Func<Piece, bool> held = piece =>
			{
				Episode e = byId[piece.stampEpisode];
				if (e.keepers.Any(s_online.Contains) || s_online.Contains(piece.creator))
				{
					return true;
				}
				if ((s_ships.Contains(piece.prefab) || piece.tended == TendedAnimal) && s_peerPositions.Any(p => (p.x - piece.at.x) * (p.x - piece.at.x) + (p.z - piece.at.z) * (p.z - piece.at.z) < ShipWatchMetres * ShipWatchMetres))
				{
					return true;
				}
				if (piece.tended != TendedNot)
				{
					// a crop or an animal rests on nothing
					return false;
				}
				long cx = (long)Math.Floor(piece.at.x / TouchMetres), cz = (long)Math.Floor(piece.at.z / TouchMetres);
				for (long dx = -1; dx <= 1; dx++)
				{
					for (long dz = -1; dz <= 1; dz++)
					{
						if (shelter.TryGetValue((cx + dx) * 1000003L + (cz + dz), out List<Vector3> near) && near.Any(q => (q - piece.at).sqrMagnitude < TouchMetres * TouchMetres))
						{
							return true;
						}
					}
				}
				return false;
			};
			// The slices of this pass took a while: whoever has come into the game since counts.
			if (s_sliced)
			{
				someoneLoading = CollectOnline();
				strike = write && !someoneLoading && !s_saveFailing;
			}

			// The tamed animals and the crops of nobody: each goes with the piece nearest to it. One that stands by a marked piece is
			// marked with that piece's episode, to go at the end of its fade; a marked one stays so until somebody takes it over.
			if (tended.Count > 0)
			{
				Surroundings around = new Surroundings();
				foreach (Piece t in tended)
				{
					around.Want(t.at);
				}
				foreach (Piece piece in marked)
				{
					around.Add(piece, true);
					if ((++turn & 255) == 0 && Spent())
					{
						yield return true;
					}
				}
				foreach (Piece piece in unmarked)
				{
					around.Add(piece, false);
					if ((++turn & 255) == 0 && Spent())
					{
						yield return true;
					}
				}
				// the marked pieces each episode has left, before the animals and crops are counted in
				Dictionary<int, int> piecesLeft = new Dictionary<int, int>(remaining);
				Dictionary<int, int> animalsJoined = new Dictionary<int, int>(), cropsJoined = new Dictionary<int, int>();
				int released = 0;
				for (int ti = 0; ti < tended.Count; ti++)
				{
					if ((ti & 31) == 31 && Spent())
					{
						yield return true;
					}
					Piece t = tended[ti];
					int nearest = around.Nearest(t.at, t.stampEpisode, out bool any, out bool adopted, out bool ownNear);
					bool led = Led(t);
					if (t.stampEpisode == 0 || t.stampAt == 0L)
					{
						if ((t.stampEpisode != 0 || t.stampAt != 0L) && write)
						{
							Unstamp(ZDOMan.instance.GetZDO(t.id), t.prefab);
						}
						if (!write || led || adopted || nearest == 0 || !byId.TryGetValue(nearest, out Episode joins))
						{
							continue;
						}
						t.stampAt = Math.Max(nowUnix, Unix(joins.started) + (long)joins.fadeSeconds);
						t.stampEpisode = nearest;
						Stamp(t.id, t.stampAt, nearest);
						Dictionary<int, int> joined = t.tended == TendedAnimal ? animalsJoined : cropsJoined;
						joined[nearest] = (joined.TryGetValue(nearest, out int sofar) ? sofar : 0) + 1;
					}
					else
					{
						bool known = byId.TryGetValue(t.stampEpisode, out Episode of) && s_episodes.ContainsKey(of.key);
						// the base is held again and nothing of it is marked any more: what lived in it stays too
						bool back = known && heldAgain.ContainsKey(t.stampEpisode) && !(piecesLeft.TryGetValue(t.stampEpisode, out int pl) && pl > 0);
						// taken to another base: the piece nearest to it is not marked, and nothing of its own base is near
						bool moved = any && nearest == 0 && !ownNear;
						if (!known || led || adopted || back || moved)
						{
							if (write)
							{
								Unstamp(ZDOMan.instance.GetZDO(t.id), t.prefab);
								released++;
							}
							continue;
						}
					}
					remaining[t.stampEpisode] = (remaining.TryGetValue(t.stampEpisode, out int count) ? count : 0) + 1;
					marked.Add(t);
				}
				foreach (int id in animalsJoined.Keys.Union(cropsJoined.Keys).ToList())
				{
					Episode e = byId[id];
					animalsJoined.TryGetValue(id, out int animals);
					cropsJoined.TryGetValue(id, out int crops);
					Say(did, $"{animals} tamed animal(s) and {crops} crop(s) go with the {TierName(e.tier)} of {Peers.CleanName(e.owner)} ({e.key}), at the end of its fade");
				}
				if (released > 0)
				{
					Say(did, $"{released} tamed animal(s) or crop(s) are no longer marked: somebody built by them, leads them or took them to another base, or their base is held again");
				}
			}
			List<Piece> due = new List<Piece>(), worn = new List<Piece>();
			foreach (Piece piece in marked)
			{
				if (held(piece))
				{
					continue;
				}
				if (piece.stampAt <= nowUnix)
				{
					due.Add(piece);
				}
				else if (piece.stampAt - nowUnix <= WornHours * 3600.0)
				{
					worn.Add(piece);
				}
			}

			// 3. carried out
			int removed = 0, removedAnimals = 0, removedCrops = 0;
			Dictionary<string, int> takenFrom = new Dictionary<string, int>();
			if (strike)
			{
				foreach (Piece piece in due.OrderBy(p => p.stampAt).Take(Math.Max(1, Configuration.decayMaxRemovals.Value)))
				{
					if (Remove(piece.id))
					{
						removed++;
						if (piece.tended == TendedAnimal)
						{
							removedAnimals++;
						}
						else if (piece.tended != TendedNot)
						{
							removedCrops++;
						}
						remaining[piece.stampEpisode] = remaining[piece.stampEpisode] - 1;
						string label = byId.TryGetValue(piece.stampEpisode, out Episode of) ? $"{TierName(of.tier)} of {Peers.CleanName(of.owner)}" : "?";
						takenFrom[label] = takenFrom.TryGetValue(label, out int taken) ? taken + 1 : 1;
					}
				}
				foreach (Piece piece in worn)
				{
					Wear(piece);
				}
				if (removed > 0)
				{
					Say(did, $"{removed} piece(s) taken down ({string.Join(", ", takenFrom.Select(kv => kv.Key + " x" + kv.Value))})"
						+ (removedAnimals + removedCrops > 0 ? $", of them {removedAnimals} tamed animal(s) and {removedCrops} crop(s)" : "")
						+ $", {due.Count - removed} more due and waiting for the next pass");
				}
			}
			else if (mode == Mode.DryRun && due.Count != s_dryDue)
			{
				s_dryDue = due.Count;
				if (due.Count > 0)
				{
					Say(did, $"(dry run) {due.Count} piece(s) marked by an earlier run would be taken down now");
				}
			}
			if (write)
			{
				// an episode with nothing marked left is over
				foreach (Episode episode in s_episodes.Values.ToList())
				{
					episode.pieces = remaining.TryGetValue(episode.Id, out int left) ? left : 0;
					if (episode.pieces <= 0 && now - episode.started > TimeSpan.FromSeconds(Math.Min(60.0, episode.fadeSeconds)))
					{
						s_episodes.Remove(episode.key);
						s_dirty = true;
						Say(did, $"the decay of the {TierName(episode.tier)} of {Peers.CleanName(episode.owner)} ({episode.key}) is over: " + (heldAgain.ContainsKey(episode.Id) ? "what was left of it is held again" : "nothing of it is left"));
					}
				}
			}

			// 4. the unmarked pieces: the claim on each that lapses last, grouped by the base it belongs to
			Dictionary<string, Base> bases = new Dictionary<string, Base>();
			foreach (Piece piece in unmarked)
			{
				if ((++turn & 255) == 0 && Spent())
				{
					yield return true;
				}
				Candidate best = bestOf[piece.id];
				// A claim is its key and the time it lapses. Under one ward the builder's own pieces (an exempt builder is never away) and the
				// pieces of others (held only as long as the keepers really play) are two claims, so two bases: before, the claim of the first
				// piece the pass came to was the claim of all of them, and the base began or did not depending on the order of the pieces.
				string group = best.key + "@" + Inv(best.start.Ticks);
				if (!bases.TryGetValue(group, out Base b))
				{
					bases[group] = b = new Base { candidate = best };
				}
				b.pieces.Add(piece);
			}

			Dictionary<long, List<string>> urgent = new Dictionary<long, List<string>>();
			Dictionary<long, List<string>> soon = new Dictionary<long, List<string>>();
			int begun = 0, postponed = 0;
			foreach (Base b in bases.Values.OrderBy(x => x.candidate.start).ThenBy(x => x.candidate.key, StringComparer.Ordinal))
			{
				if (Spent())
				{
					yield return true;
					someoneLoading = CollectOnline();
					strike = write && !someoneLoading && !s_saveFailing;
				}
				Candidate c = b.candidate;
				double daysTo = (c.start - now).TotalDays;
				if (now >= c.start)
				{
					// Someone who holds the base is in the game right now (back before the ten minutes are up): it does not start under their feet.
					if (c.keepers.Any(s_online.Contains))
					{
						if (write)
						{
							foreach (long keeper in c.keepers)
							{
								AddStatus(urgent, keeper, $"Your {TierName(c.tier)} is about to start to decay: stay in the game {Configuration.decayActiveMinutes.Value:0} minutes and it will not.");
							}
						}
						continue;
					}
					if (strike)
					{
						if (begun >= MaxBeginsPerPass)
						{
							postponed++;
						}
						else
						{
							Begin(b, now, did);
							begun++;
						}
					}
					else if (mode == Mode.DryRun && s_logged.Add($"dry/{c.key}/{nowUnix / 86400}"))
					{
						Say(did, $"(dry run) the {TierName(c.tier)} of {Peers.CleanName(c.owner)} would start to decay now: {b.pieces.Count} piece(s){Kinds(b.pieces)}: {Spread(b)}, gone in {TierFade(c.tier):0.#} days");
					}
				}
				else if (daysTo <= Math.Min(WarnDays, TierGrace(c.tier) / 2.0) && write)
				{
					foreach (long keeper in c.keepers)
					{
						AddStatus(soon, keeper, $"Your {TierName(c.tier)} ({Place(b)}) starts to decay in {Math.Max(0.1, daysTo):0.#} days: log in and stay {Configuration.decayActiveMinutes.Value:0} minutes.");
					}
				}
			}
			if (postponed > 0)
			{
				Say(did, $"{postponed} more base(s) are due to start; at most {MaxBeginsPerPass} start in a pass, the rest in the next ones");
			}
			if (write)
			{
				foreach (Episode episode in s_episodes.Values)
				{
					double left = Math.Max(0.0, (episode.started + TimeSpan.FromSeconds(episode.fadeSeconds) - now).TotalDays);
					foreach (long keeper in episode.keepers)
					{
						// a keeper who has come back is not told their base is decaying
						if (KeeperActivity(episode.creator, keeper) > episode.started)
						{
							continue;
						}
						AddStatus(urgent, keeper, $"Your {TierName(episode.tier)} is decaying: it is gone in {left:0.#} days. Stay in the game {Configuration.decayActiveMinutes.Value:0} minutes to stop it.");
					}
				}
			}
			s_status.Clear();
			foreach (long keeper in urgent.Keys.Union(soon.Keys))
			{
				List<string> lines = new List<string>();
				if (urgent.TryGetValue(keeper, out List<string> first))
				{
					lines.AddRange(first);
				}
				if (soon.TryGetValue(keeper, out List<string> second))
				{
					lines.AddRange(second);
				}
				s_status[keeper] = lines;
			}

			// 5. players nobody builds for any more are forgotten (a player who comes back starts as a new one), the report for the console
			HashSet<long> referenced = new HashSet<long>(pieces.Select(p => p.creator));
			foreach (Protector p in protectors)
			{
				referenced.UnionWith(p.keepers);
			}
			foreach (Episode e in s_episodes.Values)
			{
				referenced.UnionWith(e.keepers);
			}
			List<long> forgotten = s_people.Values.Where(p => !referenced.Contains(p.id) && !p.admin && !s_exempt.Contains(p.id) && !s_online.Contains(p.id) && p.lastActive < now.AddDays(-30)).Select(p => p.id).ToList();
			foreach (long id in forgotten)
			{
				s_people.Remove(id);
				s_dirty = true;
			}
			s_report = BuildReport(bases.Values.ToList(), now);
			string summary = $"{bases.Count} base(s) not decaying, {s_episodes.Count} decaying, {pieces.Count} piece(s) of players in the world";
			if (summary != s_lastSummary)
			{
				s_lastSummary = summary;
				double last = s_slice.Elapsed.TotalMilliseconds;
				ServersidePlugin.logger.LogInfo($"Decay ({mode}): {summary}; scan took {s_workMs + last:0.0} ms in {s_slices + 1} slice(s), the longest {Math.Max(s_longestMs, last):0.0} ms");
			}
			if (s_dirty)
			{
				Save();
			}
			s_scanDid = string.Join("\n", did);
		}
	}
}
