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
        private const int WindowWidth = 1280, WindowHeight = 720;
        private const float CheckEvery = 1f;

        /// <summary>The window is being kept off screen (and the game in a window).</summary>
        internal static bool Active { get { return _active; } }

        private static bool _active;
        private static float _next;
        private static IntPtr _window;
        private static bool _logged;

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

        private static void Windowed()
        {
            if (!Screen.fullScreen) return;
            Screen.SetResolution(WindowWidth, WindowHeight, false);
            Plugin.Log.LogInfo("hidden window: fullscreen off, " + WindowWidth + "x" + WindowHeight + " window");
        }

        /// <summary>Called every frame; puts the window back off screen if anything moved it.</summary>
        internal static void Tick()
        {
            if (!_active || Time.realtimeSinceStartup < _next) return;
            _next = Time.realtimeSinceStartup + CheckEvery;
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
                if (r.Left <= x) return; // already off screen
                SetWindowPos(_window, IntPtr.Zero, x, top, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate);
                if (!_logged) { _logged = true; Plugin.Log.LogInfo("hidden window: moved off screen to " + x + "," + top); }
            }
            catch (Exception e)
            {
                _active = false;
                Plugin.Log.LogWarning("hidden window: off (" + e.Message + ")");
            }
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
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int command);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    }

    /// <summary>The game asks for fullscreen at several points (after sign-in, when a battle loads); a hidden run stays in its window.</summary>
    [HarmonyPatch(typeof(Utility), "SetResolution", new[] { typeof(int), typeof(int), typeof(bool) })]
    internal static class HiddenWindowSizePatch
    {
        [HarmonyPrefix]
        private static void Prefix(ref bool fullScreen)
        {
            if (HiddenWindow.Active) fullScreen = false;
        }
    }

    [HarmonyPatch(typeof(Utility), "SetResolution", new[] { typeof(Resolution) })]
    internal static class HiddenWindowResolutionPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(Resolution resolution)
        {
            if (!HiddenWindow.Active) return true;
            Screen.SetResolution(resolution.width, resolution.height, false);
            return false;
        }
    }
}
