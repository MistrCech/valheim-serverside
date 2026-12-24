# World Stats

The server counts what happens in its world -- creatures killed, items they dropped, pieces built -- and shares the counts with
connected games whose mods ask for them. A trophy mod can show the real drop rate on this server, for example.

- **What it does not do:** nothing is sent to any outside service or to the plugin's authors. The counts are kept in one file next
  to the world and travel only over the game's own connection to players on this server. A game without a mod that asks gets nothing.
- **Personal data is off:** topics about single players (position, equipment, kills and deaths) and other topics that could give an
  advantage are off by default, and only admins may read them when they are switched on. They are never written to the file.
- **Switching it off:** `[WorldStats] Enabled = false`, or one topic at a time. Needs a restart.

Players can read every enabled public topic, and in a small world may work out recent events from it.

| Topic / config (capitalize first letter) | Filter per row | Value | Default / access |
|---|---|---|---|
| kills | creature,level | server-owned non-player deaths, even without loot | On / public |
| bosses | creature,level | subset marked IsBoss, collected independently | On / public |
| causes | hitType,level | non-player deaths by last HitData.HitType name or Unknown if missing | On / public |
| drops | creature,level,item | item units rolled at death | On / public |
| yield | creature,level,item | rolls,units during overlap of Kills, Drops and Yield | On / public |
| day | empty | EnvMan day number | On / public |
| clock | empty | whole world seconds | On / public |
| players | empty | game player-list count | On / public |
| keys | globalKey | membership (0 or 1), exact name, usually lowercase | On / public |
| regions | x,z | ready peers in the 100 m cell, floor(reference coordinate / 100), indices -200 through 200 | Off / admin |
| crafts | item | accepted recipe completion reports | On / public |
| built | piece | new player-created piece objects | On / public |
| destroyed | piece | removed player-created piece objects | On / public |
| pickups | item | nearby peer-owned ground item removals | On / public |
| positions | peerID | reference x,y,z in rounded metres, including hidden players | Off / admin |
| equipment | peerID | occupied equipment slots (0-7) | Off / admin |
| sessions | peerID | attributed mob kills, observed player deaths this connection | Off / admin |
| locations | locationPrefab | rounded x,y,z of the instance closest to world origin, including boss altars | Off / admin |

Each switch works independently except Yield. For sensitive topics, enabling the topic still requires
an admin-list match on the connection. AdminsOnly=false grants every connected peer access to **all**
enabled sensitive topics. Discovery, requests and flushes check access. Even a region can reveal a lone
player. Peer IDs are canonical nonzero signed decimal connection IDs. Missing peers, characters for
equipment, or locations return a single dash. Sensitive records stay out of the world file.

### Coverage and accuracy

- Vanilla crafting finishes in the client's inventory. A cooperating mod can send the global routed
  method `VSS_WorldStats_Craft` to the server with one string such as `1|Club` after a successful craft.
  Wait for discovery to advertise crafts. No reply is sent. The server checks sender, character and
  enabled recipe output, adds one completion per accepted message and shares the request budget below.
  No quantity is accepted. Reports can be fabricated, duplicated or missed. Vanilla and TrophyPercent
  do not send them. A zero can mean no reporting clients. Disable Crafts to ignore reports.
- Built requires a new piece ZDO from its creating peer with a nonzero creator on first deserialize.
  Late creator fields and server placements can be missed. Destroyed includes all causes of removal
  for pieces with a creator, even those built before collection. The difference is not a building census.
- Pickups counts one ItemDrop object removed while its owner is a ready peer within five metres.
  Merging or cleanup can look like a pickup. Partial stacks, immediate transfers and server-owned
  removals can be missed. Replicated fields are client-influenced. Do not use these totals for rewards.
- Sessions match the last hit attacker to a connected character on a server-observed mob death. Deaths
  use rising dead flags in incoming character data. Disconnect clears both. Missed updates, indirect
  damage and client-side simulation can lose attribution. Equipment counts both hands, chest, legs,
  helmet, shoulders and utility. Backpack contents and personal map pins are local to clients.
- Locations indexes generated sites, including unvisited ones, by exact prefab name. It refreshes
  when the site count changes or the world reloads. A replacement at equal count can remain stale.
  This locates summoning sites, not roaming bosses. Positions use the last network reference point.

### Optional crafting adapter

A client mod can observe `PlayerProfile.IncrementStatItemCraft` during `InventoryGui.DoCrafting`.
At that point Valheim has recorded a craft rather than an upgrade. Use the selected recipe's item prefab,
not the localized stat label. Send once per callback even for a multi-craft. Gate the callback on local
consent and a successful discovery for this connection. Clear that state on disconnect.

```cs
// In a cooperating client, after matching the active recipe to the craft stat.
var server = ZNet.instance.GetServerPeer();
if (server != null && server.IsReady() && recipe && recipe.m_item)
    ZRoutedRpc.instance.InvokeRoutedRPC(server.m_uid, "VSS_WorldStats_Craft", "1|" + recipe.m_item.name);
```

## How trophy drops work

