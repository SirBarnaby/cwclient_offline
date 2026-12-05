using BepInEx.Configuration;

namespace CW.Kex
{
    /// <summary>All saved switches and last-used choices, in BepInEx\config\com.cw.kex.cfg.</summary>
    internal static class KexConfig
    {
        internal static ConfigFile File;

        // Create game window: remembered between sessions.
        internal static ConfigEntry<string> ServerName;
        internal static ConfigEntry<int> Map;
        internal static ConfigEntry<int> Mode;
        internal static ConfigEntry<string> GunPreset;
        internal static ConfigEntry<int> MaxPlayers;
        internal static ConfigEntry<bool> Realism;
        internal static ConfigEntry<int> BotCount;
        internal static ConfigEntry<int> BotDifficulty;
        internal static ConfigEntry<bool> BotMixed;
        internal static ConfigEntry<bool> BotChat;
        internal static ConfigEntry<bool> BotAntics;
        internal static ConfigEntry<string> BotGameLevel;
        internal static ConfigEntry<string> Weather;
        private static ConfigEntry<int> _defaultsVersion;

        // Gun game rules.
        internal static ConfigEntry<bool> GunKnifeSteals;
        internal static ConfigEntry<bool> GunSuicideDemotes;
        internal static ConfigEntry<int> GunTimeLimitMinutes;
        internal static ConfigEntry<bool> GunTwoKills;
        internal static ConfigEntry<bool> GunHolster;

        // Hosting (Settings > CW Kex > Movement).
        internal static ConfigEntry<bool> SmoothHosting;
        internal static ConfigEntry<int> HostUpdateRate;

        // Movement (Settings > Game).
        internal static ConfigEntry<bool> SourceMovement;
        internal static ConfigEntry<bool> ViewRoll;
        internal static ConfigEntry<float> ViewRollAngle;
        internal static ConfigEntry<float> ViewRollSpeed;
        internal static ConfigEntry<float> Accelerate;
        internal static ConfigEntry<float> AirAccelerate;
        internal static ConfigEntry<float> AirSpeedCap;
        internal static ConfigEntry<float> Friction;
        internal static ConfigEntry<float> StopSpeed;
        internal static ConfigEntry<float> MaxAirSpeedMultiplier;
        internal static ConfigEntry<bool> GroundStick;
        internal static ConfigEntry<float> StickHeight;
        internal static ConfigEntry<bool> SmoothCrouch;
        internal static ConfigEntry<float> CrouchTime;
        internal static ConfigEntry<bool> LenientJump;
        internal static ConfigEntry<float> JumpBob;
        internal static ConfigEntry<int> ViewBobStyle;
        internal static ConfigEntry<float> ViewBobAmount;
        internal static ConfigEntry<bool> TarkovRecoil;
        internal static ConfigEntry<float> TarkovRecoilStrength;

        // Second speaker (Settings > Video & Audio).
        internal static ConfigEntry<string> SecondSpeakerDevice;
        internal static ConfigEntry<int> SecondSpeakerPlays;
        internal static ConfigEntry<float> SecondSpeakerVolume;

        // The four players of this PC (their tabs in the main menu).
        internal static readonly ConfigEntry<int>[] PlayerUser = new ConfigEntry<int>[4];
        internal static readonly ConfigEntry<string>[] PlayerKit = new ConfigEntry<string>[4];

        // Sound (Settings > CW Kex > Sound).
        internal static ConfigEntry<bool> SteamAudio;
        internal static ConfigEntry<float> ReverbAmount;
        internal static ConfigEntry<float> GunfireRing;
        internal static ConfigEntry<bool> FarGunfire;
        internal static ConfigEntry<bool> ReverbTrace;
        internal static ConfigEntry<int> ReverbRays;
        internal static ConfigEntry<bool> MuffleBehindWalls;
        internal static ConfigEntry<bool> ReverbPerSound;
        internal static ConfigEntry<float> AudioHdr;
        internal static ConfigEntry<float> HdrRecovery;
        internal static ConfigEntry<bool> GunfireEchoes;
        internal static ConfigEntry<float> EchoLevel;
        internal static ConfigEntry<float> EchoTail;
        internal static ConfigEntry<float> HdrRange;

