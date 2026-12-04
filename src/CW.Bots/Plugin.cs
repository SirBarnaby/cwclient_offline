using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using CW.Bots.Nav;
using HarmonyLib;
using UnityEngine;

[assembly: System.Reflection.AssemblyVersion("3.5.0.0")]

namespace CW.Bots
{
    [BepInPlugin(Guid, "CW Bots", Version)]
    public class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "com.cw.bots";
        internal const string Version = "3.5.0";
        internal static ManualLogSource Log;

        internal static ConfigEntry<bool> AutoBake;
        internal static ConfigEntry<float> NavCell;
        internal static ConfigEntry<float> BakeBudgetMs;
        internal static ConfigEntry<int> Skill;
        internal static ConfigEntry<bool> Mixed;
        internal static ConfigEntry<bool> ChatEnabled;
        internal static ConfigEntry<bool> Antics;
        internal static ConfigEntry<bool> StopToType;
        internal static ConfigEntry<bool> RandomKits;
        internal static ConfigEntry<int> SkillCount;
        internal static ConfigEntry<bool> Grenades;
        internal static ConfigEntry<bool> GuardEntities;
        internal static ConfigEntry<bool> UseGrenades;
        internal static ConfigEntry<bool> UseCover;
        internal static ConfigEntry<string> GameLevel;
        internal static ConfigEntry<float> Personality;
        internal static ConfigEntry<float> ClanChance;
        internal static ConfigEntry<bool> KeepItClose;
        internal static ConfigEntry<float> ChatAmount;
        internal static ConfigEntry<bool> WTaskGuns;
        internal static ConfigEntry<float> ThinkBudgetMs;
        internal static ConfigEntry<bool> FastReads;
        internal static ConfigEntry<int> SplitPlayers;
        internal static ConfigEntry<string> KeysLeft, KeysRight;
        internal static ConfigEntry<bool> SplitStacked;
        internal static ConfigEntry<float> SplitStickSpeed;
        internal static ConfigEntry<bool> SplitAimAssist;
        internal static ConfigEntry<bool> SplitInvertY;
        // One set per player on this PC (index 0 is player one).
        internal static readonly ConfigEntry<int>[] PlayerDevice = new ConfigEntry<int>[4];
        internal static readonly ConfigEntry<float>[] PlayerLook = new ConfigEntry<float>[4];
        internal static readonly ConfigEntry<bool>[] PlayerInvert = new ConfigEntry<bool>[4];
        internal static readonly ConfigEntry<bool>[] PlayerAimSlow = new ConfigEntry<bool>[4];
        internal static readonly ConfigEntry<int>[] PlayerLayout = new ConfigEntry<int>[4];
        internal static ConfigEntry<bool> WeatherSenses;

