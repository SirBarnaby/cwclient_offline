<p align="center">
  <img src="assets/social-preview.png" alt="Contract Wars Offline poster: the title beside a photocopied scene of two bots aiming over a fence" width="100%" />
</p>

<h1 align="center">Contract Wars Offline</h1>

<p align="center"><em>Contract Wars on your own PC, with bots that prefire, jump-peek and complain in chat.</em></p>

<p align="center">
  <a href="#install"><img src="https://img.shields.io/badge/client-1.6797-24292f?style=flat" alt="Contract Wars client 1.6797" /></a>
  &nbsp;
  <img src="https://img.shields.io/badge/bots-up%20to%2029-24292f?style=flat" alt="Up to 29 bots" />
  &nbsp;
  <img src="https://img.shields.io/badge/split--screen-1%E2%80%934%20players-24292f?style=flat" alt="Split-screen for one to four players" />
  &nbsp;
  <img src="https://img.shields.io/badge/BepInEx-5-24292f?style=flat" alt="BepInEx 5" />
</p>

<p align="center">
  <img src="assets/storm.jpg" alt="Two bot team-mates with rifles up beside the player in a downpour on the evac map" width="100%" />
</p>

Contract Wars was a browser shooter with great guns and no offline mode. These two plugins turn the PC client into a game you can play alone or with friends on one sofa: pick a map, fill it with bots, choose the weather and go. No lobby to wait for and no opponents needed.

<p align="center"><sub><a href="#features">Features</a> · <a href="#meet-the-bots">Meet the bots</a> · <a href="#see-it-in-action">See it in action</a> · <a href="#install">Install</a> · <a href="#faq">FAQ</a> · <a href="#credits">Credits</a></sub></p>

## Features

- **Bots that play like people.** Four difficulties, or a mix of all of them, in every game mode.
- **Create your own match.** Map, mode, player slots, weather, hardcore rules and bots, all in one window in the game's own style.
- **Gun game.** 32 levels, a new gun for every kill, and a knife kill steals a level. Eight weapon paths, from *Arms Race* to *Russian Arsenal*.
- **Split-screen.** Up to four players on one PC, with gamepads, several keyboards and mice, or even one shared keyboard. Everyone has their own account, loadout and settings.
- **Rain and storms.** Puddles that mirror the world, water running off roofs, wet guns, drops on the lens, lightning and thunder.
- **Sound with weight.** Gunfire echoes off walls and hills, rooms ring by their size, and loud shots push quiet sounds into the background.
- **HDR-style lighting.** Bloom, eye adaptation, and muzzle flashes that light up the walls.
- **Blasts that leave a mess.** Explosions throw up rubble that stays for the whole match and can be kicked around.
- **Movement you can tune.** Source-style air strafing, view roll, natural walking bob and optional Tarkov-like recoil.
- **A switch for everything.** Each feature has its own setting under *Settings → CW KEX*. Turn off whatever you don't like.

## Meet the bots

They keep their names and personalities between matches, so you will start to recognise them.

- **They aim with a "mouse".** Reaction time, a flick that overshoots, a correction, recoil control. No snapping through walls: a bot acts on what it saw or heard.
- **Better bots know more tricks.** Elites prefire corners, jump-peek, counter-strafe and crouch-spam. Recruits stand still and peek the same angle twice.
- **They play the objective.** They plant, defuse, escort, hold sites, capture points and trade kills for each other.
- **They move like players.** Campers find windows and long sightlines, flankers go around, and snipers sometimes quickscope.
- **They talk.** Short, sloppy chat about things that really happened. Call one by name and it may answer.
- **They have bad days.** A tilted bot may rage-quit, a clown shoots at the sky, and someone goes AFK. One switch, *Human moments*, turns this off.

## See it in action

**A bot squad crossing the map**

<p align="center"><img src="assets/squad.gif" alt="Two bots run together past concrete barriers and an army truck" width="100%" /></p>

**Set up a match**

<p align="center"><img src="assets/create-game.png" alt="The Create Game window with map, mode, weapon path, weather, bot count, difficulty, chat and human moments" width="80%" /></p>