        // Weather, HDR and PhysX effects (Settings > CW Kex > Graphics).
        internal static ConfigEntry<int> RainQuality;
        internal static ConfigEntry<bool> ScreenDrops;
        internal static ConfigEntry<bool> WetSurfaces;
        internal static ConfigEntry<bool> PuddleReflections;
        internal static ConfigEntry<float> WeatherVolume;
        internal static ConfigEntry<bool> Hdr;
        internal static ConfigEntry<float> HdrSun;
        internal static ConfigEntry<bool> HdrEyeAdaptation;
        internal static ConfigEntry<float> HdrExposure;
        internal static ConfigEntry<float> HdrBloom;
        internal static ConfigEntry<bool> HdrMuzzleFlash;
        internal static ConfigEntry<bool> HdrSunGlow;
        internal static ConfigEntry<int> PhysXEffects;

        // Renderer and HDR display (Settings > CW Kex > Display).
        internal static ConfigEntry<string> Renderer;
        internal static ConfigEntry<int> HdrDisplay;
        internal static ConfigEntry<int> HdrPeak;
        internal static ConfigEntry<int> HdrPaperWhite;
        internal static ConfigEntry<int> HdrUi;

        // Split-screen: an output of their own for players two to four (the rest of split-screen is CW.Bots').
        internal static ConfigEntry<string> SplitSpeaker2;
        internal static ConfigEntry<string> SplitSpeaker3;
        internal static ConfigEntry<string> SplitSpeaker4;

        // Split screen (Settings > CW Kex > Players): one copy of the game for each player.
        internal static ConfigEntry<int> CouchPlayers;
        internal static ConfigEntry<bool> CouchStacked;
        internal static ConfigEntry<bool> CouchLighter;
        internal static ConfigEntry<bool> CouchFairPace;
        internal static readonly ConfigEntry<string>[] CouchKeyboard = new ConfigEntry<string>[4];
        internal static readonly ConfigEntry<string>[] CouchMouse = new ConfigEntry<string>[4];
        internal static readonly ConfigEntry<int>[] CouchPad = new ConfigEntry<int>[4];
        internal static ConfigEntry<string> CouchRestoreScreen;
        internal static ConfigEntry<bool> CouchKeepFocus;

        // Unattended test runs.
        internal static ConfigEntry<bool> SelfTestHideWindow;

