using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class AntiCheat
	{
		// ---- the rules ----------------------------------------------------------------------------------------------------

		// The object is done with: not waiting any more.
		private static void Done(Born born)
		{
			s_pending.Remove(born.id);
			s_tampered.Remove(born.id);
			if (s_waiting.TryGetValue(born.user, out int waiting))
			{
				if (waiting <= 1)
				{
					s_waiting.Remove(born.user);
				}
				else
				{
					s_waiting[born.user] = waiting - 1;
				}
			}
		}

		private static void Judge(Born born)
		{
			ZDO zdo = ZDOMan.instance.GetZDO(born.id);
			long user = born.user;
			if (zdo == null)
			{
				Done(born);
				return;
			}
			int hash = zdo.GetPrefab();
			if (hash == 0)
			{
				// Its data has not come yet.
				if (born.looks < 2)
				{
					born.looks++;
					born.at = Time.time;
					s_born.Enqueue(born);
					return;
				}
				s_blank++;
				Done(born);
				return;
			}
			bool tampered = s_tampered.Contains(born.id);
			Done(born);
			ZNetPeer peer = ZNet.instance.GetPeer(user);
			if (peer == null)
			{
				s_unattributed++;
			}
			s_judged++;
			Vector3 pos = zdo.GetPosition();
			if (tampered)
			{
				// Another game has written to the object since (a player who opened a chest a moment after it was placed does: the game hands the
				// object over for that). It may no longer be what the game that made it sent. What is wrong with it is still taken away, but nobody
				// is blamed for it. A game that made it under a name that is not its own is acted on, and the object is left (it may be the real work
				// of the game whose name was used).
				if (born.forged && ModeOf(Rule.Forged) != Mode.Off)
				{
					Hit(Rule.Forged, user, peer, null, ZNetScene.instance.GetPrefab(hash)?.name ?? "#" + hash, $"its id says it was made by the game with session {born.id.UserID}", pos);
					return;
				}
				s_noBlame = true;
			}
			try
			{
				JudgeObject(born, zdo, peer, user, hash, pos);
			}
			finally
			{
				s_noBlame = false;
			}
		}

		private static readonly int s_tombstonePrefab = "Player_tombstone".GetStableHashCode();
		private const int GraveWidthMax = 16, GraveHeightMax = 64;

		// A grave holds everything a player had and is never taken away. Mods that add slots to the inventory write the size of the grave's container as field
		// overrides, so that nothing falls out of it when it is read again: a size within reason is left as it is. Any other override on a grave is switched
		// off, the grave and what is in it stay, and the finding is reported without taking anything away. True = handled here.
		private static bool GraveFields(ZDO zdo, ZNetPeer peer, long user, Vector3 pos)
		{
			List<string> odd = new List<string>();
			GameObject prefab = ZNetScene.instance.GetPrefab(s_tombstonePrefab);
			foreach (string type in prefab.GetComponentsInChildren<MonoBehaviour>(true).Where(c => c).Select(c => c.GetType().Name).Distinct())
			{
				if (type != nameof(Container) && zdo.GetBool("HasFields" + type))
				{
					odd.Add(type);
				}
			}
			bool sized = zdo.GetBool("HasFields" + nameof(Container));
			Container box = prefab.GetComponentInChildren<Container>(true);
			int width = 0, height = 0;
			if (sized && box)
			{
				width = zdo.GetInt("Container.m_width", box.m_width);
				height = zdo.GetInt("Container.m_height", box.m_height);
				bool other = typeof(Container).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
					.Any(f => f.Name != "m_width" && f.Name != "m_height" && Overrides(zdo, "Container." + f.Name, f.FieldType));
				if (other || width < 1 || width > GraveWidthMax || height < 1 || height > GraveHeightMax)
				{
					odd.Add(nameof(Container));
				}
			}
			if (odd.Count == 0)
			{
				Write($"{WhoIs(user, peer)}: a grave at {At(pos)} with a container of {width} x {height} (a mod with more inventory slots); left as it is");
				return true;
			}
			if (ModeOf(Rule.Fields) == Mode.On && Configuration.antiCheatAction.Value >= Action.Revert)
			{
				zdo.SetOwner(ZDOMan.GetSessionID());
				foreach (string type in odd)
				{
					zdo.Set("HasFields" + type, false);
				}
			}
			Hit(Rule.Fields, user, peer, null, "Player_tombstone", $"field overrides on a grave ({string.Join(", ", odd)}); the grave and what is in it stay", pos);
			return true;
		}

		private static bool Overrides(ZDO zdo, string name, Type type)
		{
			return type == typeof(int) ? zdo.GetInt(name, out _)
				: type == typeof(float) ? zdo.GetFloat(name, out _)
				: type == typeof(bool) ? zdo.GetBool(name, out _)
				: type == typeof(Vector3) ? zdo.GetVec3(name, out _)
				: (type == typeof(string) || type == typeof(GameObject) || type == typeof(ItemDrop)) && zdo.GetString(name, out _);
		}

		private static void JudgeObject(Born born, ZDO zdo, ZNetPeer peer, long user, int hash, Vector3 pos)
		{
			if (born.forged && ModeOf(Rule.Forged) != Mode.Off)
			{
				Hit(Rule.Forged, user, peer, zdo, ZNetScene.instance.GetPrefab(hash)?.name ?? "#" + hash, $"its id says it was made by the game with session {born.id.UserID}", pos);
				return;
			}
			Info info = InfoOf(hash);
			if (info == null)
			{
				Hit(Rule.UnknownPrefab, user, peer, zdo, "#" + hash, "the server's game has no such object", pos);
				return;
			}
			if (zdo.GetBool(s_hasFields) && ModeOf(Rule.Fields) != Mode.Off && !(hash == s_tombstonePrefab && GraveFields(zdo, peer, user, pos)))
			{
				Hit(Rule.Fields, user, peer, zdo, info.name, "the game writes field overrides (HasFields) only for the console's spawn command given component fields", pos);
				return;
			}
			if (ModeOf(Rule.Indestructible) != Mode.Off)
			{
				string tough = Tough(zdo);
				if (tough != null)
				{
					Hit(Rule.Indestructible, user, peer, zdo, info.name, tough, pos);
					return;
				}
			}
			if (hash == s_tombstonePrefab)
			{
				Grave(zdo, peer, user, info, pos);
			}
			if (info.character && hash != s_playerPrefab)
			{
				Hit(Rule.Summon, user, peer, zdo, info.name, $"level {zdo.GetInt(ZDOVars.s_level, 1)}{(zdo.GetBool(ZDOVars.s_tamed) ? ", tame" : "")}{(born.hasFrom ? $", {Vector3.Distance(born.from, pos):0} m from the player" : "")}", pos);
			}
			if (zdo.GetInt(ZDOVars.s_cheated, 0) == 2)
			{
				// A creature carries the mark only if a cheating game spawned it. Anything else may carry it for a harmless reason (a piece built
				// from items that an admin handed out): that is only a trace.
				Hit(info.character ? Rule.CheatCreature : Rule.CheatObject, user, peer, zdo, info.name, "it carries the game's mark for cheating", pos);
				if (info.character && ModeOf(Rule.CheatCreature) == Mode.On)
				{
					return;
				}
			}
			if (info.character && hash != s_playerPrefab && ModeOf(Rule.Level) != Mode.Off)
			{
				// The game levels a creature up from its spawn data: three stars at the most, a few more with the world's modifiers.
				int level = zdo.GetInt(ZDOVars.s_level, 1);
				if (level > Configuration.antiCheatMaxLevel.Value)
				{
					Hit(Rule.Level, user, peer, zdo, info.name, $"level {level}; the game makes none above {Configuration.antiCheatMaxLevel.Value}", pos);
					return;
				}
			}
			long creator = zdo.GetLong(ZDOVars.s_creator, 0L);
			if (creator != 0L)
			{
				if (!info.buildable)
				{
					Hit(Rule.NotBuildable, user, peer, zdo, info.name, info.piece ? "a piece that is in no build table of the game" : "it is not a piece at all, yet it has a creator: the game's build mode never makes this", pos);
					return;
				}
				JudgePiece(born, zdo, peer, user, info, creator, pos);
				return;
			}
			if (info.item)
			{
				JudgeItem(zdo, peer, user, info, pos);
				return;
			}
			if (info.buildable && info.piece && ModeOf(Rule.NoCreator) != Mode.Off && !Spawned(hash))
			{
				Hit(Rule.NoCreator, user, peer, zdo, info.name, "the game writes the builder into every piece it places", pos);
			}
		}

		private static void JudgePiece(Born born, ZDO zdo, ZNetPeer peer, long user, Info info, long creator, Vector3 pos)
		{
			// A piece is placed by a character, and the character is the game's own.
			if (born.character != 1 && ModeOf(Rule.Identity) != Mode.Off)
			{
				Hit(Rule.Identity, user, peer, zdo, info.name, born.character == 2 ? "its game names a character that another game made" : "its game has no character, and only a character places a piece", pos);
				return;
			}
			// What another game has written to the character cannot be held against the player.
			bool trusted = born.character == 1 && !CharacterTampered(peer);
			long sender = trusted ? PlayerId(peer) : 0L;
			if (sender != 0L && creator != sender)
			{
				Hit(Rule.Creator, user, peer, zdo, info.name, $"the creator written on it is {creator}", pos);
				return;
			}
			float max = Configuration.antiCheatMaxDistance.Value;
			if (trusted && born.hasFrom && max > 0f && Vector3.Distance(born.from, pos) > max && FarNow(peer, pos, max))
			{
				Hit(Rule.Distance, user, peer, zdo, info.name, $"{Vector3.Distance(born.from, pos):0} m from the player (the game reaches 5 m, and a little more with large pieces)", pos);
				return;
			}
			if (info.plant)
			{
				long planted = zdo.GetLong(ZDOVars.s_plantTime, 0L);
				// The planting time is the game's own word, and what grows goes by it. The game writes the server's clock, which it follows
				// to within seconds; a time far from it is put right before anything is counted from it.
				long clock = ZNet.instance.GetTime().Ticks;
				if (planted != 0L && Math.Abs(planted - clock) > 5L * TimeSpan.TicksPerMinute)
				{
					GuardLog.Write($"{(peer != null ? Peers.CleanName(peer.m_playerName) : "?")} ({user}) planted {info.name} at {At(pos)} with a planting time {(planted - clock) / (double)TimeSpan.TicksPerMinute:0} min from the server's clock: set to now");
					zdo.Set(ZDOVars.s_plantTime, clock);
					planted = clock;
				}
				if (planted != 0L && (PaidPlanting() ? Group(born, user, peer, zdo, info, planted, pos) : Faster(user, peer, zdo, info, planted, pos)))
				{
					return;
				}
			}
			else
			{
				Burst(user, peer, zdo, info, born.at, pos);
			}
			// Where the build mode refuses.
			long player = sender != 0L ? sender : creator;
			if (ModeOf(Rule.Wards) != Mode.Off && !WardGuard.MayBuildAt(pos, player, out ZDO ward))
			{
				long owner = ward != null ? ward.GetLong(ZDOVars.s_creator, 0L) : 0L;
				Hit(Rule.Wards, user, peer, zdo, info.name, $"inside the ward of {NameOfCharacter(owner)} at {(ward != null ? At(ward.GetPosition()) : "?")}", pos);
				return;
			}
			if (ModeOf(Rule.NoBuild) != Mode.Off && Location.IsInsideNoBuildLocation(pos))
			{
				Hit(Rule.NoBuild, user, peer, zdo, info.name, "inside a place where the game does not let anyone build", pos);
				return;
			}
			if (ModeOf(Rule.Biome) != Mode.Off && info.onlyInBiome != Heightmap.Biome.None)
			{
				// Only where the server has the ground loaded: the game's own test reads the ground, and without it there is no answer.
				// A ground that exists may not be built yet and then answers Meadows, and near a border its answer is an interpolation: the world
				// generator must say the same before it is held against the player.
				Heightmap ground = Heightmap.FindHeightmap(pos);
				if (ground != null && (ground.GetBiome(pos) & info.onlyInBiome) == 0 && (WorldGenerator.instance.GetBiome(pos.x, pos.z) & info.onlyInBiome) == 0)
				{
					Hit(Rule.Biome, user, peer, zdo, info.name, $"it belongs to {info.onlyInBiome}, this is {ground.GetBiome(pos)}", pos);
					return;
				}
			}
			if (ModeOf(Rule.Dungeon) != Mode.Off && !info.allowedInDungeons && Character.InInterior(pos) && !ZoneSystem.instance.GetGlobalKey(GlobalKeys.DungeonBuild))
			{
				Hit(Rule.Dungeon, user, peer, zdo, info.name, "it may not be built in a dungeon", pos);
				return;
			}
			if (ModeOf(Rule.Cultivated) != Mode.Off && info.cultivatedOnly)
			{
				Heightmap map = Heightmap.FindHeightmap(pos);
				if (map != null && !map.IsCultivated(pos))
				{
					Hit(Rule.Cultivated, user, peer, zdo, info.name, "it can only be put on cultivated ground", pos);
					return;
				}
			}
			if (ModeOf(Rule.Rotation) != Mode.Off && !info.tilting && Turned(zdo.GetRotation()))
			{
				Hit(Rule.Rotation, user, peer, zdo, info.name, "rotation " + zdo.GetRotation().eulerAngles.ToString("0.#"), pos);
				return;
			}
			if (ModeOf(Rule.Health) != Mode.Off && info.piece)
			{
				float limit = Decay.MaxHealthOf(zdo.GetPrefab());
				if (limit > 0f && zdo.GetFloat(ZDOVars.s_health, limit) > limit * 1.05f + 1f)
				{
					Hit(Rule.Health, user, peer, zdo, info.name, $"health {zdo.GetFloat(ZDOVars.s_health, limit):0}, the most it can have is {limit:0}", pos);
				}
			}
		}

		// Far from where the player is now as well: a player who teleported, or whose position the server had not caught up with, is near their piece
		// in one of the two.
		private static bool FarNow(ZNetPeer peer, Vector3 pos, float max)
		{
			if (peer == null || peer.m_characterID.IsNone())
			{
				return true;
			}
			ZDO character = Peers.Character(peer);
			return character == null || Vector3.Distance(character.GetPosition(), pos) > max;
		}

		// The game turns a piece about the vertical axis in steps of 22.5 degrees and in no other way.
		private static bool Turned(Quaternion rotation)
		{
			Vector3 e = rotation.eulerAngles;
			float pitch = Mathf.DeltaAngle(0f, e.x);
			float roll = Mathf.DeltaAngle(0f, e.z);
			float yaw = Mathf.Repeat(e.y, 22.5f);
			return Mathf.Abs(pitch) > 1f || Mathf.Abs(roll) > 1f || (yaw > 1f && yaw < 21.5f);
		}

		// The game plants once in 0.4 s at the fastest, and writes the time into the plant (the network time of the game, which now and then
		// steps by a few tenths of a second, so two plants of an honest player can come out a few hundredths apart: the real world has such
		// pairs). Three or more plants of one player inside MinInterval cannot be: a row or a grid of seeds with one press puts them all in
		// the same moment. Every member of such a group is more than the game allows; they are all taken away.
		private static bool Faster(long user, ZNetPeer peer, ZDO zdo, Info info, long planted, Vector3 pos)
		{
			if (ModeOf(Rule.Rate) == Mode.Off)
			{
				return false;
			}
			if (!s_plants.TryGetValue(user, out List<Planting> recent))
			{
				s_plants[user] = recent = new List<Planting>();
			}
			long window = (long)(Mathf.Max(0.01f, Configuration.antiCheatMinInterval.Value) * TimeSpan.TicksPerSecond);
			int need = Mathf.Max(2, Configuration.antiCheatRatePlants.Value);
			// the plants close enough in time to matter, and this one (index -1), in time order
			List<KeyValuePair<long, int>> near = new List<KeyValuePair<long, int>>();
			for (int i = 0; i < recent.Count; i++)
			{
				if (Math.Abs(recent[i].ticks - planted) <= window)
				{
					near.Add(new KeyValuePair<long, int>(recent[i].ticks, i));
				}
			}
			near.Add(new KeyValuePair<long, int>(planted, -1));
			near.Sort((a, b) => a.Key.CompareTo(b.Key));
			bool[] member = new bool[near.Count];
			bool faster = false;
			for (int i = 0; i + need <= near.Count; i++)
			{
				if (near[i + need - 1].Key - near[i].Key <= window)
				{
					for (int k = i; k < i + need; k++)
					{
						member[k] = true;
					}
				}
			}
			for (int k = 0; k < near.Count; k++)
			{
				if (near[k].Value == -1 && member[k])
				{
					faster = true;
				}
			}
			if (faster)
			{
				for (int k = 0; k < near.Count; k++)
				{
					int index = near[k].Value;
					if (!member[k] || index < 0 || recent[index].flagged)
					{
						continue;
					}
					Planting other = recent[index];
					other.flagged = true;
					recent[index] = other;
					ZDO first = ZDOMan.instance.GetZDO(other.id);
					if (first != null)
					{
						Hit(Rule.Rate, user, peer, first, info.name, $"{need} or more plants of the same player within {Configuration.antiCheatMinInterval.Value:0.##} s (the game plants one in 0.4 s)", first.GetPosition());
					}
				}
			}
			recent.Add(new Planting { ticks = planted, id = zdo.m_uid, flagged = faster });
			if (recent.Count > PlantMemory)
			{
				recent.RemoveAt(0);
			}
			if (faster)
			{
				Hit(Rule.Rate, user, peer, zdo, info.name, $"{need} or more plants of the same player within {Configuration.antiCheatMinInterval.Value:0.##} s (the game plants one in 0.4 s)", pos);
			}
			return faster;
		}
	}
}
