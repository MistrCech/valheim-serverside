using BepInEx.Configuration;

namespace PluginConfiguration
{
	public partial class Configuration
	{
		public static void Load(ConfigFile config)
		{
			modEnabled = config.Bind<bool>("General", "Enabled", true, "Enable or disable the mod");

			maxObjectsPerFrameEnabled = config.Bind<bool>("MaxObjectsPerFrame", "Enabled", true, "Enable or disable the feature");
			maxObjectsPerFrame = config.Bind<int>("MaxObjectsPerFrame", "MaxObjects", 100,
				new ConfigDescription("Maximum number of objects the server can create per frame. A vanilla dedicated server creates 100 (the game's loading-screen rate: a server has no player of its own); lower values make areas fill in more slowly.",
					new AcceptableValueRange<int>(1, 10000)));

			networkingEnabled = config.Bind<bool>("Networking", "Enabled", true,
				"Raise the limits on how fast the server sends world data to each player (server-side part of BetterNetworking). Needs a restart.");
			networkQueueSizeKB = config.Bind<int>("Networking", "QueueSizeKB", 48,
				new ConfigDescription("Data queued per player before the server stops sending world updates for that tick. Valheim: 10. At 20 ticks/s, 48 KB is ~960 KB/s, just under SteamSendRateMaxKB; more needs a higher send rate too. A fuller queue delays new updates behind it. Above 80 Steam starts failing.",
					new AcceptableValueRange<int>(10, 80)));
			networkSendRateMinKB = config.Bind<int>("Networking", "SteamSendRateMinKB", 256,
				new ConfigDescription("Minimum rate Steam attempts to send to each player, KB/s. Valheim: 150. Keep it below the server's upload speed divided by the number of players.",
					new AcceptableValueRange<int>(64, 4096)));
			networkSendRateMaxKB = config.Bind<int>("Networking", "SteamSendRateMaxKB", 1024,
				new ConfigDescription("Maximum rate Steam sends to each player, KB/s. Valheim: 150.",
					new AcceptableValueRange<int>(64, 4096)));
			networkStatsMinutes = config.Bind<int>("Networking", "StatsIntervalMinutes", 5,
				"Every this many minutes, log per player how often their send queue was full. 0 disables.");

			consoleCommandsEnabled = config.Bind<bool>("Server", "ConsoleCommands", true,
				"Read commands from standard input: save, stop, players, give <item> <amount> <player>, broadcast <text> (in it \\n is a line break and \\u010d the letter with that code, whatever the panel does to accents; \\\\ is a backslash), event <name> <player>, events, tp <player|all> <x> <z> | <x> <y> <z> | start | to <player>, pos [player|all], heal <player|all> [amount], spawn <prefab> [amount] [level] <player>, help; anything else goes to the game's own console (kick, ban, unban, banned, stopevent, devcommands, skiptime ...). In AMP set App.HasWriteableConsole=True to type them into its console, and App.ExitMethod=String with App.ExitString=stop to shut down cleanly. On Windows also set [Logging.Console] Enabled = false in BepInEx.cfg, or BepInEx's own console takes over standard input.");
			maxGiveAmount = config.Bind<int>("Server", "MaxGiveAmount", 1000,
				"Most items one give command may drop.");
			maxSpawnAmount = config.Bind<int>("Server", "MaxSpawnAmount", 20,
				"Most creatures or objects one spawn command may make.");
			consoleInputCodePage = config.Bind<int>("Server", "ConsoleInputCodePage", 852,
				new ConfigDescription("How to read a console line that is not valid UTF-8 (UTF-8 is always tried first). Panels on Windows write their OEM code page instead: AMP was seen writing 850 (Western), whose á é í ó ú ý and their capitals have the same bytes in 852 (Central European DOS), so 852 reads them right; the letters 850 lacks (č ď ě ň ř š ť ů ž) are already plain ones when the line arrives, and broadcast takes them as \\u010d (see ConsoleCommands). Also 1250 Central European (Windows), 1252 Western, 65001 UTF-8 only. The log says which bytes arrived the first time this is needed.",
					new AcceptableValueList<int>(1250, 852, 1252, 65001)));
			unityJobWorkers = config.Bind<int>("Server", "UnityJobWorkers", 8,
				"Upper limit on Unity job worker threads. Unity starts one per CPU core, and on many-core hosts the idle ones still use CPU. Only ever lowers the count. 0 leaves Unity's default.");
			cpuAffinity = config.Bind<string>("Server", "CpuAffinity", "",
				"Processors the server runs on. Empty: wherever the system puts it (as before). auto: one chiplet -- on AMD EPYC and Ryzen a die with its own L3 cache (and on the first EPYC generation its own memory) -- the one least busy over one second at startup, read from the system's own CPU topology, so the server's threads never move between dies. Or a list of processor numbers, e.g. 16-31 or 0-7,32-39. Processors above 63 are not used. Needs a restart.");
			messageLineLength = config.Bind<int>("Server", "MessageLineLength", 50,
				new ConfigDescription("Longest line, in characters, of a message the server puts in the middle of a player's screen (anti-cheat, wards, portals, the welcome, broadcasts); messages in the top left corner, in letters half as big, take twice as many. The game never wraps them, so a longer line ran off both sides of the screen: a line of 50 characters takes at most about 930 of the screen's 1920 units at the default GUI scale. Broken at spaces; 0 leaves every message on one line.",
					new AcceptableValueRange<int>(0, 1000)));
			messageSecondsPerLine = config.Bind<float>("Server", "MessageSecondsPerLine", 3f,
				new ConfigDescription("How long a message in the middle of a player's screen is held, for each line of it (see MessageLineLength; at most 30 seconds in all). The game fades such a message out over 4 seconds from the moment it arrives, so one of several lines was half gone before it was read. The server sends it again every second for this long, so it stays as bright as at first. Each repeat is one more entry in the player's message log (Compendium, Logs), which keeps the last 50. A kick that follows a message (anti-cheat, character guard) waits until the message has been held. 0: shown once, as the game does.",
					new AcceptableValueRange<float>(0f, 10f)));
			processPriority = config.Bind<string>("Server", "ProcessPriority", "Normal",
				new ConfigDescription("Priority of the server process against everything else on the host: Normal (as before), AboveNormal or High. When the host is busy, a higher priority lets the server's frames go first. Needs a restart.",
					new AcceptableValueList<string>("Normal", "AboveNormal", "High")));
			maxPlayers = config.Bind<int>("Server", "MaxPlayers", 10,
				new ConfigDescription("How many players may be in the game at once. The game: 10 -- the next one is told the server is full -- and Steam's server list says so. Only the server counts, so clients stay vanilla; more players means more for the server to simulate and send. Crossplay (PlayFab) lobbies keep the game's 10. Needs a restart.",
					new AcceptableValueRange<int>(1, 64)));
			publicWithoutPassword = config.Bind<bool>("Server", "PublicWithoutPassword", false,
				"Let a public server (-public 1) start with an empty password (-password \"\"): it is listed with no lock and anyone may join. The game will not start a public server without a password of at least 5 characters (a server that is not public may have none). A password that is given still has to meet the game's rules. Needs a restart.");

			sendIntervalMs = config.Bind<int>("Performance", "SendIntervalMs", 100,
				new ConfigDescription("How often each player is sent world updates, in real milliseconds. Valheim sends to one player per frame, so each player waits players+1 frames: at 15 FPS with 4 players ~330 ms. Every send builds that player's list of nearby objects, so shorter intervals cost server CPU. 0 keeps Valheim's behaviour.",
					new AcceptableValueRange<int>(0, 1000)));
			maxCatchUpMs = config.Bind<int>("Performance", "MaxCatchUpMs", 100,
				new ConfigDescription("Longest frame the server counts in full (Unity's maximum allowed timestep). After a slow frame Unity runs physics and every creature's fixed update again for each 20 ms it fell behind; Valheim allows 200 ms (10 steps), 100 caps it at 5, so one slow frame does not make the next one slow too. Game time runs slightly slower during such frames. Needs a restart. 0 keeps the game's setting.",
					new AcceptableValueRange<int>(0, 1000)));
			maxZonesPerTick = config.Bind<int>("Performance", "MaxZonesPerTick", 1,
				new ConfigDescription("Most new zones the server generates per zone tick (10 ticks a second), shared by all players in turn. A new zone is generated in full in one frame, so several players exploring at once used to cost one zone each in the same frame. 0 = one per player per tick, as before.",
					new AcceptableValueRange<int>(0, 100)));
			serverTargetFps = config.Bind<int>("Performance", "ServerTargetFps", 60,
				new ConfigDescription("Frame rate the server aims for. The game sets a dedicated server to 30, so even with time to spare a frame waits 33 ms; every reaction to a player (a hit, a felled tree) waits for a server frame. 60 halves that wait whenever the server has the headroom, and costs nothing when it has not. Needs a restart. 0 keeps the game's 30.",
					new AcceptableValueRange<int>(0, 240)));
			performanceStatsMinutes = config.Bind<int>("Performance", "StatsIntervalMinutes", 5,
				"Every this many minutes, log frame times, physics steps per frame, the cost of sending world updates and of generating zones. 0 disables.");

			fixSaveClientChanges = config.Bind<bool>("Fixes", "SaveClientChanges", true,
				"Mark a world chunk as changed when a player's own change to an object arrives, so the next save writes it. Valheim 1.0 only rewrites changed chunks and does not count changes received from players, so what a player just built or moved could be missing after a restart.");
			fixDungeonLoadGuard = config.Bind<bool>("Fixes", "DungeonLoadGuard", true,
				"Keep a dungeon whose room bundle fails to load from wedging its zone for good. When Unity refuses a bundle, the game still reports the load as done and then throws, the dungeon never hears back and its zone stays flagged as loading. A vanilla dedicated server never loads dungeons, this mod does. The guard takes over a bundle Unity says is already loaded, reports a load that really failed as failed, and lets such a dungeon go so its zone keeps working and it is tried again next time.");
			compatVcpSpawnQueue = config.Bind<bool>("Compat", "ValheimCommunityPatchSpawnQueue", false,
				"Only matters with ValheimCommunityPatch installed. Its spawn queue replaces ZNetScene.CreateObjectsSorted and orders new objects by the server's reference position, which on a dedicated server is the world origin, so this mod's ordering by the nearest player never runs. Off: that patch of ValheimCommunityPatch is removed when the world starts. On: it is kept.");
			compatVcpUnload = config.Bind<bool>("Compat", "ValheimCommunityPatchUnload", false,
				"Only matters with ValheimCommunityPatch installed. Its zone-diff unload replaces ZNetScene.RemoveObjects and, whenever the object lists look untouched, drops everything outside the simulation distance of the server's reference position -- the world origin on a dedicated server. With players whose areas do not overlap, objects around them are then destroyed and created again on every pass (dungeons reloading dozens of times a second, doors, beds and items that cannot be used). Off: that patch of ValheimCommunityPatch is removed when the world starts. On: it is kept, and this mod marks its object lists as edited on every pass so that patch takes the game's own unload check.");
			characterGuardEnabled = config.Bind<bool>("CharacterGuard", "Enabled", false,
				"Check the characters players join with. A vanilla client keeps its character to itself, so the server cannot see or replace what a character carries; it sees what it wears and, from the raids it is ready for, how far it has come. A character this world has not seen must be fresh (NewCharacters), and a known one that comes back wearing something new or with other progress than it left with was played elsewhere (ChangedAway). Characters that built something or own a bed or tombstone here count as known. The list is kept next to the world save (<world>.characters.txt); `allow <name>` in the console lets a character in.");
			characterGuardNewCharacters = config.Bind("CharacterGuard", "NewCharacters", Valheim_Serverside.Features.CharacterGuard.NewCharacterPolicy.RequireFresh,
				"RequireFresh: a character this world has not seen must still be ready for Eikthyr's raid (knows nothing past the first boss) and wear nothing beyond a level 1 workbench. Allow: every new character is let in and remembered.");
			characterGuardNewCharacterAction = config.Bind("CharacterGuard", "NewCharacterAction", Valheim_Serverside.Features.CharacterGuard.Action.Kick,
				"What happens to a new character that is not fresh: Kick (after a message on their screen), Log, or Ignore.");
			characterGuardMissingProgress = config.Bind("CharacterGuard", "MissingProgress", Valheim_Serverside.Features.CharacterGuard.Action.Log,
				"A game that does not send the list of raids its character is ready for (every game sends it within seconds of the character appearing) cannot have its progress compared; only what the character wears is checked. Ignore, Log (a line in the guard log and a warning) or Kick (with NewCharacterMessage).");
			characterGuardChangedAway = config.Bind("CharacterGuard", "ChangedAway", Valheim_Serverside.Features.CharacterGuard.Action.Log,
				"What happens to a known character that comes back wearing something new, or with other progress than it had when it left: Log, Kick, or Ignore.");
			characterGuardExemptAdmins = config.Bind<bool>("CharacterGuard", "ExemptAdmins", true,
				"Admins (adminlist.txt) are never checked.");
			characterGuardFreshEvent = config.Bind<string>("CharacterGuard", "FreshEvent", "army_eikthyr",
				"The raid a fresh character is still ready for. The game stops a character being ready for army_eikthyr once it knows the antler, bronze or iron pickaxe, hard antler or Eikthyr's trophy.");
			characterGuardNewMessage = config.Bind<string>("CharacterGuard", "NewCharacterMessage",
				"This character brings progress from another world. Please join with a new character, or ask an admin.",
				"Shown in the middle of the screen before a new character that is not fresh is kicked.");
			characterGuardChangedMessage = config.Bind<string>("CharacterGuard", "ChangedAwayMessage",
				"This character was played on another world since it left here. Please ask an admin.",
				"Shown in the middle of the screen before a changed character is kicked (ChangedAway = Kick).");
			characterGuardForbiddenNames = config.Bind<string>("CharacterGuard", "ForbiddenNames", "",
				"Words separated by commas. A character whose name contains one of them is not let in (ForbiddenNameAction), for example the name of this server. The name and each word are compared after the same clean-up: accents, capitals, spaces, punctuation and repeated letters are ignored and look-alikes count as one letter (0 and o, 1 l | ! and i, 3 and e, 4 @ and a, 5 $ and s, 7 and t, c and k and q, v and u, z and s, and Cyrillic letters that look like Latin ones), so Blue-Forge-UlV, BLU3F0RG3 and BLUUEFORGE.gg all contain blueforge. A word of fewer than 3 characters after the clean-up is ignored. Only the name is checked. Empty: no name check. Works only with [CharacterGuard] Enabled.");
			characterGuardForbiddenNameAction = config.Bind("CharacterGuard", "ForbiddenNameAction", Valheim_Serverside.Features.CharacterGuard.Action.Kick,
				"What happens to a character whose name contains a forbidden word: Kick (after ForbiddenNameMessage on their screen), Log (a line in the guard log and a warning) or Ignore.");
			characterGuardForbiddenNamesExempt = config.Bind<string>("CharacterGuard", "ForbiddenNamesExempt", "",
				"Characters let in whatever their name, separated by commas: each entry is a character id (the number in the first column of <world>.characters.txt) or an account id (as the guard log writes it, e.g. steam_7656...). Admins are exempt too while ExemptAdmins is on.");
			characterGuardForbiddenNameMessage = config.Bind<string>("CharacterGuard", "ForbiddenNameMessage",
				"This name is not allowed on this server. Please join with a character that has another name.",
				"Shown in the middle of the screen before a character with a forbidden name is kicked.");

			itemLedgerMode = config.Bind("ItemLedger", "Mode", Valheim_Serverside.Features.ItemLedger.Mode.Off,
				"Off, LogOnly or On. Keep an account per character of the items that lock progress (Items): what it got on this server -- picked up, taken out of containers -- and what it put back into the world -- dropped, put into containers, on stands, into smelters, kilns, cooking stations and fermenters, offered at boss altars, built with, died carrying -- and what it wears. More than it ever got here, and could have crafted from it, came from another world: that is written to <world>.guard.log next to the world save. With On it is also taken away (a dropped stack is cut down, a container or stand loses it once nobody uses it, a smelter drops it from its queue, a boss altar refuses to summon) and the player is told; what was built with or is worn is only logged. Only characters whose account is exact are acted on: a new, fresh character from the start, any other after its first death here, when the tombstone shows its whole bag.");
			itemLedgerItems = config.Bind<string>("ItemLedger", "Items", "auto",
				"Items to keep accounts of: auto, or item prefab names, comma separated. auto takes the items that lock progress, from the game's own data: what the game does not let through a portal (ores, metals, dragon eggs), what bosses drop and what summons them, every material that all recipes and pieces using it need more than a level 1 workbench for, and every item that all its recipes need more for. The list, by reason, is written to the guard log at startup. Items traders sell are always left out.");
			itemLedgerExtra = config.Bind<string>("ItemLedger", "ExtraItems", "",
				"More item prefab names to keep accounts of, comma separated.");
			itemLedgerExclude = config.Bind<string>("ItemLedger", "ExcludeItems", "",
				"Item prefab names never to keep accounts of, comma separated.");
			itemLedgerLogAll = config.Bind<bool>("ItemLedger", "LogAllMovements", false,
				"Also write every movement of a tracked item to the guard log, and every craft the ledger counts, not only what cannot be accounted for.");
			itemLedgerExemptAdmins = config.Bind<bool>("ItemLedger", "ExemptAdmins", true,
				"Admins (adminlist.txt) get no account and are never checked.");
			itemLedgerGraceHours = config.Bind<float>("ItemLedger", "GraceHours", 168f,
				new ConfigDescription("For this many real hours after the ledger first runs on a world, no character counts as new: the players who are already around come back with what they had, and their accounts start as unknown.",
					new AcceptableValueRange<float>(0f, 8760f)));
			itemLedgerMessage = config.Bind<string>("ItemLedger", "Message", "{0} x {1} did not come from this world and was taken away.",
				"Shown in the middle of the player's screen when items are taken away (Mode = On). {0} is the amount, {1} the item.");
			itemLedgerKickMinutes = config.Bind<float>("ItemLedger", "KickMinutes", 0f,
				new ConfigDescription("A character with an exact account that, within this many minutes after its account was opened here, wears or drops a tracked "
					+ "item it never got here is kicked, as the anti-cheat kicks ([AntiCheat] Enabled is needed; its Message is shown). A new, fresh character "
					+ "starts at zero, so in its first minutes such an item can only have come from another world. Works with Mode LogOnly and On. "
					+ "Nothing else the ledger finds (what goes into a station or a container, what is built with) and nothing later is kicked for: "
					+ "over a long game the ledger can miss a source an honest player used. 0: nobody is kicked.",
					new AcceptableValueRange<float>(0f, 10080f)));
			itemLedgerAltarMessage = config.Bind<string>("ItemLedger", "AltarMessage", "{0} x {1} did not come from this world; the altar refuses them.",
				"Shown when a boss altar refuses items from another world (Mode = On). {0} is the amount, {1} the item.");

			nightSpawnGuardEnabled = config.Bind<bool>("NightSpawnGuard", "Enabled", false,
				"Hold back the ambient spawns that come with boss progress (Greydwarfs at night after Eikthyr, Draugr and Greydwarf Elites and Shamans after the Elder, Skeletons after Bonemass, Goblins after Yagluth, Seekers and Ticks after the Queen, Charred after Fader) around a group of players until every player in that spawn zone has got that far themselves, as their own client's raid list shows it. Until then the zone behaves as if the boss were still alive. In a group the least progressed player decides. Raids are not affected (-setkey playerevents decides those per player).");

			welcomeEnabled = config.Bind<bool>("CharacterGuard", "Welcome", false,
				"Greet a character the first time it joins this world: WelcomeTitle in the middle of the screen, then each of WelcomeLines in the top left corner. A vanilla client shows it; nothing to install.");
			welcomeTitle = config.Bind<string>("CharacterGuard", "WelcomeTitle", "Welcome",
				"Shown in the middle of the screen a few seconds after a new character is let in. Empty = none.");
			welcomeLines = config.Bind<string>("CharacterGuard", "WelcomeLines", "",
				"Shown one after another in the top left corner after WelcomeTitle, for example the rules of the server. Separated by |. Empty = none.");
			locationIconsEnabled = config.Bind<bool>("LocationIcons", "Enabled", false,
				"Show a location's map icon (the traders Haldor, Hildir and the Bog Witch, Hildir's dungeons, the Deep North boss room, the ancient upgrade station) only to players who have been near it themselves. Vanilla sends every player the icon as soon as anyone's presence has generated the location's zone, and the map shows it whether the player has explored there or not. Found icons are remembered per character in <world>.icons.txt. The start temple's icon stays for everyone.");
			locationIconsDiscoverRadius = config.Bind<float>("LocationIcons", "DiscoverRadius", 0f,
				"How near (metres, horizontally) a player must have been to a location for its icon to appear on their map. 0: as near as the game itself shows it -- the location's zone is one the game generates around that player (within the simulation distance of their zone: 4 zones in a square by default, about 256-320 m straight ahead), the moment vanilla shows the icon the first time.");

			portalLockEnabled = config.Bind<bool>("PortalLock", "Enabled", false,
				"Let a portal be used only by those it belongs to. The server pairs portals by name alone, so anyone who builds a portal with the name of an unpaired one walks into that base; and nothing stops a player from stepping into any paired portal. Here a pair of portals is one thing: it may be used by the builder of either end, and by the owner and the players written on a ward that covers either end (one ward at one end decides for the pair; wards at both ends: a player has to be on both lists). A name that starts with PublicPrefix is open to everyone. Two portals are paired only if they have a person in common. A player who may not use a pair sees the portal unconnected. The ward's own list is used: its owner presses E on it as before. Existing pairs keep working for the builders of both ends. See the README.");
			portalLockExemptAdmins = config.Bind<bool>("PortalLock", "ExemptAdmins", true,
				"Admins (adminlist.txt) may use and rename every portal.");
			portalLockPublicPrefix = config.Bind<string>("PortalLock", "PublicPrefix", "*",
				"A portal whose name starts with this is open to everyone, as in the game: at a spawn crossroads, say. Inside someone else's ward it counts only if the ward's owner built it. Its name can still only be changed by those who manage it. Empty: no public portals.");
			portalLockExtraReach = config.Bind<float>("PortalLock", "ExtraReach", 0f,
				"Metres added to a ward's own radius (32 m for the game's ward, the circle seen around it) for deciding whether it covers a portal.");
			portalLockMessage = config.Bind<string>("PortalLock", "Message", "This portal is private. Ask its owner to add you to the ward next to it.",
				"Shown in the middle of the screen of a player who stands at a portal they may not use, or tries to rename one, at most once a quarter of an hour per portal. Empty: no message.");
			portalLockPairingMessage = config.Bind<string>("PortalLock", "PairingMessage", "No portal of this name can be linked to yours: its builder has to be on a ward next to your portal, or you on one next to theirs.",
				"Shown to the builder standing at an unconnected portal that has a partner of the same name it may not be paired with, at most once a quarter of an hour per portal. Empty: no message.");

			portalLockKeepClear = config.Bind<string>("PortalLock", "KeepClear", "StartTemple,Eikthyrnir,GDKing,Bonemass,Dragonqueen,GoblinKing,Mistlands_DvergrBossEntrance1,FaderLocation,DN_Bossroom,Vendor_BlackForest,Hildir_camp,BogWitch_Camp",
				"Locations (prefab names, comma separated) near which a player may not have a public portal: the spawn (the start temple), the boss altars, the traders. Every place the world has for each counts, the traders' other possible places included. Empty: none.");
			portalLockKeepClearRadius = config.Bind<float>("PortalLock", "KeepClearRadius", 100f,
				"How far, in metres sideways, from the place of any location in KeepClear a public portal may not stand. A player-built portal there does not count as public (its builder and the ward's list use it) and cannot be given a public name; a portal nobody built (admin-spawned) is not held to it. 0: the rule is off.");
			portalLockKeepClearMessage = config.Bind<string>("PortalLock", "KeepClearMessage", "A public portal cannot stand within {0} m of the spawn, a boss altar or a trader. Name it without the public prefix, or move it.",
				"Shown in the middle of the screen of a player whose portal is refused a public name there. {0} is the radius. Empty: no message.");
			portalLockProtect = config.Bind<bool>("PortalLock", "Protect", false,
				"Who may hit a portal or take it down with the hammer. In the game a ward only keeps the hammer off what stands in it, and nothing guards a portal out in the open, so the far end of a base's pair can be smashed by anyone and cut the base off. Here, where a ward holds a portal (it covers it and has its builder on its list, as for who may use it; switched on or off), only the ward's owner and the players on its list may; where no ward holds a portal but one holds the other end of its pair, that ward's list decides for it too; where no ward holds either end, anyone, as in the game. Admins always (ExemptAdmins). The server drops the hits (any weapon, a catapult, a battering ram, fire) and removals of everyone else; hits by creatures (a raid, a monster) and repairs are left alone. Every refusal is written to <world>.guard.log. Needs Enabled.");
			portalLockProtectMessage = config.Bind<string>("PortalLock", "ProtectMessage", "This portal belongs to a warded base: only the ward's owner and the players on its list can damage or remove it.",
				"Shown in the middle of the screen of a player whose hit or removal of a protected portal is refused, at most once a quarter of an hour per portal. Empty: no message.");

			wardGuardEnabled = config.Bind<bool>("WardGuard", "Enabled", false,
				"Make the server enforce the ward (guard stone). In the game every check of a ward is made in the acting player's own game, nothing stops a weapon from damaging a warded build (the ward only flashes), and smelters, cooking stations, fireplaces, crops, beds and stands have no ward check at all. Here the server judges the RPCs players' games send it, by the player the connection belongs to and the game's own rule: where an enabled ward covers the place, the owner of the ward and the players on its list may act, nobody else. Admins, creatures of a raid and anything the game does by itself are not touched. Every refusal is written to <world>.guard.log. Needs a restart to switch on (the patches are applied at startup); switching it off takes effect at once. See the README.");
			wardGuardStructures = config.Bind("WardGuard", "Structures", Valheim_Serverside.Features.WardGuard.Mode.On,
				"Hitting, taking down with the hammer and repairing a player's build piece (anything with a creator, and the ward itself) inside an enabled ward by a player who is not on its list: On drops it (the ward flashes and the player is told), LogOnly only writes it to the guard log, Off does nothing. A hit with no attacker (fire, a falling object) or by a creature that the sender's game owns is not a player's and is not touched.");
			wardGuardInteractions = config.Bind("WardGuard", "Interactions", Valheim_Serverside.Features.WardGuard.Mode.On,
				"The same for what a ward is meant to keep out: opening chests, doors, using item and armour stands, fermenters, beehives, sap collectors, incinerators, writing on the map table -- and what the game does not guard at all: taking the product out of a smelter, kiln or cooking station, switching a fireplace off, claiming a bed, picking planted crops. Putting something in (ore, fuel, food, ammo) is not guarded -- the player's game has already used the item up when it asks -- and neither are traps (the same request is sent when something steps on one). A chest that is refused answers the player no, as it does when it is in use.");
			wardGuardSpoofing = config.Bind("WardGuard", "Spoofing", Valheim_Serverside.Features.WardGuard.Mode.On,
				"An RPC whose sender id is not the connection it arrived on is dropped (the game's own client always sends its own id), and so are a ward's ToggleEnabled and TogglePermitted for a player id other than the sender's own: with them a modified game switches off someone's ward or puts itself on its list. LogOnly writes them to the guard log and lets them through. Admins are not exempt from this.");
			wardGuardDestroyRequests = config.Bind("WardGuard", "DestroyRequests", Valheim_Serverside.Features.WardGuard.Mode.LogOnly,
				"The game asks the server to destroy only what it owns itself, so a request for an object that another game or the server owns is what a modified game sends to take a build away. LogOnly counts them and writes a summary to the log (left in); On takes them out of the request. Leave it in LogOnly until the log shows what the honest clients send: the game claims an object and destroys it in the same frame (the hammer on a piece that is not a WearNTear, picking up, harvesting), and the claim can reach the server after the request. Admins are not exempt from this.");
			wardGuardExemptAdmins = config.Bind<bool>("WardGuard", "ExemptAdmins", true,
				"Admins (adminlist.txt) are not held to any ward.");
			wardGuardFlash = config.Bind<bool>("WardGuard", "Flash", true,
				"The ward flashes (the game's own shield effect, every player near sees it) when it refuses something, at most every 3 seconds.");
			wardGuardMessage = config.Bind<string>("WardGuard", "Message", "This place is under a ward. Ask its owner to put you on the ward's list.",
				"Shown in the middle of the screen of a player the ward refused, at most every 15 seconds. Empty: no message.");
			wardGuardOutsideWards = config.Bind("WardGuard", "OutsideWards", Valheim_Serverside.Features.WardGuard.Mode.Off,
				"A player's build is its builder's where no ward of the builder's own people covers it: where no enabled ward is, and also in a ward put up by others whose list does not have the builder on it (so a ward set up beside a build gives its owner nothing over it). There only the builder, the players on the list of one of the builder's wards (switched on or not) and admins (ExemptAdmins) may hit it, take it down with the hammer, or use it: open a chest or a door, take from an item or armour stand, a smelter, a kiln, a cooking station, a fermenter, a beehive or a sap collector, put out a fire, claim a bed, read or write a map table, and pick the crops the builder planted (crops that grew after this version came in). Builds are anything with a creator, and a ward that is switched off. On drops such a request (the player is told), LogOnly only writes it to the guard log, Off leaves it to the game, where anyone may. Repairing, putting things in and objects nobody built stay open. Where the builder's own ward covers the build, Structures and Interactions decide by that ward's list. Note that the owner of a ward cannot take down what someone not on its list built inside it either: only that builder (see OwnPieces) or an admin can. For a server where nobody should break or use what others built, ward or not.");
			wardGuardOutsideWardsMessage = config.Bind<string>("WardGuard", "OutsideWardsMessage", "Someone else built this. Only its builder and the players on their ward's list may use or break it.",
				"Shown to a player whose request was refused under OutsideWards, at most every 15 seconds. Empty: no message.");
			wardGuardTerrainMessage = config.Bind<string>("WardGuard", "TerrainMessage", "The ground here was not in step with the server. If your change is missing, do it once more.",
				"Shown to a player whose game was refused the ground itself under Terrain, where no ward has anything to do with it (the server keeps the terrain data and every change to it goes through the server), at most every 15 seconds. Empty: no message.");
			wardGuardOwnPieces = config.Bind<bool>("WardGuard", "OwnPieces", false,
				"The player who built a piece may always hit, take down and use it, also inside a ward whose list does not have them on it. The game itself refuses them there (a modified game does not), so this mostly matters to a request a vanilla game sends anyway, such as a chest or a door. Off: the ward's list decides for everyone, as in the game.");
			wardGuardTombstones = config.Bind("WardGuard", "Tombstones", Valheim_Serverside.Features.WardGuard.Mode.Off,
				"A tombstone may be opened and taken from only by the player who died, the players on the list of one of that player's wards (switched on or not) and admins (ExemptAdmins), anywhere, ward or not. On drops anyone else's request (the tombstone answers no and the player is told), LogOnly only writes it to the guard log, Off leaves it to the game, where anyone may open another player's tombstone.");
			wardGuardTombstonesMessage = config.Bind<string>("WardGuard", "TombstonesMessage", "This is someone else's tombstone. Only they and the players on their ward's list may open it.",
				"Shown to a player whose request was refused under Tombstones, at most every 15 seconds. Empty: no message.");
			wardGuardMaxActiveWards = config.Bind("WardGuard", "MaxActiveWards", 2,
				new ConfigDescription("How many wards one player may have switched on at once (a ward is switched on by its creator pressing E on it; building one costs a surtling core, so it takes a few). A player who has that many and tries to switch on another is refused and told; switching one off first, or taking it down, makes room. Two ways: the request is dropped when it passes the server, and, because the game of the player who has just placed a ward handles the key press itself, the server also looks at the wards that are on every few seconds and switches off the newest one of a player who has too many. Wards that are on when the server starts, or when this setting is changed, stay on. A player is held to it while they are in the game (that is when a ward is switched on, and they can be told), and every ward above the limit goes off, the newest first. Admins are not held to it (ExemptAdmins). 0: no limit; there is no LogOnly for this. Without a limit the world fills with wards, and every ward is a base the decay (see [Decay]) keeps alive.",
					new AcceptableValueRange<int>(0, 50)));
			wardGuardMaxActiveWardsMessage = config.Bind<string>("WardGuard", "MaxActiveWardsMessage", "You can keep only {0} wards switched on. Switch one of yours off first (E on it), or take it down. A ward that is off no longer holds its base against decay.",
				"Shown in the middle of the screen of a player refused a further ward, at most every 3 seconds. {0} is the limit. Empty: no message.");

			wardGuardDestroyLog = config.Bind<bool>("WardGuard", "DestroyLog", false,
				"Write to the guard log (<world>.guard.log, lines starting \"ward guard: destroyed:\") every time a player's build is destroyed by someone other than its builder: whose piece it was, which, where, and what destroyed it -- a player's hit (name and id), a creature (and the player it was chasing), a hit with no attacker (its type, and the player whose game sent it), a take-down with the hammer (the player), or the server itself (a piece collapsing). Also writes the requests of a player's game to destroy (RPC DestroyZDO) a piece somebody else built. At most one line a minute per destroyer and builder, with how many there were and up to 8 piece names. Only writes; nothing is stopped. Nothing to do with [Decay], whose removals are not logged here.");
			wardGuardClaims = config.Bind("WardGuard", "Claims", Valheim_Serverside.Features.WardGuard.Mode.Off,
				"A game takes over an object by telling the server it owns it now (a sign it writes on, a turret it puts a trophy on, a piece it takes down with the hammer when the piece is not a WearNTear), and the server believes it. When the sender's game takes over a player's build (anything with a creator) that another game or the server owns, and the sender may not act on that build by the rules above (Structures: inside a ward whose list does not have them; OutsideWards: a build outside wards that is not theirs and not their friends'; Vehicles: someone else's ship or cart), On keeps the owner as it is, drops the data that came with the claim and sends every game the server's copy again (so a changed sign text, a trophy or an owner is undone), LogOnly only writes it to the guard log. On also takes such a build out of the sender's request to destroy it, whatever DestroyRequests says. Objects nobody owns (a fireplace, a cooking station) and objects a game hands on by itself (a ship, a cart, a chest) are not claims. Needs at least one of Structures, OutsideWards and Vehicles to be on to do anything. Admins are exempt (ExemptAdmins).");
			wardGuardWrites = config.Bind("WardGuard", "Writes", Valheim_Serverside.Features.WardGuard.Mode.LogOnly,
				"The server reads the data a game sends for any object, whoever owns it. The game itself writes only to what it owns and takes over first what it does not (Claims looks at that), so data for an object that the sender neither owned before nor owns after is a game writing where it knows it is not the owner: a chest's contents, a ward's list, a creature, a piece's health or place. On does not read such data, puts the owner and the place back and sends every game the server's copy again; LogOnly writes it to the guard log (at most one line a minute per player and kind of object) and reads it; Off does not look. Concerns every object, built or not, inside a ward or not. Admins are exempt (ExemptAdmins).");
			wardGuardIndirectHits = config.Bind("WardGuard", "IndirectHits", Valheim_Serverside.Features.WardGuard.Mode.Off,
				"Structures and OutsideWards let through a hit that is not a player's own: one with no attacker (fire, a falling object, a catapult, a cart, a boat, a felled tree) or one whose attacker is a creature that the sender's own game owns. In this mod the server runs the creatures, so a hit like that sent by a player's game is that player's doing: a catapult, a ridden animal, a fire they lit, a tree they felled, or a modified game that names no attacker. On treats such a hit as the player's own and refuses it where Structures or OutsideWards would refuse a player's hit; LogOnly writes the refusal it would make to the guard log (with the hit's type) and lets it through; Off lets it through as before. Monsters the server owns never pass this check and are not touched. Fire that burns a wall by itself is made by the server and is not touched either.");
			wardGuardTamedAnimals = config.Bind("WardGuard", "TamedAnimals", Valheim_Serverside.Features.WardGuard.Mode.Off,
				"A tamed animal standing inside an enabled ward is held to the ward's list: a player not on it cannot hit it, give it orders (Command), name it, put a saddle on it or take it off, ride it (RequestControl, and the riding controls) -- On drops the request (a request to ride is answered no), LogOnly writes it to the guard log. Hits follow IndirectHits like any other hit. Outside wards nothing changes: the game records no tamer. Admins are exempt (ExemptAdmins).");
			wardGuardVehicles = config.Bind("WardGuard", "Vehicles", Valheim_Serverside.Features.WardGuard.Mode.Off,
				"A ship or a cart that somebody built may be used only by its builder, the players on the list of one of the builder's wards (switched on or not) and admins (ExemptAdmins), anywhere: taking the helm (RequestControl, answered no), the sail and rudder controls, taking the cart (RPC_RequestOwn, answered denied), and opening the storage of a ship or cart whose container is part of the vehicle's own object. The server also does not hand such a vehicle to the game of a player who may not use it (the mod gives a ship to the game of whoever is at its helm). On drops the request, LogOnly writes it to the guard log. Hitting or taking down a vehicle is covered as for any piece. Vehicles nobody built stay open.");
			wardGuardTerrain = config.Bind("WardGuard", "Terrain", Valheim_Serverside.Features.WardGuard.Mode.Off,
				"A hoe, a pickaxe or a cultivator changes the ground by an RPC to the terrain's owner, and nothing in the game looks at a ward. With On the server drops such an operation of a player when (a) Structures is on and an enabled ward whose list does not have the player lies within its radius plus the operation's radius of the place, or (b) OutsideWards is on and a build of someone whose side the player is not on lies within the operation's radius plus TerrainMargin of the place (horizontally, and only where the builder owns the build by the OutsideWards rule). The operation is dropped whole; there is no reply, the player's ground looks dug until they walk away and back. LogOnly writes it to the guard log and lets it through. Admins are exempt (ExemptAdmins).");
			wardGuardTerrainMargin = config.Bind("WardGuard", "TerrainMargin", 2f,
				new ConfigDescription("How far beyond the operation's own radius a build counts as touched by it (metres), for Terrain rule (b): digging beside a wall undermines it. The wards of rule (a) need no margin: a ward's radius is the margin.",
					new AcceptableValueRange<float>(0f, 20f)));

			decayMode = config.Bind("Decay", "Mode", Valheim_Serverside.Features.Decay.Mode.Off,
				"Take down what players built once the players it belongs to have stayed away long enough, so abandoned bases do not fill the world for ever. Off: nothing is tracked, and the decay clock stands still. DryRun: tracks the players and writes to the log (and <world>.guard.log) what would be taken down and when, changes nothing in the world -- run it for two weeks first (the first ward base can only begin after WardGraceDays) and read the log; it lists portals, ships and chests in every base. On: does it; `decay clear` on the server console is the way back. Pieces are everything a player built: walls and floors, chests with what is in them, beds, portals, ships and carts, crops, signs. A piece is protected as long as any claim on it is within its grace: a ward that is switched on (the owner and the players on its list hold it), a workbench within WorkbenchRadius (its builder holds it), or its builder alone; when the last has lapsed the piece goes with the base of that claim, over that claim's fade (see the days below). Nothing starts or is taken down while one of the players who hold the base is in the game. The decay clock counts only the time the server runs under decay. A player the server has not met counts as active from the first time it sees their builds, so switching decay on for the first time takes down nothing at once; after a dry run, the bases that have lapsed in the meantime (the log lists them) begin as soon as On is set. Players are told when they join. See the README.");
			decayWardGraceDays = config.Bind("Decay", "WardGraceDays", 14f,
				new ConfigDescription("A base covered by a ward that is switched on starts to decay this many days after the last of the ward's owner and the players on its list was active. The ward goes first. Then WardFadeDays go by before the last piece is gone.",
					new AcceptableValueRange<float>(0f, 365f)));
			decayWardFadeDays = config.Bind("Decay", "WardFadeDays", 10f,
				new ConfigDescription("Over how many days the pieces of a ward base go once it has started to decay: the top pieces first (roofs, walls, floors), then chests, beds and benches, the workbench last. Total life of an abandoned ward base: WardGraceDays + WardFadeDays. 0: every piece is marked to go at once and the passes that follow take them down, MaxRemovals at a time.",
					new AcceptableValueRange<float>(0f, 365f)));
			decayWorkbenchGraceDays = config.Bind("Decay", "WorkbenchGraceDays", 7f,
				new ConfigDescription("The same for what has no ward over it but stands within WorkbenchRadius of a workbench: it starts to decay this many days after the workbench's builder was last active.",
					new AcceptableValueRange<float>(0f, 365f)));
			decayWorkbenchFadeDays = config.Bind("Decay", "WorkbenchFadeDays", 10f,
				new ConfigDescription("Over how many days a workbench base then goes.",
					new AcceptableValueRange<float>(0f, 365f)));
			decayWorkbenchRadius = config.Bind("Decay", "WorkbenchRadius", 20f,
				new ConfigDescription("How far, in metres sideways, a workbench protects the pieces around it (the game lets you build within 20 m of a workbench).",
					new AcceptableValueRange<float>(1f, 100f)));
			decayNoneGraceDays = config.Bind("Decay", "NoneGraceDays", 3f,
				new ConfigDescription("The same for a piece with neither ward nor workbench: it starts to decay this many days after its builder was last active. The pieces of one builder that have no better protection are one camp.",
					new AcceptableValueRange<float>(0f, 365f)));
			decayNoneFadeDays = config.Bind("Decay", "NoneFadeDays", 4f,
				new ConfigDescription("Over how many days a camp then goes.",
					new AcceptableValueRange<float>(0f, 365f)));
			decayActiveMinutes = config.Bind("Decay", "ActiveMinutes", 10f,
				new ConfigDescription("A player counts as active when they have been in the game this many minutes in one go, so that a quick login to see whether the base is still there does not keep it alive for ever. While they are in the game their base is not started or taken down, whatever their time so far. A player who holds a decaying base and is active again stops the decay of what is left: what is gone is gone, and a ward has to be built again.",
					new AcceptableValueRange<float>(0f, 600f)));
			decayScanMinutes = config.Bind("Decay", "ScanMinutes", 10f,
				new ConfigDescription("How often the world is looked through (one pass over all objects, some tens of milliseconds) to start decay, take down what is due and update what players are told.",
					new AcceptableValueRange<float>(1f, 120f)));
			decayMaxRemovals = config.Bind("Decay", "MaxRemovals", 200,
				new ConfigDescription("At most this many pieces are taken down in one pass; the rest wait for the next. Spreads the load of a big base over several passes.",
					new AcceptableValueRange<int>(1, 5000)));
			decayExemptAdmins = config.Bind<bool>("Decay", "ExemptAdmins", false,
				"The characters of admins (adminlist.txt) count as always active, as do those put on the list with the console command `decay exempt <player>`, so what they built -- a spawn hub, say -- never decays: their pieces, and their ward and workbench over their own pieces. Over the pieces of others their ward or workbench holds only as long as its keepers really play. The server learns that a character is an admin when it is online, or from the character guard's record of its account; `decay exempt <id>` is the sure way. False (the default): nobody is exempt, admins decay like everyone else; the console command `decay exempt` still works for single characters.");
			decayLoginMessage = config.Bind<bool>("Decay", "LoginMessage", true,
				"Tell a player half a minute after they join about their bases: those that are decaying (first), and those that start to soon (within half their grace, at most three days). At most four lines are shown.");
			decayTended = config.Bind<bool>("Decay", "AnimalsAndCrops", true,
				"The tamed animals and the crops in a base go with it. A crop whose planter is known (the ward guard records who planted it, so with [WardGuard] Enabled) is a piece of its planter like anything they built. A tamed animal, and a crop nobody is known to have planted, goes with the piece nearest to it within 30 m: when that piece is marked to decay, so is the animal or crop, and it is taken at the end of the base's fade, unless by then somebody has built within 5 m of it, leads it away, or the base is held again. Not taken while a keeper of the base is in the game or a player stands within 30 m of the animal. Never touched: animals that are not tamed, crops of kinds that also grow wild and crops inside the world's own locations when nobody is known to have planted them. false: only what players built decays, and the pens and fields of a base are left where it stood. What earlier decay left behind: console command `decay strays`.");

			antiCheatEnabled = config.Bind<bool>("AntiCheat", "Enabled", false,
				"Look at what the players' games create and take away, and perhaps remove from the server, what the unmodified game cannot make: a plant the cultivator never plants, a piece placed far from its builder, forty seeds in one moment, a stack larger than the item allows, a character that flies, a piece in someone else's ward. The server does not see a player's mods; it sees what they leave in the world, and a game that is not modified cannot leave these. Changes take effect at the next start. See the README for what is covered, what is not, and which of the popular cheat mods leave which trace.");
			antiCheatAction = config.Bind("AntiCheat", "Action", Valheim_Serverside.Features.AntiCheat.Action.Kick,
				"What happens when a rule that is set to On is broken: Log (write it to the log and <world>.guard.log, nothing else), Revert (also take the object away), Kick (also tell the player what was wrong, and remove them from the server six seconds later; they may come back, and what breaks a rule is taken away again). Every rule that is set to LogOnly only writes.");
			antiCheatExemptAdmins = config.Bind<bool>("AntiCheat", "ExemptAdmins", true,
				"Admins (adminlist.txt) are not held to the rules: they have the console and the tools that bend them.");
			antiCheatMessage = config.Bind<string>("AntiCheat", "Message", "Your game did something that the game itself cannot do ({0}), and you are removed from the server. Whatever it made that the game cannot make has been taken away. Turn off the mod that did it before you come back.",
				"Shown in the middle of the screen of a player who is about to be kicked. {0} is what they broke. Empty: no message.");
			antiCheatSoftStrikes = config.Bind("AntiCheat", "SoftStrikes", 2,
				new ConfigDescription("Distance, Wards, NoBuild, Biome, Dungeon, Cultivated and Identity depend on the state of the server a moment after the player's game decided (a ward that was switched on just then, ground that was not loaded yet, a position the server had not caught up with, a character that had just died): the first time one of them is broken in ten minutes, the object is taken away and the player gets WarnMessage; the SoftStrikes-th time they are kicked. Breaks less than 15 seconds after the last one count as the same time (one mistake can be several objects). 1: kicked at once like for the others.",
					new AcceptableValueRange<int>(1, 10)));
			antiCheatWarnMessage = config.Bind<string>("AntiCheat", "WarnMessage", "That is not allowed ({0}). If your game made something it should not, it has been taken away. If it happens again you are removed from the server.",
				"Shown in the middle of the screen of a player who broke one of the rules that warn first (see SoftStrikes). {0} is what they broke. Empty: no message.");
			antiCheatUnknownPrefabs = config.Bind("AntiCheat", "UnknownPrefabs", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"A player's game created an object that the server's game does not have at all (a mod that adds things to the game, a building planner's placeholders). Off, LogOnly or On.");
			antiCheatNotBuildable = config.Bind("AntiCheat", "NotBuildable", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"An object with a creator (the game writes it when a player places a piece with the hammer, the hoe or the cultivator) that no tool of the game places: a thistle, a berry bush or an ore planted with the cultivator, a mushroom, a piece of a content mod. The tools are read from the game's own item database. Off, LogOnly or On.");
			antiCheatCreator = config.Bind("AntiCheat", "Creator", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"The creator written on a piece is not the character that sent it. Off, LogOnly or On.");
			antiCheatDistance = config.Bind("AntiCheat", "Distance", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"A piece placed more than MaxDistance metres from the player who placed it, both when it arrived and a moment later. Warns first, see SoftStrikes. Off, LogOnly or On.");
			antiCheatMaxDistance = config.Bind("AntiCheat", "MaxDistance", 30f,
				new ConfigDescription("The game places a piece within 5 m of the player's eye, a few metres more for large pieces and a few more where a piece snaps to its neighbour; the server sees the player's position a moment late. 0: no limit.",
					new AcceptableValueRange<float>(0f, 500f)));
			antiCheatRate = config.Bind("AntiCheat", "Rate", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"RatePlants or more plants of one player put down within MinInterval seconds of each other (a row or a grid of seeds with one press, a mod that plants as fast as it likes). Every plant carries the time at which the player's game planted it, so a slow connection does not bunch plants up. With PaidPlanting a group that the player's stamina paid for is let through. Off, LogOnly or On.");
			antiCheatMinInterval = config.Bind("AntiCheat", "MinInterval", 0.25f,
				new ConfigDescription("The game plants once in 0.4 s at the fastest. The time written into a plant is the game's network time, which now and then steps by a few tenths of a second, so two plants of an honest player can come out a few hundredths of a second apart (the world of this server has such pairs; no honest player has three in a quarter of a second).",
					new AcceptableValueRange<float>(0.05f, 0.4f)));
			antiCheatRatePlants = config.Bind("AntiCheat", "RatePlants", 3,
				new ConfigDescription("How many plants inside MinInterval make a group the game cannot make. 2 would also catch an honest player whose network time stepped.",
					new AcceptableValueRange<int>(2, 20)));
			antiCheatPaidPlanting = config.Bind<bool>("AntiCheat", "PaidPlanting", false,
				"false: every group of RatePlants plants inside MinInterval is a break of Rate (a mod that plants a row or a grid with one press is not let in). true: such a group is let through when the player's own game paid for it the way the game does: the cultivator is in the player's hand and the stamina of their character fell by PlantStamina for every plant of the group (all the falls from the arrival of the first plant to half a second after the last count, whatever caused them; a character whose stamina ran out inside the group is as paid as it could be). The server sees the stamina of a character and the item in its hand and nothing else of what a press costs: the seeds taken out of the bag and the wear of the cultivator it cannot see (the mods that plant a grid charge both by default, with a switch that turns the wear off), and the first plant of a press is paid by the game itself, so a group of up to three plants with free extras passes. The plants of a group that were not paid for are taken away and Rate acts as before. Only used when Rate is not Off. Needs a restart.");
			antiCheatPlantStamina = config.Bind("AntiCheat", "PlantStamina", 1.3f,
				new ConfigDescription("The stamina that must fall for every plant of a group when PaidPlanting is on. A press of the cultivator takes 5, less with the Farming skill (down to half of it) and in a dress, tunic or hat of the harvester kind (down to 65 % with both): 1.625 at the very least in this version of the game, and the world's stamina rate scales it (the server uses it too). 1.3 leaves a little for the way the server sees it. A mod that charges a fraction of it (CropUtils divides the cost by 20 unless told otherwise) pays for a few plants only: the one the game charged by itself and a little more.",
					new AcceptableValueRange<float>(0.1f, 10f)));
			antiCheatItems = config.Bind("AntiCheat", "Items", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"An item that a player's game dropped on the ground with a stack, a quality or a durability above what the item can have (stack-size mods, spawn menus). Items in chests are not looked at; the console command `anticheat scan` lists dropped ones in the stored world. Off, LogOnly or On.");
			antiCheatCheatMarks = config.Bind("AntiCheat", "CheatMarks", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"A creature that a player's game created with the game's own mark for cheating (the console's spawn command, which a player can only use with a mod that unlocks the console). Mods that keep the item mark from being written (NoCheatedTag, CheaterBypass) do not touch this one; a flying player's hits on creatures write it later than the object is judged, so it is not seen then. Off, LogOnly or On.");
			antiCheatCheatMarksOther = config.Bind("AntiCheat", "CheatMarksOther", Valheim_Serverside.Features.AntiCheat.Mode.LogOnly,
				"Anything else that carries the mark: a piece built from items an admin handed out is marked too, so this is only a trace by default. Off, LogOnly or On.");
			antiCheatFly = config.Bind("AntiCheat", "Fly", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"The character's fly switch is on (the console's fly command, and the mods that fly with the hammer in hand). The game writes the switch to the character so that others see it. Off, LogOnly or On.");
			antiCheatWards = config.Bind("AntiCheat", "Wards", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"A piece placed inside a ward that is switched on, by a player who is not the ward's owner or on its list: the game's build mode refuses it, and the check is in the player's own game. Uses the ward guard's reading of the wards; a ward that is switched off guards nothing, as in the game. Warns first, see SoftStrikes. Off, LogOnly or On.");
			antiCheatNoBuild = config.Bind("AntiCheat", "NoBuild", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"A piece placed in a place where the game lets no one build (the sites of the bosses' altars and the like). Warns first, see SoftStrikes. Off, LogOnly or On.");
			antiCheatBiome = config.Bind("AntiCheat", "Biome", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"A piece that belongs to one biome (a few do) placed in another; not judged where the server has not got the ground loaded, and only if the world generator agrees that it is the wrong biome. Warns first, see SoftStrikes. Off, LogOnly or On.");
			antiCheatDungeon = config.Bind("AntiCheat", "Dungeon", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"A piece that may not be built in a dungeon (most may not), built in one. The world modifier that allows building in dungeons is honoured; the game's other exception, an environment in which building is allowed, had no entries in the 1.0.20 server's data when this was written. Warns first, see SoftStrikes. Off, LogOnly or On.");
			antiCheatCultivated = config.Bind("AntiCheat", "Cultivated", Valheim_Serverside.Features.AntiCheat.Mode.LogOnly,
				"A crop put on ground that is not cultivated. LogOnly by default: the server has the ground only near players and a moment behind, so an honest planter right after hoeing can be caught out. Warns first, see SoftStrikes. Off, LogOnly or On.");
			antiCheatBurst = config.Bind("AntiCheat", "Burst", Valheim_Serverside.Features.AntiCheat.Mode.LogOnly,
				"BurstPieces or more pieces (not plants) from one player in three seconds: more than the game places in that time (one in 0.4 s). LogOnly by default: a connection that stalls and then delivers everything at once looks the same. Off, LogOnly or On.");
			antiCheatBurstPieces = config.Bind("AntiCheat", "BurstPieces", 15,
				new ConfigDescription("How many pieces in three seconds make a burst.",
					new AcceptableValueRange<int>(2, 200)));
			antiCheatHealth = config.Bind("AntiCheat", "Health", Valheim_Serverside.Features.AntiCheat.Mode.LogOnly,
				"A piece with more health than its prefab can have (indestructible pieces of the build-anything hammers). LogOnly by default: skill and building mods make pieces tougher on purpose. Off, LogOnly or On.");
			antiCheatRotation = config.Bind("AntiCheat", "Rotation", Valheim_Serverside.Features.AntiCheat.Mode.LogOnly,
				"A piece turned in a way the build mode does not offer: tilted, or not in a multiple of 22.5 degrees about the vertical (the free-rotation mods). Ships, carts and other pieces that the game's physics moves are not judged. LogOnly by default: it breaks nothing but the look. Off, LogOnly or On.");

			antiCheatFields = config.Bind("AntiCheat", "Fields", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"An object that a player's game created with per-object field overrides (the key HasFields: invulnerable, invisible, enormous). The game writes it for one thing only, the console's spawn command given component fields, which the build-anything admin hammers use as well. A plain spawn does not write it. A grave is never taken away: mods with more inventory slots write the size of its container this way, which is left as it is (up to 16 x 64); any other override on a grave is switched off. Off, LogOnly or On.");
			antiCheatForged = config.Bind("AntiCheat", "Forged", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"An object that arrived from one player's game with an id that carries the session of another game. The game always makes its objects under its own session; a modified game can write someone else's, to have its work put on them. Judged by the connection it arrived on, so the one who is acted on is the sender. Off, LogOnly or On.");
			antiCheatIdentity = config.Bind("AntiCheat", "Identity", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"A game that names as its own a character that another game made, or that sends a piece (an object with a creator) while it has no character at all. The game's character is made by the game that plays it, and a piece can only be placed by a character. Warns first, see SoftStrikes. Off, LogOnly or On.");
			antiCheatFlood = config.Bind("AntiCheat", "Flood", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"A game that has thousands of objects waiting to be looked at: more than the game makes in minutes. The objects past the limit are not looked at (a game cannot be allowed to hide its work among junk), and the player is acted on. Nothing is taken away. Off, LogOnly or On.");
			antiCheatLevel = config.Bind("AntiCheat", "Level", Valheim_Serverside.Features.AntiCheat.Mode.On,
				"A creature that a player's game created with a level above MaxLevel (spawn menus let a player type any level). A player's game does create creatures now and then (the skeletons of a staff, the offspring of tamed animals), but none of those is above the levels the game gives its spawns. Off, LogOnly or On.");
			antiCheatMaxLevel = config.Bind("AntiCheat", "MaxLevel", 10,
				new ConfigDescription("The highest level of a creature that is let through. The game makes up to three stars (level 4) from its spawn data; a spawn menu lets a player type any number.",
					new AcceptableValueRange<int>(2, 1000)));
			antiCheatMaxQuality = config.Bind("AntiCheat", "MaxQuality", 0,
				new ConfigDescription("The highest quality of a dropped item that is let through under the Items rule; 0 = quality is not checked. The upgrade station of 1.0 takes an item's quality one step at a time past its recipe's top, with no ceiling of its own (upgraders drop from the chests of every biome), so any number here can one day meet an honest player's item; a dropped egg or fish carries the level of the creature. Stack and durability are checked whatever this is.",
					new AcceptableValueRange<int>(0, 1000)));
			antiCheatTeleport = config.Bind("AntiCheat", "Teleport", Valheim_Serverside.Features.AntiCheat.Mode.LogOnly,
				"A character that moved TeleportMetres or more in a few seconds with no portal within 20 m of either end, and neither end in a dungeon (the map-click teleport mods). LogOnly by default: the check is new and the game has more ways to move a player than a portal. Off, LogOnly or On.");
			antiCheatTeleportMetres = config.Bind("AntiCheat", "TeleportMetres", 250f,
				new ConfigDescription("How far a character must have moved between two looks (the server looks every two seconds and counts looks 1 to 8 s apart) to be a teleport. The fastest ship under the best wind makes about 15 m/s.",
					new AcceptableValueRange<float>(50f, 5000f)));
			antiCheatSpeed = config.Bind("AntiCheat", "Speed", Valheim_Serverside.Features.AntiCheat.Mode.LogOnly,
				"A character that moved faster than SpeedLimit metres a second, sideways, in two looks in a row. LogOnly by default. Off, LogOnly or On.");
			antiCheatSpeedLimit = config.Bind("AntiCheat", "SpeedLimit", 30f,
				new ConfigDescription("Metres per second. A run is 7, a ship under a good wind 15; the mods that speed a player up on paths (SpeedyPaths: 1.4 times) stay well under this and are not caught by it.",
					new AcceptableValueRange<float>(10f, 200f)));
			antiCheatUnhurt = config.Bind("AntiCheat", "Unhurt", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A character that hits do not hurt (god mode, damage immunity mods). The server cannot read the switch, but it sees the effect: a lethal hit that leaves the character at exactly 1 health (the game's god mode clamps to 1.0; an honest character never ends at exactly 1.0), twice within ten minutes, or UnhurtHits hits in a row that should have taken a real part of its health and did not (not blocked or dodged, more than any armour and resistance could take away, and more in all than a protection shield can absorb), judged on data that the player's game has sent after the hit. Needs a lethal or a telling hit from a creature of the server's game, so it never sees a player who is never hit. Warns first, see SoftStrikes. Off by default. Off, LogOnly or On.");
			antiCheatUnhurtHits = config.Bind("AntiCheat", "UnhurtHits", 8,
				new ConfigDescription("How many hits in a row that left the health untouched (see Unhurt) make a finding.",
					new AcceptableValueRange<int>(3, 100)));
			antiCheatStamina = config.Bind("AntiCheat", "Stamina", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"Attacks that use no stamina (infinite stamina mods): the player's game writes its stamina to the character, and an attack pays its price when it starts. StaminaAttacks melee attacks in 20 seconds with a weapon that costs 4 or more, while the stamina the server sees stays within 1 of itself (and above 0) and the character sends fresh data all the while, are a finding. A bow, a spell and fists are not counted. Warns first, see SoftStrikes. Off by default. Off, LogOnly or On.");
			antiCheatStaminaAttacks = config.Bind("AntiCheat", "StaminaAttacks", 12,
				new ConfigDescription("How many attacks in 20 seconds without a change in stamina make a finding.",
					new AcceptableValueRange<int>(4, 200)));
			antiCheatDamage = config.Bind("AntiCheat", "Damage", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A hit from a player that is stronger than anything in the game deals (the total of all its damage types is above MaxDamage, by default the automatic bound): the damage of a hit is set by the attacker's game. On, the hit is also dropped on its way to the target (the server does not pass it on). LogOnly only logs. Off by default. Off, LogOnly or On.");
			antiCheatMaxDamage = config.Bind("AntiCheat", "MaxDamage", 0f,
				new ConfigDescription("The most damage one hit may deal, all types together. 0 = automatic (the default): the server works out from the game's own items and status effects the strongest hit a weapon a player can make sends, with every multiplier at its largest (quality, world level, the attack's multipliers, the status effects on damage), and allows 1.5 times that; it is logged at start (\"Damage bound\"). The butcher knife, which works only on tamed animals, has a bound of its own that counts only against a tamed animal. A positive value is used as it is (for a world with higher damage settings or a mod that makes weapons stronger); a tamed animal hit with the butcher knife still has the automatic bound of the knife.",
					new AcceptableValueRange<float>(0f, 1000000f)));
			antiCheatSkills = config.Bind("AntiCheat", "Skills", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A skill level that the character cannot have earned here. The server keeps, per character, the first level it saw of each weapon skill (zero for a new, fresh character, as the item ledger counts it) and how much experience the hits it sent since were worth; the level a hit carries (less the most any status effect adds) must be reachable from there with SkillGainFactor times that experience plus SkillAllowance. A character that brings its skills from another world looks like a cheat on a fresh account: use LogOnly if you let those in. Only Swords, Knives, Clubs, Polearms, Spears, Axes, Bows, Crossbows, Unarmed, Pickaxes, WoodCutting and ElementalMagic are tracked. An account that was not fresh when it was opened is judged on its growth only. Kept in <world>.skills.txt next to the world; uses the item ledger's GraceHours for deciding who is new. Off by default. Off, LogOnly or On.");
			antiCheatVitals = config.Bind("AntiCheat", "Vitals", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A character with more health, stamina or eitr than the game can give (mods and trainers that set them). The game gives a base and what three foods add; the server works the most out from the game's own foods (logged at start as \"Vitals bounds\") and allows VitalsFactor times that. Must be so at two looks in a row, two seconds apart. Off by default. Off, LogOnly or On.");
			antiCheatVitalsFactor = config.Bind("AntiCheat", "VitalsFactor", 1.5f,
				new ConfigDescription("How many times the most that the game's three best foods give is let through under the Vitals rule. Raise it on a server whose players use mods that give characters more.",
					new AcceptableValueRange<float>(1f, 1000f)));
			antiCheatCheatItems = config.Bind("AntiCheat", "CheatItems", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"An item that nothing in the game gives a player (SwordCheat, the attacks of creatures, which are items too), in the hands, on the back, worn, or dropped on the ground (there it is also taken away). The server works the list out from the game's own recipes, drops, chests, traders and so on, and logs it at start (\"CheatItems\"). With this on, a held or worn item that the server's game does not have at all counts under UnknownPrefabs. Off by default. Off, LogOnly or On.");
			antiCheatCheatItemsAllowed = config.Bind("AntiCheat", "CheatItemsAllowed", "",
				"Prefab names, separated by commas, that CheatItems lets through (prizes an admin hands out).");
			antiCheatQuality = config.Bind("AntiCheat", "Quality", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"An item in the hands, on the back or on the shoulders, or dropped on the ground (there it is also taken away), whose quality is more than QualityOver steps past the top of its recipe. The quality is a number in the character's own save, and armour and damage grow with it. The game does not send the quality of the helmet, chest and legs. Off by default. Off, LogOnly or On.");
			antiCheatQualityOver = config.Bind("AntiCheat", "QualityOver", 20,
				new ConfigDescription("How many steps past the top of its recipe the quality of an item may be under the Quality rule. The upgrade station goes past the top one step at a time, each dearer than the last, and may break the item.",
					new AcceptableValueRange<int>(0, 1000)));
			antiCheatWorldLevel = config.Bind("AntiCheat", "WorldLevel", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"An item whose world level (New Game+) is above MaxWorldLevel: dropped on the ground (there it is also taken away), in a new grave, or the weapon of a hit (with On the hit is dropped). The level is a number in the character's own save, and each one is worth 38 armour and 120 damage. Off by default. Off, LogOnly or On.");
			antiCheatMaxWorldLevel = config.Bind("AntiCheat", "MaxWorldLevel", 10,
				new ConfigDescription("The highest world level of an item that is let through under the WorldLevel rule; the level of this world is always let through. 10 is the most a world can have in the game. On a server where characters come with nothing from other worlds, 0 fits.",
					new AcceptableValueRange<int>(0, 255)));
			antiCheatHits = config.Bind("AntiCheat", "Hits", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A hit from a player's game with a value that nothing in the game sends: a negative damage part or one that is not a number, a larger bonus from behind, stagger multiplier or tool tier than any item has, a hit past another player's PvP setting, a hit in the name of another player's character, or a hit with no attacker (or a creature's) on a creature, a player or a building that is stronger than anything in the game deals. The bounds are logged at the first hit (\"Hits bounds\"). With On the hit is dropped. Off by default. Off, LogOnly or On.");
			antiCheatDodge = config.Bind("AntiCheat", "Dodge", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A character that is untouchable, as in a roll, for DodgeSeconds without a gap. Off by default. Off, LogOnly or On.");
			antiCheatDodgeSeconds = config.Bind("AntiCheat", "DodgeSeconds", 10f,
				new ConfigDescription("How long without a gap a character may be untouchable under the Dodge rule. A roll lasts about a second, and there is a gap between two.",
					new AcceptableValueRange<float>(3f, 120f)));
			antiCheatArmor = config.Bind("AntiCheat", "Armor", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A character whose armour cannot be real: ArmorHits hits of creatures in a row that together took less than a quarter of the least they can take, whatever the character wears (each piece QualityOver steps past its recipe, every effect on armour, the strongest resistance). The numbers of worn armour are never sent, so the effect is all the server sees. Meant for LogOnly. Off by default. Off, LogOnly or On.");
			antiCheatArmorHits = config.Bind("AntiCheat", "ArmorHits", 40,
				new ConfigDescription("How many hits the Armor rule looks at together.",
					new AcceptableValueRange<int>(10, 1000)));
			antiCheatAltered = config.Bind("AntiCheat", "Altered", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A creature that already lives and that a player's game gives another level (stars), or makes tame before its taming time can have run out. The game sets the level only at the moment a creature is made. With On the creature is put back as it was. Off by default. Off, LogOnly or On.");
			antiCheatRequests = config.Bind("AntiCheat", "Requests", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A request (routed RPC) from a player's game that in the unmodified game only the server sends (starting a raid, putting everyone to sleep, replacing the world's keys or the map's icons, connecting portals), only an admin's console sends (recall, which moves another player's character) or nothing sends (SpawnObject). With On it is dropped before it reaches anyone. Off by default. Off, LogOnly or On.");
			antiCheatWorldKeys = config.Bind("AntiCheat", "WorldKeys", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A player's game that sets a setting of the world (damage, resource rate, no map, no portals, free building; the keys that the server's own command line sets) or removes a key of the world. The game lets every player do that. The keys of the world's progress (a boss that died in the player's game, an altar, a trader) pass; a creature's key from a game that runs no such creature is only written to the guard log. With On the change is dropped. Off by default. Off, LogOnly or On.");
			antiCheatNoCreator = config.Bind("AntiCheat", "NoCreator", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A building piece made by a player's game with no builder written on it. The game writes the builder into every piece it places; a cheat menu that leaves it out would pass every rule about building. Off by default. Off, LogOnly or On.");
			antiCheatIndestructible = config.Bind("AntiCheat", "Indestructible", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A building piece with a hundred times the health it can have (or a health that is not a number), or with a mark that cheat menus leave. A new one is taken away; one that stood there before and was made so by a player's game is put right, not taken away. Off by default. Off, LogOnly or On.");
			antiCheatSummons = config.Bind("AntiCheat", "Summons", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A creature that a player's game made. Honest ones exist (what a staff summons, what hatches or grows up, a spawner that the player's game runs): meant for LogOnly, to see who makes many. On acts on the player. Off by default. Off, LogOnly or On.");
			antiCheatGhost = config.Bind("AntiCheat", "Ghost", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A character whose sneaking factor stays at exactly 0, which hides it from creatures and which the game never leaves so for longer than a moment. Meant for LogOnly. Off by default. Off, LogOnly or On.");
			antiCheatRemovals = config.Bind("AntiCheat", "Removals", Valheim_Serverside.Features.AntiCheat.Mode.Off,
				"A living creature that a player's game asked to be destroyed while it did not run it, or within ten seconds of taking it over (cheat menus that delete what the player points at). Meant for LogOnly. Off by default. Off, LogOnly or On.");
			antiCheatSkillGainFactor = config.Bind("AntiCheat", "SkillGainFactor", 3f,
				new ConfigDescription("How many times the counted experience a character may have earned (the server counts every hit, a swing that hits several targets raises a skill once; the world's skill gain rate is included; a character gets experience for things the server does not see).",
					new AcceptableValueRange<float>(1f, 1000f)));
			antiCheatSkillAllowance = config.Bind("AntiCheat", "SkillAllowance", 80f,
				new ConfigDescription("Experience on top of the counted one that is let through, in the unit of the game's skill experience (reaching level 10 from 0 takes about 76, level 20 about 330).",
					new AcceptableValueRange<float>(0f, 100000f)));

			rpcCensusEnabled = config.Bind<bool>("RpcCensus", "Enabled", false,
				"Note every RPC a player's game sends that the game itself does not have: the mark a mod on their client leaves on the wire (a config sync, a map share, a version check). Which one (by name when it is in DS's table of mods' RPC names, else its hash), how often, to whom, and a few readable words out of it. One line in the log the first time a player sends each in a run, a summary when they leave, everything kept in <world>.rpcs.txt next to the world. Nothing is blocked or changed. Needs a restart.");

			webMapEnabled = config.Bind<bool>("WebMap", "Enabled", false,
				"Write what a map of the world needs, as files for a program of yours that serves them (nothing is sent anywhere, and no map or web page comes with this): live.json (the players online and where, and if you ask for them the portals of PortalPrefix and how many player-built pieces are in each square of BaseCellMetres), places.json (every location of the world, which bosses are beaten, the seed) and, for each account, the part of the map it has been through (a disc of ExploreRadius round the character every 2 s, marked as the game marks its own map). The map each player has in their game is never sent to the server, so this one starts when the feature does. Only live.json is for the public. Needs a restart.");
			webMapDirectory = config.Bind<string>("WebMap", "Directory", "",
				"Where the private files go (places.json, explored/): the world's secrets and the players' ids, never for a web server to hand out. Empty: <world>.webmap next to the world.");
			webMapPublicDirectory = config.Bind<string>("WebMap", "PublicDirectory", "",
				"Where live.json goes, the one file a web server may hand to anyone. Empty: the folder 'public' inside Directory.");
			webMapInterval = config.Bind<int>("WebMap", "Interval", 30,
				new ConfigDescription("Seconds between two writes of live.json.",
					new AcceptableValueRange<int>(5, 600)));
			webMapOnlyPublicPositions = config.Bind<bool>("WebMap", "OnlyPublicPositions", true,
				"List only the players who have switched on 'show my position' on the game's own map (their client says so, ZNetPeer.m_publicRefPos). false: every player online is listed, whatever they chose in the game. Their explored map is kept for each either way.");
			webMapPortalPrefix = config.Bind<string>("WebMap", "PortalPrefix", "",
				"Portals whose tag begins with this are listed in live.json, tag and place: meant for the portals their owners have opened to everyone (the portal lock's PublicPrefix is * by default). Empty: no portal is listed.");
			webMapBases = config.Bind<bool>("WebMap", "Bases", false,
				"List in live.json how many player-built pieces (those with a builder) stand in each square of BaseCellMetres, squares with fewer than BaseMinPieces left out: no builder, nothing finer than a square. false: the pieces are not counted at all.");
			webMapExploreRadius = config.Bind<float>("WebMap", "ExploreRadius", 100f,
				new ConfigDescription("Metres a character explores round itself (the game's own is 100: a disc of ceil(radius / 12) cells of its 12 m grid).",
					new AcceptableValueRange<float>(20f, 300f)));
			webMapBaseCell = config.Bind<int>("WebMap", "BaseCellMetres", 512,
				new ConfigDescription("Side of the squares the player-built pieces are counted in (Bases). Nothing finer than a square leaves the server.",
					new AcceptableValueRange<int>(128, 2048)));
			webMapBaseMinPieces = config.Bind<int>("WebMap", "BaseMinPieces", 15,
				new ConfigDescription("A square with fewer pieces (with a builder) than this is not listed: a campfire and a few planks are no base.",
					new AcceptableValueRange<int>(1, 1000)));
			webMapPlaces = config.Bind<bool>("WebMap", "Places", true,
				"Write places.json (every location the world has, placed or not, the world keys of the bosses beaten, and the seed) every 5 minutes. It is the world's secrets: keep Directory out of reach of the public.");

			guardianStonesEnabled = config.Bind<bool>("GuardianStones", "Enabled", false,
				"Show a boss's trophy on its guardian stone, and so offer its power, only to players who have beaten that boss themselves, as their own client's raid list shows it (the same reading as the night spawn guard). To everyone else's game the stone is empty: a vanilla client cannot take a power it cannot see, and the server could not take one back. Players who may not use a stone cannot hang a trophy on it either.");
			guardianStonesExemptAdmins = config.Bind<bool>("GuardianStones", "ExemptAdmins", true,
				"Admins see every stone as it is.");
			guardianStonesMessage = config.Bind<string>("GuardianStones", "Message", "This power is yours once you have beaten {0} yourself.",
				"Shown in the middle of the screen of a player who stands at a stone holding a trophy they may not use, at most once a quarter of an hour per stone. {0} is the boss. Empty: no message.");

			fireControlEnabled = config.Bind<bool>("FireControl", "Enabled", false,
				"Limit how far fire spreads (the Fire world modifier, and the Ashlands, which always burn). See the README for how far each source reaches in the game.");
			fireControlMaxRadius = config.Bind<float>("FireControl", "MaxRadius", -1f,
				new ConfigDescription("A fire starts only within this many metres (straight line) of the source its chain began at: a lit fireplace, or where a fire arrow, fireball or meteor came down. Sparks still fly, but one that lands farther away starts nothing. -1: no limit in metres (vanilla).",
					new AcceptableValueRange<float>(-1f, 100f)));
			fireControlMaxSpread = config.Bind<int>("FireControl", "MaxSpread", -1,
				new ConfigDescription("How many further generations of sparks any fire may set off. The game gives a bonfire, hearth and iron fire pit 4, a campfire 2, braziers, torches and candles 1, fire arrows and fireballs 4. 0: nothing throws sparks except an arrow or fireball where it lands, and nothing that catches fire spreads it further. -1: as in the game.",
					new AcceptableValueRange<int>(-1, 10)));
			fireControlFireplaceIgnition = config.Bind<bool>("FireControl", "FireplaceIgnition", true,
				"A lit hearth, bonfire, campfire, iron fire pit, brazier or standing torch sets alight whatever burnable touches its flame (vanilla). Off: no fireplace ever does -- a hearth, brazier or torch then cannot start a fire at all, a bonfire or campfire still throws sparks.");
			fireControlOnlyProjectiles = config.Bind<bool>("FireControl", "OnlyProjectiles", false,
				"Only projectiles start fires: a fire arrow, a Staff of Embers fireball, a meteor or a lava rock, and what they set alight burns and spreads as before (within MaxRadius and MaxSpread). Nothing a base has -- no fireplace, bonfire, campfire, hearth, brazier or torch, no fire they lit -- throws a spark or sets anything alight, so a player's own build never sets it on fire. Surtlings' and fuling shamans' fireballs never set anything alight in the game.");

			deathLogEnabled = config.Bind<bool>("DeathLog", "Enabled", false,
				"Write every player's death to <world>.deaths.log next to the world save, one JSON object per line, with the cause the server can tell: another player's or a creature's hit, a hit of the server's own objects (a falling tree, a ballista, ...), a fall, drowning, the edge of the world, burning or poison after a creature's hit, cold, lava. The player's game does not send the cause, so this is the server's reading of it. Needs a restart to switch on. See docs/DEATHLOG.md.");

			chatLogEnabled = config.Bind<bool>("ChatLog", "Enabled", false,
				"Write every chat message (say and shout) to <world>.chat.log next to the world save, one JSON object per line: the time, the player's name and account, the kind and the text (trimmed, at most 500 characters). For a program outside the game that relays the chat (a Discord bot, for example). Only what reaches the server: the game of a player who is alone sends a shout to nobody, unless [ChatLog] AloneEntry is set. A reader of the text must treat it as untrusted. Needs a restart to switch on. See docs/CHATLOG.md.");
			chatLogWhispers = config.Bind<bool>("ChatLog", "Whispers", false,
				"Write whispers too. Off: a whisper is not written. Only matters with [ChatLog] Enabled.");
			chatLogAloneEntry = config.Bind<string>("ChatLog", "AloneEntry", "",
				"A name for one more entry in the player list of a player who is alone, so that their shouts reach the server and the chat log. The game sends a shout to each other player of the sender's list, so the shout of a player who is alone goes nowhere. With a name here, while at most one player has a character, the list the server sends gets an entry of this name (no character, not on the map, cut to 40 characters); the player's game sends its shouts there too, and the server writes them and passes them to nobody. Players see the name in the list of players in the menu. The game counts it as a player for a creature drop marked one per player (some boss drops), so such a drop gives one piece more while the entry is there. Empty: no entry. Only matters with [ChatLog] Enabled. See docs/CHATLOG.md.");

			chatInEnabled = config.Bind<bool>("ChatIn", "Enabled", false,
				"Show chat from outside the game: every line a program appends to <world>.chat.in next to the world save, one JSON object per line ({\"name\":\"...\",\"text\":\"...\"}), is shown to every player as chat of that name, in the chat window like a player's line. For a program that relays chat into the game (from Discord or another game, for example). The name is cut to 40 characters and the text to 256; at most 5 lines a second. Whoever can write the file can speak under any name. Needs a restart to switch on. See docs/CHATLOG.md.");

			chatInShout = config.Bind<bool>("ChatIn", "Shout", false,
				"How the lines of [ChatIn] are shown. false: as ordinary speech, a white line with the text as written. true: as a shout, which the game writes in yellow and in capitals. Either way every player gets the line, wherever they are. Needs a restart.");

			activityLogEnabled = config.Bind<bool>("ActivityLog", "Enabled", false,
				"Write what players do to one file per day (UTC) in the folder <world>.activity next to the world save, one JSON object per line: sessions, positions, health and stamina, equipment, hits sent through the server, damage taken, the health creatures lose in each player's game, kills, building, pickups, and every line of the guard log. For studying how players play (for example to tune the anti-cheat). Only the server's view: what a player's game does without telling the server is not in it. Needs a restart to switch on. See docs/ACTIVITYLOG.md.");
			activityLogDays = config.Bind<int>("ActivityLog", "Days", 7,
				new ConfigDescription("Keep the files of the last this many days (today included); older ones are deleted when the server starts and when a new day begins. 0 = keep everything.",
					new AcceptableValueRange<int>(0, 365)));
			activityLogPositionSeconds = config.Bind<float>("ActivityLog", "PositionSeconds", 5f,
				new ConfigDescription("How often a line with each online player's position, health, stamina and held items is written.",
					new AcceptableValueRange<float>(1f, 60f)));
			activityLogMaxMegabytes = config.Bind<float>("ActivityLog", "MaxMegabytesPerDay", 200f,
				new ConfigDescription("When a day's file reaches this size, only sessions, deaths, kills and guard lines are written for the rest of that day (one line \"cap\" says so). 0 = no limit.",
					new AcceptableValueRange<float>(0f, 100000f)));

			dvergrTradeEnabled = config.Bind<bool>("DvergrTrade", "Enabled", false,
				"Let players buy from the dvergr of the Mistlands for trophies, and have a camp's ward switched off. Next to each dvergr ward (the guard towers, the lighthouse, the excavations, the harbour, the charred tower) the server puts up a chest and a sign; what a player puts into the chest and closes is weighed against Offers, the price taken and the goods left in its place. An offer can also switch the camp's ward off for some hours (and calm the dvergr that are angry), so what lies in the camp can be taken without anyone being attacked. Vanilla clients: nothing to install. Needs a restart to switch on; switching it off puts up nothing new and takes nothing down (wards that are off still come back on in time). See the README.");
			dvergrTradeOffers = config.Bind<string>("DvergrTrade", "Offers", "TrophySeeker:3 > BlackMarble:20, TrophyTick:2 > Softtissue:10, TrophyGjall:1 > BlackCore:2, TrophyHare:1 > Lantern:1, TrophySeekerBrute:1 > Ward:24",
				"What the dvergr trade, comma separated: `price > reward`. The price is one or more `Prefab:count` joined by `+`; the reward is `Prefab:count` (an item) or `Ward:<hours>` (the camp's ward off for so many hours, decimals allowed, at most 7 days from now in all). Offers are paid in this order, each as many times as it is paid in full. Two offers that take the same item: the first wins, the other is skipped with a warning, as is an unknown item.");
			dvergrTradeOffersAshlands = config.Bind<string>("DvergrTrade", "OffersAshlands", "TrophyCharredMelee:3 > Grausten:20, TrophyAsksvin:2 > FlametalOreNew:5, TrophyMorgen:1 > MoltenCore:2, TrophyVolture:1 > Lantern:1, TrophyFallenValkyrie:1 > Ward:24",
				"What the dvergr of the Ashlands trade (the charred tower), written as Offers: the goods and trophies of their own land. Offers holds for the Mistlands. Empty, or not one offer in it valid (the log names what was skipped): Offers holds for the Ashlands too.");
			dvergrTradeStandRange = config.Bind<float>("DvergrTrade", "StandRange", 48f,
				new ConfigDescription("Metres, sideways: a player this close to a dvergr ward makes the server put up that camp's chest and sign (and tell the players this close when its ward goes off and on).",
					new AcceptableValueRange<float>(8f, 200f)));
			dvergrTradeSignTitle = config.Bind<string>("DvergrTrade", "SignTitle", "Dvergr trade: put trophies into the chest",
				"The first line of the sign; one line per offer follows, with the item names in SignLanguage (the sign is not translated for each player).");
			dvergrTradeSignLanguage = config.Bind<string>("DvergrTrade", "SignLanguage", "",
				"The language of the item names on the sign, as the game's own language list names it: Czech, German, Polish, ... (the game's own words, as the players' inventories show them). Empty: the server's language, English on a dedicated server. The messages need nothing: each player's game translates their item names.");
			dvergrTradeSignTextSize = config.Bind<int>("DvergrTrade", "SignTextSize", 45,
				new ConfigDescription("Percent: the text of the sign is put in <size=..%> so that it fits the board.",
					new AcceptableValueRange<int>(10, 100)));
			dvergrTradeWardOffText = config.Bind<string>("DvergrTrade", "WardOffText", "ward off for {hours} h",
				"How an offer that switches the ward off reads on the sign and in {offers}. {hours} is the hours.");
			dvergrTradeWardStateOn = config.Bind<string>("DvergrTrade", "WardStateOn", "Ward: on",
				"{ward} in MessageOpen while the camp's ward is on.");
			dvergrTradeWardStateOff = config.Bind<string>("DvergrTrade", "WardStateOff", "Ward: off for {hours} h more",
				"{ward} in MessageOpen while the camp's ward is off. {hours} is the hours left.");
			dvergrTradeMessageOpen = config.Bind<string>("DvergrTrade", "MessageOpen", "Dvergr trade (put the trophies in, close the chest):\n{offers}\n{ward}",
				"Shown in the top left corner to whoever opens the chest. {offers} is one line per offer (item names are translated on the player's own game), {ward} the state of the camp's ward. Empty: no message.");
			dvergrTradeMessageTrade = config.Bind<string>("DvergrTrade", "MessageTrade", "The dvergr took {paid} and left {got} in the chest.",
				"Shown in the middle of the screen to the player who closed the chest after a trade that left items. {paid} and {got} are lists such as `3x Seeker trophy`. Empty: no message.");
			dvergrTradeMessageMissing = config.Bind<string>("DvergrTrade", "MessageMissing", "Not enough for a trade: {missing}",
				"Shown in the middle of the screen when there are items of a price in the chest but no offer is paid in full. {missing} is what the first offer that has some of its price still lacks. Empty: no message.");
			dvergrTradeMessageFull = config.Bind<string>("DvergrTrade", "MessageFull", "No room in the chest for {got}; take something out.",
				"Shown in the middle of the screen when the goods of a trade do not fit; that trade is not made. {got} is the goods. Empty: no message.");
			dvergrTradeMessageWardOff = config.Bind<string>("DvergrTrade", "MessageWardOff", "The dvergr switched their ward off for {hours} h and calmed down. Take and mine what you want, but do not hurt them.",
				"Shown in the middle of the screen to every player within StandRange of the camp when its ward is paid off. {hours} is the hours it is off for from now. Empty: no message.");
			dvergrTradeMessageWardOn = config.Bind<string>("DvergrTrade", "MessageWardOn", "The dvergr switched their ward back on.",
				"Shown in the middle of the screen to every player within StandRange of the camp when its ward comes back on. Empty: no message.");
			dvergrTradeMessageWardMax = config.Bind<string>("DvergrTrade", "MessageWardMax", "The ward is off for {hours} h already; the dvergr do not switch it off for longer than {max} h. The trophies stay in the chest.",
				"Shown in the middle of the screen to the player who closed the chest when an offer of the ward was paid but its hours would take the ward past seven days from now; that offer is not taken. {hours} is the hours the ward is off for, {max} the most (168). Empty: no message.");

			fixTeleportGhosts = config.Bind<bool>("Fixes", "TeleportGhosts", true,
				"Tell the players near the old spot to drop a player who teleported away. Valheim 1.0 checks whether an object left their area before it stores the new position, so the teleported player stayed there for them, frozen, until they next crossed a zone line.");
			fixServerSmoke = config.Bind<bool>("Fixes", "ServerSmoke", true,
				"Let fires and fireplaces make smoke on the server while a player is within 64 m, as they do on that player's computer in vanilla. A smoke source only puffs while the local player is that close, and a dedicated server has none, so the server never saw smoke: a fireplace in a room full of smoke, which every player sees go out, kept burning on the server -- using fuel, throwing sparks and setting what touches it alight -- and a fire under a roof never choked.");
			fixAntiSting = config.Bind<bool>("Fixes", "AntiSting", true,
				"Let creatures flee a player who drank something that makes them flee, as the Anti-Sting Concoction does Deathsquitos. The game that runs a creature checks the player's status effects, which exist only in that player's own game, so with the server running the creatures the drink did nothing. The server sees the drink's glow, which the player's game shows to everyone for as long as the drink lasts, and answers that check from it.");
			fixStatCredit = config.Bind<bool>("Fixes", "StatCredit", true,
				"Let players get their chops and mining in their stats, as in vanilla: a player's hit on a tree, a log or a rock the server runs hands that object to the player's game, which counts it. The game only counts these (TreeChops, Tree -- the \"Lumberjack\" achievement --, Logs, MineHits, Mines ...) in the game that runs the object, for its own local player, so with the server running them nobody got them. The object goes back to the server when the player leaves, like everything else a player owns.");
			fixStationRefund = config.Bind<bool>("Fixes", "StationRefund", true,
				"Give back an item put into a station that had just filled up: food on a cooking station or oven, the ingredients for a fermenter, fuel for a fireplace or torch. The player's game checks its own copy of the station, takes the item out of the bag and asks the station's owner -- with this mod usually the server -- to add it; when the station filled up in the meantime (pressing quickly, or another player), the game drops the request and the item is gone. Here the server sends the station to that player at once after each request, so their game sees it full sooner and keeps the item, and gives an item that is lost anyway back to the player at their feet, where their game picks it up into the bag; only within 5 seconds of the station filling up and at most 5 items per filling (a request does not prove that anything was used up).");
		}
	}
}
