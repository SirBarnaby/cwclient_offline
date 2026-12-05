using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using CW.Kex.ServerCreator;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// Player one's side of split screen: starts a copy of the game for every other player, keeps
    /// the copies in their parts of the screen, tells them which match to join, and closes them
    /// again. Player one's own copy moves into its part of the screen too and, when other players
    /// have keyboards and mice of their own, listens to player one's keyboard and mouse alone.
    /// </summary>
    internal static class Host
    {
        internal static bool Running { get; private set; }
        internal static int Players { get; private set; }
        /// <summary>Split screen is closing: the other copies have been told and are being waited for.</summary>
        internal static bool Ending { get { return _endAt > 0f; } }

        private static bool _stacked;
        private static long _session;
        private static readonly Process[] Copies = new Process[3];
        private static readonly int[] Restarts = new int[3];
        private static readonly IntPtr[] CopyWindows = new IntPtr[3];
        private static readonly string[] Stage = new string[3];
        private static readonly string[] Nick = new string[3];
        private static readonly float[] Started = new float[3];
        private static readonly bool[] Answered = new bool[3];
        private static readonly float[] SeatFps = new float[3];
        /// <summary>A copy that has not said a word by then is not running CW Kex: it is closed.</summary>
        private const float SilentLimit = 90f;
        private static IntPtr _window;
        private static Win32.Rect _screen, _tile;
        private static string _savedScreen = string.Empty;
        private static int _wasW, _wasH;
        private static bool _wasFull;
        private static bool _placed, _top, _virtual;
        private static float _resizeAt, _nextLook, _nextWrite, _endAt;
        private static int _gunChanges;
        private static int _resizeAsks;
        private static int _match, _port;
        private static bool _hosting;
        private static string _password = string.Empty;
        private static CouchLink _link;
        private static string _why = string.Empty;

        /// <summary>How far player N's copy has got ("signing in", "in the menu", "in the match"...), for the Players page.</summary>
        internal static string StageOf(int player)
        {
            if (player < 2 || player > 4) return string.Empty;
            return Stage[player - 2] ?? string.Empty;
        }

        /// <summary>The name player N's copy plays under, once it is signed in.</summary>
        internal static string NickOf(int player)
        {
            if (player < 2 || player > 4) return string.Empty;
            return Nick[player - 2] ?? string.Empty;
        }

        // ------------------------------------------------------------------ start and end

        /// <summary>Starts split screen with the players and controls on the Players page; null, or why it cannot.</summary>
        internal static string Start()
        {
            if (Running) return null;
            int players = Mathf.Clamp(KexConfig.CouchPlayers.Value, 1, 4);
            if (players < 2) return Text.CouchNeedTwo;
            for (int p = 2; p <= players; p++)
                if (!CouchPlan.HasControls(p) && !SelfTest.SelfTest.CouchTest) return Text.CouchNoControls(p);
            if (Main.IsGameLoaded) return Text.CouchNotInMatch;

            _window = Win32.GameWindow();
            if (_window == IntPtr.Zero) return Text.CouchNoWindow;
            Players = players;
            _stacked = KexConfig.CouchStacked.Value;
            _screen = Win32.MonitorOf(_window);
            _tile = Couch.Tile(players, _stacked, 1, _screen);
            _session = DateTime.Now.Ticks;
            _savedScreen = Couch.SavedScreen();
            _wasW = Screen.width;
            _wasH = Screen.height;
            _wasFull = Screen.fullScreen;
            // If the game is closed while split, the engine saves the split part's size: the next start puts this back.
            KexConfig.CouchRestoreScreen.Value = _wasW + "," + _wasH + "," + (_wasFull ? 1 : 0);
            _match = 0;
            _port = 0;
            _hosting = false;
            _placed = false;
            _resizeAsks = 0;
            _endAt = 0f;
            _top = false;
            for (int i = 0; i < 3; i++) { Copies[i] = null; Restarts[i] = 0; CopyWindows[i] = IntPtr.Zero; Stage[i] = string.Empty; Nick[i] = string.Empty; }
            Running = true;
            for (int i = 0; i < 3; i++) SeatFps[i] = 0f;
            _fairCap = 0;
            CouchLink.Delete(CouchLink.HostFile);
            for (int p = 2; p <= 4; p++) CouchLink.Delete(CouchLink.SeatFile(p));
            Write();

            Plugin.Log.LogInfo("split screen: " + players + " players, " + (players == 2 ? (_stacked ? "one above the other" : "side by side") : "in quarters")
                               + " on the " + _screen.Width + "x" + _screen.Height + " screen; player one is " + CouchPlan.Describe(1));
            // One copy at a time: started together, a copy now and then hung before the game had even made
            // its window (live run 115, three players). The next starts once the one before is up.
            _nextLaunch = 3;
            Launch(2);

            // Player one's own copy goes into its part of the screen.
            Screen.SetResolution(_tile.Width, _tile.Height, false);
            _resizeAt = Time.realtimeSinceStartup;
            StartInput();
            BotsLink.SetNow("CouchDevice", CouchPlan.BotsDevice(1));
            return null;
        }

        private static void StartInput()
        {
            int pad = KexConfig.CouchPad[0].Value;
            _virtual = CouchPlan.OthersOnKeyboards(Players);
            if (_virtual)
            {
                // Several keyboards and mice: player one's copy listens to player one's alone.
                CouchRaw.Start(true);
                CouchRaw.SetMine(CouchPlan.Keyboard(1), CouchPlan.Mouse(1), CouchPlan.OthersDevices(Players));
                CouchRaw.CursorX = _tile.Width / 2;
                CouchRaw.CursorY = _tile.Height / 2;
                CouchRaw.Synthesize = true;
                CouchMessages.Start(_window, true, false);
                CouchInput.Begin(true, true, pad);
            }
            else if (pad >= 0)
            {
                // Player one on a gamepad, everyone else on gamepads: the PC's keyboard and mouse still work in player one's menus.
                CouchMessages.Start(_window, false, false);
                CouchInput.Begin(false, false, pad);
            }
        }

        /// <summary>Ends split screen: the other copies are told to close, then player one's copy goes back to how it was.</summary>
        internal static void End(string why)
        {
            if (!Running || Ending) return;
            _why = why ?? string.Empty;
            Plugin.Log.LogInfo("split screen: ending (" + _why + ")");
            _endAt = Time.realtimeSinceStartup + 8f;
            Write();
        }

        private static void Finish()
        {
            for (int i = 0; i < Copies.Length; i++)
            {
                Process c = Copies[i];
                if (c == null) continue;
                try
                {
                    if (!c.HasExited)
                    {
                        Plugin.Log.LogWarning("split screen: player " + (i + 2) + "'s copy did not close; it is ended");
                        c.Kill();
                    }
                }
                catch (Exception e) { Plugin.Log.LogWarning("split screen: closing player " + (i + 2) + "'s copy: " + e.Message); }
                Copies[i] = null;
            }
            CouchInput.End();
            CouchMessages.Stop();
            CouchRaw.Stop();
            BotsLink.SetNow("CouchDevice", -1);
            Win32.UnclipCursor(IntPtr.Zero);
            Couch.Unplace(_window);
            Running = false;
            _endAt = 0f;
            Screen.SetResolution(_wasW, _wasH, _wasFull);
            Couch.RestoreSavedScreen(_savedScreen);
            KexConfig.CouchRestoreScreen.Value = string.Empty;
            CouchLink.Delete(CouchLink.HostFile);
            for (int p = 2; p <= 4; p++) CouchLink.Delete(CouchLink.SeatFile(p));
            Plugin.Log.LogInfo("split screen: ended; back to " + _wasW + "x" + _wasH + (_wasFull ? " full screen" : " window"));
        }

        private static int _fairCap;

        internal static int CurrentFairCap { get { return _fairCap; } }

        /// <summary>
        /// One frame rate for every copy in a match. The copies share one graphics chip, and Windows
        /// favours the window in front (player one's) for it: left alone, player one drew 40-46 frames
        /// a second while player two got 9-20 (2 players on a 2560x1440 screen). So every copy is held
        /// a few frames above the slowest one; the time player one stops spending on frames beyond
        /// that goes to the others, and the rate rises again as they catch up. 0 = no cap (menus).
        /// </summary>
        private static int FairCap()
        {
            if (!KexConfig.CouchFairPace.Value || !_hosting || Couch.Uncapped) { _fairCap = 0; return 0; }
            int hz = Couch.ScreenRate();
            float slowest = CouchPace.Fps;
            for (int p = 2; p <= Players; p++)
            {
                float f = SeatFps[p - 2];
                if (f <= 0f) return _fairCap; // not every copy is drawing yet
                if (f < slowest) slowest = f;
            }
            if (slowest <= 0f) return _fairCap;
            int target = Mathf.Clamp(Mathf.RoundToInt(slowest) + FairHeadroom, FairFloor, hz);
            // Step towards it, so the copies' frame rates (averaged over a few seconds) can follow.
            int now = _fairCap > 0 ? _fairCap : hz;
            _fairCap = target > now ? Math.Min(target, now + 2) : Math.Max(target, now - 4);
            return _fairCap;
        }

        private const int FairHeadroom = 4, FairFloor = 20;

        internal static void Quitting()
        {
            if (!Running) return;
            // The other copies close when they see this, or when this copy is gone. One that never
            // answered would not see it either.
            _endAt = Time.realtimeSinceStartup;
            Write();
            for (int i = 0; i < Copies.Length; i++)
                if (!Answered[i]) EndCopy(i, "it never answered");
            Couch.RestoreSavedScreen(_savedScreen);
        }

        private static void EndCopy(int i, string why)
        {
            Process c = Copies[i];
            if (c == null) return;
            try
            {
                if (c.HasExited) return;
                Plugin.Log.LogWarning("split screen: player " + (i + 2) + "'s copy is ended: " + why);
                c.Kill();
            }
            catch (Exception e) { Plugin.Log.LogWarning("split screen: ending player " + (i + 2) + "'s copy: " + e.Message); }
        }

        // ------------------------------------------------------------------ the other copies

        private static void Launch(int player)
        {
            int i = player - 2;
            try
            {
                Win32.Rect r = Couch.Tile(Players, _stacked, player, _screen);
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                var args = new List<string>();
                foreach (string a in Environment.GetCommandLineArgs())
                {
                    string l = a.ToLowerInvariant();
                    if (l == "-force-d3d11" || l == "-force-d3d9" || l == "-force-opengl" || l == "-kexmute" || l == "-kexhidden" || l == "-kexheadless") args.Add(a);
                }
                args.Add("-popupwindow");
                args.Add("-screen-width");
                args.Add(r.Width.ToString());
                args.Add("-screen-height");
                args.Add(r.Height.ToString());
                args.Add("-kexseat=" + player);
                args.Add("-kexcouch=" + Process.GetCurrentProcess().Id);
                if (SelfTest.SelfTest.CouchTest) args.Add("-kexseattest");
                if (SelfTest.SelfTest.LiveTest) args.Add("-kexseatlive");
                if (CouchRaw.TestDevices) args.Add("-kextestdevices");
                var psi = new ProcessStartInfo(exe, string.Join(" ", args.ToArray()))
                {
                    UseShellExecute = false,
                    WorkingDirectory = Directory.GetCurrentDirectory(),
                };
                // The game asks Windows for admin rights; a copy started from here runs with this copy's rights instead.
                psi.EnvironmentVariables["__COMPAT_LAYER"] = "RunAsInvoker";
                // BepInEx's loader marks the process it loaded into; a copy that inherits the mark skips
                // loading, and would be the plain game with no split screen in it.
                var marks = new List<string>();
                foreach (string key in psi.EnvironmentVariables.Keys)
                    if (key.StartsWith("DOORSTOP_", StringComparison.OrdinalIgnoreCase)) marks.Add(key);
                foreach (string key in marks) psi.EnvironmentVariables.Remove(key);
                Copies[i] = Process.Start(psi);
                Started[i] = Time.realtimeSinceStartup;
                Answered[i] = false;
                Stage[i] = "starting";
                Plugin.Log.LogInfo("split screen: started player " + player + "'s copy (" + CouchPlan.Describe(player) + ") at " + r.Left + "," + r.Top + " " + r.Width + "x" + r.Height
                                   + (Copies[i] != null ? ", process " + Copies[i].Id : string.Empty));
            }
            catch (Exception e)
            {
                Stage[i] = "failed";
                Plugin.Log.LogError("split screen: player " + player + "'s copy could not be started: " + e.Message);
            }
        }

        /// <summary>The next player whose copy is still to be started (past <see cref="Players"/> when all are).</summary>
        private static int _nextLaunch;
        private const float NextLaunchAfter = 25f;

        private static void Watch()
        {
            if (_nextLaunch <= Players && !Ending)
            {
                int before = _nextLaunch - 3;
                if (Answered[before] || Stage[before] == "failed" || Time.realtimeSinceStartup - Started[before] > NextLaunchAfter)
                    Launch(_nextLaunch++);
            }
            for (int p = 2; p <= Players; p++)
            {
                if (p >= _nextLaunch) continue;
                int i = p - 2;
                CouchLink seat = CouchLink.Read(CouchLink.SeatFile(p));
                if (seat != null && seat.Long("session", 0) == _session)
                {
                    CopyWindows[i] = new IntPtr(seat.Int("window", 0));
                    Stage[i] = seat["stage"];
                    Nick[i] = seat["nick"];
                    SeatFps[i] = seat.Float("fps", 0f);
                    Answered[i] = true;
                }
                Process c = Copies[i];
                if (!Answered[i] && c != null && Time.realtimeSinceStartup - Started[i] > SilentLimit)
                {
                    // Started again once (below, when it has gone); a second silent start is given up.
                    EndCopy(i, "it did not answer within " + SilentLimit + " s (CW Kex did not load in it?)");
                    Stage[i] = "failed";
                    Restarts[i]++;
                }
                bool gone;
                try { gone = c == null || c.HasExited; }
                catch (Exception) { gone = true; }
                if (!gone || Ending) continue;
                // The copy closed: the engine saved its small window as the screen mode, put back.
                Couch.RestoreSavedScreen(_savedScreen);
                CopyWindows[i] = IntPtr.Zero;
                if (c != null) Plugin.Log.LogWarning("split screen: player " + p + "'s copy closed by itself");
                if (Restarts[i] < 2)
                {
                    Restarts[i]++;
                    Launch(p);
                }
                else
                {
                    Copies[i] = null;
                    Stage[i] = "failed";
                }
            }
        }

        private static bool AllClosed()
        {
            foreach (Process c in Copies)
            {
                try { if (c != null && !c.HasExited) return false; }
                catch (Exception) { /* gone */ }
            }
            return true;
        }

        // ------------------------------------------------------------------ every frame

        internal static void Tick()
        {
            if (!Running) return;
            float now = Time.realtimeSinceStartup;
            bool inFront = InFront();
            CouchInput.Tick(inFront, _window);
            BotsLink.SetNow("CouchLocked", CouchInput.CursorLocked);

            if (Ending)
            {
                if (AllClosed() || now >= _endAt) Finish();
                return;
            }

            Hosting();
            if (now >= _nextWrite || GunGame.GunGameView.Changes != _gunChanges) Write();
            if (now < _nextLook) return;
            _nextLook = now + 0.25f;

            if (_window == IntPtr.Zero || !Win32.IsWindow(_window)) _window = Win32.GameWindow();
            PlaceSelf(now);
            KeepOnTop(inFront);
            if (!_virtual && inFront && !CouchInput.CursorLocked && !Screen.lockCursor) KeepCursorHome();
            if (Time.frameCount % 4 == 0) Watch();
        }

        /// <summary>The window is another player's copy of this split screen.</summary>
        internal static bool IsCopyWindow(IntPtr w)
        {
            if (w == IntPtr.Zero) return false;
            for (int i = 0; i < CopyWindows.Length; i++)
                if (CopyWindows[i] == w) return true;
            return false;
        }

        /// <summary>Player N's copy's window (zero until it has said which).</summary>
        internal static IntPtr WindowOf(int player) { return player >= 2 && player <= 4 ? CopyWindows[player - 2] : IntPtr.Zero; }

        internal static Win32.Rect ScreenArea { get { return _screen; } }

        private static bool InFront()
        {
            IntPtr f = Win32.GetForegroundWindow();
            if (f == IntPtr.Zero) return false;
            if (f == _window) return true;
            for (int i = 0; i < CopyWindows.Length; i++)
                if (CopyWindows[i] != IntPtr.Zero && f == CopyWindows[i]) return true;
            return false;
        }

        private static void PlaceSelf(float now)
        {
            if (Screen.fullScreen)
            {
                AskSize(now);
                return;
            }
            // The frame comes off first: a framed window as tall as the screen does not fit, and the
            // engine then makes it smaller than asked.
            if (Couch.Place(_window, _tile, false) && !_placed)
                Plugin.Log.LogInfo("split screen: player one's part is " + _tile.Left + "," + _tile.Top + " " + _tile.Width + "x" + _tile.Height);
            _placed = true;
            if (Screen.width != _tile.Width || Screen.height != _tile.Height) AskSize(now);
        }

        /// <summary>The engine changes size on its own time; ask again, a few times, if it has not.</summary>
        private static void AskSize(float now)
        {
            if (now - _resizeAt <= 2f || _resizeAsks >= 6) return;
            _resizeAsks++;
            _resizeAt = now;
            Screen.SetResolution(_tile.Width, _tile.Height, false);
        }

        /// <summary>
        /// While a copy of the game is in front, all of them are kept over the taskbar like a full
        /// screen game; when the player goes to another program they step back.
        /// </summary>
        private static void KeepOnTop(bool inFront)
        {
            if (inFront == _top) return;
            _top = inFront;
            IntPtr where = inFront ? Win32.HwndTopMost : Win32.HwndNoTopMost;
            const uint flags = Win32.SwpNoMove | Win32.SwpNoSize | Win32.SwpNoActivate;
            Win32.SetWindowPos(_window, where, 0, 0, 0, 0, flags);
            // Another program's window is only asked (a busy copy must never hold this one up).
            for (int i = 0; i < CopyWindows.Length; i++)
                if (CopyWindows[i] != IntPtr.Zero) Win32.SetWindowPos(CopyWindows[i], where, 0, 0, 0, 0, flags | Win32.SwpAsyncWindowPos);
        }

        /// <summary>Player one's cursor stays in player one's part of the screen (the other parts are other players' games).</summary>
        private static void KeepCursorHome()
        {
            Win32.Rect r;
            if (_window == IntPtr.Zero || !Win32.GetWindowRect(_window, out r)) return;
            Win32.ClipCursor(ref r);
        }

        /// <summary>Notes when player one hosts a match, so the other copies join it.</summary>
        private static void Hosting()
        {
            bool hosting;
            int port = 0;
            try
            {
                // Announced once player one is in the match too: while the host's own copy is still
                // loading the map, it takes no one in, and the others' tries ran out (live run 118).
                hosting = Network.isServer && Peer.ServerGame != null && Main.IsGameLoaded;
                if (hosting) port = Network.player.port;
            }
            catch (Exception) { hosting = false; }
            if (hosting == _hosting && port == _port) return;
            if (hosting && !_hosting)
            {
                _match++;
                _password = eNetwork.password ?? string.Empty;
                Plugin.Log.LogInfo("split screen: hosting match " + _match + " on port " + port + "; the other players join it");
            }
            _hosting = hosting;
            _port = hosting ? port : 0;
            Write();
        }

        private static void Write()
        {
            _nextWrite = Time.realtimeSinceStartup + 1f;
            var link = _link ?? (_link = new CouchLink());
            link.Set("session", _session);
            link.Set("hostpid", Process.GetCurrentProcess().Id);
            link.Set("hostwindow", _window.ToInt32());
            link.Set("players", Players);
            link.Set("stacked", _stacked ? 1 : 0);
            link.Set("lighter", KexConfig.CouchLighter.Value ? 1 : 0);
            link.Set("screen.left", _screen.Left);
            link.Set("screen.top", _screen.Top);
            link.Set("screen.right", _screen.Right);
            link.Set("screen.bottom", _screen.Bottom);
            link.Set("match", _hosting ? _match : 0);
            link.Set("port", _port);
            // A gun game hands out guns the other copies never chose: they load them with the map.
            link["guns"] = _hosting && GunGame.GunGameServer.Armed ? string.Join(",", Array.ConvertAll(GunGame.GunGameServer.Guns, g => g.ToString(System.Globalization.CultureInfo.InvariantCulture))) : string.Empty;
            _gunChanges = GunGame.GunGameView.Changes;
            link["gunlevels"] = _hosting ? GunGame.GunGameServer.Share() : string.Empty;
            link["password"] = _password;
            link.Set("quit", Ending ? 1 : 0);
            link.Set("mousescale", CouchInput.MouseScale);
            link.Set("cap", FairCap());
            link.Set("time", DateTime.Now.Ticks);
            for (int p = 2; p <= 4; p++)
            {
                link["keyboard" + p] = CouchPlan.Keyboard(p);
                link["mouse" + p] = CouchPlan.Mouse(p);
                link.Set("pad" + p, KexConfig.CouchPad[p - 1].Value);
            }
            link.Write(CouchLink.HostFile);
        }
    }
}
