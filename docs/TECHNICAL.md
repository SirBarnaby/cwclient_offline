# Technical guide: CW Kex and CW Bots

Every feature in detail, the console commands, building, self-tests and the interface for other plugins.
New here? Start with the [README](../README.md).

Extras for the offline Contract Wars 1.6797 client (Unity 4.1.5, BepInEx 5) running against the local
CW.Server backend. Everything is drawn with the game's own widgets and art and has its own switch.

- **Create game.** A CREATE GAME button in the main menu opens the game's own create-server form (it
  shipped unreachable), redrawn like Settings: name, map, mode, gun game path, player slots, realism
  (hardcore), weather, bot count, bot difficulty (recruit, regular, veteran, elite), mixed difficulty, bot
  accounts (how far along their guns, skills and armour are), bot chat and "human moments". Choices are
  remembered.
- **Gun game.** A mode on every deathmatch map. 32 levels, one gun each, from the easiest gun to get a
  kill with to the hardest; a kill with your current gun moves you up. The old gun is holstered and the
  next one drawn where you stand, and your aim is kept across the change. Optional two kills per gun. A
  knife kill steals a level, suicide or a fall costs one. First to a kill on level 32 wins; at the time
  limit the highest level wins. Eight paths: Arms Race, Classic, Marksman, Close Quarters, Russian
  Arsenal, NATO Arsenal, Reverse and Random.
- **Realism.** The create window's Realism switch is the game's own hardcore mode.
- **Source-style movement.** Real velocity with friction, slightly slower acceleration than stock, and
  Half-Life air strafing. Your feet stay on the ground down slopes and steps, and crouching glides the
  view down instead of snapping. Jump, gravity, wind, fall damage and every speed modifier stay the
  game's own.
- **View roll.** A small tilt when moving sideways, like `cl_rollangle`.
- **Jump and landing bob.** Legs push off with a small dip, and a landing sinks the view by how fast
  you came down, then springs back: a hop off a crate barely nods, a two-storey drop thumps. One
  slider (0-200%) scales it and the game's own jump and fall curves.
- **Human walking bob.** In place of the game's boat-like sway, the view follows the gait as in Squad:
  lowest as each heel strikes and caught by the neck, swaying toward the standing leg once a stride,
  eyes holding their target, and the gun hanging from the arms in a loose figure of eight, lagging
  the head. Walking is gentle, a sprint heavier; crouching and aiming steady it. "Walking bob" picks
  Human or the game's own; a strength slider (0-200%) sits under it.
- **Tarkov recoil (0.12).** A switch for recoil the way Escape from Tarkov played it around patch 0.12:
  each shot kicks the gun up and a little to the side and back into the shoulder, the view follows part
  of the way, and the gun settles back toward where you aimed. Full auto climbs, then holds a band. The
  bullets go where the gun points; nothing of the game's own recoil is left under it (its growing
  spread is off, and the kick baked into each gun's fire animation is held still while the bolt and
  hands still move).
  Built from what is publicly known of 0.12 and tuned by feel; nothing is read from Tarkov. A strength
  slider (50-150%) sits under it.
- **Second speaker.** Pick an output device; kill streaks, kill and XP sounds, sonar beeps, banners,
  round-end calls and (with "Menu sounds too") menu clicks play there instead of the main mix, as in
  NFM:LIT. The log says once per session whether routed sounds reach it.
- **Steam Audio reverb.** Rooms ring the way their size and walls say: Steam Audio traces the map's own
  collision geometry, gunfire indoors rings hard, and sounds behind a wall lose their highs. Reverb
  and the indoor gunfire ring each go up to 400%. Needs `phonon.dll` (Steam Audio 4.6, the 32-bit
  build) in `BepInEx/plugins/CWKex/`.
- **Gunfire carries far.** A shot is heard several times further than the game's hearing radius,
  still a hard crack at a few hundred metres but dulled by the air (the highs go with distance).
