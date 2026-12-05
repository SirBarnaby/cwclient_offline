using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// Split screen: every player on this PC gets the whole game. Player one's copy of the game starts
    /// one more copy for each other player, gives each a part of the screen, and the other copies sign
    /// in as their player's own account and join player one's matches by themselves. Each copy is the
    /// game itself: first person, the HUD, the menus, that player's own loadouts, key bindings and
    /// mouse sensitivity. Each copy listens only to its own player's keyboard and mouse or gamepad.
    /// This class runs both sides: <see cref="Seat"/> is 0 in player one's copy (or any normal game)
    /// and 2 to 4 in the copies it started.
    /// </summary>
    internal static class Couch
    {
        /// <summary>This copy is player N's (2 to 4), started by player one's copy; 0 otherwise.</summary>
        internal static readonly int Seat = Arg("-kexseat=");
        /// <summary>The process of player one's copy, for a started copy.</summary>
        internal static readonly int HostPid = Arg("-kexcouch=");

        internal static bool IsSeat { get { return Seat >= 2 && Seat <= 4; } }

        /// <summary>Split screen is on in this copy (player one's while it runs; always in a started copy).</summary>
        internal static bool Running { get { return IsSeat || Host.Running; } }

        /// <summary>The window's size and place are split screen's to keep (nothing else may change them).</summary>
        internal static bool WindowOwned { get { return Running; } }

        /// <summary>Players on the screen right now (1 when split screen is off).</summary>
        internal static int Players
        {
            get
            {
                if (IsSeat) return SeatSide.Players;
                return Host.Running ? Host.Players : 1;
            }
        }

        private static int Arg(string prefix)
        {
            foreach (string a in Environment.GetCommandLineArgs())
            {
                int v;
                if (a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && int.TryParse(a.Substring(prefix.Length), out v)) return v;
            }
            return 0;
        }

        /// <summary>Every frame (CouchRunner.Update).</summary>
        internal static void Tick()
        {
            KeepSignedIn();
            CouchInput.Upkeep();
            CouchPace.Tick();
            Pace();
            CouchDetail.Tick();
            if (IsSeat) SeatSide.Tick();
            else Host.Tick();
        }

        /// <summary>Tests: the frame rate is left free while split screen runs.</summary>
        internal static bool Uncapped;

        /// <summary>Tests only: a frame cap below the screen's rate (0 = the screen's rate).</summary>
        internal static int CapTo;
        private static int _rateBefore = int.MinValue;

        /// <summary>
        /// While the screen is split, every copy draws at most as often as the screen shows a new picture.
        /// The copies share one graphics chip: a copy drawing frames nobody sees (a menu at 160 a second)
        /// takes them from the others.
        /// </summary>
        internal static int ScreenRate()
        {
            int hz = Screen.currentResolution.refreshRate;
            return hz < 30 || hz > 360 ? 60 : hz;
        }

        private static void Pace()
        {
            if (Running && !Uncapped)
            {
                if (_rateBefore == int.MinValue) _rateBefore = Application.targetFrameRate;
                int hz = ScreenRate();
                int fair = IsSeat ? SeatSide.FairCap : Host.CurrentFairCap;
                if (fair > 0 && fair < hz) hz = fair;
                if (CapTo > 0) hz = CapTo;
                if (Application.targetFrameRate != hz) Application.targetFrameRate = hz;
            }
            else if (_rateBefore != int.MinValue)
            {
                Application.targetFrameRate = _rateBefore;
                _rateBefore = int.MinValue;
            }
        }

        /// <summary>
        /// The game draws its in-match interface only while it counts itself signed in; otherwise its
        /// GUI pass goes to the sign-in window, which is closed, and the match is played with no
        /// interface at all. Its own sign-in button sets that, but a sign-in that reached the game
        /// another way (a player's copy, a remembered session) loaded the profile without it, in about
        /// half the split screen starts. A loaded profile is a signed-in player.
        /// </summary>
        private static void KeepSignedIn()
        {
            if (Main.StandaloneLogined || !LoadProfile.profileLoaded || !CVars.IsStandaloneRealm) return;
            // A banned account also ends with a loaded profile; it keeps the game's own banned window.
            if (Main.UserInfo == null || Main.UserInfo.banned > 0) return;
            Main.StandaloneLogined = true;
            Plugin.Log.LogInfo((IsSeat ? "player " + Seat : "this copy") + ": profile loaded without the game counting it signed in; counted signed in now (in-match interface)");
        }

        internal static void Quitting()
        {
            if (IsSeat) SeatSide.Quitting();
            else Host.Quitting();
        }

        // ------------------------------------------------------------------ the screen's parts

        /// <summary>Player <paramref name="player"/>'s part of a screen <paramref name="w"/> x <paramref name="h"/>.</summary>
        internal static Win32.Rect Tile(int players, bool stacked, int player, Win32.Rect screen)
        {
            int x = screen.Left, y = screen.Top, w = screen.Width, h = screen.Height;
            int hw = w / 2, hh = h / 2;
            var r = new Win32.Rect();
            if (players <= 1) { r.Left = x; r.Top = y; r.Right = x + w; r.Bottom = y + h; return r; }
            if (players == 2)
            {
                if (stacked) { r.Left = x; r.Right = x + w; r.Top = player == 1 ? y : y + hh; r.Bottom = player == 1 ? y + hh : y + h; }
                else { r.Top = y; r.Bottom = y + h; r.Left = player == 1 ? x : x + hw; r.Right = player == 1 ? x + hw : x + w; }
                return r;
            }
            if (players == 3 && player == 1) { r.Left = x; r.Right = x + w; r.Top = y; r.Bottom = y + hh; return r; }
            // Quarters: 0 top left, 1 top right, 2 bottom left, 3 bottom right. Three players: two quarters under player one's half.
            int i = players == 3 ? player : player - 1;
            r.Left = (i % 2 == 0) ? x : x + hw;
            r.Right = (i % 2 == 0) ? x + hw : x + w;
            r.Top = i < 2 ? y : y + hh;
            r.Bottom = i < 2 ? y + hh : y + h;
            return r;
        }

        // ------------------------------------------------------------------ the window

        private static uint _savedStyle, _savedExStyle;
        private static bool _styleSaved;

        /// <summary>
        /// Makes the game's window a borderless part of the screen. Another player's copy also never
        /// takes the keyboard and stays out of the taskbar. No copy's window is tied to another's
        /// (an owned window): Windows then joins the two programs' input, and one copy busy or
        /// stuck (loading, closing) held up the others, player one's quit included.
        /// </summary>
        internal static bool Place(IntPtr window, Win32.Rect r, bool otherPlayer)
        {
            if (window == IntPtr.Zero) return false;
            uint style = Win32.GetWindowLong(window, Win32.GwlStyle), ex = Win32.GetWindowLong(window, Win32.GwlExStyle);
            if (!_styleSaved) { _savedStyle = style; _savedExStyle = ex; _styleSaved = true; }
            uint wantStyle = (style & ~(Win32.WsCaption | Win32.WsThickFrame | Win32.WsSysMenu | Win32.WsMinimizeBox | Win32.WsMaximizeBox)) | Win32.WsPopup;
            uint wantEx = otherPlayer ? (ex | Win32.WsExNoActivate | Win32.WsExToolWindow) & ~Win32.WsExAppWindow : ex;
            bool changed = false;
            if (style != wantStyle) { Win32.SetWindowLong(window, Win32.GwlStyle, wantStyle); changed = true; }
            if (ex != wantEx) { Win32.SetWindowLong(window, Win32.GwlExStyle, wantEx); changed = true; }
            if (Win32.GetWindowLongPtr(window, Win32.GwlHwndParent) != IntPtr.Zero)
            {
                Win32.SetWindowLongPtr(window, Win32.GwlHwndParent, IntPtr.Zero);
                changed = true;
            }
            Win32.Rect now;
            Win32.GetWindowRect(window, out now);
            if (changed || now.Left != r.Left || now.Top != r.Top || now.Width != r.Width || now.Height != r.Height)
            {
                Win32.SetWindowPos(window, IntPtr.Zero, r.Left, r.Top, r.Width, r.Height, Win32.SwpNoZOrder | Win32.SwpNoActivate | Win32.SwpFrameChanged | Win32.SwpShowWindow);
                return true;
            }
            return false;
        }

        /// <summary>The window's own frame back, as it was before split screen.</summary>
        internal static void Unplace(IntPtr window)
        {
            if (window == IntPtr.Zero || !_styleSaved) return;
            Win32.SetWindowLong(window, Win32.GwlStyle, _savedStyle);
            Win32.SetWindowLong(window, Win32.GwlExStyle, _savedExStyle);
            Win32.SetWindowPos(window, Win32.HwndNoTopMost, 0, 0, 0, 0, Win32.SwpNoMove | Win32.SwpNoSize | Win32.SwpNoActivate | Win32.SwpFrameChanged);
            _styleSaved = false;
        }

        // ------------------------------------------------------------------ the engine's saved screen size

        /// <summary>The screen size the engine saves at exit, as "width,height,full" (from the game's settings key).</summary>
        internal static string SavedScreen()
        {
            int w = PlayerPrefs.GetInt("Screenmanager Resolution Width", 0), h = PlayerPrefs.GetInt("Screenmanager Resolution Height", 0);
            int full = PlayerPrefs.GetInt("Screenmanager Is Fullscreen mode", 1);
            return w > 0 && h > 0 ? w + "," + h + "," + full : string.Empty;
        }

        /// <summary>Puts a saved screen size back where the engine reads it at the next start.</summary>
        internal static void RestoreSavedScreen(string saved)
        {
            if (string.IsNullOrEmpty(saved)) return;
            string[] p = saved.Split(',');
            int w, h, full;
            if (p.Length < 3 || !int.TryParse(p[0], out w) || !int.TryParse(p[1], out h) || !int.TryParse(p[2], out full)) return;
            PlayerPrefs.SetInt("Screenmanager Resolution Width", w);
            PlayerPrefs.SetInt("Screenmanager Resolution Height", h);
            PlayerPrefs.SetInt("Screenmanager Is Fullscreen mode", full);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// At start: the game quit last time while it was split (the engine then saved the split
        /// part's size): the size from before split screen comes back, now and for later starts.
        /// </summary>
        internal static void AfterSplitQuit()
        {
            if (IsSeat) return;
            string saved = KexConfig.CouchRestoreScreen.Value;
            if (string.IsNullOrEmpty(saved)) return;
            KexConfig.CouchRestoreScreen.Value = string.Empty;
            RestoreSavedScreen(saved);
            string[] p = saved.Split(',');
            int w, h, full;
            if (p.Length >= 3 && int.TryParse(p[0], out w) && int.TryParse(p[1], out h) && int.TryParse(p[2], out full) && !Diagnostics.HiddenWindow.RequestedByArgument)
            {
                Plugin.Log.LogInfo("split screen: the game was closed while split; back to " + w + "x" + h + (full != 0 ? " full screen" : " window"));
                Screen.SetResolution(w, h, full != 0);
            }
        }

        // ------------------------------------------------------------------ the game's own pieces

        /// <summary>Settings' Save and the full-screen key ask the engine for a screen mode: not while the screen is split.</summary>
        [HarmonyPatch(typeof(Utility), "SetResolution", new[] { typeof(int), typeof(int), typeof(bool) })]
        internal static class KeepSizeA
        {
            private static bool Prefix(int width, int height, bool fullScreen)
            {
                if (!WindowOwned) return true;
                Plugin.Log.LogInfo("split screen: the game asked for " + width + "x" + height + (fullScreen ? " full screen" : string.Empty) + "; the split screen keeps its size");
                return false;
            }
        }

        [HarmonyPatch(typeof(Utility), "SetResolution", new[] { typeof(Resolution) })]
        internal static class KeepSizeB
        {
            private static bool Prefix() { return !WindowOwned; }
        }

        /// <summary>A started copy signs in as its own player, never as whoever this PC remembers.</summary>
        [HarmonyPatch(typeof(Main), "Awake")]
        internal static class SeatAccount
        {
            private static void Postfix() { if (IsSeat) SeatSide.UseOwnAccount(); }
        }

        /// <summary>
        /// The game goes silent when its window is not the one in use. Another player's copy never
        /// is (player one's keeps the keyboard), so it keeps playing its player's sound.
        /// </summary>
        [HarmonyPatch(typeof(FocusController), "OnBlur")]
        internal static class SeatKeepsSound
        {
            private static bool Prefix() { return !IsSeat; }
        }

        /// <summary>The player's cursor is drawn last in the game's own GUI pass, over all of its windows.</summary>
        [HarmonyPatch(typeof(Main), "OnGUI")]
        internal static class CursorOnTop
        {
            private static void Prefix()
            {
                Event e = Event.current;
                if (e != null && e.type == EventType.MouseDown) CouchInput.LastClickAt = e.mousePosition;
            }

            private static void Postfix()
            {
                if (Event.current.type != EventType.Repaint) return;
                try { CouchInput.DrawCursor(true); }
                catch (Exception e) { Plugin.Log.LogError("split screen (cursor): " + e.Message); }
            }
        }
    }

    /// <summary>Lives on the plugin's object: split screen's place in every frame.</summary>
    internal sealed class CouchRunner : MonoBehaviour
    {
        private void Awake()
        {
            useGUILayout = false;
            Instance = this;
        }

        private void Start()
        {
            try { Couch.AfterSplitQuit(); }
            catch (Exception e) { Plugin.Log.LogError("split screen (start): " + e); }
            if (Couch.IsSeat) SeatSide.Starting();
            else CouchPlan.TidySaved();
            // Ready before it is needed: a player's copy always, player one's when split screen is set up.
            if (Couch.IsSeat || KexConfig.CouchPlayers.Value >= 2) CouchInput.Prepare();
        }

        private void Update()
        {
            try { Couch.Tick(); }
            catch (Exception e) { Failed(e); }
        }

        private void LateUpdate()
        {
            try { CouchView.LateTick(); }
            catch (Exception e) { Failed(e); }
        }

        internal static CouchRunner Instance { get; private set; }


        /// <summary>Tests: at the end of this frame, looks whether the player's arrow is in the finished picture.</summary>
        internal static void CheckArrow()
        {
            if (Instance != null) Instance.StartCoroutine(CouchInput.CheckArrow());
        }

        private void OnGUI()
        {
            // Only when the game's own GUI pass is not running (it draws the cursor itself, see CursorOnTop).
            GUI.depth = -10000;
            if (Event.current.type != EventType.Repaint) return;
            try { CouchInput.DrawCursor(false); }
            catch (Exception e) { Failed(e); }
        }

        private void OnApplicationQuit()
        {
            try { Couch.Quitting(); }
            catch (Exception e) { Plugin.Log.LogError("split screen (quit): " + e); }
        }

        private static string _last;
        private static int _count;

        private static void Failed(Exception e)
        {
            string what = e.GetType().Name + ": " + e.Message;
            if (what == _last) return;
            _last = what;
            if (++_count <= 8) Plugin.Log.LogError("split screen: " + e);
        }
    }
}
