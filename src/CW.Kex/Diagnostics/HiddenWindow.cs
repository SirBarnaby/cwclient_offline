using System;
using System.Runtime.InteropServices;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Diagnostics
{
    /// <summary>
    /// Keeps the game window off every screen during unattended test runs, so a test can play
    /// while the player uses the PC. The game still renders and takes screenshots: only the
    /// window's position changes, and it keeps its taskbar button. Unity's -batchmode is no use
    /// here because it switches off OnGUI and the screen the tests photograph.
    /// While hidden the game runs in a window, never fullscreen: a fullscreen game minimises itself
    /// the moment the player clicks anything else, and a minimised game draws nothing.
    /// On for the CW Kex self-test (config [Self-test] HideWindow) and for any launch with
    /// the command-line argument <c>-kexhidden</c>.
    /// </summary>
    internal static class HiddenWindow
    {
        private const int SmXVirtualScreen = 76, SmYVirtualScreen = 77;
        private const uint SwpNoSize = 0x0001, SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010;
        private const int SwShowNoActivate = 4;
        internal const int WindowWidth = 1280, WindowHeight = 720;
        private const float CheckEvery = 1f;

        /// <summary>The window is being kept off screen (and the game in a window).</summary>
        internal static bool Active { get { return _active; } }

        /// <summary>The game is in its small window already, so there is nothing to ask for.</summary>
        internal static bool RightSize { get { return !Screen.fullScreen && Screen.width == WindowWidth && Screen.height == WindowHeight; } }

        private const int MaxSizeAsks = 5;

        private static bool _active;
        private static float _next, _watchClosely;
        private static IntPtr _window;
        private static bool _logged, _consoleLogged;
        private static int _sizeAsks;

        internal static bool RequestedByArgument =>
            Array.IndexOf(Environment.GetCommandLineArgs(), "-kexhidden") >= 0;

        /// <summary>Starts keeping the window hidden; safe to call more than once.</summary>
        internal static void Activate(string why)
        {
            if (_active) return;
            _active = true;
            _next = 0f;
            Plugin.Log.LogInfo("hidden window: on (" + why + ")");
            Windowed();
        }

        /// <summary>
        /// Puts the game in its small window if it is fullscreen or any other size. A window as large
        /// as the desktop does not fit on it (Windows clips it), so the size is always this one.
        /// </summary>
        internal static void Windowed()
        {
            if (RightSize) return;
            // Every change of size puts the window back in the middle of the screen, so never ask without end.
            if (_sizeAsks >= MaxSizeAsks) return;
            _sizeAsks++;
            // The change lands at the end of the frame; look every frame for a moment, to move the window away at once.
            _watchClosely = Time.realtimeSinceStartup + 2f;
            _next = 0f;
            bool was = Screen.fullScreen;
            Screen.SetResolution(WindowWidth, WindowHeight, false);
            Plugin.Log.LogInfo("hidden window: " + (was ? "fullscreen off, " : "was " + Screen.width + "x" + Screen.height + ", ") + WindowWidth + "x" + WindowHeight + " window");
            if (_sizeAsks == MaxSizeAsks) Plugin.Log.LogWarning("hidden window: the window will not keep " + WindowWidth + "x" + WindowHeight + "; leaving its size alone");
        }

        /// <summary>Called every frame; puts the window back off screen if anything moved it.</summary>
        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (!_active || now < _next) return;
            _next = now < _watchClosely ? 0f : now + CheckEvery;
            // Split screen places the window in its part of the screen (a hidden run's split screen runs on a desktop of its own).
            if (Couch.Couch.WindowOwned) return;
            try
            {
                if (_window == IntPtr.Zero) _window = FindGameWindow();
                if (_window == IntPtr.Zero) return;
                Windowed();
                if (IsIconic(_window))
                {
                    // Minimised draws nothing: bring it back, without taking the keyboard from the player.
                    ShowWindow(_window, SwShowNoActivate);
                    Plugin.Log.LogInfo("hidden window: was minimised, restored without focus");
                }
                if (!GetWindowRect(_window, out Rect r)) { _window = IntPtr.Zero; return; }
                int left = GetSystemMetrics(SmXVirtualScreen), top = GetSystemMetrics(SmYVirtualScreen);
                int width = r.Right - r.Left;
                int x = left - width - 200;
                if (r.Left > x)
                {
                    SetWindowPos(_window, IntPtr.Zero, x, top, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
                    if (!_logged) { _logged = true; Plugin.Log.LogInfo("hidden window: moved off screen to " + x + "," + top); }
                }

                // BepInEx's log console, when it is switched on, is a second window of the game.
                IntPtr console = GetConsoleWindow();
                if (console == IntPtr.Zero || !IsWindowVisible(console) || IsIconic(console)) return;
                if (!GetWindowRect(console, out Rect c)) return;
                int cx = left - (c.Right - c.Left) - 200;
                if (c.Left <= cx) return; // already off screen
                SetWindowPos(console, IntPtr.Zero, cx, top, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
                if (!_consoleLogged) { _consoleLogged = true; Plugin.Log.LogInfo("hidden window: log console moved off screen to " + cx + "," + top); }
            }
            catch (Exception e)
            {
                _active = false;
                Plugin.Log.LogWarning("hidden window: off (" + e.Message + ")");
            }
        }

        /// <summary>The game's own window (zero if it cannot be found).</summary>
        internal static IntPtr GameWindow()
        {
            try { return FindGameWindow(); }
            catch (Exception) { return IntPtr.Zero; }
        }

        // The game's own window: Unity's window class in this process.
        private static IntPtr FindGameWindow()
        {
            uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            IntPtr found = IntPtr.Zero;
            var name = new StringBuilder(64);
            EnumWindowsProc visit = (hWnd, _) =>
            {
                GetWindowThreadProcessId(hWnd, out uint pid);
                if (pid != me) return true;
                name.Length = 0;
                GetClassNameW(hWnd, name, name.Capacity);
                if (name.ToString() != "UnityWndClass") return true;
                found = hWnd;
                return false;
            };
            EnumWindows(visit, IntPtr.Zero);
            GC.KeepAlive(visit);
            return found;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr hWnd, StringBuilder name, int max);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int command);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("kernel32.dll")] private static extern IntPtr GetConsoleWindow();
    }

    /// <summary>
    /// Every change of screen size ends up in Unity's own call: the game's (after sign-in, when a battle
    /// loads) and other plugins' (CW Window Size applies the size from Settings once after sign-in).
    /// A hidden run keeps its small window instead: the game's size is the whole desktop, which does not
    /// fit on it as a window, and every change of size puts the window back in the middle of the
    /// player's screen.
    /// </summary>
    [HarmonyPatch(typeof(Screen), "SetResolution", new[] { typeof(int), typeof(int), typeof(bool) })]
    internal static class HiddenWindowScreenPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ref int width, ref int height, ref bool fullscreen)
        {
            if (!HiddenWindow.Active) return true;
            if (HiddenWindow.RightSize) return false; // nothing to change, and no trip to the middle of the screen
            width = HiddenWindow.WindowWidth;
            height = HiddenWindow.WindowHeight;
            fullscreen = false;
            return true;
        }
    }

    /// <summary>The game's own two ways in, kept as well: a call this short may be compiled into its caller, past the patch above.</summary>
    [HarmonyPatch(typeof(Utility), "SetResolution", new[] { typeof(int), typeof(int), typeof(bool) })]
    internal static class HiddenWindowSizePatch
    {
        [HarmonyPrefix]
        private static bool Prefix()
        {
            if (!HiddenWindow.Active) return true;
            HiddenWindow.Windowed();
            return false;
        }
    }

    [HarmonyPatch(typeof(Utility), "SetResolution", new[] { typeof(Resolution) })]
    internal static class HiddenWindowResolutionPatch
    {
        [HarmonyPrefix]
        private static bool Prefix()
        {
            if (!HiddenWindow.Active) return true;
            HiddenWindow.Windowed();
            return false;
        }
    }
}