**A quiet moment at the lake**

<p align="center"><img src="assets/lake.jpg" alt="First-person view over a misty lake with a pine forest behind it, during a gun game" width="100%" /></p>

## Install

This repository has the plugins' source code. It does **not** include the game. You need:

- the Contract Wars PC client, version **1.6797**, with [BepInEx 5](https://github.com/BepInEx/BepInEx/releases)
- the `CW.ClientEmu` plugin from [CW.Patches](https://github.com/EFT-SDK/CW.Patches), which points the game at a local server
- [CW.Server](https://github.com/EFT-SDK/CW.Server), the community server that runs on your PC (its ready-made ZIP needs the [ASP.NET Core Runtime 9](https://dotnet.microsoft.com/download/dotnet/9.0))
- the [.NET SDK](https://dotnet.microsoft.com/download), to build the plugins

Then:

1. Download this repository (*Code → Download ZIP*) and extract it.
2. Make a [publicized](https://github.com/BepInEx/BepInEx.AssemblyPublicizer) copy of the game's `CWClient_Data\Managed\Assembly-CSharp.dll` and save it as `lib\Assembly-CSharp.dll`.
3. Build both plugins, with the path to your own game folder:

   ```powershell
   dotnet build -c Release src/CW.Kex -p:GameDir="C:\Games\cwclient"
   dotnet build -c Release src/CW.Bots -p:GameDir="C:\Games\cwclient"
   ```

4. Copy `CW.Kex.dll` and `CW.Bots.dll` from each project's `bin\Release` folder into the game's `BepInEx\plugins` folder.
5. Put the server in a `CWServer` folder inside the game folder. Copy `src\Play Contract Wars.cmd` next to `CWClient.exe`, and `src\CWServer\choose-port.ps1` into `CWServer`.
6. In `BepInEx\config\com.cw.clientemu.cfg`, set `Host = 127.0.0.1:8099`. The default is an online server, not your own PC. If the file isn't there yet, start the game once and close it.
7. Run `Play Contract Wars.cmd`. It starts the server, then the game, and closes the server when you quit.

In the main menu, click **CREATE GAME**, choose how many bots you want, and play.

> [!TIP]
> For room reverb, copy the 32-bit `phonon.dll` from [Steam Audio 4.6](https://github.com/ValveSoftware/steam-audio/releases) into `BepInEx\plugins\CWKex\`. Everything else works without it.

The optional server patch that makes the skill reset button work, the console commands and the notes for plugin authors are in the [technical guide](docs/TECHNICAL.md).

## FAQ

**Can I play this online?**  
No. It is made for matches on your own PC against a server that runs on your own PC.

**My PC is old. Will it run?**  
The base game is light. If the frame rate drops, turn off HDR, rain reflections or reverb first under *Settings → CW KEX*.

**The bots are too hard, or too easy.**  
Change *Difficulty* in the Create Game window, or tick *Mixed difficulty* for a lobby that ranges from newcomers to experts.

**Some maps are missing from the list.**  
Maps whose files are empty in the game's `Cache` folder are hidden, because they would hang on the loading screen.

**Is this an official release?**  
No. It is a fan project and isn't affiliated with the makers of Contract Wars or Escape from Tarkov.

Found a bug or have an idea? Open an [issue](https://github.com/SirBarnaby/cwclient_offline/issues).

## Credits

Contract Wars belongs to its original developers. CW Bots is built on the bots in EFT-SDK's [CW.Patches](https://github.com/EFT-SDK/CW.Patches) and has grown a lot since. The local server and the plugin that connects to it are [CW.Server](https://github.com/EFT-SDK/CW.Server) and [CW.Patches](https://github.com/EFT-SDK/CW.Patches) by EFT-SDK. The plugins run on [BepInEx](https://github.com/BepInEx/BepInEx) and [Harmony](https://github.com/pardeike/Harmony), and reverb uses Valve's [Steam Audio](https://github.com/ValveSoftware/steam-audio).

Like bots in old shooters? See [Barnabots for Max Payne 3](https://github.com/SirBarnaby/maxpayne3_barnabot).