- **Gunfire echoes.** A ray fan from your ear finds the walls, hillsides and stands of trees around
  you; every shot and blast comes back off each one the shot can reach, later by the extra way the
  sound travelled, duller for the longer path and from that side (trees smear the echo, walls clap it
  back), and in open country a rolling tail stands in for the land further out. Far gunfire is mostly
  echo. Its own switch, level (up to 400%) and tail length (how long gunfire rolls on over open
  country, up to 300%) under Sound > GUNFIRE.
- **Audio HDR.** A loudness window like Battlefield's: right after your shot (or a blast) the quiet
  world (wind, rain, footsteps, reloads, far voices) is gone and fades back in over about 2.5 s,
  longer after a louder bang; many guns at once add up, so a heavy firefight is a choir of guns until
  it stops. Strength (up to 200%), how many decibels are heard at once (a narrower window drops more)
  and recovery time (up to 10 s) under Sound > GUNFIRE. It only lowers each sound's volume: the
  quiet world gets quieter but never muddier (the muffled sound is the grenade's alone), and it
  does not depend on Unity running filters on the game's sounds. The game's grenade muffle can no
  longer stick: a muffle left on from an earlier match or past its time is opened (and logged).
- **Weather.** Clear, rain or storm, picked in the create game window. A heavy downpour in the
  manner of Driveclub: dense streaks that blur close to the eye and stop at roofs, splash crowns
  where they land, spray that greys out the distance, drops that run down the lens and bend the
  picture, wet and misty maps, rain that sounds duller indoors, and in a storm wind, lightning and thunder.
  The world reacts: puddles stand on flat and bumpy open ground and mirror the sky, walls, trees and
  players, rippling in the rain (Settings > Weather > Reflections in puddles); water runs down walls
  that face the sky, pours off roof edges and ledges and drips; footsteps splash, more so in a puddle.
  The gun in your hands gets a wet film and gathers beads of every size that catch the sky; water
  comes down its sides in runs that leave wet lines, and a drop gathers under the muzzle, hangs and falls.
- **HDR.** Brighter-than-white light with a filmic tone curve, bloom and eye adaptation; gunfire and
  explosions light the walls around them; the sun glows and hides behind buildings. This is rendering
  inside the game: the game's Direct3D 9 cannot send an HDR10 signal to the monitor.
- **PhysX effects.** Blasts tear the ground up into lumps, stones and gravel coloured like it, with
  embers that glow and cool as they fall; the rubble stays for the rest of the match, the next blast
  throws it about again, walking through it kicks it aside and bullets make it jump. Bullets knock
  chips off what they hit (sparks off dark metal). On the PhysX the engine already runs (2.8, on the
  CPU); the oldest pieces out of sight are reused, so the cost has a ceiling. The game's own shell
  casings are left to the game.
- **Smooth hosting.** Hosting alone with bots, your own view of the match is updated 30 times a second
  instead of 10 and shown sooner, and the bots are no longer each sent the whole match ten times a second.
- **Split-screen.** Up to four players on this PC, each with a part of the screen, the game's own HUD,
  rain and HDR of their own and, if wanted, their own speaker. Bots fill the rest of the lobby.
- **Four players in the main menu.** Four player tabs stand above the weapon-set tabs. Each tab is a
  whole player with an account of their own on the game server, so weapons, weapon tasks, armour,
  skills, sets, nick and the keys on the CONTROLS tab are that player's. In split-screen each player
  spawns with what their tab shows. Matches are hosted as player one.
- **Controls for each player.** Any player can have the keyboard and mouse or one of four gamepads,
  with their own turn speed, invert and button layout. Player one can play on a gamepad. Without
  gamepads, one keyboard and one mouse seat three: W A S D with Y G H J to look, the arrows with the
  number pad to look, and the mouse alone. With more keyboards and mice plugged in, each player can
  have a keyboard and mouse of their own.
- **One settings page.** A CW KEX button in Settings opens every switch above in groups: Gun game,
  Movement, Sound, Weather, HDR, PhysX effects, Split-screen, Player controls.
- **Starts every time.** `Play Contract Wars.cmd` starts the local server, then the game. When Windows has
  reserved the server's port for its virtual machines (Hyper-V, WSL), the server moves to the next free
  port and the game follows (`CWServer\choose-port.ps1`). A start that comes up as a tiny window, or as
  a window as large as the desktop, is put back to the size and full screen you chose.
- **Skill reset.** The game's own Skills reset button now works offline (server patch below), so you
  can pick your own skills; unlock-all no longer re-unlocks them.

## Bots (CW.Bots 3.4)

A separate plugin that replaces the stock bots with players who feel like a real public server.

- **People, not bots.** Every bot has a name, a mild personality and a skill level, kept in a roster
  between sessions. Difficulty is recruit, regular, veteran or elite; **mixed** fills the lobby from
  newcomers to elites around the chosen level, like a real server. Now and then a few join as a clan.
- **Skill is how they play.** The aim gap between levels is narrow. Better bots know more moves and use
  them at the right time: strafing and crouching in a fight, spraying through thin cover, jumping
  corners, prefiring a spot they heard, crouch-spam from the best. Weaker bots stand still, peek the same
  angle twice and, very rarely, let a shot go by accident.
- **Accounts.** Separate from skill: low accounts carry plain guns and few skills, high ones tuned guns
  and more skills, the oldest W-task guns and FORT armour.
- **Mouse aim.** Aim moves like a hand on a mouse: a reaction delay after first sight, a fast flick
  that overshoots and settles, tracking with lag, recoil pulled down by skill, taps and counter-strafes.
  Up close and at middle range they hold the trigger until the target drops or the magazine is empty;
  only at range do they fire bursts. Nobody snaps through walls; they react to what they saw or heard.
- **Off open ground.** Caught in the open, the ones who know better get to cover a few steps away,
  shooting as they go, and fight from beside it: up from low cover to shoot, or out from a wall and
  back in, sometimes from the other side. Arriving somewhere open, they step over to cover to look
  around. Routes avoid wide open ground when an enemy is about.
- **Moves people make.** Some lives go round the edge of the map; machine gunners run with the pistol
  out between fights; after a kill some move to a new spot; team-mates go straight for the trade, some
  go round to flank while a team-mate has the enemy busy, snipers may quickscope, and a dry magazine
  gets a "reloading" call.
- **Far goals on big maps.** A route across lighthouse, interchange or evac2 is worked out over a few
  frames instead of being given up on, so a bot sent to a far capture point goes there. A bot that
  slips out of the map starts again on real spawn ground, and one that spawns in a room the walk map
  has no way out of (lighthouse's bear base) steps outside while nobody is looking. Stretches of the
  walk map the bake linked one way only (on lighthouse, evac and interchange) get their way back on load.
  Places under water (the bottom of a lake or river, deeper than wading) are left off the walk map,
  so bots go round the water instead of walking along its bed.
- **Camping spots.** Each map gets its own corners, windows, ledges and long sightlines, found once
  and remembered. Campers, snipers and lurkers pick the ones that suit them; pushers stay on the move.
- **Plays the mode.** Deathmatch roams and hunts sounds; Team Elimination trades and holds; Target
  Designation has a planter, escorts, site holds, retakes and defuses; Tactical Conquest splits for
  points; gun game rushes when behind. Grenades follow a real arc; bots break to cover to reload.
- **Chat and radio.** Quiet, like a real public server: a line only about something that happened (a
  kill, a death, a close round, a streak), with typos and slang, answers when you talk to them by name,
  and radio calls that teammates answer and follow.
- **Human moments.** A tilted bot crashes out and may rage quit, a clown jumps around, shoots the sky
  or teabags, someone goes afk for a bit. Off with one switch.

Console: `bots <n|off|status>`, `botskill <0-3> [mixed]`, `botmix`, `botchat`, `botantics`,
`botlevel`, `botpersonality`, `botmoves`, `botroster`, `botspots [rebake]`, `botkits [reroll]`,
`navbake`, `navinfo`, `navforget`, `navdraw`, `botdebug`, `botperf`, `split <1-4>`, `botreport`
(per-bot stats to `BepInEx/cw_bots_report.txt`), `botcam [seconds]` (films a bot from behind into
`BepInEx/kex-selftest/`). Settings live in `com.cw.bots.cfg`.

Bot self-test: put one run per line in `BepInEx/config/cw-bots-selftest.txt`, for example
`mode=2 bots=9 difficulty=2 mixed=1 seconds=180` (mode 0 deathmatch, 1 team elimination, 2 target
designation, 3 tactical conquest, 100 gun game). One launch signs in, hosts each run through the create
window, checks the bots (joined, moved, fought, talked, human-like first shot, no flicks, mode play),
leaves to the menu and takes the next line, then quits. Results in `BepInEx/cw-bots-selftest/`. The game
must run elevated, as its manifest asks.

## Layout

| Path | What |
|---|---|
| `src/CW.Kex` | The BepInEx plugin (`CW.Kex.dll`, net35, C# 7.3) |
| `src/CW.Bots` | Bot overhaul plugin (`CW.Bots.dll`, net35; game reached only by reflection, reads `CW.Kex.KexMatch`) |
| `src/CW.Kex/Fx` | Weather, HDR, reverb, debris: engine only, no game types; `FxHost` is the one door in |
| `tests/CW.Bots.Tests` | xunit tests for the Unity-free bot brain (`src/CW.Bots/Core`), net8 |
| `tests/CW.Kex.Fx.Tests` | xunit tests for the reverb against the real Steam Audio library, the audio HDR window and the echo line |
| `tests/CW.Kex.Typecheck` | Compiles the effects against a stand-in engine, for machines without the game |
| `src/Play Contract Wars.cmd`, `src/CWServer/choose-port.ps1` | The launcher in the game folder and its port picker (into `CWServer\`) |
| `server/cw-server-skill-reset.patch` | Patch for EFT-SDK/CW.Server: working skill reset, unlock-all respects it |
| `lib/` | Publicized `Assembly-CSharp.dll` (made from game files, never committed) |

## Build

```
# lib/Assembly-CSharp.dll: publicize the game's CWClient_Data/Managed/Assembly-CSharp.dll
DOTNET_ROLL_FORWARD=Major dotnet build -c Release src/CW.Kex
DOTNET_ROLL_FORWARD=Major dotnet build -c Release src/CW.Bots    # needs no lib/
dotnet test tests/CW.Bots.Tests
dotnet test tests/CW.Kex.Fx.Tests -p:SteamAudioLib=<path to libphonon.so or phonon.dll>
# copy src/*/bin/Release/*.dll to cwclient/BepInEx/plugins/
# Steam Audio: copy the SDK's lib/windows-x86/phonon.dll to cwclient/BepInEx/plugins/CWKex/
```

Pass `-p:GameDir=<cwclient folder>` to build against another copy of the game.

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
`GunLevel(id)`, `GunWeapon(id)`, `GunGamePreset`, `GunGameLevels`, `GunKillsPerLevel`, `Weather`,
`BotCount`, `BotDifficulty`, `BotMixed`, `SplitListener(player, ear)`, `SeatTaken(player, serverPlayer)`,
`SeatLeft(player, serverPlayer)`, `SeatHud(player, view, numbers, texts)`, events `MatchStarted` and
`GunLevelChanged(Action<int,int,int>: id, old, new)`.
CW.Bots owns the split-screen soldiers and devices: `BotsApi.GetPlayer/SetPlayer(player, name, value)`
(Device, LookSpeed, InvertLook, AimSlowdown, PadLayout), `KeyboardPlayer`, `InputDevices`,
`ForgetInputDevices()`, `KeySet(device)`, `SetSeatKit(...)`,
`SetPlayerBinds(player, binds)`.
The create window and the settings page drive bots through `CW.Bots.BotsApi` (Count, Difficulty, Mixed,
GameLevel, Personality, ClanChance, KeepItClose, Chat, Antics, the Split properties, Apply) and fall back
to the console commands.
