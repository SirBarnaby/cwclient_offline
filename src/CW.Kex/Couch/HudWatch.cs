using System;
using HarmonyLib;

namespace CW.Kex.Couch
{
    /// <summary>
    /// For the self-tests only (<c>-kexselftest</c> or its flag file, or a player's copy started for a test):
    /// whether this copy draws the game's in-match interface, and if not, which way its GUI pass went.
    /// Only counts; changes nothing; never patched in normal play.
    /// </summary>
    internal static class HudWatch
    {
        private static readonly bool Wanted =
            Array.IndexOf(Environment.GetCommandLineArgs(), "-kexselftest") >= 0
            || Array.IndexOf(Environment.GetCommandLineArgs(), "-kexseattest") >= 0
            || Array.IndexOf(Environment.GetCommandLineArgs(), "-kexseatlive") >= 0
            || System.IO.File.Exists(System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "kex-selftest.flag"));

        private static int _calls, _entered, _menuBranch, _popupBranch, _gameBranch, _noBranch;
        private static string _thrown = string.Empty;

        [HarmonyPatch(typeof(Forms), nameof(Forms.GameGUI))]
        internal static class Count
        {
            private static bool Prepare() { return Wanted; }
            private static void Prefix() { _entered++; }
            private static void Postfix() { _calls++; }
            private static Exception Finalizer(Exception __exception)
            {
                if (__exception != null && _thrown.Length == 0) _thrown = __exception.GetType().Name + ": " + __exception.Message + " " + __exception.StackTrace;
                return __exception;
            }
        }

        /// <summary>Which of its three ways the game's GUI pass is about to take, as the game decides it.</summary>
        [HarmonyPatch(typeof(MainGUI), nameof(MainGUI.MasterGUI))]
        internal static class Branch
        {
            private static bool Prepare() { return Wanted; }
            private static void Prefix(MainGUI __instance)
            {
                if (__instance.Visible) _menuBranch++;
                else if (CVars.IsStandaloneRealm && !Main.StandaloneLogined) _popupBranch++;
                else if (Main.IsGameLoaded) _gameBranch++;
                else _noBranch++;
            }
        }

        /// <summary>Times the game's in-match interface was drawn through.</summary>
        internal static int Drawn { get { return _calls; } }

        internal static string State()
        {
            try
            {
                MainGUI menu = MainGUI.Instance;
                return "interface drawn " + _calls + " of " + _entered + " times" + (_thrown.Length > 0 ? " (threw " + _thrown + ")" : string.Empty)
                       + ", ways taken: menu " + _menuBranch + ", sign-in " + _popupBranch + ", match " + _gameBranch + ", none " + _noBranch
                       + ", menu " + (menu == null ? "missing" : menu.Visible ? "open" : "closed")
                       + ", match loaded " + Main.IsGameLoaded + ", alive " + Main.IsAlive
                       + ", hide interface " + Main.UserInfo.settings.graphics.HideInterface + ", signed in " + Main.StandaloneLogined;
            }
            catch (Exception e) { return "interface: " + e.GetType().Name + ": " + e.Message; }
        }
    }
}
