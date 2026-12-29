## [1.44.0] - 2026-12-29

### Added

- `[AntiCheat] WorldLevel` (off by default): an item whose world level is above `MaxWorldLevel` (10, the game's own ceiling): dropped on the ground (there
  it is also taken away), in a new grave, or the weapon of a hit. The level is a number in the character's own save, and each one is worth 38 armour
  and 120 damage.
- `[AntiCheat] Hits` (off by default): a hit with a value that nothing in the game sends: a damage part that is negative or not a number, a larger bonus
  from behind, stagger multiplier or tool tier than any item has, a hit past another player's PvP setting or in the name of another player's character, and a
  hit with no attacker (or a creature's) that is stronger than anything in the game deals.
- `[AntiCheat] Dodge` (off by default): a character that is untouchable, as in a roll, for `DodgeSeconds` (10) without a gap.
- `[AntiCheat] Armor` (off by default, meant for LogOnly): `ArmorHits` (40) hits in a row that together took less than a quarter of the least they can take with
  the best armour the character could be wearing.
- `[AntiCheat] Altered` (off by default): a creature that already lives and that a player's game gives another level (stars), or makes tame before its taming
  time can have run out. With On the creature is put back as it was.

### Changed

- `[AntiCheat] Quality` and `CheatItems` also look through a new grave, the one place where the numbers of a helmet, a chest piece and leggings are
  seen. The grave and what is in it stay.
- `[AntiCheat] Requests` also covers requests about another player's character (moving it, changing its health, declaring it dead) and about taming a
  creature that the sender's game does not run.

## [1.43.0] - 2026-12-29

### Added

- `[AntiCheat] Quality` (off by default): an item in the hands, on the back or on the shoulders, or dropped on the ground (there it is also taken
  away), whose quality is more than `QualityOver` (20) steps past the top of its recipe. The quality is a number in the character's own save, and armour
  and damage grow with it. The game does not send the quality of the helmet, chest and legs, so those are not seen.

### Fixed

- `[ItemLedger] Mode = On`: before anything is taken out of a chest, a grave or off a stand, the account is looked at again; what reached it late (a pickup
  just before the deposit) now pays for the items, and only the rest is taken (#19).
- `[ItemLedger]`: a player who put items the account could not explain into a chest and took them out again before it was closed got them credited.
  Taking them back now gives nothing.
- `[ItemLedger]`: when a material was short, the ledger supposed that an item the player was not wearing had broken at an upgrade station and wrote it
  off; the player who still had it was later reported for "an item it never got". An item seen again now goes back on the account, and that kind of
  item is not written off again before the next start.
- `[ItemLedger]`: a grave or a cargo crate emptied and gone at once (its removal arrives before its last contents) now counts as emptied by the player
  beside it; everything in it was missing from the account before.

### Changed

- `[ItemLedger]`: next to a finding for an exact account the guard log has a second line with the last eight movements of that item and what the account
  has of the things it is made from.

## [1.42.0] - 2026-12-29

### Added

- `[AntiCheat] Vitals` (off by default): a character with more health, stamina or eitr than the game can give. The server works the
  most out from the game's own foods (those that can be eaten) and allows `VitalsFactor` (1.5) times that; it must be so at two looks in a row, two seconds apart.
- `[AntiCheat] CheatItems` (off by default): an item to hold or wear that nothing in the game gives a player (`SwordCheat`, the attacks of creatures) in
  the hands, on the back, worn, or dropped on the ground, where it is also taken away. The list is worked out from the game's own recipes,
  drops, chests, traders and so on, and logged at start. `CheatItemsAllowed` lets named items through. `anticheat scan` lists them too.
  See `docs/ANTICHEAT.md`.
- Four `[AntiCheat]` rules (off by default) against what cheat menus ask the server or leave in the world:
  - `Requests`: remote calls that in the unmodified game only the server or an admin sends, or nobody (moving another player, making an
    object in everybody's game, starting a raid or the night's sleep). `On` drops the call.
  - `WorldKeys`: a player's game that sets one of the world's settings (no map, no portals, free building, damage) or removes the progress
    of the world. `On` refuses it. The keys that bosses, creatures and altars set are let through.
  - `NoCreator`: a new piece without the builder's name, which every rule about building goes by. `On` takes it away.
  - `Indestructible`: a piece with a health that is not a number or a hundred times what it can have, or with a mark known from cheat menus.
    `On` takes a new one away; one that was there before gets its health back and stays. `anticheat scan` lists the ones in the world.
- Three `[AntiCheat]` rules (off by default) that are meant for the log: `Summons` (a creature made by a player's game), `Ghost` (a character that
  creatures cannot see) and `Removals` (a living creature that a player's game had destroyed while it was not running it).

### Changed

- `[WardGuard] Claims = On` also takes a build that the player may not act on, and whose owner their game is not, out of their request to destroy it,
  whatever `DestroyRequests` is set to. Until now such a request went through with `DestroyRequests = LogOnly`.

### Fixed

- `[ItemLedger]`: the account of a new character was sometimes opened as "unknown" when its game sent something in the first seconds,
  before the character guard could tell that the character was new, and `KickMinutes` then never applied to it. It is now counted
  exactly from zero as soon as the guard finds the character new and fresh.
- `[AntiCheat] Skills`: a player whose Axes were well above their WoodCutting could be kicked for chopping trees (#17). The game sends the
  level of the weapon's own skill with a hit, also where the experience goes to another skill; the level is now held against the skill it belongs to.
- `[AntiCheat] Skills`: with `[Fixes] StatCredit` on, a player who mined big deposits could be kicked for Pickaxes (#18). Once a rock is handed to
  the player's game, the server no longer sees the hits on it; what the rock loses, and its end, are now counted as the player's hits.
- `[AntiCheat] Fields`: a grave is never taken away (#16). Mods with more inventory slots write the size of the grave's container into it; up to
  16 x 64 that is left as it is, with one line in the guard log and nothing else. Any other override on a grave is switched off, and the
  grave and what is in it stay.
- `[WardGuard] Terrain`: a player whose game was refused the ground itself, with no ward involved, was told that someone else had built there (#20).
  They now see a text of its own, `TerrainMessage`.

## [1.41.1] - 2026-12-21

### Fixed

- `[Fixes] StationRefund` (on by default): an item put into a station that had just filled up is given back -- food on a cooking
  station or oven, the ingredients for a fermenter, fuel for a fireplace or torch. The player's game checks its own copy of the station
  and uses the item up before the station's owner, usually the server here, adds it; an item that arrived after the station filled up
  (pressing quickly, or another player) was dropped by the game and lost -- ten bread doughs in, nine breads out. The server now sends
  the station to that player at once after each request, so their game sees it full sooner and keeps the item, and an item lost anyway
  is given back at the player's feet, where their game picks it up into the bag (they see the usual pickup line); within 5 seconds of
  the station filling up and at most 5 items per filling.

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

## Older versions

Versions 1.19.0 and older, including the original 1.0.x releases by ddormer, are in [docs/CHANGELOG-older.md](https://github.com/MistrCech/valheim-serverside/blob/main/docs/CHANGELOG-older.md).