In Valheim 1.0.32 the ZDO owner runs Character.CheckDeath. Character.OnDeath either gives a loot-bearing
ragdoll the CharacterDrop list (Setup calls SaveLootList and disables direct drops), or the enabled
CharacterDrop.OnDeath callback rolls and spawns directly. The ragdoll later spawns stored quantities without
rerolling. Neither tameness nor a player last hit is required by GenerateDropList.

Dedicated Simulation keeps ordinary mobs on the server, so the server runs their deaths and sees every
CharacterDrop roll, including misses. Core replaces ZDOMan.ReleaseNearbyZDOS to assign active unowned
persistent objects to the server. One creature exception is a mount that grants riding control.
Core.Routing transfers its ZDO to the rider on an approved RequestRespons. If the mount dies while
the rider still owns it, the rider's game runs the roll outside the server's counts.

TrophyPercent reads the prefab entry's m_chance (for example 0.15 for Boar). With m_levelMultiplier, multiply
chance by 2^(level-1). At effective chance <= 30% the game normally uses an owner-local pseudo counter keyed by
item hash plus truncated chance times 1000. NoPseudoDrops disables it. Otherwise the ordinary test compares a
random value with chance. A displayed 15% need not be an independent trial or the observed yield.

Success uses integer Random.Range(m_amountMin,m_amountMax), upper exclusive for unequal bounds, if m_dontScale
or ordinary unscaled loot. Game.ScaleDrops can instead use a rounded resource-rate-scaled float range for
eligible item types. ResourceRate changes quantity, not chance. The level factor also multiplies quantity unless
m_levelMultiplierNotAmount. m_onePerPlayer then replaces quantity with player count. Positive results cap at 100.

Count the first completed GenerateDropList for that character within each server-owned death, including an empty
result. Ignore extra calls, later ragdoll removal and pickups. Yield divides actual units by these death rolls
across the creature, even if a table lacks the requested item. It can exceed 100%. No roll means no sample.
Use case-sensitive prefab names and level 1 for zero stars through level 100, or 0 for all levels.

## Protocol 1

Unicast one string via ZRoutedRpc.InvokeRoutedRPC to the ready server UID. Replies use VSS_WorldStats_Reply.
Discover once per connection. Use unique IDs across mods, for example GUIDs without separators.

~~~
VSS_WorldStats_Discover   1|a
VSS_WorldStats_Reply      1|a|VSS|crafts,built,destroyed,pickups,causes,day,bosses,players,clock,keys,kills,drops,yield
VSS_WorldStats_Query      1|b|players|
VSS_WorldStats_Reply      1|b|players|2
VSS_WorldStats_Subscribe  1|c|yield|Boar,0,TrophyBoar;Neck,0,TrophyNeck
VSS_WorldStats_Reply      1|c|yield|60,3;0,0
VSS_WorldStats_Reply      1|c|yield|+1,2,1
VSS_WorldStats_Cancel     1|c
~~~

Query and Subscribe take the same filters and return full rows in request order. Subscribe replaces that ID
and then sends only changes. A leading + marks a list of semicolon-separated rows with zero-based index
followed by absolute replacement values (here Neck becomes 2 rolls, 1 unit). Cancel silently removes the ID.
Disconnect clears subscriptions. No polling or heartbeat. FlushSeconds defaults to 3, clamped to 2-60.
One shared pass caches each distinct topic/key and sends at most one update per changed subscription per pass.
At most 16 subscriptions per connection. Fall back on silence after ten seconds during setup.

Valheim allows only one `Register<string>` handler per name. To coexist with other consumers, a mod can observe
`ZRoutedRpc.HandleRoutedRPC` with a Harmony prefix. Check the current router, reply method hash, empty target ZDO,
local target peer, current server sender, size and outstanding ID. Save `data.m_parameters.GetPos()`, read one
string, check that it used the full package and restore the position in a finally block. Let the original run.
Discard malformed, late and incomplete results. Treat replies as display data only.

## Bounds and storage

- Use 1–32 ASCII letters, digits, underscores or hyphens for IDs and 1–64 for each prefab. Use canonical decimal
  levels without signs or leading zeros. Other prefab names are outside this schema.
- At most 16 keys per request and 2048 serialized parameter bytes including the string length. Replies contain at
  most 1024 ASCII characters. The server allows 12 attempts across all methods per connection in a ten-second
  window. Invalid, oversized, over-budget, disabled and unknown requests receive no answer.
- The handler checks the actual connection against the sender before reading the string. It consumes only the
  reserved global methods, refuses broadcasts and forwarded replies, and never lets the caller choose a reply
  method. Only the registered readers can run. There are no expressions, arbitrary field lookups or client-selected counter values.
- The server writes `<world>.<world-uid>.worldstats.tsv` beside the world on save via a temporary file and atomic
  replacement. Back up and restore it with the world. The file has a format and world header, then the exact
  level keys, totals and paired totals. Level 0 is rebuilt on load. There are no player identifiers, positions,
  inventories, messages or connection details in the counters.
- Invalid files, files over 8 MiB, arithmetic overflow and more than 32768 distinct keys including the level 0
  index stop the feature for that world until restart, preserving the previous file. Correct or move the file
  while the server is stopped. Failed writes are retried at the next world save.
