using System;
using HarmonyLib;

namespace CW.Kex.Couch
{
    /// <summary>
    /// For the live self-test: whether this copy draws the game's in-match interface, and why not
    /// (the game draws it from Main.OnGUI only while its menu is closed and the match has loaded).
    /// Only counts; changes nothing.
    /// </summary>
    internal static class HudWatch
    {
        private static int _calls, _entered, _master, _mainGui, _menuBranch, _popupBranch, _gameBranch, _noBranch, _interface, _popup;
        private static string _thrown = string.Empty;

        [HarmonyPatch(typeof(Forms), nameof(Forms.GameGUI))]
        internal static class Count
        {
            private static void Prefix() { _entered++; }
            private static void Postfix() { _calls++; }
            private static Exception Finalizer(Exception __exception)
            {
                if (__exception != null && _thrown.Length == 0) _thrown = __exception.GetType().Name + ": " + __exception.Message + " " + __exception.StackTrace;
                return __exception;
            }
        }

        [HarmonyPatch(typeof(Forms), nameof(Forms.InterfaceGUI))]
        internal static class CountInterface
        {
            private static void Prefix() { _interface++; }
        }

        [HarmonyPatch(typeof(Forms), nameof(Forms.PopupInterfaceGUI))]
        internal static class CountPopup
        {
            private static void Prefix() { _popup++; }
        }

        /// <summary>Which of its three ways the game's GUI pass is about to take, as the game decides it.</summary>
        [HarmonyPatch(typeof(MainGUI), nameof(MainGUI.MasterGUI))]
        internal static class Branch
        {
            private static void Prefix(MainGUI __instance)
            {
                if (__instance.Visible) _menuBranch++;
                else if (CVars.IsStandaloneRealm && !Main.StandaloneLogined) _popupBranch++;
                else if (Main.IsGameLoaded) _gameBranch++;
                else _noBranch++;
            }
        }

        [HarmonyPatch(typeof(Forms), nameof(Forms.MasterGUI))]
        internal static class CountMaster
        {
            private static void Postfix() { _master++; }
        }

        [HarmonyPatch(typeof(MainGUI), nameof(MainGUI.MasterGUI))]
        internal static class CountMainGui
        {
            private static void Postfix() { _mainGui++; }
        }

        internal static string State()
        {
            try
            {
                int rendering = 0;
                var forms = SingletoneComponent<Forms>.instance != null ? SingletoneComponent<Forms>.instance.forms : null;
                if (forms != null) foreach (MonoEvented f in forms) if (f != null && f.isRendering) rendering++;
                MainGUI menu = MainGUI.Instance;
                Main main = SingletoneComponent<Main>.instance;
                return "interface drawn " + _calls + " of " + _entered + " times" + (_thrown.Length > 0 ? " (threw " + _thrown + ")" : string.Empty)
                       + ", ways taken: menu " + _menuBranch + " (drawn " + _interface + "), sign-in " + _popupBranch + " (drawn " + _popup + "), match " + _gameBranch + ", none " + _noBranch
                       + " (game GUI passes " + _master + ", menu passes " + _mainGui + ", Main " + (main == null ? "missing" : main.enabled ? "on" : "OFF")
                       + ", main menu form " + (menu == null ? "-" : menu.isRendering ? "drawing" : "NOT drawing") + "), menu " + (menu == null ? "missing" : menu.Visible ? "open (" + menu.visibility.ToString("F2") + ")" : "closed")
                       + ", match loaded " + Main.IsGameLoaded + ", ready clicked " + SingletoneForm<Loader>.Instance.IsGameLoadedAndClicked
                       + ", alive " + Main.IsAlive + ", forms drawing " + rendering + "/" + (forms != null ? forms.Length : 0)
                       + ", hide interface " + Main.UserInfo.settings.graphics.HideInterface + ", signed in " + Main.StandaloneLogined;
            }
            catch (Exception e) { return "interface: " + e.GetType().Name + ": " + e.Message; }
        }
    }
}
