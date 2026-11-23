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

        // Gun game rules.
        internal static ConfigEntry<bool> GunKnifeSteals;
        internal static ConfigEntry<bool> GunSuicideDemotes;
        internal static ConfigEntry<int> GunTimeLimitMinutes;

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

        // Second speaker (Settings > Video & Audio).
        internal static ConfigEntry<string> SecondSpeakerDevice;
        internal static ConfigEntry<int> SecondSpeakerPlays;
        internal static ConfigEntry<float> SecondSpeakerVolume;

        // Unattended test runs.
        internal static ConfigEntry<bool> SelfTestHideWindow;

        internal static void Bind(ConfigFile cfg)
        {
            File = cfg;
            const string sc = "Create game";
            ServerName = cfg.Bind(sc, "Name", string.Empty, "Server name; empty uses \"<nick>'s game\".");
            Map = cfg.Bind(sc, "Map", 0, "Map index (Globals.maps).");
            Mode = cfg.Bind(sc, "Mode", 0, "0 Deathmatch, 1 Team Elimination, 2 Target Designation, 3 Tactical Conquest, 100 Gun Game.");
            GunPreset = cfg.Bind(sc, "GunGamePath", "arms_race", "Gun game path id.");
            MaxPlayers = cfg.Bind(sc, "MaxPlayers", 16, "Player slots, bots included (2-30).");
            Realism = cfg.Bind(sc, "Realism", false, "Hardcore rules: no radar or hit markers, skills off, real damage, broken legs.");
            BotCount = cfg.Bind(sc, "BotCount", 8, "Bots added when the match starts (0-29).");
            BotDifficulty = cfg.Bind(sc, "BotDifficulty", 1, "0 recruit, 1 regular, 2 veteran, 3 elite.");
            BotMixed = cfg.Bind(sc, "BotMixed", false, "Mix difficulties around the chosen one.");
            BotChat = cfg.Bind(sc, "BotChat", true, "Bots chat and use the radio.");
            BotAntics = cfg.Bind(sc, "BotAntics", true, "Bots sometimes rage, troll or tilt like people do.");

            const string gg = "Gun game";
            GunKnifeSteals = cfg.Bind(gg, "KnifeStealsLevel", true, "A knife kill moves you up a level and the victim down one.");
            GunSuicideDemotes = cfg.Bind(gg, "SuicideLosesLevel", true, "Dying by your own hand or a fall costs a level.");
            GunTimeLimitMinutes = cfg.Bind(gg, "TimeLimitMinutes", 20, "Match time limit; the highest level wins when it runs out.");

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

            const string sp = "Second speaker";
            SecondSpeakerDevice = cfg.Bind(sp, "Device", string.Empty, "Output device name; empty is off.");
            SecondSpeakerPlays = cfg.Bind(sp, "Plays", 1, "0 kill streaks and XP, 1 also menu and UI sounds.");
            SecondSpeakerVolume = cfg.Bind(sp, "Volume", 1f, "0-1, on top of the game's sound volume.");

            SelfTestHideWindow = cfg.Bind("Self-test", "HideWindow", true,
                "Keep the game window off screen while the self-test plays (it still renders and takes screenshots).");
        }
    }
}