        internal static void Bind(ConfigFile cfg)
        {
            File = cfg;
            const string sc = "Create game";
            ServerName = cfg.Bind(sc, "Name", string.Empty, "Server name; empty uses \"<nick>'s game\".");
            Map = cfg.Bind(sc, "Map", 0, "Map index (Globals.maps).");
            Mode = cfg.Bind(sc, "Mode", 0, "0 Deathmatch, 1 Team Elimination, 2 Target Designation, 3 Tactical Conquest, 100 Gun Game.");
            GunPreset = cfg.Bind(sc, "GunGamePath", GunGame.GunPaths.DefaultId, "Gun game path id.");
            MaxPlayers = cfg.Bind(sc, "MaxPlayers", 16, "Player slots, bots included (2-30).");
            Realism = cfg.Bind(sc, "Realism", false, "Hardcore rules: no radar or hit markers, skills off, real damage, broken legs.");
            BotCount = cfg.Bind(sc, "BotCount", 8, "Bots added when the match starts (0-29).");
            BotDifficulty = cfg.Bind(sc, "BotDifficulty", 1, "0 recruit, 1 regular, 2 veteran, 3 elite.");
            BotMixed = cfg.Bind(sc, "BotMixed", false, "Mix difficulties around the chosen one.");
            BotChat = cfg.Bind(sc, "BotChat", true, "Bots chat and use the radio.");
            BotAntics = cfg.Bind(sc, "BotAntics", true, "Bots sometimes rage, troll or tilt like people do.");
            BotGameLevel = cfg.Bind(sc, "BotAccounts", "mixed", "How far along the bots' accounts are: mixed, low, mid, high or max (guns, skills, armour; not how well they play).");
            Weather = cfg.Bind(sc, "Weather", "clear", "Weather for the hosted match: clear, rain or storm.");
            _defaultsVersion = cfg.Bind(sc, "DefaultsVersion", 0, "Internal: which round of new defaults has been applied to this file.");

            const string gg = "Gun game";
            GunKnifeSteals = cfg.Bind(gg, "KnifeStealsLevel", true, "A knife kill moves you up a level and the victim down one.");
            GunSuicideDemotes = cfg.Bind(gg, "SuicideLosesLevel", true, "Dying by your own hand or a fall costs a level.");
            GunTimeLimitMinutes = cfg.Bind(gg, "TimeLimitMinutes", 20, "Match time limit; the highest level wins when it runs out.");
            GunTwoKills = cfg.Bind(gg, "TwoKillsPerGun", false, "Two kills with each gun before the next one (the last gun still needs only one).");

            GunHolster = cfg.Bind(gg, "HolsterBetweenGuns", true, "The old gun is put away before the next one comes up, instead of changing in your hands.");

            const string hs = "Hosting";
            SmoothHosting = cfg.Bind(hs, "SmoothHosting", true, "While you host with nobody connected from outside: your own view of the match is updated more often, hits are judged closer to what you see, and bots are no longer sent match state they never read.");
            HostUpdateRate = cfg.Bind(hs, "UpdateRate", 30, "Times a second your own view of the hosted match is updated (the game's own value is 10; 55 is the most it can use).");

            const string mv = "Movement";
            SourceMovement = cfg.Bind(mv, "SourceStyle", true, "Source/GoldSource-style acceleration, friction and air strafing.");
            ViewRoll = cfg.Bind(mv, "ViewRoll", true, "Tilt the view slightly when moving sideways.");
            ViewRollAngle = cfg.Bind(mv, "ViewRollAngle", 1.5f, "Degrees of roll at full sideways speed (Half-Life cl_rollangle is 2).");
            ViewRollSpeed = cfg.Bind(mv, "ViewRollSpeed", 0.9f, "Fraction of run speed sideways that gives the full roll.");
            Accelerate = cfg.Bind(mv, "Accelerate", 6.5f, "Ground acceleration (Source sv_accelerate 10 feels twitchy; lower is heavier).");
            AirAccelerate = cfg.Bind(mv, "AirAccelerate", 10f, "Air acceleration for strafing.");
            AirSpeedCap = cfg.Bind(mv, "AirWishCap", 0.12f, "Wish speed cap in the air, as a fraction of run speed (Source: 30/320).");
            Friction = cfg.Bind(mv, "Friction", 5f, "Ground friction (sv_friction).");
            StopSpeed = cfg.Bind(mv, "StopSpeed", 0.35f, "Below this fraction of run speed friction acts as if at it (sv_stopspeed).");
            MaxAirSpeedMultiplier = cfg.Bind(mv, "MaxAirSpeed", 1.35f, "Air strafing can build speed up to this multiple of run speed.");
            GroundStick = cfg.Bind(mv, "StickToGround", true, "Walking down a slope or a step keeps your feet on it instead of floating off (Source's stay-on-ground).");
            StickHeight = cfg.Bind(mv, "StickHeight", 0.3f, "How far down, in metres, the stick reaches (Source: 18 units, about 0.34 m).");
            SmoothCrouch = cfg.Bind(mv, "SmoothCrouch", true, "The view glides down and up when you crouch and stand instead of jumping.");
            CrouchTime = cfg.Bind(mv, "CrouchTime", 0.2f, "Seconds the view takes to go between standing and crouching.");
            LenientJump = cfg.Bind(mv, "LenientJump", true, "Forgiving jumps as in Half-Life 2 and Counter-Strike: a jump pressed just before landing or just after running off an edge still happens, and jump stands you up from a crouch.");
            JumpBob = cfg.Bind(mv, "JumpBob", 1f, "How much the view moves when you jump and land (0 still, 1 normal, 2 double).");
            ViewBobStyle = cfg.Bind(mv, "WalkingBob", 1, "Walking bob: 0 the game's own, 1 human (follows the gait like Squad: heel strikes, sway toward the standing leg, the gun swinging and lagging behind the head).");
            ViewBobAmount = cfg.Bind(mv, "WalkingBobAmount", 1f, "How strong the human walking bob is (0-2).");
            TarkovRecoil = cfg.Bind(mv, "TarkovRecoil", false, "Recoil kicks the gun and the view up and back, then the gun settles back toward where you aimed (Escape from Tarkov 0.12 style), instead of the game's own spread that grows with each shot.");
            TarkovRecoilStrength = cfg.Bind(mv, "TarkovRecoilStrength", 1f, "How hard the Tarkov style recoil kicks (0.5-1.5).");

            const string sp = "Second speaker";
            SecondSpeakerDevice = cfg.Bind(sp, "Device", string.Empty, "Output device name; empty is off.");
            SecondSpeakerPlays = cfg.Bind(sp, "Plays", 1, "0 kill streaks and XP, 1 also menu and UI sounds.");
            SecondSpeakerVolume = cfg.Bind(sp, "Volume", 1f, "0-1, on top of the game's sound volume.");

            const string au = "Sound";
            SteamAudio = cfg.Bind(au, "SteamAudio", false, "Steam Audio reverb: rooms ring the way their size and walls say, and gunfire indoors rings hard. Needs phonon.dll beside the plugin.");
            ReverbAmount = cfg.Bind(au, "ReverbAmount", 1f, "How loud the reverb is (0-4).");
            GunfireRing = cfg.Bind(au, "GunfireRing", 0.8f, "Extra ring on gunfire and explosions indoors (0-4).");
            ReverbTrace = cfg.Bind(au, "TraceMap", true, "Steam Audio traces the map's own geometry for the reverb time; off uses the quick room estimate only.");
            ReverbRays = cfg.Bind(au, "TraceRays", 2048, "Rays per trace (512-4096). More is steadier and costs more of one background core.");
            MuffleBehindWalls = cfg.Bind(au, "MuffleBehindWalls", true, "With Steam Audio on, sounds with a wall between you and them lose their highs.");
            ReverbPerSound = cfg.Bind(au, "ReverbPerSound", true, "Each sound sends its own share to the reverb: gunfire most, footsteps and reloads little, hits on you and the interface none. Off sends the whole mix.");
            FarGunfire = cfg.Bind(au, "FarGunfire", true, "Gunfire and blasts carry far: loud a long way off, dulled by the distance the sound travelled.");
            GunfireEchoes = cfg.Bind(au, "GunfireEchoes", true, "Gunfire and blasts echo back off the trees, hills and buildings around you; far gunfire rolls round the map.");
            EchoLevel = cfg.Bind(au, "EchoLevel", 1.5f, "How loud the echoes are (0-4).");
            EchoTail = cfg.Bind(au, "EchoTail", 1.5f, "How long gunfire rolls on over open country, as a share of a plain echo tail (0.5-3).");
            AudioHdr = cfg.Bind(au, "LoudMoments", 1f, "Audio HDR (0-2): after a shot or a blast the quiet sounds drop away and fade back in; in a heavy firefight mostly the guns are heard. 0 is off.");
            HdrRecovery = cfg.Bind(au, "HdrRecovery", 2.5f, "Seconds until the quiet sounds are back after a rifle shot at your ear (1-10); a louder bang takes longer.");
            HdrRange = cfg.Bind(au, "HdrRange", 36f, "How many decibels the ear hears at once (20-60): a narrower window drops more of the quiet world after every shot.");
            // 1.8 rebuilt audio HDR as a loudness window: the old, much gentler setting is raised to full once.
            var hdrLevels = cfg.Bind(au, "HdrLevels", 1, "Which audio HDR the LoudMoments setting was chosen for; the plugin keeps this up to date.");
            if (hdrLevels.Value < 2)
            {
                AudioHdr.Value = 1f;
                hdrLevels.Value = 2;
            }
            // 1.9 made the HDR window narrower and the echoes louder and longer by default: echoes left at the old default follow.
            if (hdrLevels.Value < 3)
            {
                if (System.Math.Abs(EchoLevel.Value - 1f) < 0.001f) EchoLevel.Value = 1.5f;
                hdrLevels.Value = 3;
            }
            // 1.4 made the reverb about ten times louder at the same setting: a slider pushed past 100% to hear the old one comes back once.
            var levels = cfg.Bind(au, "Levels", 1, "Which loudness the reverb setting was chosen for; the plugin keeps this up to date.");
            if (levels.Value < 2)
            {
                if (ReverbAmount.Value > 1f) ReverbAmount.Value = 1f;
                levels.Value = 2;
            }

            const string gr = "Graphics";
            RainQuality = cfg.Bind(gr, "RainQuality", 2, "0 low, 1 medium, 2 high: how many drops and splashes rain draws.");
            ScreenDrops = cfg.Bind(gr, "RainOnLens", true, "Raindrops land on the screen, run and bend the picture behind them.");
            WetSurfaces = cfg.Bind(gr, "WetSurfaces", true, "Rain darkens the map and makes it shine.");
            PuddleReflections = cfg.Bind(gr, "PuddleReflections", true, "Puddles mirror the sky, walls, trees and players (draws the world a second time, small).");
            WeatherVolume = cfg.Bind(gr, "WeatherVolume", 0.7f, "Rain and thunder volume (0-1).");
            Hdr = cfg.Bind(gr, "Hdr", false, "HDR rendering: brighter-than-white light, a filmic tone curve and bloom.");
            HdrSun = cfg.Bind(gr, "HdrSun", 1.6f, "Sun brightness with HDR on (1-2.5).");
            HdrEyeAdaptation = cfg.Bind(gr, "HdrEyeAdaptation", true, "Exposure follows what you look at, like eyes getting used to light and dark.");
            HdrExposure = cfg.Bind(gr, "HdrExposure", 1f, "Overall exposure (0.5-2).");
            HdrBloom = cfg.Bind(gr, "HdrBloom", 0.6f, "Glow around very bright things (0-1.5).");
            HdrMuzzleFlash = cfg.Bind(gr, "HdrMuzzleFlash", true, "Gunfire and explosions light the world around them and glow.");
            HdrSunGlow = cfg.Bind(gr, "HdrSunGlow", true, "The sun glows in the sky and hides behind buildings.");
            PhysXEffects = cfg.Bind(gr, "PhysXEffects", 0, "PhysX effects: 0 off, 1 low, 2 high. Explosions tear up the ground into rubble and embers that stay where they land; bullets knock chips off what they hit.");

            const string ds = "Display";
            Renderer = cfg.Bind(ds, "Renderer", "Direct3D9", "Direct3D9 or Direct3D11. Read by \"Play Contract Wars.cmd\" when the game starts; Direct3D11 is needed for HDR output.");
            HdrDisplay = cfg.Bind(ds, "HdrDisplay", 0, "HDR output to the display (Direct3D 11 only): 0 automatic (on when Windows has HDR on for the display), 1 on, 2 off.");
            HdrPeak = cfg.Bind(ds, "HdrPeakNits", 0, "Peak brightness in nits (400-4000); 0 uses what the display reports.");
            HdrPaperWhite = cfg.Bind(ds, "HdrPaperWhiteNits", 200, "Paper white in nits (80-500): how bright plain white in the scene is. Highlights rise from here to the peak.");
            HdrUi = cfg.Bind(ds, "HdrUiNits", 200, "Menu and HUD brightness in nits (80-500).");

            const string ss = "Split-screen";
            SplitSpeaker2 = cfg.Bind(ss, "Player2Speaker", string.Empty, "Output device player two hears the match on; empty shares player one's.");
            SplitSpeaker3 = cfg.Bind(ss, "Player3Speaker", string.Empty, "Output device player three hears the match on; empty shares player one's.");
            SplitSpeaker4 = cfg.Bind(ss, "Player4Speaker", string.Empty, "Output device player four hears the match on; empty shares player one's.");
            CouchPlayers = cfg.Bind(ss, "Players", 1, new ConfigDescription("Players on this PC (1 to 4). Each other player gets a copy of the game in their part of the screen.", new AcceptableValueRange<int>(1, 4)));
            CouchStacked = cfg.Bind(ss, "Stacked", false, "Two players: one above the other instead of side by side.");
            CouchLighter = cfg.Bind(ss, "LighterPicture", true, "While the screen is split: the heaviest picture effects off and fewer lights per pixel, so every player's game runs smoothly on one graphics chip.");
            CouchFairPace = cfg.Bind(ss, "EvenFrameRate", true, "While the screen is split, in a match: every player's game is held to about the same frame rate, so the player in front does not take the graphics chip from the others.");
            for (int i = 0; i < 4; i++)
            {
                int n = i + 1;
                CouchKeyboard[i] = cfg.Bind(ss, "Player" + n + "Keyboard", string.Empty, "Windows device path of player " + n + "'s own keyboard (set on the Players page); empty: none of their own.");
                CouchMouse[i] = cfg.Bind(ss, "Player" + n + "Mouse", string.Empty, "Windows device path of player " + n + "'s own mouse (set on the Players page); empty: none of their own.");
                CouchPad[i] = cfg.Bind(ss, "Player" + n + "Gamepad", -1, "Player " + n + "'s gamepad (0 to 3 for gamepads 1 to 4); -1: none.");
            }
            CouchRestoreScreen = cfg.Bind(ss, "RestoreScreen", string.Empty, "Kept by split screen: the screen mode to go back to if the game was closed while split. Leave empty.");
            CouchKeepFocus = cfg.Bind(ss, "KeepFocus", true, "The other players' copies are told they have the keyboard (they only ever get their own player's keys).");

            for (int i = 0; i < 4; i++)
            {
                string section = "Player " + (i + 1);
                PlayerUser[i] = cfg.Bind(section, "Account", 0, "This player's account number on the game server (0: none yet). Set when their tab in the main menu is first opened.");
                PlayerKit[i] = cfg.Bind(section, "Loadout", string.Empty, "The loadout this player last had selected in the main menu; split-screen spawns them with it.");
            }

            SelfTestHideWindow = cfg.Bind("Self-test", "HideWindow", true,
                "Keep the game window off screen while the self-test plays (it still renders and takes screenshots).");

            // New defaults reach files saved by an older version once, then the choice is the player's again.
            if (_defaultsVersion.Value < 2)
            {
                GunPreset.Value = GunGame.GunPaths.DefaultId;
                _defaultsVersion.Value = 2;
            }
        }
    }
}
