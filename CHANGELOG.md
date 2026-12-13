## [1.41.0] - 2026-12-13

### Added

- `[ChatLog] AloneEntry` (empty by default: off): the shout of a player who is alone on the server reaches the chat log. The game
  sends a shout to each other player of its player list, so a lone player's shout went to nobody and the server never saw it.
  With a name set (`Discord`, say), while at most one player has a character, every player list the server sends ends with one
  more entry of that name, whose character belongs to no connection: the lone player's game sends the shout to it, the server
  passes it on to nobody, and the chat log has its line. The entry shows in the menu's player list (with the game's buttons to
  report and mute it), not on the map. The game counts it as a player for a creature drop marked one per player (Bonemass's
  Wishbone, the Elder's Swamp key, the Queen's drop in game 1.0.32), so a lone player gets one more of such a drop while it is
  there. Vanilla clients. See `docs/CHATLOG.md`.

## [1.40.0] - 2026-12-13

### Added

- `[ChatIn] Enabled` (off by default): chat from outside the game. Every line a program appends to `<world>.chat.in` next to the
  world save, `{"name":"Ann [Discord]","text":"hello"}`, is shown to all players as chat of that name: a line in the chat
  window like a player's, wherever they are (a white line as written; with `[ChatIn] Shout = true` a shout), no pin on the map. For a bot that brings chat from Discord or from another game into the game;
  the other direction of `[ChatLog]`. Vanilla clients. At most 40 characters of name and 256 of text, `<` and `>` dropped, 5 lines
  a second. What the file held before the server started is not shown, and a line shown this way is not written to the chat log.
  Whoever can write the file can speak under any name. See `docs/CHATLOG.md`.

## [1.39.0] - 2026-12-12

### Added

- `[ChatLog] Enabled` (off by default): one JSON line per chat message in `<world>.chat.log` next to the world save, for a program
  outside the game that relays the chat: the time, the player's name (the connection's own) and account id, `say`, `shout` or
  `whisper` (only with `[ChatLog] Whispers = true`), and the text (trimmed, at most 500 characters). The copies a game sends to each
  recipient count once. A reader only; nothing is dropped. See `docs/CHATLOG.md`.
- `[CharacterGuard] ForbiddenNames` (empty by default), with `ForbiddenNameAction` (`Kick`, `Log` or `Ignore`; default `Kick`),
  `ForbiddenNamesExempt` (character ids or account ids let in whatever their name) and `ForbiddenNameMessage`: a character whose
  name contains one of the words is turned away at the join, before the guard's other checks (it is not added to the known list).
  Name and word are compared after accents, capitals, spaces, punctuation and repeated letters are dropped and look-alikes
  (`0`/`o`, `1`/`l`/`i`, `4`/`a`, `c`/`k`, Cyrillic letters, ...) are made one letter. A name check and nothing more.

### Fixed

- No more `Anti-cheat: System.IO.EndOfStreamException` warning in the log after the ward guard refused an RPC: the anti-cheat's
  reader went on to read a package the guard had already dropped (nothing was let through or dropped because of it).

## [1.38.1] - 2026-12-11

### Fixed

- `[AntiCheat] Rotation` no longer judges ships, carts, battering rams and other pieces that the game's physics moves after they
  are placed: they lie tilted on the water or on a slope, and every one a player built was written down as a finding (with the
  rule set to `On`, the builder would have been acted on). The rule still finds a tilted wall or floor.

## [1.38.0] - 2026-12-09

### Changed

- `[Decay]`: the tamed animals and the crops in a base go with it (`[Decay] AnimalsAndCrops`, on by default; `false` for decay as
  it was). Nobody built them, so a base that decayed left its pens and fields standing. A crop whose planter is known (the ward
  guard records it as the crop grows) is a piece of its planter and is taken at the end of its base's fade. A tamed animal, and a
  crop nobody is known to have planted, goes with the piece nearest to it within 30 m, also at the end of the fade, unless by then
  somebody has built within 5 m of it, leads the animal or has taken it to another base, or the base is held again. Animals that
  are not tamed, crops of kinds that also grow wild, crops inside the world's own locations and anything with no piece of a
  player within 30 m are never touched.
  With decay on, a server that updates will see this the next time a base decays: set `AnimalsAndCrops = false` first if the
  animals should stay.

### Added

- Console: `decay strays [<x> <z> <radius>]` lists the tamed animals and the crops of nobody that have no piece of a player
  within 30 m (what a base that decayed earlier left behind, and also an animal a player keeps away from anything built), and
  `decay strays remove [<x> <z> <radius>]` takes them, except those a player stands by or leads.

## [1.37.0] - 2026-12-08

A review of the whole code: what the server takes from a player's game on trust, what can fail quietly, and what is done more often
than needed. Nothing here was seen used on a server.

### Added

- `[WardGuard] Writes` (`Off`, `LogOnly`, `On`; `LogOnly` by default): data a player's game sends for an object it does not own. The
  game itself writes only to what it owns. On: the data is not read and every game gets the server's copy again; LogOnly: a line in
  the guard log, at most one a minute per player and kind of object. Look at your own log before switching it On (see
  `docs/WARDGUARD.md`).
- A feature whose patches did not apply at start-up (after a game update, say) is named in the log again every half an hour
  (`NOT RUNNING, though enabled in the config: ...`), not only in one line at start-up.
- `[CharacterGuard]`: a line in the guard log when a known character joins from another account than the one it was last seen
  with (a character file moved between accounts is honest, so nothing else happens).
- `[CharacterGuard] MissingProgress` (`Ignore`, `Log`, `Kick`; `Log` by default): a game that does not send the list of raids its
  character is ready for, which every game sends within seconds. Until now such a character was let in on what it wears alone,
  without a word.
- Console: a command that takes a player's name also takes the account (as `players` prints it), and says so when several players
  online have the same name instead of picking the first.
- The start-up check that warns when the game's code changed under a patch covers five more methods. Reviewed against Valheim 1.0.32.

### Fixed

- The server checks more of what a player's game says about itself and about objects: which character is its own (ward guard,
  portal lock, item ledger, decay, location icons, night spawn guard), requests to destroy objects (`[WardGuard] DestroyRequests`),
  the hand-over of a ship's helm and of a saddle, and what kind of object a packet says an existing object is.
- `[Fixes] StatCredit`: a hit on a tree or a rock is handed to the player it names only when that player's game sent it.
- `[ItemLedger]`: an item counts as picked up, and a fish as caught, only when the player is beside it.
- `[AntiCheat]`: a planting time far from the server's clock is set to the clock before anything is counted from it; a hit raises
  a skill by no more than the most an attack in the game gives; and a character another game wrote to is named in the guard log.
- Without the ward guard, an RPC that names another sender than the connection it came in on is dropped (with it,
  `[WardGuard] Spoofing` decides, as before).
- A message in the config that is not a valid format (`[ItemLedger] Message`, `AltarMessage`) is shown as written instead of
  faulting.
- `[WardGuard] DestroyLog` wrote `destroyed` for a piece that `DestroyRequests = On` had kept standing.
- A hit whose handler failed (`[Fixes] StatCredit`) was tried again on every frame; it is dropped with a warning.
- A fault in one of the plugin's callbacks while a packet is read no longer stops the rest of the packet.
- Player names are cleaned of control characters once, when a connection is let in, before they reach a log, a file or a message.
- The time a dvergr ward is switched off for (`[DvergrTrade]`) is held to the seven days that can be bought when it is read, too.
- `[RpcCensus]`: lines only for players who are in the game, and the file stays under a set size.
- The plugin's own files (bans, the ledger, the web map's files) are replaced in one step, so a crash cannot leave half a file.

### Changed

- Warnings that can repeat are counted in one way everywhere: the first 20 are written, the rest counted, and the count starts again
  after a quarter of an hour.
- Three lookups are done once instead of for every object: the zones players are in, guardian stones and location icons.
- The source: the long files are split into parts (but for one generated list of names, no code file is longer than 600 lines),
  with one place each for player names, repeated warnings and file writes. The split itself changed no code: the DLL before and
  after it is the same byte for byte.
- The README is short now: what the plugin does and a table of the optional features with their switches. The full description
  of every feature and of every setting moved, unchanged, to `docs/FEATURES.md` and `docs/CONFIGURATION.md`.

## [1.36.2] - 2026-12-07

### Fixed