        private void Awake()
        {
            Log = Logger;

            AutoBake = Config.Bind("nav", "AutoBake", true,
                "Bake a navigation grid (and the map's camping spots) automatically the first time a map is hosted.");
            NavCell = Config.Bind("nav", "Cell", 0.75f,
                "Grid spacing in metres. Smaller is more accurate and much slower to bake.");
            BakeBudgetMs = Config.Bind("nav", "BakeBudgetMs", 3f,
                "Milliseconds of bake work per frame. Higher bakes faster and stutters more.");

            Skill = Config.Bind("bots", "Skill", 1,
                "How well the bots play: 0 recruit, 1 regular, 2 veteran, 3 pro. Skill shows in movement and game sense far more than in aim: "
                + "recruits walk in straight lines and spray, pros clear corners, jiggle, prefire and strafe-jump. Change live with 'botskill'.");
            GameLevel = Config.Bind("bots", "GameLevel", "mixed",
                "How far along their accounts the bots are, separate from how well they play: low, mid, high, max or mixed. "
                + "Low levels bring starter guns and few skills; high levels better guns, more skills and armour; max brings W-task guns, "
                + "FORT armour and a few careerist skills. Mixed gives every bot its own level. Change live with 'botlevel'.");
            Personality = Config.Bind("bots", "Personality", Core.Persona.DefaultStrength,
                "How much of each bot's personality shows, 0 to 1. Lower means fewer quirks, tantrums and jokes and a more even lobby; "
                + "1 is the full 2.0 personalities. Change live with 'botpersonality'.");
            ClanChance = Config.Bind("bots", "ClanChance", 0.12f,
                "Chance, when a lobby of six or more fills, that three to five of the bots arrive as a clan: one tag, one team, moving together.");
            KeepItClose = Config.Bind("bots", "KeepItClose", false,
                "Nudge the bots' game sense a little by how you are doing, so a one-sided match drifts back toward even. Never touches their aim.");
            ChatAmount = Config.Bind("bots", "ChatAmount", 1f,
                "How much bots type without being spoken to: 1 is a normal public server (a few lines a match from a few regulars), 0 means they only answer you.");
            Mixed = Config.Bind("bots", "Mixed", false,
                "Mixed lobby: everyone from newcomers to elites, centred on the chosen difficulty, like a real public server. Toggle with 'botmix'.");
            ChatEnabled = Config.Bind("bots", "Chat", true,
                "Bots talk in chat and use the team radio: greetings, reactions to kills, answers to what you say. Toggle with 'botchat'.");
            Antics = Config.Bind("bots", "Antics", true,
                "Human moments: tilted bots crash out and sometimes rage quit, playful ones troll, someone goes afk for a bit, teabags. Toggle with 'botantics'.");
            StopToType = Config.Bind("bots", "StopToType", true,
                "Bots stand still while typing a chat line when nothing is going on, like people do.");

            RandomKits = Config.Bind("loadout", "RandomKits", true,
                "Give each bot its own weapons and skills, matched to its personality, instead of copying the host's suit.");
            SkillCount = Config.Bind("loadout", "SkillCount", -1,
                "How many skills each bot unlocks. -1 follows the bot's account level (see GameLevel); a number forces that many for everyone.");
            Grenades = Config.Bind("loadout", "Grenades", true,
                "Bots carry grenades: one at low levels, the full grenade line at high levels.");
            WTaskGuns = Config.Bind("loadout", "WTaskGuns", true,
                "Bots with the oldest accounts carry the W-task version of their gun.");

            UseGrenades = Config.Bind("combat", "UseGrenades", true,
                "Bots throw grenades, solving a real ballistic arc for the target. Skilled bots throw more and better.");
            UseCover = Config.Bind("combat", "UseCover", true,
                "Bots break to cover when reloading, hurt or outgunned, and crouch behind low cover.");

            ThinkBudgetMs = Config.Bind("performance", "ThinkBudgetMs", 2.5f,
                "Milliseconds of bot thinking allowed per frame before bots that are not in a fight coast on last frame's decision. See 'botperf'.");
            FastReads = Config.Bind("performance", "FastReads", true,
                "Read the game's fields through compiled accessors instead of reflection (several times faster). Switch off only to compare.");
            Core.FastField.Enabled = FastReads.Value;

            SplitPlayers = Config.Bind("splitscreen", "Players", 1,
                "People playing on this PC, 1 to 4. Player one uses keyboard and mouse; players two to four each take a gamepad "
                + "and a soldier in the lobby, with their own part of the screen. Bots fill the rest. Change live with 'split'.");
            SplitStacked = Config.Bind("splitscreen", "Stacked", false,
                "With two players: one above the other instead of side by side.");
            SplitStickSpeed = Config.Bind("splitscreen", "StickSpeed", 1f,
                "How fast the right stick turns the view (0.3 to 3).");
            SplitAimAssist = Config.Bind("splitscreen", "AimSlowdown", true,
                "The view turns slower while the crosshair is on an enemy in plain sight, as console shooters do. It never aims for you.");
            SplitInvertY = Config.Bind("splitscreen", "InvertY", false,
                "Pushing the right stick up looks down.");
            for (int i = 0; i < 4; i++)
            {
                string section = "player" + (i + 1);
                PlayerDevice[i] = Config.Bind(section, "Device", i,
                    "What this player plays with: 0 keyboard and mouse, 1 to 4 that gamepad, 5 keys on a shared keyboard (W A S D to walk, Y G H J to look), "
                    + "6 keys on a shared keyboard (arrows to walk, number pad to look), 7 to 9 a keyboard and mouse of their own (number 2 to 4), 10 the mouse alone.");
                PlayerLook[i] = Config.Bind(section, "LookSpeed", SplitStickSpeed.Value,
                    "How fast this player's view turns (0.3 to 3). For player one on keyboard and mouse the game's own mouse sensitivity applies instead.");
                PlayerInvert[i] = Config.Bind(section, "InvertLook", SplitInvertY.Value,
                    "Pushing up looks down.");
                PlayerAimSlow[i] = Config.Bind(section, "AimSlowdown", SplitAimAssist.Value,
                    "On a gamepad the view turns slower while the crosshair is on an enemy in plain sight. It never aims for you.");
                PlayerLayout[i] = Config.Bind(section, "PadLayout", 0,
                    "Gamepad buttons: 0 standard, 1 bumper jumper (jump on the left bumper), 2 left-handed sticks.");
            }
            KeysLeft = Config.Bind("splitscreen", "KeysLeft", Split.KeyLayout.LeftDefault,
                "The keys of a player set to 'WASD + YGHJ', as Name=Key pairs. Key names are Unity's (W, Space, LeftShift, Keypad8, UpArrow, None).");
            KeysRight = Config.Bind("splitscreen", "KeysRight", Split.KeyLayout.RightDefault,
                "The keys of a player set to 'Arrows + numpad', as Name=Key pairs. Num Lock should be on.");
            WeatherSenses = Config.Bind("bots", "WeatherSenses", true,
                "In rain and storms (CW Kex weather) bots see and hear less far, like everyone else.");
            // 2.0 saved SkillCount = 14 as its default; in 3.0 the account level decides unless a number is forced.
            if (SkillCount.Value == 14) SkillCount.Value = -1;

            GuardEntities = Config.Bind("safety", "GuardEntities", true,
                "Stop one broken player entity from aborting the whole client render loop. "
                + "BaseClientGame.OnLateUpdate iterates entities with a plain foreach, so an exception "
                + "in one freezes every entity after it in the list.");

            Refl.Init();
            if (!Refl.Ready)
            {
                Log.LogError("reflection bind failed; CW.Bots is inert");
                return;
            }

            var go = new GameObject("CW.Bots");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;

            var dir = go.AddComponent<BotDirector>();
            dir.SkillTier = Mathf.Clamp(Skill.Value, 0, Core.SkillProfile.TierCount - 1);
            dir.Mixed = Mixed.Value;
            Core.LevelBand band;
            if (Core.GameLevel.TryParse(GameLevel.Value, out band)) dir.Band = band;
            dir.Strength = Mathf.Clamp01(Personality.Value);
            go.AddComponent<NavDebug>();
            go.AddComponent<Split.SplitRunner>();
            SelfTest.StartIfRequested(dir);

            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            Log.LogInfo("CW.Bots " + Version + " ready - console: " + string.Join(", ", Commands.Names));
        }
    }
}
