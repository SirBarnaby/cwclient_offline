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
        private static int _calls;

        [HarmonyPatch(typeof(Forms), nameof(Forms.GameGUI))]
        internal static class Count
        {
            private static void Postfix() { _calls++; }
        }

        internal static string State()
        {
            try
            {
                int rendering = 0;
                var forms = SingletoneComponent<Forms>.instance != null ? SingletoneComponent<Forms>.instance.forms : null;
                if (forms != null) foreach (MonoEvented f in forms) if (f != null && f.isRendering) rendering++;
                MainGUI menu = MainGUI.Instance;
                return "interface drawn " + _calls + " times, menu " + (menu == null ? "missing" : menu.Visible ? "open (" + menu.visibility.ToString("F2") + ")" : "closed")
                       + ", match loaded " + Main.IsGameLoaded + ", ready clicked " + SingletoneForm<Loader>.Instance.IsGameLoadedAndClicked
                       + ", alive " + Main.IsAlive + ", forms drawing " + rendering + "/" + (forms != null ? forms.Length : 0)
                       + ", hide interface " + Main.UserInfo.settings.graphics.HideInterface;
            }
            catch (Exception e) { return "interface: " + e.GetType().Name + ": " + e.Message; }
        }
    }
}
