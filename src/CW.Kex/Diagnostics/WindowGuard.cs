using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CW.Kex.Diagnostics
{
    /// <summary>
    /// The engine opens a 320x240 window and then goes to the saved screen size. When that second
    /// step is lost (seen on Direct3D 11 starts, once right after the admin prompt: the game stayed a
    /// 314x211 window), nothing in the game ever puts it right. This asks again for the size and mode
    /// the player chose, up to three times. If full screen will not take, the last ask is a window
    /// that fits on the desktop, and full screen is asked for again once the game has the keyboard:
    /// Unity saves whatever mode the game quits in, so a window left there would stick.
    /// Never during a hidden test run, which keeps its own small window off screen.
    /// </summary>
    internal static class WindowGuard
    {
        private const int TooSmallWidth = 600, TooSmallHeight = 400, MaxAsks = 3;
        /// <summary>Room a window needs on the desktop besides its picture: borders, title bar, taskbar.</summary>
        private const int WindowRoomWidth = 40, WindowRoomHeight = 120;
        private const int SmCxScreen = 0, SmCyScreen = 1;

        private static float _next = 5f;
        private static int _asks;
        /// <summary>The player's choice, read once before the first ask (the engine rewrites the saved one as it goes).</summary>
        private static int _chosenWidth, _chosenHeight;
        private static bool _chosenFull, _chosenRead, _startLooked;
        /// <summary>The last ask fell back to a window although the player chose full screen.</summary>
        private static bool _owesFullScreen;

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _next) return;
            _next = now + 3f;
            if (HiddenWindow.Active || HiddenWindow.RequestedByArgument) return;
            // The live self-test keeps the window it was started in (the engine froze switching to full screen in front).
            if (SelfTest.SelfTest.LiveTest) return;
            // Split screen sizes and places the window itself; its parts can be smaller than this guard's floor.
            if (Couch.Couch.WindowOwned) return;
            if (Screen.width >= TooSmallWidth && Screen.height >= TooSmallHeight)
            {
                if (_asks > 0) Plugin.Log.LogInfo("window: now " + Screen.width + "x" + Screen.height + (Screen.fullScreen ? " full screen" : " window"));
                _asks = 0;
                if (!_startLooked) LookAtStart();
                if (_owesFullScreen) GiveBackFullScreen();
                return;
            }
            if (_asks >= MaxAsks) return;
            _asks++;
            if (!_chosenRead) ReadChoice();

            Resolution desk = Desktop();
            int w = _chosenWidth, h = _chosenHeight;
            bool full = _chosenFull;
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
            catch (Exception) { /* not signed in yet */ }
            if (!Usable(w, h, desk))
            {
                w = desk.width;
                h = desk.height;
                from = "the desktop's size";
            }
            if (full && _asks == MaxAsks)
            {
                // Full screen did not take twice: a window that fits now, full screen again later.
                _owesFullScreen = true;
                Fit(desk, ref w, ref h);
                full = false;
                from += ", fitted as a window";
            }
            Plugin.Log.LogWarning("window: the game is only " + Screen.width + "x" + Screen.height + "; asking for " + w + "x" + h
                + (full ? " full screen" : " window") + " (" + from + ", try " + _asks + " of " + MaxAsks + ")");
            Screen.SetResolution(w, h, full);
        }

        /// <summary>
        /// A start in a window as large as the desktop is one that went wrong earlier and was saved
        /// that way at exit (the game's own full-screen key, F12, goes to an 800x600 window, never
        /// one that size, and such a window does not fit on the desktop). Full screen is given back.
        /// </summary>
        private static void LookAtStart()
        {
            _startLooked = true;
            if (Screen.fullScreen) return;
            Resolution desk = Desktop();
            if (Screen.width < desk.width || Screen.height < desk.height) return;
            if (!_chosenRead) ReadChoice();
            _owesFullScreen = true;
            Plugin.Log.LogInfo("window: started as a " + Screen.width + "x" + Screen.height + " window, as large as the desktop; full screen comes back once the game has the keyboard");
        }

        private static void ReadChoice()
        {
            _chosenRead = true;
            _chosenWidth = PlayerPrefs.GetInt("Screenmanager Resolution Width", 0);
            _chosenHeight = PlayerPrefs.GetInt("Screenmanager Resolution Height", 0);
            _chosenFull = PlayerPrefs.GetInt("Screenmanager Is Fullscreen mode", 1) != 0;
        }

        /// <summary>Full screen at the player's size, once, as soon as the game window has the keyboard.</summary>
        private static void GiveBackFullScreen()
        {
            if (Screen.fullScreen) { _owesFullScreen = false; return; }
            IntPtr game = HiddenWindow.GameWindow();
            if (game == IntPtr.Zero || GetForegroundWindow() != game) return;
            _owesFullScreen = false;
            Resolution desk = Desktop();
            int w = _chosenWidth, h = _chosenHeight;
            if (!Usable(w, h, desk)) { w = desk.width; h = desk.height; }
            Plugin.Log.LogInfo("window: asking for " + w + "x" + h + " full screen again (the player's choice)");
            Screen.SetResolution(w, h, true);
        }

        /// <summary>A size worth asking for: not tiny, and no larger than the desktop.</summary>
        private static bool Usable(int w, int h, Resolution desk) =>
            w >= TooSmallWidth && h >= TooSmallHeight && w <= desk.width && h <= desk.height;

        /// <summary>
        /// The desktop's size. Unity's current resolution is the desktop's only while the game is a
        /// proper window; in a start gone wrong it is the broken size itself (314x211 was seen), so the
        /// largest of it, the screen's own modes and Windows' screen size is taken.
        /// </summary>
        private static Resolution Desktop()
        {
            Resolution best = Screen.currentResolution;
            if (!Screen.fullScreen && best.width >= TooSmallWidth && best.height >= TooSmallHeight) return best;
            foreach (Resolution r in Screen.resolutions)
                if (r.width * r.height > best.width * best.height) best = r;
            try
            {
                int sw = GetSystemMetrics(SmCxScreen), sh = GetSystemMetrics(SmCyScreen);
                if (sw * sh > best.width * best.height) best = new Resolution { width = sw, height = sh, refreshRate = best.refreshRate };
            }
            catch (Exception) { /* not Windows */ }
            return best;
        }

        /// <summary>Shrinks <paramref name="w"/> x <paramref name="h"/> to the largest of the screen's modes that fits as a window.</summary>
        private static void Fit(Resolution desk, ref int w, ref int h)
        {
            int maxW = desk.width - WindowRoomWidth, maxH = desk.height - WindowRoomHeight;
            if (w <= maxW && h <= maxH) return;
            int bestW = 0, bestH = 0;
            foreach (Resolution r in Screen.resolutions)
            {
                if (r.width > maxW || r.height > maxH || r.width < TooSmallWidth || r.height < TooSmallHeight) continue;
                if (r.width * r.height > bestW * bestH) { bestW = r.width; bestH = r.height; }
            }
            if (bestW == 0)
            {
                // No listed mode fits: keep the desktop's shape at the room there is.
                bestH = Math.Max(TooSmallHeight, maxH);
                bestW = Math.Max(TooSmallWidth, Math.Min(maxW, bestH * desk.width / Math.Max(1, desk.height)));
            }
            w = bestW;
            h = bestH;
        }

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    }
}
