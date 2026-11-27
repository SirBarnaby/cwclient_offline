using UnityEngine;

namespace CW.Kex.Diagnostics
{
    /// <summary>
    /// The engine opens a 320x240 window and then goes to the saved screen size. When that second
    /// step is lost (seen once on a Direct3D 11 start: the game stayed a tiny window), nothing in the
    /// game ever puts it right. This asks again for the size the player chose, up to three times.
    /// Never during a hidden test run, which keeps its own small window off screen.
    /// </summary>
    internal static class WindowGuard
    {
        private const int TooSmallWidth = 600, TooSmallHeight = 400, MaxAsks = 3;

        private static float _next = 5f;
        private static int _asks;

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _next) return;
            _next = now + 3f;
            if (HiddenWindow.Active || HiddenWindow.RequestedByArgument) return;
            if (Screen.width >= TooSmallWidth && Screen.height >= TooSmallHeight)
            {
                if (_asks > 0) Plugin.Log.LogInfo("window: now " + Screen.width + "x" + Screen.height + (Screen.fullScreen ? " full screen" : " window"));
                _asks = 0;
                return;
            }
            if (_asks >= MaxAsks) return;
            _asks++;

            Resolution desk = Screen.currentResolution;
            int w = PlayerPrefs.GetInt("Screenmanager Resolution Width", 0), h = PlayerPrefs.GetInt("Screenmanager Resolution Height", 0);
            bool full = PlayerPrefs.GetInt("Screenmanager Is Fullscreen mode", 1) != 0;
            string from = "the saved screen size";
            try
            {
                // Signed in: the size on the game's own settings page is the one the player chose.
                Resolution chosen = Main.UserInfo.settings.resolution;
                if (chosen.width >= TooSmallWidth && chosen.height >= TooSmallHeight)
                {
                    w = chosen.width;
                    h = chosen.height;
                    from = "the size in Settings";
                }
            }
            catch (System.Exception) { /* not signed in yet */ }
            if (w < TooSmallWidth || h < TooSmallHeight || w > desk.width || h > desk.height)
            {
                w = desk.width;
                h = desk.height;
                from = "the desktop's size";
            }
            // A second failure in a row: stop asking for full screen and take a window of that size.
            if (_asks > 1) full = false;
            Plugin.Log.LogWarning("window: the game is only " + Screen.width + "x" + Screen.height + "; asking for " + w + "x" + h
                + (full ? " full screen" : " window") + " (" + from + ", try " + _asks + " of " + MaxAsks + ")");
            Screen.SetResolution(w, h, full);
        }
    }
}
