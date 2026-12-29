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
	/*
		Anti-cheat for a server whose players run the unmodified game. The server does not see a player's mods (the game sends the
		server nothing about them), and almost every rule of the game is kept by the player's own game: what may be built where, how
		fast, how many seeds it costs, how big a stack may be, whether the character may fly. A modified game just does not keep it.
		What the server does see are the results: the objects a game creates are sent to it, and it can ask of each one whether the
		game could have made it. That is all this does; it is not a scanner of players' computers and it cannot see a cheat that
		leaves nothing in the world and nothing on the wire (a faster run, a free build, a bigger carry weight, a longer reach for a
		pickaxe); a cheat that changes how hard a player hits, how it is hurt, what it pays in stamina or how well it fights is seen
		only by the traces it leaves in what the player's game sends (the combat rules below).

		Every object that a player's game creates (the server sees them arrive in ZDOMan.RPC_ZDOData; whose it is, is the connection it came
		in on, not the id it carries, which is the sender's claim) is looked at a moment later, when its data has come.
		The rules a game that is not modified cannot break:
		- UnknownPrefabs: an object of a kind the server's game has never heard of (a content mod, a build-planner's placeholder).
		- NotBuildable: an object with a creator (only Player.PlacePiece sets it) that no tool of the game places: a thistle, a berry
		  bush, an ore, a mushroom planted with the cultivator (PlantEverything, CropUtils with its compatibility mode), a piece of
		  another mod. The tools of the game are taken from the game's own item database: every piece in the build table of any item.
		- Forged: an object whose id carries the session of another game than the one that sent it (a game that puts its work on someone else).
		- Creator: the creator written on a piece is not the character that sent it (someone else's name on one's own work).
		- Distance: a piece placed far from the player who placed it (the game reaches 5 m and a little more for large things).
		- Rate: plants that were planted less than MinPlaceInterval apart, or at the same moment, by one player. The game plants
		  at most once every 0.4 s, and a plant carries the time at which it was planted, so a slow connection cannot fake this.
		  Several seeds with one press (a row, a grid) are what this catches.
		- Items: an item the player's game dropped, with a stack, a quality or a durability above what the item can have (bigger
		  stacks, EasySpawner).
		- CheatMarks: a creature that a player's game created with the game's own mark for cheating on it (the console's `spawn`).
		  Other objects with the mark (a piece built from items that an admin handed out is marked too) are only logged.
		- Fly: the character's flight switch (`fly` in the console, flight mods that use it) is on. The game writes it to the
		  character so that others see it.
		- Fields: an object with HasFields (per-object overrides of what a component does: invulnerable, invisible, huge). The game writes them for
		  one thing only, the console's spawn command, which is what the admin tools of the build-anything kind use too.
		- Wards, NoBuild, Biome, Dungeon, Cultivated: a piece placed where the game's build mode refuses: in a ward that is switched
		  on and that the player is not on the list of (the server uses the same rule as the ward guard), in a place where nothing may
		  be built, in a biome the piece does not belong to, in a dungeon, and (a plant) on ground that is not cultivated.
		The combat rules (all four Off by default, they only log or kick: there is no object to take away, and admins are exempt). The player's
		game keeps its own health, stamina, skills and damage; the server sees what that game writes to the character (health, stamina, what it
		holds and wears, the switches for blocking and dodging), the hits the game sends to what it hit (a routed RPC with the HitData: the
		damage, the skill and its level, the quality of the weapon) and the hits that creatures the server runs land on the character:
		- Unhurt: a character that hits do not hurt (god mode, damage immunity). A lethal hit that leaves the health at exactly 1.0 (the
		  game's god mode clamps to it), twice in ten minutes; or UnhurtHits hits in a row, from creatures, that could not have been
		  blocked or dodged, worth more than any armour and any protection shield could take (the server reads the largest shield and armour
		  the game's own status effects give), without the health going down, judged on data the player's game sent after the hit. A player who
		  is never hit is never seen. Warns first.
		- Stamina: StaminaAttacks melee attacks in 20 s with a weapon that costs 4 or more while the stamina stays within 1 and the game goes on
		  sending data -- at the hits AND in the half-second samples taken in between (the game waits a second after an attack before the
		  stamina regenerates, so an honest character shows "top minus cost" there even if it is back at the top at every attack). A bow, a
		  spell and fists are not counted. Warns first.
		- Damage: a hit whose damage in all is above MaxDamage, which is 0 (automatic) by default: the strongest hit a weapon a player can make
		  sends, every multiplier at its largest, times 1.5, worked out from the game's items and status effects (logged at start as "Damage
		  bound"). The butcher knife (it works only on tamed animals) has a bound of its own, used when the target is tamed and the knife is in
		  hand. With On the hit is dropped on its way to the target (the one thing here that changes what the server passes on).
		- Skills: a weapon skill level (Swords .. ElementalMagic, not the others) that the character cannot have earned here. Per character the
		  server keeps (<world>.skills.txt) the first level it saw of each skill and the experience of the hits it has seen since; the level a
		  hit carries, less the most that any status effect adds, must be reachable from there with SkillGainFactor times that experience
		  plus SkillAllowance. A new, fresh character (the item ledger's rule, with its GraceHours) starts at 0 and is judged exactly;
		  any other character is judged only on its GROWTH after the first level seen, never on that level (it may have come from another
		  world). A character that brings its skills from another world looks like a cheat on a fresh account.
		  After every finding of these rules the guard log gets a line "evidence:" with the last eight hits taken or dealt.
		The character rules (Off by default) read the character that its own game writes, whether or not it ever hits or is hit:
		- Vitals: health, stamina or eitr above VitalsFactor times the most that the base and the three best foods that can be eaten give, at two looks in a row.
		- CheatItems: an item (of a kind that can be held or worn) in the hands, on the back or worn that nothing in the game gives (SwordCheat, the attacks of creatures), or dropped on the
		  ground, where it is also taken away. The list is worked out from the game's own data at start and logged. An item that the server's game does
		  not have at all, held or worn, goes under UnknownPrefabs.
		- Quality: an item in the hands, on the back or on the shoulders, or dropped on the ground, whose quality is more than QualityOver steps past its
		  recipe's top. The game sends no quality for the helmet, chest and legs.
		The request rules (Off by default) read what a player's game asks the server to do or to pass on, and drop it:
		- Requests: an RPC that only the server or an admin's console sends (moving another player, starting a raid, putting everyone to sleep), or that
		  nothing in the game sends (SpawnObject).
		- WorldKeys: a setting of the world (damage, drops, no map, free building) set or removed by a player's game.
		The trace rules (Off by default) look at what cheat menus leave in the objects:
		- NoCreator: a piece built with no builder written on it, which would pass every rule about building. Taken away.
		- Indestructible: a piece with a hundred times the health it can have, or with a mark of a cheat menu. A new one is taken away, an old one put right.
		- WorldLevel, Hits, Dodge, Armor, Altered: values that no game makes, in items, hits, rolls, armour and living creatures (AntiCheat.Values.cs).
		- Summons, Ghost, Removals: a creature that a player's game made; a character that creatures cannot see; a living creature that a player's game
		  had deleted. These have honest sources too and are meant for LogOnly.
		Items also looks at a melee hit: its weapon quality (HitData.m_itemLevel) above the quality of the weapon in hand.
		Only logged by default (LogOnly; set to On they act like the others): Burst (many pieces at once), Health (a piece with more
		health than its prefab can have; a mod that makes pieces tougher does that too), Rotation (a piece turned in a way the build
		mode does not offer; the free-rotation mods), Teleport (a jump of hundreds of metres in a moment with no portal at either end;
		the map-click teleport mods), Speed (faster than anything in the game for a few seconds).

		What happens: Action Log writes every finding to <world>.guard.log and the log, nothing else. Revert also takes the object
		away (a player's game that is told so by the server removes it; a game that holds the object is told to drop it). Kick also
		sends the player a message and removes them from the server a few seconds later; they can come back, and every object that
		breaks a rule is taken away again. The rules set to LogOnly never revert or kick. Admins (adminlist.txt) are not held to
		any of it (ExemptAdmins): they have the console, and a hammer that bends the rules is theirs to use.

		The same rules look through the stored world: the console command `anticheat scan` says what is in the world now that no tool of
		the game can make, who made it, and plants that were put down faster than the game allows; `anticheat revert` takes the objects
		that are set to On away. Objects of players the server has no record of, and admins' objects, are left alone.

		Not covered, and said so in the README: anything the game does inside the player's own game that leaves no trace in what it sends
		(the speed of the character, what a tool costs, what a recipe asks for, how much can be carried; a damage cheat below the Damage bound, a
		god mode of a player who is never hit by a creature of the server, stamina cheats on a bow or a spell, skills that grow by what the
		server cannot count), a mod that changes nothing in what
		the game sends, and a cheat that is careful: a player who places things one at a time, within reach, on cultivated ground,
		with a mod that only rotates them, cannot be told from one who does not use the mod.
	*/
	public partial class AntiCheat : IFeature
	{
		public enum Mode { Off, LogOnly, On }

		public enum Action { Log, Revert, Kick }

		public bool FeatureEnabled()
		{
			return Configuration.antiCheatEnabled.Value;
		}

		private enum Rule
		{
			UnknownPrefab, NotBuildable, Creator, Distance, Rate, Items, CheatCreature, CheatObject, Fly,
			Wards, NoBuild, Biome, Dungeon, Cultivated, Burst, Health, Rotation, Fields, Teleport, Speed, Forged, Identity, Flood, Level,
			Unhurt, Stamina, Damage, Skills, Vitals, CheatItem,
			Request, WorldKey, NoCreator, Indestructible, Summon, Ghost, Removal, Quality,
			WorldLevel, Hits, Dodge, Armor, Altered
		}

		private static readonly string[] s_labels =
		{
			"an object the game does not have", "an object no tool of the game places", "a creator that is not the player who sent it",
			"placed far from the player", "planted faster than the game allows", "an item above the game's maximum",
			"a creature marked as spawned by cheating", "an object marked as made by cheating", "fly mode is on",
			"built in a ward that is not theirs", "built where nothing may be built", "built in the wrong biome",
			"built in a dungeon", "planted on ground that is not cultivated", "many pieces at once",
			"a piece with more health than it can have", "a piece turned in a way the build mode does not offer",
			"an object with field overrides of an admin tool", "moved far in a moment with no portal", "moved faster than anything in the game",
			"an object made under the name of another game", "a game that has no character of its own, or names another's", "a flood of objects", "a creature of a level the game never makes",
			"a character that a lethal hit leaves at exactly 1 health, or that hits do not hurt", "attacks that use no stamina", "a hit stronger than anything in the game deals", "a skill level the character cannot have earned here",
			"health, stamina or eitr that no food of the game gives", "an item that nothing in the game gives",
			"a request that only the server or an admin sends", "a change of the world's settings", "a piece with no builder written on it", "a piece made indestructible",
			"a creature made by a player's game", "a character that creatures cannot see", "a living creature deleted",
			"an item of a quality that nobody reaches",
			"an item of a world level that nothing gives", "a hit that nothing in the game sends", "a character that never stops dodging", "hits that take less than any armour lets them",
			"a creature changed in a way the game never does"
		};

		// The names the settings and the documentation use.
		private static readonly string[] s_names =
		{
			"UnknownPrefabs", "NotBuildable", "Creator", "Distance", "Rate", "Items", "CheatMarks", "CheatMarksOther", "Fly",
			"Wards", "NoBuild", "Biome", "Dungeon", "Cultivated", "Burst", "Health", "Rotation", "Fields", "Teleport", "Speed", "Forged", "Identity", "Flood", "Level",
			"Unhurt", "Stamina", "Damage", "Skills", "Vitals", "CheatItems",
			"Requests", "WorldKeys", "NoCreator", "Indestructible", "Summons", "Ghost", "Removals", "Quality",
			"WorldLevel", "Hits", "Dodge", "Armor", "Altered"
		};

		private static Mode ModeOf(Rule rule)
		{
			switch (rule)
			{
				case Rule.UnknownPrefab: return Configuration.antiCheatUnknownPrefabs.Value;
				case Rule.NotBuildable: return Configuration.antiCheatNotBuildable.Value;
				case Rule.Creator: return Configuration.antiCheatCreator.Value;
				case Rule.Distance: return Configuration.antiCheatDistance.Value;
				case Rule.Rate: return Configuration.antiCheatRate.Value;
				case Rule.Items: return Configuration.antiCheatItems.Value;
				case Rule.CheatCreature: return Configuration.antiCheatCheatMarks.Value;
				case Rule.CheatObject: return Configuration.antiCheatCheatMarksOther.Value;
				case Rule.Fly: return Configuration.antiCheatFly.Value;
				case Rule.Wards: return Configuration.antiCheatWards.Value;
				case Rule.NoBuild: return Configuration.antiCheatNoBuild.Value;
				case Rule.Biome: return Configuration.antiCheatBiome.Value;
				case Rule.Dungeon: return Configuration.antiCheatDungeon.Value;
				case Rule.Cultivated: return Configuration.antiCheatCultivated.Value;
				case Rule.Burst: return Configuration.antiCheatBurst.Value;
				case Rule.Health: return Configuration.antiCheatHealth.Value;
				case Rule.Fields: return Configuration.antiCheatFields.Value;
				case Rule.Teleport: return Configuration.antiCheatTeleport.Value;
				case Rule.Speed: return Configuration.antiCheatSpeed.Value;
				case Rule.Forged: return Configuration.antiCheatForged.Value;
				case Rule.Identity: return Configuration.antiCheatIdentity.Value;
				case Rule.Flood: return Configuration.antiCheatFlood.Value;
				case Rule.Level: return Configuration.antiCheatLevel.Value;
				case Rule.Unhurt: return Configuration.antiCheatUnhurt.Value;
				case Rule.Stamina: return Configuration.antiCheatStamina.Value;
				case Rule.Damage: return Configuration.antiCheatDamage.Value;
				case Rule.Skills: return Configuration.antiCheatSkills.Value;
				case Rule.Vitals: return Configuration.antiCheatVitals.Value;
				case Rule.CheatItem: return Configuration.antiCheatCheatItems.Value;
				case Rule.Request: return Configuration.antiCheatRequests.Value;
				case Rule.WorldKey: return Configuration.antiCheatWorldKeys.Value;
				case Rule.NoCreator: return Configuration.antiCheatNoCreator.Value;
				case Rule.Indestructible: return Configuration.antiCheatIndestructible.Value;
				case Rule.Summon: return Configuration.antiCheatSummons.Value;
				case Rule.Ghost: return Configuration.antiCheatGhost.Value;
				case Rule.Removal: return Configuration.antiCheatRemovals.Value;
				case Rule.Quality: return Configuration.antiCheatQuality.Value;
				case Rule.WorldLevel: return Configuration.antiCheatWorldLevel.Value;
				case Rule.Hits: return Configuration.antiCheatHits.Value;
				case Rule.Dodge: return Configuration.antiCheatDodge.Value;
				case Rule.Armor: return Configuration.antiCheatArmor.Value;
				case Rule.Altered: return Configuration.antiCheatAltered.Value;
				default: return Configuration.antiCheatRotation.Value;
			}
		}

		// What can be taken away: an object. A flying character, a burst of pieces, a tough piece, a fast run, a flood, and what the combat rules see are not taken away.
		private static bool Revertible(Rule rule)
		{
			return rule != Rule.Fly && rule != Rule.Burst && rule != Rule.Health && rule != Rule.Rotation && rule != Rule.Teleport && rule != Rule.Speed && rule != Rule.Flood
				&& rule != Rule.Unhurt && rule != Rule.Stamina && rule != Rule.Damage && rule != Rule.Skills && rule != Rule.Vitals
				&& rule != Rule.Request && rule != Rule.WorldKey && rule != Rule.Summon && rule != Rule.Ghost && rule != Rule.Removal
				&& rule != Rule.Hits && rule != Rule.Dodge && rule != Rule.Armor;
		}

		// The rules whose answer depends on the state of the server a moment after the player's game decided (a ward switched on, the ground loaded,
		// the position of the player, a character that has just died): the first time one is broken the object is taken away and the player told, the
		// second time they are kicked.
		private static bool Soft(Rule rule)
		{
			return rule == Rule.Wards || rule == Rule.NoBuild || rule == Rule.Biome || rule == Rule.Dungeon || rule == Rule.Distance || rule == Rule.Identity || rule == Rule.Cultivated
				|| rule == Rule.Unhurt || rule == Rule.Stamina || rule == Rule.Dodge || rule == Rule.Armor;
		}

		// A moment for the rest of an object's data to come before it is judged: the game sends an object and, a frame later, what it
		// sets when it starts (the time a plant was planted, the creator of a piece).
		private const float LookAfterSeconds = 1.2f;
		private const float KickDelaySeconds = 6f;
		private const int MaxQueued = 20000;
		private const int MaxQueuedPerPlayer = 4000;
		private const float KickMemorySeconds = 120f;
		// Two breaks of a warn-first rule count as one incident when they are less than this far apart: one honest mistake can be several objects.
		private const float IncidentSeconds = 15f;
		private const int PlantMemory = 64;
		private static readonly int s_hasFields = "HasFields".GetStableHashCode();

		private struct Born
		{
			public ZDOID id;
			public long user;
			public float at;
			public Vector3 from;
			public bool hasFrom;
			// 0: the game has no character, 1: its own, 2: another game's (a character is made by the game that plays it, so its id carries that session)
			public int character;
			public bool forged;
			public int looks;
			// The serial of the newest stamina sample of the sender when the object arrived (see Sample).
			public long sample;
		}

		// What the server's game knows about a prefab that matters for the rules.
		private class Info
		{
			public string name;
			public bool buildable;
			public bool piece;
			public bool plant;
			public bool character;
			public bool item;
			public bool container;
			public bool tilting;
			public int maxStack = 1;
			public int maxQuality = 1;
			public ItemDrop.ItemData data;
			public bool allowedInDungeons = true;
			public Heightmap.Biome onlyInBiome;
			public bool cultivatedOnly;
		}

		private struct Planting
		{
			public long ticks;
			public ZDOID id;
			public bool flagged;
		}

		// What the server saw of a character's stamina and of the item in its right hand after each package of object data from its game, kept
		// as the value that holds until the next one (a sample is added only when the stamina or the item changed). Serials count the samples of
		// one player: an object that arrived knows the serial of the newest sample before its package, and what its package and the ones after
		// it brought have higher serials, so the order is exact whatever the clock says.
		private struct Stamina
		{
			public long serial;
			public float at;
			public float value;
			public int right;
		}

		// The plants of one player that belong together: each within MinInterval of the one before in planting time, or, once the group is a burst,
		// arriving within ContinueSeconds of the one before (what one press of a mod that plants a row or a grid makes, and the presses that follow it
		// closely). A group is a burst when RatePlants of its plants lie inside MinInterval.
		private class Chain
		{
			public long firstTicks;
			public long lastTicks;
			public int count;
			public long sample;
			public float lastAt;
			public bool bursty;
			public bool logged;
			// the planting times so far, sorted (the newest 64): the burst test
			public readonly List<long> times = new List<long>();
			public readonly List<ZDOID> ids = new List<ZDOID>();
			// the plants before this index are dealt with: paid for, or taken
			public int dealt;
		}

		private class Tally
		{
			public float since;
			public int count;
			public string who;
			public string label;
			public string outcome;
		}

		private static readonly Queue<Born> s_born = new Queue<Born>();
		private static readonly Dictionary<int, Info> s_info = new Dictionary<int, Info>();
		private static HashSet<int> s_buildable;
		private static readonly Dictionary<long, List<Planting>> s_plants = new Dictionary<long, List<Planting>>();
		private static readonly Dictionary<long, List<Stamina>> s_stamina = new Dictionary<long, List<Stamina>>();
		private static readonly Dictionary<long, long> s_serial = new Dictionary<long, long>();
		private static readonly Dictionary<long, List<Chain>> s_chains = new Dictionary<long, List<Chain>>();
		private static readonly int s_cultivator = "Cultivator".GetStableHashCode();
		// How long after the last plant of a group the stamina still counts as paid for it (the game takes the price in the frame of the press;
		// this is for the way it reaches the server), how soon after the last plant of a burst the next one still belongs to the group (it must be
		// longer than the first, so that what the next group pays is never counted for this one), how long samples are kept (the newest older one is
		// always kept), the most stamina a character can have in the server's eyes, and how many plants and groups are remembered.
		private const float PaidSeconds = 0.5f;
		private const float ContinueSeconds = 1f;
		private const float StaleSeconds = 5f;
		private const float StaminaMemorySeconds = 20f;
		// The most stamina a character has in the game is 75 and what three foods add (about 210); more is not a stamina. What can fall inside
		// one window is what the character had, plus what regeneration or a potion brought in that time.
		private const float StaminaCap = 400f;
		private const float RegenAllowance = 15f;
		private const float ExhaustedStamina = 0.05f;
		// The game does not start a press of the cultivator with 5 stamina or less (Player.HaveStamina of the tool's attack stamina).
		private const float PressStamina = 5f;
		private const int ChainIds = 512;
		private const int MaxChains = 4;
		private static int s_groups;
		private static int s_paidPlants;
		private static readonly Dictionary<long, Queue<float>> s_bursts = new Dictionary<long, Queue<float>>();
		private static readonly Dictionary<long, string> s_who = new Dictionary<long, string>();
		private static readonly Dictionary<long, float> s_kickAt = new Dictionary<long, float>();
		private static readonly Dictionary<long, float> s_kicked = new Dictionary<long, float>();
		private static readonly Dictionary<long, int> s_waiting = new Dictionary<long, int>();
		private static readonly Dictionary<long, List<float>> s_strikes = new Dictionary<long, List<float>>();
		// Objects waiting to be judged and who made them; the ones another game has written to meanwhile; the characters another game has written to.
		private static readonly Dictionary<ZDOID, long> s_pending = new Dictionary<ZDOID, long>();
		private static readonly Dictionary<long, KeyValuePair<float, bool>> s_adminAt = new Dictionary<long, KeyValuePair<float, bool>>();
		private static readonly HashSet<ZDOID> s_tampered = new HashSet<ZDOID>();
		private static readonly Dictionary<ZDOID, float> s_characterTampered = new Dictionary<ZDOID, float>();
		private static readonly Queue<KeyValuePair<long, ZDOID>> s_characterWrites = new Queue<KeyValuePair<long, ZDOID>>();
		private static readonly int s_playerPrefab = "Player".GetStableHashCode();
		private static float s_nextPrune;
		private static float s_writeWindow;
		private static int s_writeCount;
		private static int s_writeSuppressed;
		private static int s_blank;
		private struct Track
		{
			public Vector3 pos;
			public float at;
			public ZDOID id;
			public int fast;
		}

		private static readonly Dictionary<long, Track> s_tracks = new Dictionary<long, Track>();
		// Teleports the server itself sent (the console's tp), by player: where to and when.
		private static readonly Dictionary<long, List<KeyValuePair<Vector3, float>>> s_serverMoves = new Dictionary<long, List<KeyValuePair<Vector3, float>>>();
		private const float ServerMoveSeconds = 60f;
		private const float ServerMoveMetres = 50f;
		private static readonly Dictionary<string, Tally> s_tallies = new Dictionary<string, Tally>();
		private static readonly Dictionary<string, float> s_rate = new Dictionary<string, float>();
		private static readonly int[] s_hits = new int[Enum.GetValues(typeof(Rule)).Length];
		private static int s_judged;
		private static int s_reverted;
		private static int s_kicks;
		private static int s_dropped;
		private static int s_unattributed;
		private static float s_nextPlayers;
		private static float s_nextFlush;
		private static readonly FaultLog s_faults = new FaultLog("Anti-cheat");

		// ---- the feed ---------------------------------------------------------------------------------------------------

		// Every object that arrives in a package of object data from a player's game is put in a queue, with where the player was at that
		// moment; it is judged by Tick a moment later. Whose it is, is the connection it came in on: the id of the object is the sender's
		// claim, and a game that wants to put its work on someone else can write that someone's session into the id. While the package is
		// handled, s_sender is the connection; anything else (the server's own objects) has none.
		[HarmonyPatch(typeof(ZDOMan), "RPC_ZDOData")]
		public static class ZDOMan_RPC_ZDOData_Patch
		{
			static void Prefix(ZRpc rpc)
			{
				try
				{
					s_sender = Configuration.antiCheatEnabled.Value && ZNet.instance != null && ZNet.instance.IsServer() ? ZNet.instance.GetPeer(rpc) : null;
					s_fed |= s_sender != null;
				}
				catch (Exception e)
				{
					s_sender = null;
					Fault(e);
				}
			}

			static void Finalizer()
			{
				ZNetPeer sender = s_sender;
				s_sender = null;
				if (sender != null && PaidPlanting())
				{
					try
					{
						Sample(sender);
					}
					catch (Exception e)
					{
						Fault(e);
					}
				}
			}
		}

		[HarmonyPatch(typeof(ZDOMan), "CreateNewZDO", typeof(ZDOID), typeof(Vector3), typeof(int))]
		public static class ZDOMan_CreateNewZDO_Patch
		{
			static void Postfix(ZDOID uid)
			{
				if (s_sender == null)
				{
					return;
				}
				try
				{
					Arrived(uid);
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		// The server accepts a write to any object from any game that sends a newer revision of it, whoever owns it. What matters here: an
		// object that waits to be judged and is written by another game than the one that made it (it is then no longer that game's work), and
		// a character object written by a game that is not its own (nothing in the game does that).
		[HarmonyPatch(typeof(ZDO), "Deserialize", typeof(ZPackage))]
		public static class ZDO_Deserialize_Patch
		{
			static void Postfix(ZDO __instance, bool __runOriginal)
			{
				ZNetPeer sender = s_sender;
				if (sender == null)
				{
					return;
				}
				try
				{
					// A character object written by a game that is not the one that made it. (This comes first: a character is waiting to be judged
					// like any other new object for its first 1.2 s.)
					if (__instance.GetPrefab() == s_playerPrefab && __instance.m_uid.UserID != sender.m_uid)
					{
						// Data that another guard did not let in has changed nothing in the character.
						if (__runOriginal)
						{
							if (!s_characterTampered.ContainsKey(__instance.m_uid))
							{
								ZNetPeer written = ZNet.instance.GetPeer(__instance.m_uid.UserID);
								GuardLog.Write($"the character of {(written != null ? Peers.CleanName(written.m_playerName) : __instance.m_uid.UserID.ToString())} was written to by the game of {Peers.CleanName(sender.m_playerName)}: the rules on what that character does are not held against it until it is made anew");
							}
							s_characterTampered[__instance.m_uid] = Time.time;
						}
						if (s_characterWrites.Count < 200)
						{
							s_characterWrites.Enqueue(new KeyValuePair<long, ZDOID>(sender.m_uid, __instance.m_uid));
						}
					}
					if (s_pending.Count > 0 && s_pending.TryGetValue(__instance.m_uid, out long maker) && maker != sender.m_uid)
					{
						s_tampered.Add(__instance.m_uid);
					}
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		private static ZNetPeer s_sender;
		// True once the feed has run, which it can only if the patches were applied (they are, at start, only if [AntiCheat] Enabled was set): the rules
		// that read the character are not run without it, because they could not tell a character another game has written to.
		private static bool s_fed;
		// Set while an object is judged that another game has written to: what is wrong with it is taken away, but nobody is warned or kicked for it.
		private static bool s_noBlame;

		private static void Arrived(ZDOID uid)
		{
			ZNetPeer peer = s_sender;
			long user = peer.m_uid;
			if (AdminOf(peer))
			{
				// Admins are not held to any rule, so nothing of theirs is queued (a pasted base of thousands of pieces is theirs to paste).
				return;
			}
			s_waiting.TryGetValue(user, out int waiting);
			if (waiting >= MaxQueuedPerPlayer || s_born.Count >= MaxQueued)
			{
				s_dropped++;
				if (waiting >= MaxQueuedPerPlayer)
				{
					// This player's own objects fill their share: they are acted on. When only the whole queue is full, whoever sent one more is not blamed.
					if (Rate("queue" + user, 60f))
					{
						Hit(Rule.Flood, user, peer, null, "?", $"{waiting} of its objects are waiting to be looked at ({s_born.Count} in all; the limit is {MaxQueuedPerPlayer} for one player); the rest are not looked at", peer.m_refPos);
					}
				}
				else if (Rate("queue", 60f))
				{
					Write($"{s_born.Count} objects are waiting to be looked at; those that come now are not looked at");
				}
				return;
			}
			s_waiting[user] = waiting + 1;
			Born born = new Born { id = uid, user = user, at = Time.time, forged = uid.UserID != user };
			if (PaidPlanting())
			{
				s_serial.TryGetValue(user, out born.sample);
			}
			if (!s_who.ContainsKey(user))
			{
				s_who[user] = Who(peer);
			}
			if (!peer.m_characterID.IsNone())
			{
				born.character = peer.m_characterID.UserID == user ? 1 : 2;
				ZDO character = ZDOMan.instance.GetZDO(peer.m_characterID);
				if (character != null && born.character == 1)
				{
					born.from = character.GetPosition();
					born.hasFrom = true;
				}
			}
			s_pending[uid] = user;
			s_born.Enqueue(born);
		}
	}
}
