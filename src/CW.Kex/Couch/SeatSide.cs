using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using BepInEx;
using CW.Kex.ServerCreator;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// A copy of the game started for player 2, 3 or 4. It signs in as that player's own account,
    /// goes past the title screen, sits in its part of the screen without ever taking the keyboard
    /// from the window in front, listens only to its player's keyboard and mouse or gamepad, and
    /// joins player one's match whenever player one hosts one. It closes when player one ends split
    /// screen or player one's game is gone. It never writes the shared settings files, and it puts
    /// back the remembered sign-in it changes, so player one's next start is unchanged.
    /// </summary>
    internal static class SeatSide
    {
        internal const string Password = "splitscreen";

        internal static int Players { get; private set; } = 2;

        private static CouchLink _host;
        private static long _session;
        private static float _nextRead, _nextWrite, _lostSince = -1f, _joinAt;
        private static IntPtr _window, _hostWindow;
        private static Win32.Rect _screen;
        private static bool _stacked, _inputOn, _signing, _prefsBack, _quitting, _consoleHidden;
        private static string _prefLogin, _prefPassword;
        private static int _prefSave = -1;
        private static int _joined = -1, _joinTries;
        private static float _readySince = -1f;
        private static string _stage = "starting";

        /// <summary>Tests: where this copy is (starting, signing, menu, joining, match), and why it is not free to join.</summary>
        internal static string StageNow { get { return _stage; } }
        internal static string FreeNow
        {
            get
            {
                try
                {
                    return "profile " + LoadProfile.profileLoaded + ", splash " + LoadProfile.splashScreenOn + ", menu " + MenuUp()
                           + ", connections " + Network.connections.Length + ", peer " + Peer.PeerType + ", flags " + SeatJoinWatch.Flags;
                }
                catch (Exception e) { return e.GetType().Name; }
            }
        }

        internal static int HostMatch { get { return _host == null ? 0 : _host.Int("match", 0); } }
        internal static int HostPort { get { return _host == null ? 0 : _host.Int("port", 0); } }

        /// <summary>The guns player one's gun game hands out (empty outside a gun game).</summary>
        internal static int[] HostGuns
        {
            get
            {
                string list = _host == null ? null : _host["guns"];
                if (string.IsNullOrEmpty(list)) return new int[0];
                var guns = new List<int>();
                foreach (string part in list.Split(','))
                {
                    int gun;
                    if (int.TryParse(part, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out gun)) guns.Add(gun);
                }
                return guns.ToArray();
            }
        }

        /// <summary>Main.Awake: the sign-in this copy uses is its player's own, never the one this PC remembers.</summary>
        internal static void UseOwnAccount()
        {
            if (_prefSave < 0)
            {
                _prefLogin = PlayerPrefs.GetString("Login");
                _prefPassword = PlayerPrefs.GetString("Password");
                _prefSave = PlayerPrefs.GetInt("SavePass");
            }
            Main.StandaloneMail = "Player" + Couch.Seat + "@splitscreen.local";
            Main.StandalonePass = Password;
            Main.SavePass = false;
            Main.PassHashed = false;
        }

        internal static void Starting()
        {
            Plugin.Log.LogInfo("split screen: this is player " + Couch.Seat + "'s copy, started by process " + Couch.HostPid);
            // Never write the shared settings files: player one's copy owns them.
            try
            {
                foreach (PluginInfo info in BepInEx.Bootstrap.Chainloader.PluginInfos.Values)
                    if (info.Instance != null) info.Instance.Config.SaveOnConfigSet = false;
            }
            catch (Exception e) { Plugin.Log.LogWarning("split screen: settings files: " + e.Message); }
            if (_prefSave < 0) UseOwnAccount();
            HideConsole();
        }

        /// <summary>BepInEx's log console is player one's business: the other copies keep theirs hidden.</summary>
        private static void HideConsole()
        {
            IntPtr console = Win32.GetConsoleWindow();
            if (console == IntPtr.Zero) return;
            if (Win32.IsWindowVisible(console)) Win32.ShowWindow(console, Win32.SwHide);
            _consoleHidden = true;
        }

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (!_consoleHidden || Time.frameCount % 30 == 0) HideConsole();
            if (now >= _nextRead) Read(now);
            if (_quitting) return;
            if (_window == IntPtr.Zero || !Win32.IsWindow(_window)) _window = Win32.GameWindow();
            if (_host != null)
            {
                Place();
                if (!_inputOn) StartInput();
            }
            CouchInput.Tick(false, _window);
            BotsLink.SetNow("CouchLocked", CouchInput.CursorLocked);
            SignIn();
            Join(now);
            // The player's own speaker is a nicety: trouble there must never stop the copy
            // reporting to player one or playing.
            try { CouchSpeaker.Tick(); }
            catch (Exception e) { SpeakerFailed(e); }
            if (now >= _nextWrite) Write(now);
            if (SeatTest.Requested) SeatTest.Tick();
            if (SeatTest.Live) SeatTest.LiveTick();
        }

        private static bool _speakerFailed;

        private static void SpeakerFailed(Exception e)
        {
            if (_speakerFailed) return;
            _speakerFailed = true;
            Plugin.Log.LogError("split screen: player " + Couch.Seat + "'s own speaker: " + e);
            try { CouchSpeaker.Stop(); } catch (Exception) { /* already reported above */ }
        }

        private static void Read(float now)
        {
            _nextRead = now + 0.3f;
            CouchLink link = CouchLink.Read(CouchLink.HostFile);
            bool hostAlive = HostAlive();
            if (link == null || !hostAlive)
            {
                if (_lostSince < 0f) _lostSince = now;
                // Player one's game is gone (or never wrote): close after a short grace.
                if (!hostAlive || now - _lostSince > 20f) Quit(hostAlive ? "player one's split screen is gone" : "player one's game closed");
                return;
            }
            _lostSince = -1f;
            if (_host == null || link.Long("session", 0) != _session)
            {
                _session = link.Long("session", 0);
                Plugin.Log.LogInfo("split screen: following player one's split screen (" + link["players"] + " players)");
            }
            _host = link;
            GunGame.GunGameView.Follow(link["gunlevels"], HostGuns);
            Players = Mathf.Clamp(link.Int("players", 2), 2, 4);
            _stacked = link.Int("stacked", 0) != 0;
            _screen = new Win32.Rect { Left = link.Int("screen.left", 0), Top = link.Int("screen.top", 0), Right = link.Int("screen.right", 1920), Bottom = link.Int("screen.bottom", 1080) };
            _hostWindow = new IntPtr(link.Int("hostwindow", 0));
            CouchInput.MouseScale = link.Float("mousescale", 0.1f);
            if (link.Int("quit", 0) != 0) Quit("player one ended split screen");
        }

        private static bool HostAlive()
        {
            if (Couch.HostPid <= 0) return false;
            try { return !Process.GetProcessById(Couch.HostPid).HasExited; }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        private static void Place()
        {
            if (_window == IntPtr.Zero) return;
            Win32.Rect tile = Couch.Tile(Players, _stacked, Couch.Seat, _screen);
            if (Couch.Place(_window, tile, true))
                Plugin.Log.LogInfo("split screen: player " + Couch.Seat + "'s part is " + tile.Left + "," + tile.Top + " " + tile.Width + "x" + tile.Height);
            if (Screen.width != tile.Width || Screen.height != tile.Height)
            {
                if (Time.frameCount % 120 == 0) Screen.SetResolution(tile.Width, tile.Height, false);
            }
            // This copy never keeps the keyboard: the window in front stays player one's.
            if (Win32.GetForegroundWindow() == _window && _hostWindow != IntPtr.Zero) Win32.SetForegroundWindow(_hostWindow);
        }

        private static void StartInput()
        {
            _inputOn = true;
            int seat = Couch.Seat;
            string keyboard = _host["keyboard" + seat], mouse = _host["mouse" + seat];
            int pad = _host.Int("pad" + seat, -1);
            if (SeatTest.Requested && keyboard.Length == 0 && pad < 0) keyboard = mouse = SeatTest.Device;
            bool own = keyboard.Length > 0 || mouse.Length > 0;
            CouchRaw.Start(mouse.Length > 0);
            CouchRaw.SetMine(keyboard, mouse);
            CouchRaw.Synthesize = true;
            CouchRaw.CursorX = Screen.width / 2;
            CouchRaw.CursorY = Screen.height / 2;
            CouchMessages.Start(_window, true, KexConfig.CouchKeepFocus.Value);
            CouchInput.Begin(own && keyboard.Length > 0, mouse.Length > 0, pad);
            BotsLink.SetNow("CouchDevice", pad >= 0 ? pad + 1 : 0);
            Audio.SecondSpeaker.Muted = true;
            CouchSpeaker.Use(seat);
        }

        // ------------------------------------------------------------------ signing in

        private static bool MenuUp()
        {
            try
            {
                return Main.UserInfo != null && Globals.I != null && Globals.I.maps != null && Globals.I.maps.Length > 0
                       && MainGUI.Instance != null && Peer.ClientGame == null && PrefabFactory.CurrentLevel == null;
            }
            catch (Exception) { return false; }
        }

        private static void SignIn()
        {
            if (!LoadProfile.profileLoaded)
            {
                if (_signing || Main.StandaloneLogined || !MenuUp()) return;
                _signing = true;
                _stage = "signing";
                UseOwnAccount();
                Login login = SingletoneComponent<Main>.Instance.GetComponentInChildren<Login>();
                Main.AddDatabaseRequestCallBack<StandaloneLoginRequest>(delegate
                {
                    Main.StandalonePass = string.Empty;
                    if (login != null) login.SuccessAction();
                    Main.StandaloneLogined = true;
                    EventFactory.Call("HidePopup", new Popup(WindowsID.Invite, Language.StandaloneLoginCaption, string.Empty, PopupState.StandaloneLogin, false, true, "ExitGame", string.Empty));
                    EventFactory.Call("StartSplash");
                    Plugin.Log.LogInfo("split screen: player " + Couch.Seat + " signed in");
                }, delegate
                {
                    if (login != null) login.FailedAction();
                    _signing = false;
                    Plugin.Log.LogWarning("split screen: player " + Couch.Seat + "'s sign-in was refused; trying again");
                }, Main.StandaloneMail, Main.StandalonePass);
                return;
            }
            if (!_prefsBack)
            {
                // The game remembered this copy's sign-in for the PC; player one's comes back.
                _prefsBack = true;
                PutPrefsBack();
            }
            if (LoadProfile.splashScreenOn)
            {
                LoadProfile.splashScreenOn = false;
                if (SplashGUI.I != null)
                {
                    SplashGUI.I.Hide(0.35f);
                    SplashGUI.I.buttonA.Hide(0.5f, 0f);
                }
                _stage = "menu";
            }
        }

        private static void PutPrefsBack()
        {
            if (_prefSave < 0) return;
            PlayerPrefs.SetString("Login", _prefLogin ?? string.Empty);
            PlayerPrefs.SetString("Password", _prefPassword ?? string.Empty);
            PlayerPrefs.SetInt("SavePass", _prefSave);
            PlayerPrefs.Save();
        }

        // ------------------------------------------------------------------ joining player one

        /// <summary>The copy is in its main menu, not in or on the way into a match.</summary>
        private static bool Free()
        {
            try
            {
                return LoadProfile.profileLoaded && !LoadProfile.splashScreenOn && MenuUp() && Network.connections.Length == 0
                       && Peer.PeerType == NetworkPeerType.Disconnected;
            }
            catch (Exception) { return false; }
        }

        /// <summary>Player one hosts a match this copy has not joined yet.</summary>
        internal static bool CanJoin { get { return HostMatch > 0 && HostPort > 0 && Free() && CreateGameWindow.WeaponDataReady(); } }

        private static bool InMatch()
        {
            try { return Peer.ClientGame != null; }
            catch (Exception) { return false; }   // the game's network object is not up yet
        }

        private static void Join(float now)
        {
            if (InMatch()) _stage = "match";
            else if (Free()) _stage = "menu";
            int match = HostMatch;
            if (match <= 0 || match == _joined || !Free() || now < _joinAt) return;
            // The menu has to have the player's weapons in first: a soldier spawned without them has no hands to hold a gun.
            if (!CreateGameWindow.WeaponDataReady()) { _readySince = -1f; return; }
            if (_readySince < 0f) _readySince = now;
            if (now - _readySince < 3f) return;
            if (_joinTries >= 12) { _joined = match; _joinTries = 0; Plugin.Log.LogWarning("split screen: player one's match " + match + " could not be joined"); return; }
            _joinTries++;
            _joinAt = now + 6f;
            JoinNow("player one hosts match " + match);
        }

        /// <summary>Joins player one's match through the game's own join (also the menu's JOIN PLAYER 1 button).</summary>
        internal static void JoinNow(string why)
        {
            int port = HostPort;
            if (port <= 0) return;
            int flags = SeatJoinWatch.Flags;
            Plugin.Log.LogInfo("split screen: joining 127.0.0.1:" + port + " (" + why + ")" + (flags == 1 ? string.Empty : "; the game's cheat flags are " + flags + ", so it will not try"));
            _stage = "joining";
            eNetwork.password = _host["password"];
            Peer.Info = null;
            Peer.JoinGame("127.0.0.1", port);
        }

        /// <summary>Called once the copy is in player one's match: no more tries for this one.</summary>
        internal static void Joined()
        {
            if (_joined == HostMatch) return;
            _joined = HostMatch;
            _joinTries = 0;
            Plugin.Log.LogInfo("split screen: player " + Couch.Seat + " is in player one's match " + _joined);
        }

        // ------------------------------------------------------------------ telling player one

        private static void Write(float now)
        {
            _nextWrite = now + 1f;
            if (InMatch() && HostMatch > 0) Joined();
            var link = new CouchLink();
            link.Set("session", _session);
            link.Set("pid", Process.GetCurrentProcess().Id);
            link.Set("window", _window.ToInt32());
            link["stage"] = _stage;
            link["nick"] = SafeNick();
            link.Write(CouchLink.SeatFile(Couch.Seat));
        }

        private static string SafeNick()
        {
            try { return Main.UserInfo != null ? Main.UserInfo.nick ?? string.Empty : string.Empty; }
            catch (Exception) { return string.Empty; }
        }

        private static void Quit(string why)
        {
            if (_quitting) return;
            _quitting = true;
            Plugin.Log.LogInfo("split screen: player " + Couch.Seat + "'s copy closes (" + why + ")");
            Quitting();
            Application.Quit();
            // The engine can stall on its way out of a match (seen in live run 113: still there after 8 s).
            // Nothing of this copy is left to save by then, so it is not left on the player's screen.
            var watchdog = new System.Threading.Thread(() =>
            {
                System.Threading.Thread.Sleep(3000);
                Plugin.Log.LogWarning("split screen: player " + Couch.Seat + "'s copy was still closing after 3 s; it ends itself");
                System.Threading.Thread.Sleep(200);
                Process.GetCurrentProcess().Kill();
            }) { IsBackground = true, Name = "CW Kex split screen close" };
            watchdog.Start();
        }

        internal static void Quitting()
        {
            if (!_prefsBack) PutPrefsBack();
            CouchInput.End();
            CouchMessages.Stop();
            CouchRaw.Stop();
            CouchSpeaker.Stop();
            CouchLink.Delete(CouchLink.SeatFile(Couch.Seat));
        }
    }
}
