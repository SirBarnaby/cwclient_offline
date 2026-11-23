using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using CW.Bots.Nav;
using HarmonyLib;
using UnityEngine;

[assembly: System.Reflection.AssemblyVersion("2.0.0.0")]

namespace CW.Bots
{
    [BepInPlugin(Guid, "CW Bots", "2.0.0")]
    public class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "com.cw.bots";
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
                "Difficulty: 0 recruit, 1 regular, 2 veteran, 3 elite. Bots who fit the level join the server. Change live with 'botskill'.");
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
            SkillCount = Config.Bind("loadout", "SkillCount", 14,
                "How many skills each bot rolls, on top of the grenade line. Prerequisites unlock automatically.");
            Grenades = Config.Bind("loadout", "Grenades", true,
                "Always roll the grenade skill line (efd, efd2, efd_throw, ...) so bots carry grenades.");

            UseGrenades = Config.Bind("combat", "UseGrenades", true,
                "Bots throw grenades, solving a real ballistic arc for the target. Skilled bots throw more and better.");
            UseCover = Config.Bind("combat", "UseCover", true,
                "Bots break to cover when reloading, hurt or outgunned, and crouch behind low cover.");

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
            go.AddComponent<NavDebug>();
            SelfTest.StartIfRequested(dir);

            new Harmony(Guid).PatchAll(typeof(Plugin).Assembly);
            Log.LogInfo("CW.Bots 2.0 ready - console: " + string.Join(", ", Commands.Names));
        }
    }
}
