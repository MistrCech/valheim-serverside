# Sarkastic.gg Dedicated Simulation

![version: 1.37.0](https://img.shields.io/badge/version-1.37.0-3b6e8f?style=flat-square)  ![players: vanilla clients](https://img.shields.io/badge/players-vanilla%20clients-4f7a4a?style=flat-square)  ![Valheim: 1.0.32](https://img.shields.io/badge/Valheim-1.0.32-7a5c2e?style=flat-square)  ![BepInEx: 5.4.2351](https://img.shields.io/badge/BepInEx-5.4.2351-5b5f66?style=flat-square)  ![license: MIT (own code)](https://img.shields.io/badge/license-MIT%20%28own%20code%29-5b5f66?style=flat-square)

[Source code](https://github.com/MistrCech/valheim-serverside)  ·  [Report a bug](https://github.com/MistrCech/valheim-serverside/issues/new)  ·  [Changelog](https://github.com/MistrCech/valheim-serverside/blob/main/CHANGELOG.md)  ·  [Every feature in full](https://github.com/MistrCech/valheim-serverside/blob/main/docs/FEATURES.md)  ·  [Every setting](https://github.com/MistrCech/valheim-serverside/blob/main/docs/CONFIGURATION.md)  ·  [Resource Regrowth](https://thunderstore.io/c/valheim/p/Sarkastic_gg/Resource_Regrowth/)

[![Join us on Discord](https://img.shields.io/badge/Join_us_on-Discord-5865F2?style=for-the-badge&logo=discord&logoColor=white)](https://discord.sarkastic.gg)  [![Support us on Patreon](https://img.shields.io/badge/Support_us_on-Patreon-FF424D?style=for-the-badge&logo=patreon&logoColor=white)](https://www.patreon.com/sarkasticgamingservers)

> **Fork of [Serverside Simulations](https://github.com/ddormer/valheim-serverside)** by ddormer, which is no longer maintained as of 2026, renamed at the original authors' request. Updated for Valheim 1.0, building on [ddormer/valheim-serverside#118](https://github.com/ddormer/valheim-serverside/pull/118) by @mreastman.

The dedicated server simulates the world — monsters, physics, ships without a driver — instead of handing each area to whichever player got there first. **Server-side only: players keep vanilla clients.**

Runs on Valheim **1.0.32**. A startup check warns when a vanilla method the mod uses has changed in a game update; if the core patches cannot be applied, the mod removes itself and the server runs vanilla.

Companion plugin: [Resource Regrowth](https://github.com/MistrCech/valheim-resource-regrowth) ([Thunderstore](https://thunderstore.io/c/valheim/p/Sarkastic_gg/Resource_Regrowth/)) brings back surtling cores, chest loot, creatures and whole zones in areas left alone; the two are made to run together.

## Why, compared to vanilla

In vanilla, the first player to enter an area owns it: their game runs the monster AI and physics there, and everyone else nearby sees that area through them. If that player has a poor connection or a slow PC, everyone around suffers — monsters jump around, hits land late — and updates travel from each player to the server, on to the owner and back.

With this mod the server owns and simulates those areas:

- Each player depends only on their own connection to the server, not on someone else's.
- Clients no longer run AI and physics for the areas they would have owned, which helps slower PCs.
- Ships are handed to their driver, so steering has no round trip.

What it costs:

- The server needs more CPU, RAM and upload than a vanilla server.
- A player alone in an area now has their round trip to the server where vanilla would have had none. With a nearby server this is rarely noticeable.

Measurements from one server are in [docs/FEATURES.md](https://github.com/MistrCech/valheim-serverside/blob/main/docs/FEATURES.md#observed-on-one-server).

## What it does

On by default:

- **Server-side simulation** of the zones around every player, on Valheim 1.0.
- **Fixes for the dedicated server:** a memory leak in location prefabs, player changes that the save skipped, teleported players left behind as ghosts, fireplaces that never choked on smoke, and the 1.0 errors with ship sails, the Frost Foundry and leviathans.
- **Smoother server frames:** world updates reach every player at a steady interval, one slow frame does not make the next one slow, new zones are generated one per tick, and Unity's idle job worker threads are capped.
- **Server-side networking limits** from BetterNetworking, with a per-player log of how often they are reached.
- **Commands on the server console**, for panels that write to standard input: `save`, `stop`, `players`, `tp`, `give`, `spawn`, `heal`, `broadcast`, `event`, and the game's own `kick` and `ban`.

Off until you switch them on. A server that changes no setting gets only the list above:

| Feature | Switch | What it does |
|---|---|---|
| [Character guard](https://github.com/MistrCech/valheim-serverside/blob/main/docs/FEATURES.md#character-guard) | `[CharacterGuard] Enabled` | Checks the characters players join with: one this world has not seen must be fresh, and a known one that comes back changed was played elsewhere. Logs, or kicks. |
| [Item ledger](https://github.com/MistrCech/valheim-serverside/blob/main/docs/FEATURES.md#item-ledger) | `[ItemLedger] Mode` | An account per character of the items that lock progress. Items that came from another world are logged, or taken away. |
| [Night spawn guard](https://github.com/MistrCech/valheim-serverside/blob/main/docs/FEATURES.md#night-spawn-guard) | `[NightSpawnGuard] Enabled` | Holds back the spawns that come with boss progress around players who have not got that far themselves. |
| [Guardian stones](https://github.com/MistrCech/valheim-serverside/blob/main/docs/FEATURES.md#guardian-stones) | `[GuardianStones] Enabled` | A boss's power only for players who have beaten that boss themselves. |
| [Location icons](https://github.com/MistrCech/valheim-serverside/blob/main/docs/FEATURES.md#location-icons) | `[LocationIcons] Enabled` | Map icons of traders and other locations only for players who have found the place themselves. |
| [Portal lock](https://github.com/MistrCech/valheim-serverside/blob/main/docs/PORTALLOCK.md) | `[PortalLock] Enabled` | A pair of portals used only by its builders, or by the players on the ward over it. A name starting with `*` is open to everyone. |
| [Ward guard](https://github.com/MistrCech/valheim-serverside/blob/main/docs/WARDGUARD.md) | `[WardGuard] Enabled` | The game's ward enforced by the server: where a ward covers a place, only its owner and the players on its list may hit, take down, open or use what stands there. |
| [Base decay](https://github.com/MistrCech/valheim-serverside/blob/main/docs/DECAY.md) | `[Decay] Mode` | Takes down what players built once they have stayed away long enough (3 to 14 days, by how the base is protected). Players are warned; a dry run comes first. |
| [Anti-cheat](https://github.com/MistrCech/valheim-serverside/blob/main/docs/ANTICHEAT.md) | `[AntiCheat] Enabled` | Takes away what the unmodified game cannot make (planted ore, pieces in someone else's ward, oversized stacks, the fields of admin hammers) and by default kicks the player. It sees only what a cheat leaves in the world; [what 65 mods leave](https://github.com/MistrCech/valheim-serverside/blob/main/docs/MODS.md). |
| [Fire control](https://github.com/MistrCech/valheim-serverside/blob/main/docs/FIRECONTROL.md) | `[FireControl] Enabled` | Limits how far fire spreads from its source. |
| [Dvergr trade](https://github.com/MistrCech/valheim-serverside/blob/main/docs/DVERGRTRADE.md) | `[DvergrTrade] Enabled` | A chest and a sign at each dvergr ward: goods for what a player puts in, or the camp's ward switched off for some hours. |
| [Death log](https://github.com/MistrCech/valheim-serverside/blob/main/docs/DEATHLOG.md) | `[DeathLog] Enabled` | One JSON line per player death, with its cause, for a bot to post. |
| [Activity log](https://github.com/MistrCech/valheim-serverside/blob/main/docs/ACTIVITYLOG.md) | `[ActivityLog] Enabled` | One JSON line per thing a player does, as far as the server sees it; one file per day. |
| [RPC census](https://github.com/MistrCech/valheim-serverside/blob/main/docs/FEATURES.md#rpc-census) | `[RpcCensus] Enabled` | Notes which mods' calls players' games send. Nothing is blocked. |
| [Web map](https://github.com/MistrCech/valheim-serverside/blob/main/docs/WEBMAP.md) | `[WebMap] Enabled` | Writes the files of a map feed, which you serve and draw yourself. Nothing is sent anywhere. |
| [Processor placement](https://github.com/MistrCech/valheim-serverside/blob/main/docs/CONFIGURATION.md) | `[Server] CpuAffinity`, `ProcessPriority` | Pins the server to one chiplet of an AMD EPYC or Ryzen, or to processors you name, and raises its priority. |
| [More players](https://github.com/MistrCech/valheim-serverside/blob/main/docs/CONFIGURATION.md) | `[Server] MaxPlayers` | More than the game's 10 players at once. |
| [Public server with no password](https://github.com/MistrCech/valheim-serverside/blob/main/docs/CONFIGURATION.md) | `[Server] PublicWithoutPassword` | Lets a public server start with an empty password, listed with no lock. |

Each of these is described in full, with what it cannot do, in [docs/FEATURES.md](https://github.com/MistrCech/valheim-serverside/blob/main/docs/FEATURES.md); how they were tested is in [docs/TESTS.md](https://github.com/MistrCech/valheim-serverside/blob/main/docs/TESTS.md).

## What it touches on the server

- **Files:** its config, and for the features that are on, logs and state files next to the world's save (`<world>.guard.log`, `<world>.deaths.log` and the like).
- **Network:** it opens no connection of its own and sends nothing anywhere. It talks to players only through the game's own networking.
- **Operating system:** with `CpuAffinity` or `ProcessPriority` set, it calls the system's own functions for processor affinity and priority. On Windows the game's argument parser is given the command line as Windows splits it, because Unity drops an empty argument such as `-password ""`; no value is ever logged.
- **Console:** it reads standard input for the commands above (`[Server] ConsoleCommands`).

## Installation

1. Install [BepInExPack_Valheim](https://thunderstore.io/c/valheim/p/denikson/BepInExPack_Valheim/) 5.4.2350 or newer on the dedicated server.
2. Copy `SarkasticGG_Dedicated_Simulation.dll` from the [latest release](https://github.com/MistrCech/valheim-serverside/releases/latest) into `BepInEx/plugins/`.
3. Back up the world and restart the server. `BepInEx/LogOutput.log` should show `Sarkastic.gg Dedicated Simulation installed` and `Vanilla drift check passed`.

Clients need nothing.

**Upgrading from Serverside Simulations:** delete `Serverside_Simulations.dll`. Both use the same plugin GUID, so only one can load; the config file `MVP.Valheim_Serverside_Simulations.cfg` carries over.

**Do not also run BetterNetworking on the server:** its server-side limits are built in.

## Configuration

`BepInEx/config/MVP.Valheim_Serverside_Simulations.cfg`, read at startup. Every setting with its default is in [docs/CONFIGURATION.md](https://github.com/MistrCech/valheim-serverside/blob/main/docs/CONFIGURATION.md), and the config file itself carries a description of each.

## Hosting notes

- **After a game update**, look for `Vanilla ... changed` warnings in the log, and keep world backups.
- **On a shared host with a chiplet CPU** (AMD EPYC, Ryzen), `CpuAffinity = auto` keeps the server on one die, the one least busy when it starts; other servers on the host are not pinned and may still use it. Each server measures for itself, so two started in the same second can pick the same die.
- Running under AMP (CubeCoders)? Settings and pitfalls (Sleep mode, stop without save, console commands) are in [MistrCech/amp-valheim-bepinex](https://github.com/MistrCech/amp-valheim-bepinex).

## Caveats

- Only runs on dedicated servers.
- Uses considerably more server resources than vanilla; a weak CPU or little RAM may make play worse, not better.
- Disable the mod when using the `optterrain` command.
- On its own it does not prevent cheating or client manipulation; the optional guards catch only what their descriptions say.
- Game updates can break it in unexpected ways; back up characters and worlds before updating.

## How it works

Ordinarily, to keep server resource usage low, the Valheim server hands off simulation of an area to the first client that enters it. This mod makes terrain, monsters and other objects that are normally created and owned by clients be created on — and thus owned and simulated by — the server, around every connected player.

#### For mod developers - compatibility

This mod keeps the plugin GUID of Serverside Simulations, `MVP.Valheim_Serverside_Simulations`, so existing checks for it keep working.

If your mod changes the simulation or behaviour of the world, it has to be able to run on the dedicated server:
- `Player.m_localPlayer` is always `null` on a dedicated server; check for it.
- On a dedicated server, `ZNet.instance.GetReferencePosition()` returns a position outside of the world, unrelated to any player.
- Graphics or HUD code should be behind a `ZNet.instance.IsDedicated()` check if it can run on the server.

## Credits

- **Serverside Simulations** by ddormer and its contributors: this is a fork, and the simulation itself -- the zones around players loaded and simulated on the server, the configuration and the feature framework -- is their work. The original is at [ddormer/valheim-serverside](https://github.com/ddormer/valheim-serverside) and on Thunderstore as `mvp/Serverside_Simulations`.
- **@mreastman**: the port to Valheim 1.0 ([ddormer/valheim-serverside#118](https://github.com/ddormer/valheim-serverside/pull/118)) this fork builds on.
- **@Merl**: found why the frame rate patch broke on Valheim 1.0.14 ([#1](https://github.com/MistrCech/valheim-serverside/pull/1)); the refresh rate idea is in 1.11.0.
- **BetterNetworking**: the server-side network limits are its idea.

## License

Our own work is MIT, see [LICENSE](https://github.com/MistrCech/valheim-serverside/blob/main/LICENSE). A few files carry code from Serverside Simulations by ddormer, which has no licence; that code is not covered, see [NOTICE.md](https://github.com/MistrCech/valheim-serverside/blob/main/NOTICE.md).

## Building

Create `src/Environment.props` pointing at a Valheim dedicated server install that has BepInEx:

```
<?xml version="1.0" encoding="utf-8"?>
<Project ToolsVersion="Current" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
  <PropertyGroup>
    <!-- Needs to be your path to the base Valheim dedicated server folder -->
    <VALHEIM_DEDI_INSTALL>E:\SteamLibrary\steamapps\common\Valheim dedicated server</VALHEIM_DEDI_INSTALL>
  </PropertyGroup>
</Project>
```

Then, from the repository root (Windows or Linux, tested with .NET SDK 10):

```
dotnet build src/Valheim_Serverside/Serverside_Simulations.csproj -c Release -p:SolutionDir=<repository root>/
```

The DLL ends up in `bin/Release/`. `SolutionDir` is needed when building the project on its own; building `Valheim_Serverside.sln` sets it.