- Players got no stats for chopping and mining (#10): `TreeChops`, `Tree` (the Steam achievement "The Lumberjack"), `LogChops`,
  `Logs`, `MineHits`, `Mines` and the tier counts stayed 0. The game counts them only in the game that runs the tree, log or rock,
  for its own local player, and with this mod the server runs them. A player's hit on one the server runs now hands it to that
  player's game, held back until that game has been told it is the owner, and the game counts the hit as vanilla does; it goes back
  to the server when the player leaves. `[Fixes] StatCredit`, on by default. By @sh0xy (#11), with a fix for metal deposits
  (`MineRock`: copper, iron, meteorite), whose first hit was lost.
- Runs on Valheim 1.0.32 unchanged (tested with the live configs and a copy of a live world).

## [1.36.1] - 2026-11-28

### Fixed

- Valheim 1.0.30 and later: the server made no smoke, so creatures it runs took no smoke damage, and the log filled with an exception
  from `SmokeSpawner.CustomUpdate` many times a second (#8). The game dropped `SmokeRenderer.Instance`, which the server's smoke code
  read on every puff; it is now read only where the game still has it. This version runs on 1.0.21 and on 1.0.30/1.0.31.
- Valheim 1.0.30 and later: `CookingStation.SpawnItem: replaced 1 Player.m_localPlayer call(s), expected 2` on startup (#7). The game
  now records who cooked the food in one place instead of two; the one call left was replaced as before, so cooking stations already
  worked. The patch now expects one call on 1.0.30 and later, two before.
- Valheim 1.0.30 and later: location icons (`[LocationIcons]`) are sent by the name the game gives each location when it sets them up,
  as the property they were read from was renamed. Found when building against 1.0.31, before any report.

## [1.36.0] - 2026-11-18

### Fixed

- Deathsquitos stung players who drank the Anti-Sting Concoction (#6). The game that runs a creature looks for the drink in the player's
  status effects, which exist only in the player's own game; with the server running the creatures it never found it. The server now
  sees the drink's glow, a networked effect the player's game keeps on the player while the drink lasts and that names the player, and
  answers that check from it: the creature flees as in single player, and stings again when the drink runs out, the player dies or logs
  out. Vanilla clients, no mod on them. Which drinks make which creature flee is read from the game's items. `[Fixes] AntiSting`, on by
  default.

## [1.35.0] - 2026-11-13

### Added

- `[ActivityLog] Enabled` (off by default): what the server can see of players' play, one JSON line at a time, one file per UTC day in `<world>.activity` next to the world save (`Days` kept, 7 by default): sessions, positions with speed, health and stamina, equipment, jumps, deaths, hits sent through the server, damage taken, the health creatures lose in the game that owns them (`mobhp`, and `mobend` when the creature is gone), building, unbuilding, pickups, and every line of the guard log. A size cap per day keeps only sessions, deaths, kills and guard lines once reached. Rules and format: `docs/ACTIVITYLOG.md`.

## [1.34.0] - 2026-11-10

### Added

- `[DeathLog] Enabled` (off by default): one JSON line per player death in `<world>.deaths.log` next to the world save, with the cause the server can infer (a player's or a creature's hit, a hit of the server's own objects, a fall, drowning, the edge of the world, burning or poison after a creature's hit, cold, lava), for a bot to post. Rules and format: `docs/DEATHLOG.md`.

## [1.33.0] - 2026-11-09

### Added

All off by default; the rules of the ward guard (`[WardGuard] Enabled`) it extends are unchanged.

- `[WardGuard] DestroyLog`: a line in `<world>.guard.log` when a player's build is destroyed by someone other than its builder:
  who (a player; a creature and the player it was after; the kind of hit and the game that sent it; "took it down";
  "collapsed or removed by the server"), whose piece, where. One line per destroyer and builder a minute, with a count and up to eight
  prefab names. A request to destroy what another game or the server owns is logged too, whatever `DestroyRequests` says. Nothing is stopped.
- `[WardGuard] Claims` (Off, LogOnly, On): a game taking over a player's build it may not act on by the ward guard's rules (the first
  step of destroying it, since a destroy request has no owner check, or of rewriting it). On leaves the owner where it was and drops the
  data in the packet; LogOnly writes the line and lets it through. An object nobody owns, a new object and a player's own are left alone.
- `[WardGuard] IndirectHits` (Off, LogOnly, On): a hit with no attacker (catapult, fire, falling object) or by a creature the sender's
  game owns, which the guard let through as not a player's own, counted as the sender's own hit. LogOnly names the kind of hit in the line.
- `[WardGuard] TamedAnimals` (Off, LogOnly, On): hitting, commanding, naming, saddling and riding a tamed animal inside an enabled ward
  by a player who is not on its list.
- `[WardGuard] Vehicles` (Off, LogOnly, On): ships and carts a player built, anywhere: the helm, steering, owning a cart and a ship's
  chest are for the builder, the players on the list of one of the builder's wards and admins. The server also does not hand such a ship
  or cart to a game that may not use it. A catapult's loading, firing and legs are dropped as well, and a shot sent to a catapult the
  server owns (it would be fired by the server itself, and its hits are never seen by the guard) is dropped for anyone but an admin
  whenever `Vehicles` or `IndirectHits` is not Off (the stricter of the two decides; LogOnly only writes the line).
- `[WardGuard] Terrain` (Off, LogOnly, On) and `TerrainMargin` (2 m): terrain operations (hoe, pickaxe, cultivator, paving) that reach
  into an enabled ward the player is not on the list of (`Structures`), or come within `TerrainMargin` of a build of a player whose side
  the player is not on (`OutsideWards`), are dropped. The server keeps the terrain compilers: a compiler a player's game creates (the first
  dig in a zone nobody dug before, which that game would own and run on its own) is judged on the last operation in its data and on every place where its
  data changes the height of the ground (in cells of 2 m), whoever the packet names as its owner, and destroyed (On) if that would be refused or if the zone already has a compiler (a forged duplicate with many operations replaces the ground in every
  game); one that is kept is taken over by the server at once, so the player's next operation goes through the check; a game that says it
  owns an existing compiler, or sends the data of one it does not own, is refused like a `Claims` claim, whatever `Claims` is set to.
  An admin's game is exempt.
- `[AntiCheat]` combat rules `Unhurt`, `Stamina`, `Damage`, `Skills` (all Off by default; they log or kick, nothing in the world is taken
  away, admins are exempt) for cheats of the player's own game that the server sees only by what the game sends:
  - `Unhurt` (+`UnhurtHits` 8, warns first): a lethal hit from a creature of the server that leaves the character at exactly 1.0 health
    twice in ten minutes (the game's god mode), or `UnhurtHits` hits in a row that no armour or shield the game can give could have taken
    and that did not lower the health, judged on the data the player's game sends after the hit.
  - `Stamina` (+`StaminaAttacks` 12, warns first): melee attacks with a weapon that costs 4 or more in 20 seconds while the stamina stays put
    at the hits and in the half-second samples the server takes between them (a character whose stamina is back at the top at every swing is
    no finding: the game shows the price for a second after each).
  - `Damage` (+`MaxDamage` 0 = automatic): a hit above the strongest a weapon of the game can make (every multiplier at its largest, the world
    level, the status effects on damage: their multiplier and their percentage per damage type, times 1.5: 2067 on game 1.0.20, logged at start); the butcher knife, which works only on tamed
    animals, has a bound of its own (5625) against a tamed animal. A positive `MaxDamage` is used as it is. On drops the hit on its way to the target.
  - `Skills` (+`SkillGainFactor` 3, +`SkillAllowance` 80): a weapon skill level that costs more experience than the server has seen the
    character earn since the first level it saw (zero for a new, fresh character, as the item ledger counts it; for any other character the
    first level seen is not judged, only the growth). Kept per character in `<world>.skills.txt`, saved with the world.
  - Each finding is followed by an `evidence:` line in the guard log with the last eight hits taken or dealt.
  - `Items` also flags a melee hit that carries a weapon quality higher than that of the weapon in the character's hand.

## [1.32.0] - 2026-11-08

### Added

- `[ItemLedger] KickMinutes` (0, off, by default): a character with an exact account that, within this many minutes after its
  account was opened here, wears or drops a tracked item it never got here is kicked, as the anti-cheat kicks (`[AntiCheat] Enabled`
  is needed; its `Message` is shown, admins are exempt). A new, fresh character starts at zero, so in its first minutes such an item
  can only have come from another world or a cheat. Works with `Mode` LogOnly and On. Nothing else the ledger finds (what goes into
  a station or a container, what is built with), nothing of an unverified account and nothing later is kicked for: over a long game
  the ledger can miss a source an honest player used. The guard log line says so: `; kicked (N min after its account was opened)`.

## [1.31.0] - 2026-11-08

### Added

- `[WardGuard] OutsideWards` (Off by default) and `OutsideWardsMessage`: builds are protected where no ward is, too. Where no
  enabled ward covers the place, hitting a player's build, taking it down with the hammer and the uses `Interactions` covers
  (opening a chest or a door, a stand, taking from a smelter, kiln or cooking station, switching a fire off, claiming a bed, picking
  a crop) are refused to anyone but its builder, the players on the list of one of the builder's wards (switched on or not: the
  people the builder lets into their base) and admins. A ward the builder may not act in gives no rights over their build either:
  a ward put up beside someone's base does not let its owner take it apart, nor take a non-member's pieces down inside their own
  ward (the builder or an admin can). Repairing and putting things in stay open to everyone; a hit with no attacker (fire, a falling object) or by a creature the sender's game
  owns is let through, as under `Structures`; a piece with no creator (placed by the world itself) stays open. Where the
  builder's own ward is, its list decides as before. A refusal is written to the guard log with the builder's name and player id, at most one line a
  minute per player and builder.
- A grown crop carries its planter (that of the sapling it grew from), so `OutsideWards` keeps it for them; crops planted before
  this version have none and stay open.
- `[WardGuard] OwnPieces` (false by default): a player may always hit, take down, repair and use what they built, also inside a
  ward they are not on.
- `[WardGuard] Tombstones` (Off by default) and `TombstonesMessage`: a tombstone opens, and gives up what is in it, only to the dead
  player, the players on the list of one of their wards and admins.

### Changed

- The ward guard's README section moved to [docs/WARDGUARD.md](docs/WARDGUARD.md); the README keeps a summary (Thunderstore's
  README limit).

## [1.30.1] - 2026-11-08

### Changed

- Thunderstore package only (`Sarkastic_gg/Dedicated_Simulation`): the package is in the `AI Generated` category, as
  Thunderstore's rules ask of mods whose code was written with AI tools (Claude Code). The plugin is 1.30.0, the same DLL.

## [1.30.0] - 2026-11-07

### Added

- More players (`[Server] MaxPlayers`, 10 by default, the game's number): how many players may be in the game at once, 1 to
  64. The game turns away whoever comes when 10 are in ("server is full", ZNet.RPC_PeerInfo) and tells Steam's server list
  10; both become the configured number, so a vanilla client's server list shows players / that number. A transpiler puts
  the setting in place of the 10 of that one check, and the feature is switched off, not half applied, should the game have
  more or fewer such checks. Crossplay (PlayFab) lobbies keep the game's limit of 10.
- A public server with no password (`[Server] PublicWithoutPassword`, off by default): the game will not start a public
  server (`-public 1`) without a password of at least 5 characters that is not part of the world's name or seed, and a
  server that is not public is not listed. With this on, a public server starts with an empty password (`-password ""`)
  and is listed with no lock. A password that is given still has to meet the game's rules. On Windows the game's player
  leaves an empty argument out of the list it hands the game, so `-password ""` took the next argument for the password
  (`-public`, the way AMP writes the line, which was then not read for itself) and the server came up locked with it. With
  this on, the server reads its command line as Windows split it (CommandLineToArgvW), with its empty arguments, and only
  when that differs from the game's list in nothing else; the log says after which flag an empty argument was kept. Both
  are their own features, so
  that a game update that breaks one does not take the other with it: a public server without a password that lost this
  one would not start.

## [1.29.1] - 2026-11-04

### Fixed

- Decay: under one ward there can be two claims, the builder's own pieces (an exempt builder is never away) and the pieces
  of others (held only as long as the keepers really play). The pass gave every piece under a ward the claim of the first
  piece it came to, so whether the base of the strangers' pieces began at all depended on the order of the pieces in the
  world: with the ward's piece first nothing of theirs began, with a stranger's first the exempt builder's own pieces were
  marked as well (and unmarked again in the next pass). A base is now the pieces that share a claim (its key and the time it
  lapses): two bases, and the same result in any order. Nothing changes where no builder is exempt: the live world with
  the live configuration gives the same 521 lines of report as 1.29.0.

### Changed

- Decay: the pass over the world no longer runs in one go. The tick works through a copy of the list of objects in slices of
  some 4 ms and gives the frame back in between (before: 20 ms a pass, 80 ms the first one after a start, on a world of
  891,000 objects). Who is in the game is read again after the slices, before anything is judged or started. The console's
  `decay scan`, a login that finds the status old, and the tests still run the whole pass at once. The log line of a pass
  now says how many slices it took and how long the longest was.

## [1.29.0] - 2026-11-03

### Added

- Web map (`[WebMap] Enabled`, off by default): the server writes the files a map of the world can be made from, for a
  program of yours to serve. Nothing is sent anywhere, and no map or web page comes with it: anyone can build one on the
  files. `live.json`, every 30 s and the one file for the public: the players online with their positions (by default only
  those who show their position on the game's map, `OnlyPublicPositions`), with `PortalPrefix` the portals whose tag begins
  with it, with `Bases` the player-built pieces counted per 512 m square -- no builder, no exact place -- and an id of the
  world, not its seed. `places.json`, private, every 5 minutes: the seed, every location of the world, placed or not, and the
  bosses beaten. `explored/<account>.bin`, private: the part of the map each account has been through. That lives only in the
  player's game and never reaches the server, so the server makes it again from where the character is, every 2 s, with the
  disc the game itself marks (9 cells of 12 m); it starts when the feature does, and what a cartography table gives is not
  counted. By default the public file lists only players who show their position, no portals and no bases, and goes to the
  folder `public` inside the private one. Files are written by a background thread through a temporary file; a map is held in
  memory only while its player is online. On a copy of a world of 85,788 index entries the count of the pieces took 8 ms in
  all, 3 ms the worst frame. Formats, how to draw the files and limits: [docs/WEBMAP.md](docs/WEBMAP.md). Needs a restart.

### Changed

- The default greeting of `[CharacterGuard] Welcome` (off by default) names no server and describes no one's mechanics: the
  title is `Welcome` and there are no lines. It used to say "Welcome to Sarkastic.gg" and to explain how zones grow back
  and how fire spreads on that server. A config that already holds a text keeps it: only a config without the keys gets
  the new defaults.

## [1.28.0] - 2026-11-01

### Added

- RPC census (`[RpcCensus] Enabled`, off by default): every RPC a player's game sends that the game itself does not have --
  the mark a mod on their client leaves on the wire -- is noted: the first time in a run with a line in the log, at the
  end of a visit with a summary of it, and all of it in `<world>.rpcs.txt` next to the world (player, call, to whom, on
  what object, how many times, bytes, first and last seen, a few readable words out of it). Calls are named from a table
  of the game's own 183 and 468 of mods, read out of the code of the 300 most downloaded mods on Thunderstore; one without
  a name is written as its hash. Nothing is blocked or changed. Needs a restart.

## [1.27.1] - 2026-11-01

### Changed

- The ward guard, the portal lock, the guardian stones and the decay no longer look through every object of the world to
  find what they need. Each did that in a single frame: the ward guard every 5 s, the portal lock every 10 s, the guardian
  stones every minute (35-45 ms each time on the live world, 891,000 objects), and the decay at every pass. A world index
  now finds the wards, the portals, the guardian stones and everything that can have a builder once, after the world has
  loaded, and keeps them up to date as the game makes and takes away objects. Every 10 minutes it is checked against the
  whole world, at most 20,000 objects a frame, and whatever it had wrong is put right and written to the log. The log line
  "Ward guard: N ward(s) among ... objects, found in ... ms" is replaced by "World index: ...".
- A ward, portal or guardian stone that is built counts at once, not at the next look: a stranger no longer sees a new
  portal's connection for up to 10 s after the ward over it was built.
- Decay: a pass reads only the objects that can have a builder (on the live world 86,000 of 891,000), and finds the wards
  and workbenches over a piece in a grid instead of trying each of them for every piece. The first pass after a start still
  reads every object, to check that nothing but pieces has a builder; should anything else have one (set by another mod),
  every pass reads every object again, as before, and the log says so. What it decides is the same: on a copy of the live
  world, five passes 0 to 24 days on gave the same report, line for line.

Measured on a copy of the live world with the live configuration, on the test machine (where the old looks took 14-18 ms),
over 640 s: what the plugin does in its frame updates came to 0.98 s instead of 4.42 s, and frames longer than 20 ms fell
from 39 to 9 (longer than 50 ms, from 8 to 3). The ward guard's 14 ms every 5 s are gone; the portal lock takes 0.35 ms
instead of 18 ms every 10 s, the guardian stones at most 0.02 ms instead of 16 ms every minute, a decay pass 18 ms instead
of 80-97 ms (75 ms for the first one after a start). The world index costs 33 ms once, after the world has loaded, and its
check every 10 minutes some 30 ms, spread over 50 frames of at most about 1 ms. On the live server, where the old looks
took 35-45 ms, the index took 121 ms to make and its first check 73 ms over 50 frames, at most 3.1 ms in one; it found
the index right.

## [1.27.0] - 2026-11-01

### Added

- Console commands that act on a player: the server's versions of the game's own, which cannot work on a dedicated server.
  - `tp <player|all> <x> <z>` (also `teleport`, `goto`) sends the player there with the game's own teleport. That is the
    message vanilla's `recall` sends, so a vanilla game obeys it. The height is 30, the one the game's own `goto` uses.
    About 15 s later the game puts the player on top of whatever stands there (the ground, a roof, a rock); at sea, in the
    water. The other forms:
    - `tp <player|all> <x> <y> <z>` uses that height; after 8 s the game puts the player on the floor below it.
    - `x,z` or `x,y,z` may be written as one word, as `players` and `pos` print them.
    - `tp <player|all> start` sends the player 2 m above the middle of the start, where a new character first appears.
    - `tp <player|all> to <player>` sends the player where that player stands, facing as they do.

    A name may contain spaces and may be a unique beginning; `all` is everyone online, but the player sent to. The console
    says whom it sent from where. Once the character is there, it says where and with what health. If the character is not
    there after 40 s, it says so: their game did not move them, because the player is dead, in a menu or already
    teleporting. A game takes the first of several teleports sent at once and refuses the rest.
  - `pos [player|all]` (also `where`) prints where each player is, the biome (or "in a dungeon") and their health.
  - `heal <player|all> [amount]` heals to full health, or by that amount. It heals health only: the game has no message for
    another player's stamina. A dead player is not healed.
  - `spawn <prefab> [amount] [level] <player>` does what the game's own `spawn` does in front of its own player, 3 m in
    front of that player: level 1 to 9, at most `[Server] MaxSpawnAmount` (new, 20) at once, marked as cheated as the game
    marks its own, so what such a creature drops is cheated too. Items go through `give`; players cannot be spawned.
- `[AntiCheat]` Teleport and Speed do not count the console's teleports. For a minute after the console sends a player
  somewhere, the character's moves within 50 m of any spot it was sent to are not judged.

## [1.26.0] - 2026-11-01

### Added

- `[PortalLock] Protect` (default false) and `ProtectMessage`: who may hit a portal or take it down with the hammer. Where a
  ward holds the portal (it covers it and has its builder on its list, switched on or off -- as for who may use it), the
  ward's owner and the players on its list; where no ward holds it but one holds the other end of its pair, that ward's
  list too, so the far end of a base's pair out in the open can no longer be smashed to cut the base off; where no ward
  holds either end, anyone, as in the game. Admins always (`ExemptAdmins`). A refused hit (`RPC_Damage`) or removal
  (`RPC_Remove`) is not passed on to the game that owns the portal, or not handled where the server owns it; the player is
  told (`ProtectMessage`, at most once a quarter of an hour per portal) and `<world>.guard.log` gets a line (once a minute
  per player, portal and kind, with a count). A hit from a player's game counts whatever made it -- a weapon, a catapult or
  a battering ram (their hits name no attacker), fire; only a hit by a creature that game runs (a raid) goes through.
  Repairs are not held back. In the game a ward keeps only the hammer off what stands in it, and nothing guards a portal
  out in the open.
- The vanilla drift check also watches `WearNTear.Damage` and `Remove`, which `Protect` relies on to send both requests to
  the game that owns the piece.

## [1.25.0] - 2026-10-30

### Added

- `[DvergrTrade] OffersAshlands`: the dvergr of the Ashlands' charred tower (`CharredTowerRuins1_dvergr`) have a price list of
  their own, on the sign and in the chest: `TrophyCharredMelee:3 > Grausten:20, TrophyAsksvin:2 > FlametalOreNew:5,
  TrophyMorgen:1 > MoltenCore:2, TrophyVolture:1 > Lantern:1, TrophyFallenValkyrie:1 > Ward:24`, written as `Offers`. Up to
  1.24.0 every camp had the one list, so a camp in the Ashlands sold black marble and black cores for seeker trophies. A camp
  goes by the land its location is placed for, not by the ground under its ward. Empty, or not one offer in it valid (the log names what was skipped): `Offers` holds for the Ashlands too. A sign
  standing since 1.24.0 is rewritten when a player next comes near. A warning about an offer names its list, and one in both
  lists is given for each.

## [1.24.0] - 2026-10-24

### Added

- `[DvergrTrade]` (off by default): buy from the dvergr of the Mistlands with trophies, and have a camp's ward switched
  off, with vanilla clients. Each of the eight dvergr camps (the three guard towers, the lighthouse, the two
  excavations, the harbour, the Ashlands' charred tower) has one `dverger_guardstone`; when a player comes within
  `StandRange` (48 m) of it, the server puts up a stand beside it once the camp is loaded: a dvergr chest and a sign
  with the offers (ZDOs marked `sgg_trade` 1 and 2, found again after a restart; a spot found with physics at 2.5 to
  5 m; a destroyed part is put up again after ten minutes). What a player puts into the chest and closes is weighed
  against `Offers` (`price > reward`, e.g. 3 seeker trophies for 20 black marble): the server takes the chest back from
  the player's game once it is closed (the game gives an opened chest to the player and never returns it), takes the
  price, leaves the goods, and tells the player; goods that do not fit undo that trade. A reward `Ward:<hours>` switches
  the camp's ward off for that long (`sgg_ward_off_until` in the ward's data; the game switches a dvergr ward on again
  whenever its area is made, so it is kept off every two seconds and by a patch on `PrivateArea.Awake`), calms the
  dvergr near it that were angry, and, while it is off, does not pass on the anger of picking what lies in the camp
  (`BaseAI.SetAggravated` with the reason "thief"); hitting a dvergr still angers them. Messages: top left to whoever
  opens the chest (prices, state of the ward), in the middle of the screen after a trade, when nothing is paid in full,
  when the goods do not fit, and to the players near the camp when its ward goes off and on. Besides the keys in the
  README, `WardOffText`, `WardStateOn` and `WardStateOff` hold the few words that are not item names, so a server in
  another language can have them in its own. Switching the feature off puts up nothing new and takes nothing down;
  wards that are off still come back on in time. The sign is not translated for each player, so `SignLanguage` (e.g.
  `Czech`) gives its item names in one language, the game's own words read from its localization files without
  changing the server's language; empty, the server's (English). Needs a reference to `assembly_guiutils`
  (`Localization`, `LocalizationSettings`).
  Guards from a review before release: the chest carries `s_cheated` = 1 (Regrowth skips it; the game marks drops as
  cheated only at 2, so a broken chest's wood is not cheated); a chest taken back is weighed a tick later, and if the
  player's game granted itself an open meanwhile (its owner revision goes down) it is given back unweighed; for 2.5 s
  after the server wrote a chest an open is answered "in use" (a game would show and save back the old contents); an
  offer of the ward is taken only while all its hours fit in seven days (else `MessageWardMax`, the trophies stay);
  goods that do not fit stop the item offers after them but not the ward's; a ward that is off takes no damage. The
  sign is lifted onto the ground (its pivot is the middle of the board). A count and its item are joined by a no-break
  space (`3× Seeker trophy`), so the messages' wrap does not put them on two lines; each line of the sign is in
  `<nobr>`, since the game sizes a sign's text to fill the board and so grew it until a line broke ("... 24" over "h").

### Changed

- README: the details of the anti-cheat (paid planting, the stored world, what it cannot see; `docs/ANTICHEAT.md`) and of
  the dvergr trade (`docs/DVERGRTRADE.md`) moved out of it, with summaries and links left behind: with the dvergr trade it
  had grown to 103,505 characters, and Thunderstore takes at most 100,000.

## [1.23.3] - 2026-10-24

### Changed

- `[AntiCheat] Items`: a dropped item's quality was limited to 6 (or the recipe's top, whichever is more). Valheim 1.0's
  upgrade station takes quality one step at a time past the recipe's top with no ceiling of its own, and the upgraders it
  needs drop from the chests of every biome, so an honest player's item of quality 7 would have been taken away and the
  player kicked. Quality is now checked only against the new `[AntiCheat] MaxQuality` (0 = not checked, the default);
  stack and durability are checked as before.

### Added

- Night spawn guard: a spawn gated by a world key outside the boss chain the guard knows (Deep North's `jotun_killed`) is
  logged once and left as the game has it; before, nothing said so.
- Guardian stones: a stone whose power is not in that chain is logged (its trophy is shown to everyone); before it was
  silently left out.
- Portal lock: each `KeepClear` name the world has no location of is logged once (a world generated before an update, or a
  misspelt name); before, only a world with none of them was.
- Two more game methods made safe on the server (`ServerSafe`): `Trap.RPC_OnStateChanged` (the Fuling and troll traps read
  the local player on every state change: a null reference on the server for every trap it owns) and
  `MusicVolume.RPC_PlayMusic` (skipped on the server; music means nothing there). Found by a scan of the game's RPC
  handlers for `Player.m_localPlayer`; neither had shown in a live log yet.

## [1.23.2] - 2026-10-18

### Added

- A message in the middle of a player's screen is held. The game shows it at full strength and fades it out over 4 seconds
  from the moment it arrives, so a message of several lines was half gone before it was read. The server now sends it again
  every second, `[Server] MessageSecondsPerLine` (3) seconds for each of its lines, at most 30 in all, and the fade starts
  again each time: the anti-cheat notice (5 lines) is held 15 seconds, a 2-line broadcast 6. A new message to a player
  takes the place of the one held for them, a broadcast replaces what is held for everybody, and a player who has left is
  dropped. Each repeat is one more entry in the player's message log (Compendium, Logs; the last 50 are kept). 0 = shown
  once, as the game does. The top left corner is not held (its messages queue and fade one after another). The repeats
  keep real time, not `Time.time`: a loaded server's game time falls behind (a frame counts for at most a third of a
  second; 15 s of it took 20 on the test server). Tested on a dedicated server with six fake players: a message of one line
  arrived 3 times about a second apart, one of three lines 9 times over 8 s, a message that replaced it cut the old one
  off, a broadcast of two lines reached everybody 6 times (the broadcast once, five repeats) and a player who was told
  something else in the middle got nothing more of it, a player kicked in the middle got one more while the game was
  still disconnecting them (it takes a second) and then nothing, the top left corner got one, and 0 sent one.
- `broadcast` in the server console takes `\n` (a line break), `\u010d` (the letter with that code) and `\\` (a backslash);
  any other backslash stays. A panel such as AMP passes a console line in the host's OEM code page and replaces the
  letters that page lacks by plain ones before the server sees them (č ř š ž ů ě came out as c r s z u e), so these could not
  be written at all, and a verse could not be broken into lines. Tested through the server's real standard input: bytes
  of code page 850 with \u016f and \u017e in the line came out as "Skilinův zadek, a line break, nemytý ží" and were held 6 s;
  a valid UTF-8 line, \\ and a backslash that is no escape (\t, \u12, \uZZZZ) came out as typed.

### Changed

- A kick that follows a message waits until the message has been held: the anti-cheat (6 s) and the character guard (8 s)
  kick after the longer of their own delay and the message's, so the notice can be read to its end. Whatever the
  anti-cheat judges meanwhile is still taken away at once. Tested: the character guard kicks 8 s after a message of one
  line and 30 s after one of 12 lines (the most a message is held); the anti-cheat kicked a fake player 16.0 s of the
  game's time after its notice of 5 lines (15 s), having told it 15 times, the last 14 s after the first. The anti-cheat
  test of 30 fake players (41 checks) passed twice: with `MessageSecondsPerLine = 0` the kicks came 6 s after the notice, as
  before, and with the default 16 to 19 s after it.
- `[Server] ConsoleInputCodePage` 852, now the default (it was 1250). AMP on this host writes code page 850; its á é í ó ú ý
  and capitals have the same bytes in 852, and 1250 read them as ě ˇ and so on. A config that has `ConsoleInputCodePage = 1250`
  keeps it. The line in the log that tells which bytes arrived now says what AMP does with the other letters.
- A broadcast is logged and answered with its line breaks written `\n`, and with how long it is held.

## [1.23.1] - 2026-10-17

### Fixed

- Messages on players' screens are broken into lines: `[Server] MessageLineLength` (50) characters in the middle of the
  screen, twice as many in the top left corner. A vanilla client never wraps them (a TextMeshPro without wrapping,
  Averia Serif at 40 in the middle, 20 in the corner), so a long one ran off both sides of the screen -- the anti-cheat
  notice (218 characters), the ward limit and portal pairing messages, a long broadcast or welcome line. Measured
  with the game's own fonts on a dedicated server: the 72 characters of the portal lock message take 1200 units in the
  middle, and the screen is 1920 units wide at the default GUI scale. Every message the plugin sends goes through one
  place now (`PlayerMessages.Show`); line breaks already in a text are kept. Tested on a dedicated server with the
  game's font: every message of the config now takes at most 927 units a line in the middle (the anti-cheat notice 5
  lines instead of one of 3921 units), and a broadcast and a message to a player arrived with the line breaks.

## [1.23.0] - 2026-10-17

### Changed

- `[LocationIcons] DiscoverRadius` 0, now the default: a player finds a location's icon as near as the game itself shows
  it -- once the location's zone is one the game generates around that player (`ZoneSystem.CreateGhostZones`: within the
  simulation distance, near + far zones of the player's zone; a square unless the distance is not "classic"; 4 zones by
  default, about 256-320 m straight ahead). That is when vanilla shows the icon the first time, to everyone; here to the
  player who comes that near, and to every later player when they do. With 50 m a player who went to a trader someone
  else had found saw nothing on the map until within 50 m of it. A number above 0 is still metres; a config that has
  `DiscoverRadius = 50` keeps it. Tested on a copy of the live world: a player 257 m (4 zones) from the Black Forest
  trader got the icon and a second player who had not been there did not; at 321 m (5 zones) nobody got it, and with
  50 m nobody got it at 257 m.
- The vanilla drift check also watches `ZoneSystem.CreateGhostZones`, which DiscoverRadius 0 copies.

## [1.22.1] - 2026-10-17

### Fixed

- Item ledger: part of a pile picked up was never counted in. When the bag has room for only some of a pile (a full bag
  beside a heap of ore), the game merges that part into the bag and writes the smaller stack back to the item on the
  ground; there is no DestroyZDO, so the ledger saw nothing and later reported the ore as items the character "never got"
  (`put into a smelter 1 TinOre it never got`, which is what the 6 TinOre in a row of one player looked like). The smaller stack
  from the player who owns the item, within 10 m of their character, is now counted as a pickup of the difference. Tested: 15
  of a pile of 40 picked up and 15 put into a chest -- reported before, silent now; the 16th is reported in both.
  Nothing is taken away by this; the ledger stays LogOnly where it was.

## [1.22.0] - 2026-10-17

### Added

- `[AntiCheat] PaidPlanting` (off by default; `Rate` must not be `Off`) and `PlantStamina` (1.3): a row or a grid of crops put
  down with one press (PlantEasily, MassFarming, ComfyMassFarming, CropUtils) is let through instead of being a break of `Rate`
  when the player's own game paid for it as the game does. The server sees one of the three prices of a plant (seed, wear of the
  cultivator, stamina): the stamina of a character is in the character object, with the item in its hand. For a group of plants
  (RatePlants inside MinInterval, as before) it checks that the cultivator was in the hand and that the stamina went down, by
  the sum of its falls from the moment the first plant arrived to half a second after the last, by `PlantStamina` for each plant
  (the game takes 1.625 at the least, times the world's stamina rate). The plants the stamina paid for stay, in the order they
  came; the rest are taken away and the player is kicked, as under `Rate`. Once a group is a burst it goes on while its plants
  arrive less than a second after each other (a hitch of the player's game does not split a grid; what the next group pays is not
  counted for this one); up to four groups per player are followed; a character that another game has written to, and an admin,
  are not held to it; a character whose stamina ran out inside the group is as paid as it could be (PlantEasily does not look at
  the stamina for the extras). Stamina values above 400 and not-a-number are ignored, and the credit of one group is at most what
  the character had plus 15. What it cannot see: why the stamina fell (sprinting, jumping), the seeds and the wear of the tool,
  and what a game that forges the values writes; the first plant of a press is paid by the game itself, so a group of up to three
  with free extras passes. By the code of the four mods as of October
  2026, PlantEasily, MassFarming and ComfyMassFarming pay at their defaults, CropUtils (a twentieth, by its own discount) pays for a few plants only.
  Each group is written once to the guard log with what the server saw; `anticheat` counts groups and plants let through.
  Tested with 29 simulated players (29 checks), the 41 of 1.21.0 unchanged with the setting off, and a real client's character
  (its stamina is in the character object, a jump takes 12 at once, regeneration starts a second later).

### Changed

- README: the long accounts of the tests (`docs/TESTS.md`) and the table of what the popular cheat mods leave in the world
  (`docs/MODS.md`) moved out of it, with summaries and links left behind: Thunderstore takes at most 100,000 characters of a README.

## [1.21.0] - 2026-10-17

### Added

- `[AntiCheat]` (off by default; `Action` Log / Revert / Kick, default Kick): the server looks at every object a player's
  game creates (`ZDOMan.RPC_ZDOData`; whose it is, is the connection it came in on, not the id it carries) at least 1.2 s
  after it arrives, and acts on what the unmodified game cannot make. Rules, each Off / LogOnly / On, with their defaults:
  On: `UnknownPrefabs` (an object the server's game does not have), `NotBuildable` (a creator on something no build table
  of the game contains and no item's attack puts down: a thistle, berry bush, mushroom or ore planted with the
  cultivator), `Forged` (an id with another game's session in it, or a write to another game's character), `Identity` (a
  game that names another's character as its own, or sends a piece with no character), `Creator` (not the sender's),
  `Distance` (a piece more than `MaxDistance` 30 m from the player, at arrival and a moment later), `Rate` (`RatePlants` 3
  plants within `MinInterval` 0.25 s: rows and grids with one press; set from the real planting times of three players
  of the live world), `Items` (a dropped item with a stack, durability or quality above the maximum), `CheatMarks` (a
  creature with the game's cheating mark), `Fields` (`HasFields`, which the game writes only for the console's `spawn`
  given component fields), `Fly` (the character's debug-fly switch), `Flood` (thousands of objects waiting from one
  player), `Level` (a creature above `MaxLevel` 10), `Wards` (a piece in a switched-on ward by a player not on its list,
  by the ward guard's rule), `NoBuild`, `Biome`, `Dungeon`. LogOnly: `CheatMarksOther` (other objects, and items, with the
  mark), `Cultivated`, `Burst`, `Health`, `Rotation`, `Teleport` (250 m between two looks, every 2 s, with no portal near), `Speed`
  (30 m/s). `Distance`, `Wards`, `NoBuild`, `Biome`, `Dungeon`, `Cultivated` and `Identity` depend on the server's state a moment after
  the player's game decided and warn first (`SoftStrikes` 2, `WarnMessage`): the first time in ten minutes the object is
  taken away and the player told, the second time (15 s or more later; one mistake can be several objects) they are kicked. Admins are not held to the rules (`ExemptAdmins`). An object
  another game has written to meanwhile is judged but nobody is blamed for it; a character another game has written to is
  left out of the rules. Findings go to the log and `<world>.guard.log` (`AntiCheat: ...`, at most 120 lines a minute).
- Console command `anticheat` (what was found since the start), `anticheat scan` (the stored world: what no tool of the
  game makes, dropped items and chests above the maximum, plants put down in groups, biome and dungeon; who made what) and
  `anticheat revert [all]` (takes away only what no tool of the game makes and dropped items above the maximum: never the
  contents of a chest, a piece in the wrong biome or a dungeon, or an object the game does not have, and it spares the
  pieces of admins and, unless `all` is said, of makers the character guard does not know).
- README: the rules, how to roll them out, what they cannot see, and what popular cheat and tweak mods leave in the world and
  which rule sees it (65 READMEs read, the decompiled code of 29 of the mods).

### Changed

- `[Decay] ExemptAdmins` is false by default (was true): nobody is exempt from decay unless named with `decay exempt`.

## [1.20.0] - 2026-10-16

### Added

- `[Decay]` (off by default; `Mode` Off / DryRun / On): base decay. What players built is taken down by the server once
  the players it belongs to have stayed away long enough, so abandoned bases do not fill the world. A piece can be
  claimed by a ward that is switched on over it (its owner and the players on its list hold it; 14 days of grace, then
  10 days over which it goes), by a workbench within 20 m (its builder; 7 + 10) and by its builder alone (a camp; 3 + 4).
  It is protected while any claim is within its grace; when the last has lapsed it goes with the base of that claim.
  The two halves of a portal pair live while either end is held. A player counts as active after `ActiveMinutes` (10) in
  the game in one go. Nothing starts or is taken down while one of the players who hold the base is in the game, while a
  player is connecting, while a player stands by a ship or cart that is due, or while a protected piece rests against it;
  at most five bases begin in a pass. A player the server has not met counts as active from the first time it sees their
  builds, so switching it on takes nothing down at once. The decay clock counts only the time the server runs under
  decay (a week of maintenance takes nothing from anyone's grace). When a base's grace is over every piece is given the
  time at which it goes, spread over the fade: the ward first (within a day, so a mistake can be put right before it is
  gone for good), then the highest pieces, then chests and beds, the workbench last; the pieces that go within a day are
  worn (a fifth of their health). Every pass the marked pieces are judged again, one by one: a piece whose builder (or
  any other claim on it) is active again is unmarked and mended. Bases are named by builder and place, not by the game's
  object numbers, which change every time the world is loaded. Players are told at login (at most four lines). Admins'
  characters (`ExemptAdmins`, learned online or from the character guard) and those named with `decay exempt` count as
  always active for their own pieces, ward and workbench; over other players' pieces their ward or workbench holds only
  while its keepers really play. DryRun writes what it would do (with portals, ships and chests counted) to the log and
  `<world>.guard.log` and changes nothing. New console command `decay` (who is away, every base and its stage;
  `decay away <player|all> <days>`, `decay exempt|unexempt <player>`, `decay clear`, `decay scan`). State in
  `<world>.decay.txt`, which also names the world (a file of another world of the same name is set aside); with the file
  unwritable nothing is taken down. See the README.
- `[WardGuard] MaxActiveWards` (2; 0: no limit) and `MaxActiveWardsMessage`: a player who already has that many wards
  switched on is refused a further one. Two ways, because the game of the player who has just placed a ward handles the
  key press itself and the request never passes the server: the `ToggleEnabled` request is dropped when it does, and
  every five seconds the server counts the wards that are on and switches off the newest ones of a player who has too
  many (taking the ward over and writing `enabled` off), and tells them. Wards that are on when the server starts, or
  when the limit is changed, stay on. Switching one off, or taking it down, makes room. Needs `[WardGuard] Enabled`.

### Changed

- The ward guard's description of what it sees is exact now: a request for an object that a player's own game owns is
  handled in that game and never passes the server. This mod's core patch gives the server the objects near players, so
  the builds of others are not a thief's to own; a piece a player has just placed stays with their game while they are
  in the area.
- Plugin version 1.20.0.

## [1.19.0] - 2026-10-16

### Added

- `[WardGuard]` (off by default): the game's ward enforced by the server. Every check of a ward is made in the
  acting player's own game, nothing checks it when a piece is hit (the ward only flashes), and smelters, kilns,
  cooking stations, fireplaces, beds and crops have no check at all. Now every routed RPC a client sends is looked
  at in `ZRoutedRpc.RPC_RoutedRPC` on the server and judged, by the player the connection belongs to, with the
  game's own rule: where an enabled ward covers the place, only its owner and the players on its list may act.
  `Structures`: hitting, taking down and repairing a player's build piece (and the ward itself) is dropped, the ward
  flashes and the player is told; a hit with no attacker or by a creature the sender's game owns is not a player's
  and is not touched. `Interactions`: chests and doors with the guard stone flag, stands, fermenters, beehives,
  incinerators, the map table, and taking the product out of smelters and cooking stations, switching a fireplace
  off, claiming a bed and picking planted crops; a chest asked to open answers no; putting something in, and traps,
  are left alone (the player's game has already used the item up; the same request is sent when something steps on
  a trap). `Spoofing`: a packet whose sender id is not its connection, and a ward's `ToggleEnabled` /
  `TogglePermitted` for another player's id, are dropped. `DestroyRequests` (LogOnly by default): requests to
  destroy what the sender's game does not own are counted and logged, or taken out. Refusals go to
  `<world>.guard.log`. The startup drift check watches `ZRoutedRpc.RPC_RoutedRPC` and `RoutedRPCData.Deserialize`, which
  the guard reads by hand. Tested with three simulated players on a copy of the live world, with the guard off for
  comparison, and with a real Valheim 1.0.20 client hitting a warded wall (untouched while off the list, hit once on it; with the guard off it was taken down). See the README.
- `[PortalLock] KeepClear` / `KeepClearRadius` / `KeepClearMessage`: no public portal within 100 m (sideways) of the
  start temple, a boss altar or a trader (Haldor, Hildir, the Bog Witch; every place the world has for each). A
  player-built portal there does not count as public and cannot be given a public name; admin-spawned portals are
  not held to it. Portals that were public there stop being public; the log names each.

### Changed

- Updated for Valheim 1.0.20 (the game's own code the mod depends on is unchanged from 1.0.16). The startup check
  still passes. Plugin version 1.19.0.

## [1.18.3] - 2026-10-12

### Changed

- Thunderstore package only (`Sarkastic_gg/Dedicated_Simulation`): `LICENSE` (MIT, for the work of MistrCech /
  Sarkastic.gg) and `NOTICE.md` (what it does not cover: the parts that come from Serverside Simulations, which has
  no licence, and third-party components) are in the repository and in the package; the README says so. The
  plugin is the 1.18.0 DLL, unchanged.

## [1.18.2] - 2026-10-12

### Changed

- Thunderstore package only (`Sarkastic_gg/Dedicated_Simulation`): the README has badges and links (Discord, Patreon)
  and the package is listed in the "Deep North Update" section. The plugin is the 1.18.0 DLL, unchanged.

## [1.18.1] - 2026-10-12

### Changed

- Thunderstore package only (`Sarkastic_gg/Dedicated_Simulation`): an icon of its own, and the README's credits
  and companion plugin. The plugin is the 1.18.0 DLL, unchanged; a package's icon can only change with a new
  version number.

## [1.18.0] - 2026-10-11

### Added

- `[PortalLock]` (off by default): a pair of portals is used only by those it belongs to. Valheim
  pairs portals by name alone and a connected portal teleports whoever steps into it, so a portal built
  with the name of someone's unpaired one walks into that base. Now the builders may use the pair, and
  where a ward holds an end (covers it and has the builder on its list) the owner and the players on that
  list instead -- one ward at one end decides for the pair, the far end included; wards at both ends: a
  player has to be on both lists. A name starting with `PublicPrefix` (`*`) is open to everyone. A player
  who may not use a pair is sent the portal unconnected (the connection is left out of that one copy;
  nothing is changed on the server); two portals of one name are paired only if both builders may use the
  pair (without a ward: the same player built both); a name is changed only by those who may use the pair;
  pairs that exist are not touched (usable by both builders where no ward holds either end). A ward holds
  an end only with the portal's builder on its list, so a ward put up over someone's portal afterwards
  takes nothing. Messages at the portal tell the player why. Tested on a copy of the world with four
  simulated players: the same scenario with the lock off shows vanilla (every player is sent every pair,
  a stranger renames a portal and takes it over, portals with nobody in common pair), with it on only the
  intended players get each pair, a stranger's rename and forged data are refused, a name written on a
  ward's list and taken off it again reach the players within seconds. The ward's radius is the game's
  own, 32 m for `guard_stone`. On a copy of the live world (11. 10.) there are 4 portals, one pair, all
  built by one player: nothing that exists changes.

## [1.17.0] - 2026-10-11

### Added

- `[CharacterGuard] Welcome` (off by default), `WelcomeTitle`, `WelcomeLines`: a character let in for
  the first time is greeted a few seconds after joining -- the title in the middle of the screen, then
  each line in the top left corner (the vanilla `ShowMessage` RPC, nothing to install). A kicked
  character gets its kick message instead.

### Fixed

- `[CharacterGuard] ChangedAway` flagged a new player who picked up a club in the minute before a
  restart (live, 10. 10.): what a character wears was noted every minute and when it left, but a server
  shutdown never disconnects anyone, so a change in the last minute looked like play elsewhere. It is now
  noted at every world save and at shutdown too, and only gear past a level 1 workbench counts as a
  change -- a club or rags are made anywhere in minutes. Tested on a copy of the world with four
  simulated players, against 1.16.0 as the control: a bronze sword put on 5 s before quitting and a
  club are no longer flagged (1.16.0 flagged both), an iron sword never worn here still is.

## [1.16.0] - 2026-10-10

### Added

- `[LocationIcons]` (off by default): a location's map icon -- Haldor, Hildir, the Bog Witch, Hildir's
  dungeons, the Deep North boss room, the ancient upgrade station -- only for players who have been
  within `DiscoverRadius` (50 m) of it themselves. Vanilla sends every player every such icon as soon as
  the location is placed, which happens when anyone passes within a few zones of it, and the map shows
  it whatever the player has explored: the first player near Haldor's camp gives everyone his position.
  `ZoneSystem.SendLocationIcons` is replaced by a per-player version (also when a player joins and when
  a location is placed); found icons are remembered per character in `<world>.icons.txt` and sent within
  two seconds of finding one. The start temple's icon (always shown by the game) stays for everyone.
  Tested with two simulated players on a copy of the live world, including a restart.

## [1.15.0] - 2026-10-09

### Added

- `[Server] CpuAffinity` (empty by default: as before): `auto` pins the server to one chiplet --
  on AMD EPYC and Ryzen a die with its own L3 cache, on the first EPYC generation also with its own
  memory -- the one least busy over one second at startup (measured on a background thread, so
  startup does not wait), read from the system's own topology: Windows processor dies
  (GetLogicalProcessorInformationEx), else NUMA nodes, else L3 groups; Linux `/sys` die, node and
  cache lists. Only processors the process may already use are considered. Or a list such as
  `16-31`. Windows sets the whole process (SetProcessAffinityMask: no thread can leave it); Linux
  every thread, read again until no new one appears, and once more 30 s and 5 min after startup for
  threads that set their own processors (Steam starts three). If anything is unclear -- one chiplet,
  load unknown, a list that is not one -- nothing changes and the log says why.
- `[Server] ProcessPriority`: `Normal` (as before), `AboveNormal` or `High` (Linux: nice -5 / -10).
- `[FireControl] OnlyProjectiles` (off): only a projectile starts a fire -- a fire arrow, a Staff of
  Embers fireball, a meteor, a lava rock -- and what it sets alight burns and spreads as before
  (within `MaxRadius` and `MaxSpread`); nothing a base has (fireplaces, the fires they lit, the troll a
  player summons) throws a spark or sets anything alight. Every spark and fire records whether its
  chain began at a projectile (`sgg_fire_kind` in its ZDO). From the game's data: surtlings', fuling
  shamans' and the Charred mages' fireballs never set anything alight.

### Fixed

- Fire control reached only the fires and fireplaces the server simulated. What a player builds or
  sets alight is created and owned by their own game, and the server only takes over what nobody
  owns or what its owner has left, so a hearth a player had just built, or the fire their arrow
  started, burned by the game's own rules on that player's computer until they left or the server
  restarted -- since 1.13.0. The server now takes every fire source (every fire, and every fireplace
  that ignites or throws sparks) the moment a player's game names itself its owner: a new one, an
  update from a game that has not heard yet, or a bare claim with no data (`Fireplace.Interact` on an
  ownerless fireplace, which never reaches `ZDO.Deserialize`) -- noted in `ZDO.SetOwnerInternal` while
  `ZDOMan.RPC_ZDOData` runs, taken when it is done. A fire taken over without a record of its chain
  counts as from a projectile, rooted at its own position, unless a creature that throws sparks (the
  summoned troll) is within 8 m; with `OnlyProjectiles` such a fire is put out. The server's copy of a
  fire finds the piece, tree or log it burns on, so it goes out when that is gone.

An independent review by two readers found that a bare ownership claim was missed, that a fire taken
over lost the piece it burned on, that fires of the summoned troll counted as from a projectile, and,
in the processor placement, that an unknown load picked a chiplet blindly, that offline Linux
processors broke the die reading, that a priority failure could stop the plugin loading, and that
malformed lists were read leniently; all fixed above. A player's own arrow or fireball still throws
its first sparks on their computer, so `MaxRadius` counts from the first fire it lit (up to 2.9 m
from an arrow's impact, 5.0 m from a fireball's).

Tested on 1.0.16: with `OnlyProjectiles` a lit bonfire, hearth and floor brazier on a wood deck and
two loose fires set nothing alight in 60 s, while a Staff of Embers burst (6 sparks, recorded as
projectile) lit the grass twice and those fires threw sparks on. A simulated player's game reported a
lit hearth, a fire and a fire arrow: the server took the hearth and the fire at once (the fire as from
a projectile) and left the arrow; a newer update naming the player's game the owner, and a bare claim,
were both taken back the same moment, with the owner change sent back. A fire reported 2 m from a
summoned troll was put out; one on a wood floor found the floor and went out when the floor was
destroyed. Processor placement on a Ryzen 9 7900X3D: `auto` read 2 dies and took the idler one
(processors 0-5,12-17); the three threads Steam starts a few seconds later with all processors were
moved back after 30 s, leaving all 88 threads on the die. On the live host (Windows 11, EPYC 7551P),
a standalone probe with the same code, pinning only itself, read 4 processor dies (0-15, 16-31,
32-47, 48-63), the same 4 NUMA nodes and 8 L3 groups, measured all 64 processors and took die 0-15,
5 % busy; malformed lists were refused with the reason.

## [1.14.0] - 2026-10-09

### Added

- `[GuardianStones]` (off by default): a boss's trophy on its guardian stone, and so its power, only for
  players who have beaten that boss themselves. A power is taken and kept wholly in the player's own game,
  so a server can never take one back; instead each player's game is sent the stone as that player may
  use it: a stone whose boss they have not beaten arrives without its trophy (`s_item` set to 0 in the
  stone's own data for that one serialization in `ZDOMan.SendZDOs`, and put back -- no revision change,
  nothing saved), and their vanilla client has no power to offer. Their game would offer to hang a trophy
  of their own on what looks empty, which first asks the stone's owner for it: refused where it reaches
  the server, whether the server owns the stone (`ItemStand.RPC_RequestOwn`) or a player's game does (the
  request is not passed on, `ZRoutedRpc.RouteRPC` -- that game would grant it); also refused while their
  game may still hold an empty copy. A stone a player's game took over goes back to the server after
  10 s. Data for a stone from a player who was sent it empty is not taken (`ZDO.Deserialize` skipped, the
  server takes the stone back and raises its revision). Once a player gets that far, the stone's revision
  is raised once (while the server owns it), and their game takes the trophy; an empty copy counts as
  theirs until a newer revision has gone out. No stone is sent to a player until their raid list has
  arrived (`ZDOMan.CreateSyncList`), so a veteran logging in at the temple is never sent them empty
  first. A player standing at such a stone, or refused one, is told why (`Message`). Progress is read as
  for the night spawn guard (now shared, `Progress`). The game's guardian stones set no world key and
  their trophies cannot be taken down (read from its data). A review by three independent readers found
  that a stone owned by another player's game let the request through to that game, that dropping the
  bookkeeping when the same revision went out left a player's game with a stale empty copy, and that a
  veteran logging in got the stones empty first; all three are fixed above. Tested on a 1.0.16 copy of
  the live world, all seven stones with their trophies, reading back what each simulated player's
  connection was actually sent: a fresh player got every stone empty, a veteran all seven trophies, a
  player past the Elder only Eikthyr's and the Elder's; the fresh player was refused the Eikthyr stand,
  the veteran given it; with the veteran's game owning Yagluth's stone, the fresh player's request for it
  was not passed on (the veteran's connection never got it) and the stone was the server's again 10 s
  later; data sending Bonemass's stone back empty was not taken; the fresh player at Eikthyr's stone was
  told; a request from the fresh player in the moment their list said past the Queen, while their game
  still held the empty copy, was refused; then all seven stones went out to them with the trophies; a
  player whose list had not arrived got no stone at all until it did, then all seven with the trophies;
  every trophy in place at the end; patch, transpiler and raid checks pass; no exceptions from the
  plugin.

### Changed

- The night spawn guard's README now says which drops count for each boss, read from the game's drop
  tables: for Yagluth only a Torn Spirit (or a Wisp or Demister), for the Queen only a Majestic Carapace,
  not their trophies; "passing the trophy around" was right only for the first four bosses.

## [1.13.0] - 2026-10-09

### Added

- `[NightSpawnGuard] Enabled` (off by default): the spawns that come with boss progress -- Greydwarfs
  at night after Eikthyr; Draugr, Greydwarf Elites and Shamans and Odin after the Elder; Skeletons
  after Bonemass (the Menhir alt biome's too); Goblins after Yagluth; Seekers, Seeker Brood and Ticks
  after the Queen; Charred after Fader, read from the game's own spawn tables -- are held back in a
  spawn zone until every player in it has got that far themselves. Until then the zone behaves as in
  a world where that boss still lives (the entry's key is swapped for one no world has, for the one
  call, and always restored, also when the game's code throws). A player's progress is read from the
  raids their own client still lists for them (`possibleEvents`): the first main raid still listed,
  with the forest troll and surtling raids confirming the Elder's and Bonemass's steps, so a power
  taken at a stone someone else filled does not count as a kill. Worked out with a port of the game's
  raid check over its 1.0.16 raid data, for every progress level and every combination of other
  people's powers (README). Raids are not touched. If the game's raid data stops matching, the guard
  does nothing and says so. Tested on a 1.0.16 server at midnight with every boss's key set, players
  in open meadows: a newcomer with a veteran, and a newcomer who took Eikthyr's power from someone
  else's trophy -- all 13 entries held back; two players past Bonemass -- only Goblins, Seekers,
  Seeker Brood, Ticks and Charred held back, and a Greydwarf Elite spawned; a player past the Elder
  holding four other bosses' powers -- held back from Skeletons on; two veterans -- nothing held back;
  after a minute of it no spawn entry was left with the stand-in key (0 of 2602).
- `[FireControl]` (off by default): `MaxRadius` -- a fire starts only within this many metres of the
  source its chain began at (a lit fireplace, or where an arrow, fireball or meteor came down; every
  spark and fire keeps it in its ZDO); `MaxSpread` -- caps every spark generation count;
  `FireplaceIgnition` -- off, no fireplace sets alight what touches its flame, so a hearth, brazier or
  torch cannot start a fire at all. How far every fire source reaches in the game is in the README,
  worked out from its code and data: what each fireplace sets alight directly (the hearth about 1.4 m,
  the bonfire 1.7 m around and 6.2 m up, a floor brazier the floor under it, standing torches 0.1 m;
  sconces, lanterns, forges, kilns and smelters never), how far a spark lands (simulated with the
  game's own spark code: bonfire 2.9 m, campfire 1.0 m, a fire 3.9 m on flat ground and farther from
  a height), and how many generations follow. Tested on a fresh copy of the live world with a lit
  bonfire on a 14x14 m wooden deck, a hearth 1.3 m from a wooden wall and a floor brazier on wood:
  with the game's rules the hearth lit the wall three times in 15 s, the brazier the floor under it,
  and the deck burned outwards to 8.4 m within 25 s of the first spark landing (7 floors gone after 40 s); with
  `MaxRadius = 3` and `FireplaceIgnition = false` nothing was lit directly, no fire started beyond
  3.0 m of its source (5 stopped, 3.1-6.1 m out) and no floor burned; 0 exceptions.

### Fixed

- Fireplaces smothered for everyone but the server (`[Fixes] ServerSmoke`, on). A smoke source only
  puffs while the local player is within 64 m; a dedicated server has none, so the server never saw
  smoke: a fireplace in a room full of smoke -- every smoke source counts itself blocked with smoke
  within 0.75 m of it (0.4 m for braziers), and a fireplace blocked for 4 s goes out until the air
  clears -- went out for every player and kept burning on the server, using fuel, throwing sparks
  and setting what touches it alight; and a fire under a roof never choked. Now a smoke source
  puffs on the server while any player is within the same 64 m (`SmokeSpawner.Spawn`, one read of
  `Player.m_localPlayer` swapped for the nearest player in range), and the game's cap of 100 puffs
  at a time is counted once per connected player. Tested: the server made smoke around a player
  (up to 230 puffs with the test's fires and fireplaces), and a fire's own smoke source in a closed
  room counted itself blocked once its smoke had nowhere to go, as it does on a player's computer;
  0 exceptions. How often that smothers a fireplace or chokes a fire depends on the room; a fire
  still burns 30 s at most either way.

## [1.12.1] - 2026-10-07

### Changed

- Renamed to Sarkastic.gg Dedicated Simulation: the community moved from sarkastic.eu to sarkastic.gg.
  The DLL is now `SarkasticGG_Dedicated_Simulation.dll`; delete `SarkasticEU_Dedicated_Simulation.dll`
  from `BepInEx/plugins` when upgrading (BepInEx would load only the newer of the two, but the old file
  stays behind). The plugin GUID, and so the config file `MVP.Valheim_Serverside_Simulations.cfg`, is
  unchanged, and nothing else is.

## [1.12.0] - 2026-10-03

Valheim 1.0.16 (Steam build 25527701, 25 September 2026) changes none of the methods this mod
patches; 1.11.1 passes the patch, transpiler and raid checks on it, and so does this release.

### Added

- `[CharacterGuard]` (off by default): a server-side check on the characters players join with, for
  servers whose players keep vanilla clients. A vanilla client never sends its inventory, so the
  server cannot read or replace it; it sees the character's id, what it wears (with weapon upgrade
  levels), and the raids it is ready for, which the game derives from the items it knows and the
  bosses it has beaten. A character this world has not seen must be fresh -- still ready for
  Eikthyr's raid and wearing nothing beyond a level 1 workbench -- or it is shown a message and
  kicked (`NewCharacterAction`: Kick, Log, Ignore). A known character that comes back wearing
  something new or ready for other raids than when it left is logged (`ChangedAway`: Log, Kick,
  Ignore). Characters that built something or own a bed or tombstone in the world count as known,
  so existing players are not locked out; admins are exempt. Console: `characters`, `allow <name>`.
  The list is kept in `<world>.characters.txt`. Tested with fake players on a copy of a live world:
  a fresh character and one with a club and rags let in, one with iron gear and progress kicked,
  a builder of the world let in; on their return a new sword and new raid readiness logged (or
  kicked with `ChangedAway = Kick`), an unchanged character let in, and `allow` both cancelling a
  pending kick and letting a kicked character in.
- `[ItemLedger] Mode` (Off by default; LogOnly; On): an account per character of the items that lock
  progress, for servers whose players keep vanilla clients: what it got on the server and what it
  put back into the world. In: picked up (a DestroyZDO from that player), taken out of a container
  or off a stand. Out: dropped -- only what has been in a bag, which the game marks, so the
  resources of a removed piece do not count, and what falls out of a chest or stand its owner
  removed is matched against what it held -- put into a container or on a stand, fed to a smelter,
  cooking station or fermenter, offered at a boss altar, built with, died carrying. What a character
  wears and holds is checked every 10 seconds; an upgrade shows as a higher quality. More out than
  in, and than it could have crafted, came from another world: written to `<world>.guard.log`, and
  with On taken away -- a dropped stack cut down, a container or stand emptied of it once nobody
  uses it, a smelter's queue undone, a boss altar refusing -- and the player told (`Message`,
  `AltarMessage`). Only exact accounts are acted on: a new, fresh character from zero, any other
  after its first death here, when the tombstone shows the whole bag; for the first `GraceHours`
  (168) no character counts as new. Admins are exempt. Accounts in `<world>.items.txt`. Findings
  for an account that is not exact yet go to the guard log only, not to the BepInEx log.
- Both features keep out of the game's way: every patch catches its own faults and logs them (at
  most 20 in a quarter of an hour), so a fault never stops the original method -- a disconnect, a
  boss summon, object data from a player. If the accounts or the known characters cannot be read,
  that feature stays off until the next start and leaves the file as it is; a save cut short is
  read back from its `.tmp`. Container contents are read without creating the items, as
  `Inventory.Load` would for every stack. The guard notes what an online character wears and knows
  every minute, since a server shutdown does not disconnect the players one by one.
- `[ItemLedger] Items = auto`: the items that lock progress, from the game's own data -- what cannot
  go through a portal, what bosses drop and what summons them, every material that all recipes and
  pieces using it need more than a level 1 workbench for, every item that all its recipes need more
  for. 544 items in Valheim 1.0.16, listed by reason in the guard log at startup; `ExtraItems` and
  `ExcludeItems` adjust it, and what traders sell is always left out.
- Crafting is not seen, so a tracked item counts as crafted from the tracked items the character got,
  reckoned in its favour wherever the game leaves room: the crafting bonus at its luckiest (three
  more per craft at a station, for a lucky batch of five), an upgrade made at the 1.0 upgrade station
  with upgrader items, an item broken there handing back 35 % of its materials (never one it wears),
  a caught fish bringing the most its extra drops can (a Fish10 one silver, a Fish6 two iron ore).
  A recipe is paid in full or not at all, and an item the game removes after an hour with nobody
  near is no pickup.
- Tested on a copy of a live world on Valheim 1.0.16, with simulated vanilla clients sending through
  the server's own network entry points (`ZDOMan.RPC_ZDOData`, routed calls): black metal put into a
  chest, iron dropped, iron scrap and copper ore fed to a smelter, a boss trophy put on a stand,
  silver beyond what one caught fish brings and copper the game had removed 37 m away put into a
  chest, a boss summoned with blood the character never got -- logged, and with On taken out of the
  chest, cut, dropped from the smelter's queue, taken off the stand, refused by the altar. Bronze
  dropped beyond the four bars its copper and tin could make with the best luck: the one bar over
  logged, and only logged when the drop was picked up again at once. Nothing logged for a chest a
  player removed or a trophy taken off a stand, picked up again; a caught fish's silver; bronze from
  a sword broken at the upgrade station once it was no longer worn. Its upgrade while worn was
  reported as the cheaper of the two ways, one upgrader item. An older character's silver noted as
  unverified until its death, then 2 beyond what it took back taken away; a forge built from copper
  it never got only logged.
- The character guard and the item ledger write their own log, `<world>.guard.log`.

### Fixed

- The console help said `setkey` and `removekey` need `devcommands`; they do not (only `listkeys`,
  `resetkeys` and the like are cheats).

## [1.11.1] - 2026-09-25

An audit of every patch against Valheim 1.0.15 and 1.0.12, prompted by MistrCech/valheim-serverside#2.
That pull request's premise does not hold -- the only public build, 1.0.15 (25390671, 18 September
2026), still calls `IsAnyPlayerInEventArea` in `RandEventSystem.FixedUpdate`, and raids go active on
it with this mod -- but the patch was fragile in the way it describes.

### Fixed

- Random events: the `RandEventSystem.FixedUpdate` patch finds the three sites it needs by the field
  and method each uses and changes the method completely or not at all, with a warning naming what
  is missing. Before, if a game update moved the call it reuses, it did nothing without a word -- or
  reversed the local player check without replacing the local player's position, which would throw
  on every fixed step of an event. Checked by blanking each site in the real IL: 1.11.0 reversed the
  check alone in two of three cases, 1.11.1 left the method unchanged and warned in all three. The
  same for `SpawnSystem.UpdateSpawning`, whose patch threw instead and so switched off the whole mod.
- Players still logging in (version check, password) no longer count as players standing at the
  world origin. Every per-player loop counted them, so while someone sat at the password prompt the
  server loaded the zones around the origin and simulated what is there. Measured with a player who
  never finishes logging in: 1.11.0 loaded the origin zone and 9 objects around it, 1.11.1 nothing.
- `Ship.UpdateOwner` checks that the ship still has its network object, as vanilla does: the timer
  can fire in the frame the ship is removed.
- Event spawners check the player against the active event, the one whose spawners they get,
  instead of the random event.
- ValheimPlus compatibility is patched outside the per-feature safety net, so a ValheimPlus version
  its patches do not fit threw out of startup and left the whole mod unpatched. It is now logged and
  the rest applies.
- `[Fixes] DungeonLoadGuard` runs after ValheimCommunityPatch's own fix for failed dungeon rooms, as
  its description always said; before, that depended on the plugins' load order.

### Changed

- `[MaxObjectsPerFrame] MaxObjects` accepts 1 to 10000 (0 or less throttled creation to about one
  object per frame), and its description says what a vanilla dedicated server does: 100.
- The vanilla drift check also watches `ZNetScene.OutsideActiveArea` and is reviewed for 1.0.15.

### Removed

- The `WearNTear.UpdateSupport` prefix. It called `SetupColliders` when `m_colliders` was set and
  `m_bounds` was not, but the game only ever sets both together, so it never did anything -- on every
  building piece's support update.

## [1.11.0] - 2026-09-23

### Added

- `[Fixes] DungeonLoadGuard` (on): a dungeon whose room bundle Unity refuses to load no longer
  wedges its zone. In the game's asset loader a refused bundle ("another AssetBundle with the same
  files is already loaded") is stored as null and still reported as loaded; the next step throws,
  the dungeon never hears back, never spawns, and its zone stays flagged as loading -- on a server
  seen as an endless loop over the same dungeons (ddormer/valheim-serverside#120). Only a server
  running this mod gets there, since a vanilla dedicated server never loads dungeons. The guard
  takes over the bundle Unity already holds, reports a load that really failed as failed instead
  of throwing, and lets a dungeon with a failed room go so its zone keeps working and it is tried
  again the next time it is created. Checked by opening the forest crypt room bundles behind the
  loader's back: 1.10.2 logged 13 refusals, threw, and spawned none of three crypts; 1.11.0 took
  over all 13 bundles and spawned all three.
- Compatibility with ValheimCommunityPatch, which speeds up the object pass around one point, the
  server's reference position -- the world origin on a dedicated server -- while this mod simulates
  around every player:
  - its zone-diff unload (`ZNetScene.RemoveObjects`) drops everything outside the simulation
    distance of that point whenever the object lists look as the game filled them, which they do
    when no players' areas overlap. Objects around the players were then destroyed and created
    again on every pass: doors, beds and items that could not be used, dungeons reloading dozens of
    times a second until Unity refused their room bundles as already loaded, once a crash of the
    server itself (ddormer/valheim-serverside#119, #120). Measured with two players walking
    between two dungeons: 178 to 1903 dungeon loads at up to 90 a second and hundreds of refused
    bundles with it, 52 loads and none without it;
  - its spawn queue (`ZNetScene.CreateObjectsSorted`) orders new objects by distance from that
    point, so this mod's ordering by the nearest player never ran.

  Neither has a switch of its own; both are removed when the world starts unless
  `[Compat] ValheimCommunityPatchUnload` / `ValheimCommunityPatchSpawnQueue` keeps them, the rest
  of ValheimCommunityPatch is left alone. With the unload kept, the object lists are marked as
  edited on every pass so it takes the game's own unload check, its own path for mods like this
  one (measured: 52 loads, no errors).

### Changed

- The frame rate patch also sets the refresh rate the game assumes (1.0.14 and later), so 30 and
  60 FPS no longer depend on what display modes a headless process reports. Idea from @Merl in
  MistrCech/valheim-serverside#1.

## [1.10.2] - 2026-09-21

### Fixed

- Valheim 1.0.14 gave `PresentManager.RequestTargetFrameRate` a second parameter and renamed the
  first (the patch that let the frame rate limiter work with v-sync), so the patch that sets the
  server's frame rate failed and took the whole Performance feature down with it (logged as
  "Feature Performance failed to apply and is disabled"). From 1.0.14 on, the server therefore ran
  at the game's 30 FPS, without the even world-update interval, the physics catch-up limit, the
  zone budget and the performance report. The patch now takes every overload of that method and
  its first argument by position, not by name. Reported by @Merl in MistrCech/valheim-serverside#1,
  who found it first and also traced it to 1.0.14.

  Checked on 1.0.15 against 1.0.12 with a server simulating a base: a client's `UseDoor` toggles
  the door, a bed takes its owner, an item a client claims stays claimed, and `army_eikthyr`
  spawns its waves -- the same on both versions.

## [1.10.1] - 2026-09-13

### Fixed

- Accented letters typed into the server console arrived as `?`: AMP on Windows writes its own code page to the process while Unity's Mono reads standard input as UTF-8. Lines are now read as bytes; valid UTF-8 is taken as such, anything else is decoded with `[Server] ConsoleInputCodePage` (1250 by default; 852, 1252, 65001), and the first such line is logged with its bytes so the right page can be set.


## [1.10.0] - 2026-09-13

### Added

- Console commands `broadcast <text>` (a message in the middle of every player's screen, the way the game announces a raid) and `event <name> <player>` (a raid at that player; `events` lists the names). The game's own `event` needs a local player and cannot work on a dedicated server.
- Anything typed on the server console that is not one of ours is passed to the game's own console, which a dedicated server has but never reads, and what it prints goes to standard output for the panel. So the vanilla server commands work too: `kick`, `ban`, `unban`, `banned`, `stopevent`, `randomevent`, and after `devcommands` the cheat commands that need no player: `skiptime`, `setkey`, `removekey`, `resetkeys`, `listkeys`, `env`, `tod`, `wind`. Verified on a local 1.0.12 server.

### Fixed

- `[Fixes] TeleportGhosts`: a player who portalled or respawned stayed visible to the players near the old spot, frozen, until they next crossed a zone line. Valheim 1.0 files an object under its new sector before it stores the new position, and the check that tells each player to drop objects that left their area reads the position, so it saw the old spot and queued nothing. The check is re-run once the position is stored; a player already told has no entry left, so nothing is sent twice. Reproduced and verified with a fake peer on a local 1.0.12 server. Reported for 1.0 by ValheimCommunityPatch ("Fix Teleport Ghost Players").

### Removed

- `[AdminChat]`: a Valheim client runs anything typed into the chat with a leading `/` as a local console command and never sends it, so `/give` could not reach the server from a real client. `MaxGiveAmount` moved to `[Server]`.


## [1.9.0] - 2026-09-12

### Fixed

- `[Fixes] SaveClientChanges`: Valheim 1.0 saves only the world chunks it marked as changed, and a change that arrives from a player for an object the player owns marks nothing, so the new state lived only in memory until something else in that chunk changed. The chunk is now marked when such a change arrives. With this mod the server owns nearly everything near players, so the window was small: what a player just built, the ship they steer, their drops. Reported for 1.0 by ValheimCommunityPatch.


## [1.8.0] - 2026-09-11

### Added

- Console replies are also written to standard output, so a panel such as AMP shows them even with BepInEx's console off.
- Console commands `give <item> <amount> <player>` (drops the items in front of that player, stacked as the item allows; the name may be a unique beginning) and `players`, next to `save` and `stop`, for the panel the server runs in. Valheim 1.0 only lets the host use cheat commands, so `spawn` from the game console says "not valid in the current context" on a dedicated server even for admins.
- `[AdminChat]` (off by default): admins listed in adminlist.txt can shout `/give <item> [amount]`, `/save` and `/help`; replies go to their console.
- The performance log now says what the slowest frame of each period was doing: players' messages, world updates, object creation, zone generation, creature logic, other game updates, saving, and how much was Unity's own work (physics, garbage collection), with the garbage collections that ran in that frame. On the live server a ~300 ms frame showed up almost every 5 minutes without a known cause.


## [1.7.0] - 2026-09-11

### Added

- `[Performance] ServerTargetFps` (60): the game sets a dedicated server to 30 FPS, so a frame finished in 12 ms still lasts 33 ms and every reaction to a player waits for it. Measured on the live server with one player: 30 FPS at a median frame of 35 ms while the game logic took a fraction of that. 60 halves the wait whenever the server has the headroom and changes nothing under load. 0 keeps the game's 30.


## [1.6.0] - 2026-09-11

### Added

- `[Performance]` settings that smooth the server's frame time, and a periodic performance log (`StatsIntervalMinutes`): FPS, frame time (average, median, 95%, 99%, worst), fixed steps per frame and the share of time their game logic takes, the cost of sending world updates and of generating zones. With this mod the server simulates everything, so its frame time is what players feel: a felled tree turns into wood only after the server has caught up.
- `SendIntervalMs` (100): every player gets world updates at a fixed interval, the sends spread over the frames in between. Valheim serves one player per frame, so with N players each waited N+1 frames: at 15 FPS with 4 players about 330 ms, and longer with every player who joins. Measured under load with 4 players: about 3x as many sends for 0.4 percentage points more of the main thread.
- `MaxCatchUpMs` (100): after a slow frame Unity reruns the fixed step (physics, every character, creature AI) once per 20 ms missed; Valheim allowed 200 ms of catch-up, i.e. 10 steps after one bad frame, which made the next frame bad too. Now at most 5. Game time runs slightly slow during such frames.
- `MaxZonesPerTick` (1): new zones are generated one per zone tick, players taking turns, instead of one per exploring player in the same frame. Measured under load with 4 players exploring: the worst zone tick fell from 70-177 ms to 22-47 ms, with the same number of zones generated per minute. It caps how many zones a tick generates, not what one costs: a zone holding a large location can still take a few hundred ms.

None of these raise the frame rate; they cut the spikes and the waiting between server and player. Measured on a local copy of a live world with four simulated players walking outward and an artificial 50 ms of load per frame plus a 300 ms stall every 10 s.


## [1.5.0] - 2026-09-10

### Added

- Console commands on standard input: `save` saves the world, `stop` saves and shuts down cleanly. Lets server panels such as AMP stop the server without losing progress since the last autosave (AMP: App.ExitMethod=String, BepInEx console disabled).
- Cap Unity job worker threads at 8 (`[Server] UnityJobWorkers`). Unity starts one per CPU core and idle ones still use CPU; an idle server on a 24-thread machine went from 108% to 38% of a core.
- The server creates the objects nearest to a player first. It sorted them by its own reference position, which on a dedicated server lies outside the world, so after a portal or entering a new area the surroundings of a player could be the last to become active. Idea from upstream PR #100 by jsza.


### Changed

- Default per-player send queue raised from 32 KB to 48 KB. On a live server with four players it was full in about 0.1% of send ticks, only in bursts (portals, new areas), peaking at the 32 KB limit. 48 KB at 20 ticks/s is about 960 KB/s, just under the Steam send rate cap. Existing config files keep their value.


### Fixed

- Generate ghost zones around players again, as vanilla does. The ZoneSystem.Update replacement only created local zones, which reach the near simulation distance, so unexplored land in the far ring was not generated ahead of players and distant objects there (large trees, cliffs, the Mistlands mist) appeared only much closer.


## [1.3.0] - 2026-09-10

### Added

- Server-side networking limits from BetterNetworking (by CW-Jesse, MIT): per-player send queue 32 KB instead of 10 KB and Steam send rate 256-1024 KB/s instead of 150 KB/s, configurable under [Networking], with a periodic log of how often each player's send queue was full. Clients stay vanilla.


## [1.2.0] - 2026-09-10

### Changed

- Renamed to Sarkastic.eu Dedicated Simulation, a fork of Serverside Simulations by ddormer. The plugin GUID is unchanged; delete `Serverside_Simulations.dll` when upgrading.
- Game members are accessed directly instead of through Traverse, so game updates that rename them fail the build instead of silently doing nothing. If a Core patch fails to apply the mod now removes all its patches and the server runs vanilla. A startup check logs a warning when a vanilla method replaced by the mod has changed since it was last reviewed.


### Fixed

- Update for Valheim 1.0 (Vector2s zones and SimulationDistance). Based on ddormer/valheim-serverside#118 by @mreastman, which also fixed item pickup and the Pickable.RPC_Pick null reference.
- Fix the ZoneSystem.Update replacement dropping vanilla behaviour: location prefabs loaded by the server were never released (a memory leak), zones were created while locations were still being generated, and ZoneSystem.TimeSinceStart stayed at zero.
- Fix the server never creating objects when started with a non-classic -simulationdistance (any value other than 0 or 2).
- Fix Valheim 1.0 null references on the server: ship sails changing (repeated every physics frame while the sail moved), taking items from a Frost Foundry (the item was duplicated and stayed in the station) and leviathans diving.
- Update ValheimPlus compatibility (GetNearbyChests)


## [1.1.9] - 2025-05-14

### Fixed

- Fix missing effects (Revert EffectList.Create patch)


## [1.1.8] - 2025-04-20

### Added

- Remove `AudioMan.Update`, reducing future error spam


### Fixed

- Fix null references to `WearNTear.m_bounds` and `Humanoid.m_currentAttack.m_character`
- Fix shield generators and audio log spam


## [1.1.7] - 2024-11-12

### Added

- Environment.props and bepinex publicizer


### Fixed

- Update method references to static, fixing Bog Witch launch issue. Thanks to @bpage-dev


## [1.1.6] - 2023-11-22

### Fixed

- Fix exception when updating ship owner in 0.217.28
- Fix MaxObjectsPerFrame transpiler for Valheim 0.217.28


## [1.1.5] - 2023-10-25

### Fixed

- Fix private method access errors in Release build


## [1.1.4] - 2023-10-24

### Changed

- Mistlands update


### Misc

- Fix AssemblyPublicizer output path.
- Update BepInEx, Harmony and MonoMod libs


## [1.1.4] - 2023-10-24

### Changed

- Mistlands update


## [1.1.3] - 2021-09-22

### Fixed

- Fix Valheim Plus autofuel compatibility.


## [1.1.2] - 2021-09-16

### Changed

- Remove old fishing fixes (appears to have been fixed in latest Valheim patch)


## [1.1.1] - 2021-05-14

### Changed

- Update to BepInEx 5.4.10


### Fixed

- Fix fishing


## [1.1.0] - 2021-05-07

### Added

- Added "max objects per frame" configuration. Allowing for faster or slower area loading on the server.


## [1.0.3] - 2021-04-21

### Fixed

- Fix Ship container access and improve Ship ownership transfer
- Fix Ship taking 10 damage when owner changes to server.


## [1.0.2] - 2021-04-19

### Fixed

- Fix objects not being created on the server in 0.150.3.


## [1.0.1] - 2021-04-15

### Fixed

- Prevent event monsters from spawning outside of the random event area, during a random event.
