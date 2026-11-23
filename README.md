# CW Kex

Extras for the offline Contract Wars 1.6797 client (Unity 4.1.5, BepInEx 5) running against the local
CW.Server backend. Everything is drawn with the game's own widgets and art and has its own switch.

- **Create game.** A CREATE GAME button in the main menu opens the game's own create-server form (it
  shipped unreachable), redrawn like Settings: name, map, mode, gun game path, player slots, realism
  (hardcore), bot count, bot difficulty (recruit, regular, veteran, elite), mixed difficulty, bot chat and
  "human moments". Choices are remembered.
- **Gun game.** A mode on every deathmatch map. 32 levels, one gun each; a kill with your current gun
  moves you up and swaps the next gun into your hands where you stand. A knife kill steals a level,
  suicide or a fall costs one. First to a kill on level 32 wins; at the time limit the highest level
  wins. Eight paths: Arms Race, Classic, Marksman, Close Quarters, Russian Arsenal, NATO Arsenal,
  Reverse and Random.
- **Realism.** The create window's Realism switch is the game's own hardcore mode.
- **Source-style movement** (Settings > Game). Real velocity with friction, slightly slower
  acceleration than stock, and Half-Life air strafing. Jump, crouch, gravity, wind, fall damage and every
  speed modifier stay the game's own.
- **View roll** (Settings > Game). A small tilt when moving sideways, like `cl_rollangle`.
- **Second speaker** (Settings > Video & Audio). Pick an output device; kill streaks, XP, sonar beeps,
  banners, round-end calls and (with "Menu sounds too") menu clicks play there instead of the main mix,
  as in NFM:LIT.
- **Skill reset.** The game's own Skills reset button now works offline (server patch below), so you
  can pick your own skills; unlock-all no longer re-unlocks them.

## Layout

| Path | What |
|---|---|
| `src/CW.Kex` | The BepInEx plugin (`CW.Kex.dll`, net35, C# 7.3) |
| `src/CW.Bots` | Bot overhaul plugin (separate thread; reads `CW.Kex.KexMatch`) |
| `server/cw-server-skill-reset.patch` | Patch for EFT-SDK/CW.Server: working skill reset, unlock-all respects it |
| `lib/` | Publicized `Assembly-CSharp.dll` (made from game files, never committed) |

## Build

```
# lib/Assembly-CSharp.dll: publicize the game's CWClient_Data/Managed/Assembly-CSharp.dll
DOTNET_ROLL_FORWARD=Major dotnet build -c Release src/CW.Kex
# copy src/CW.Kex/bin/Release/CW.Kex.dll to cwclient/BepInEx/plugins/
```

`Directory.Build.props` points `GameDir` at a copy of the game's `CWClient_Data/Managed` and
`BepInEx/core`.

Server: apply the patch to a copy of EFT-SDK/CW.Server and publish
`-r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true`.
The patch retargets net8.0 because only the .NET 8 SDK was available. It also names a JSON type resolver
in `Json.SerializerOptions`: .NET 8 refuses to write some replies without one (the profile load failed with
`InvalidOperationException`), where .NET 9 fills it in.

## Self-test

Create `BepInEx/config/kex-selftest.flag` (or start `CWClient.exe -kexselftest`). The game then signs in
the way the Sign In button does, with the e-mail it remembered (the local server keys accounts by e-mail),
screenshots the menu and both Settings tabs, hosts a gun game with five bots, spawns, forces a level-up
swap, plays 30 seconds and quits. Results: `BepInEx/kex-selftest/report.txt` and PNGs; earlier runs move
to `BepInEx/kex-selftest-runs/<time>/` (ten kept). Game errors are copied into `LogOutput.log`, and every
step has a time limit, so an unattended run always ends.

Other plugins can add steps that run in the same match, before it quits, through
`BepInEx/config/kex-selftest-extra.txt` (kept between runs), one per line: `console <line>`,
`wait <seconds>`, `shot <name>`, `players`, `log <text>`; `#` starts a comment.

## For other plugins

`CW.Kex.KexMatch`: `Mode` (-1 not hosting, 0-3 game modes, 100 gun game), `IsGunGame`, `Realism`,
`GunLevel(id)`, `GunWeapon(level)`, `GunGamePreset`, `BotCount`, `BotDifficulty`, `BotMixed`,
events `MatchStarted` and `GunLevelChanged(Action<int,int,int>: id, old, new)`.
The create window applies bots through `CW.Bots.BotsApi` (Count, Difficulty, Mixed, Chat, Antics, Apply)
and falls back to the `bots` / `botskill` console commands.
