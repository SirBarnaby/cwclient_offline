using System;
using System.Collections.Generic;
using CW.Kex.Couch;
using CW.Kex.ServerCreator;
using UnityEngine;

namespace CW.Kex.Settings
{
    /// <summary>
    /// The PLAYERS tab: how many play on this PC, what each of them plays with, and the button that
    /// splits the screen. A player is given their keyboard and mouse by pressing CHANGE and then a
    /// key on that keyboard and a click of that mouse (or A on a gamepad), the way a console asks
    /// "press A to join". Player one plays with whatever no one else has.
    /// </summary>
    internal static partial class KexSettingsPage
    {
        private const int PlayersGroup = 6;
        private const float ListenSeconds = 20f;

        private static int _shownPlayer = 1;
        private static int _listen;                 // the player being given devices, 0 when none
        private static bool _gotKeyboard, _gotMouse, _rawForListen;
        private static float _listenUntil;
        private static readonly CouchPad.State[] PadsBefore = new CouchPad.State[4];
        private static string _startProblem = string.Empty;
        /// <summary>Where CHANGE/DONE is drawn: a click there is the button, never a player picking their mouse.</summary>
        private static Rect _changeRect;

        /// <summary>The self-test presses CHANGE (or DONE) on the next drawing of the page, as a click would.</summary>
        internal static bool TestPressChange, TestPressStart;

        /// <summary>The live self-test turns to player N's controls, as the arrows would.</summary>
        internal static void ShowPlayer(int player)
        {
            _shownPlayer = player;
            StopListening();
        }

        /// <summary>A player is picking their keyboard and mouse right now.</summary>
        internal static bool Listening { get { return _listen != 0; } }

        /// <summary>The Players group, for the self-test to open.</summary>
        internal static int PlayersGroupIndex { get { return PlayersGroup; } }

        private static void Players(MainGUI gui)
        {
            bool running = Couch.Host.Running;
            bool seat = Couch.Couch.IsSeat;
            if (seat)
            {
                // Another player's copy: split screen is set up and ended in player one's.
                Note(gui, Text.CouchRunningHelp, 3);
                return;
            }

            Color before = gui.color;
            if (running) gui.color = new Color(1f, 1f, 1f, 0.45f);
            int players = Mathf.Clamp(KexConfig.CouchPlayers.Value, 1, 4);
            string[] counts = Text.CouchCounts;
            int count = Steps(gui, Text.SplitPlayers, players - 1, 4, counts[players - 1]) + 1;
            if (!running && count != players) { KexConfig.CouchPlayers.Value = count; players = count; _startProblem = string.Empty; }
            bool stacked = gui.CheckBox(new Vector2(X, _y), KexConfig.CouchStacked.Value, new Rect(40f, 0f, 400f, 30f), Text.SplitStacked, 16, players == 2 ? Label : Grey);
            if (!running && stacked != KexConfig.CouchStacked.Value) KexConfig.CouchStacked.Value = stacked;
            _y += Step;
            // Takes effect at once, in every player's copy.
            bool lighter = gui.CheckBox(new Vector2(X, _y), KexConfig.CouchLighter.Value, new Rect(40f, 0f, 400f, 30f), Text.SplitLighter, 16, players >= 2 ? Label : Grey);
            if (lighter != KexConfig.CouchLighter.Value) KexConfig.CouchLighter.Value = lighter;
            _y += Step + 8f;

            if (players < 2)
            {
                gui.color = before;
                StopListening();
                Note(gui, Text.CouchHelp, 4);
                return;
            }

            _shownPlayer = Mathf.Clamp(_shownPlayer, 1, players);
            int p = Mathf.Clamp(Steps(gui, Text.ControlsPlayer, _shownPlayer - 1, players, Text.PlayerName(_shownPlayer), 120f) + 1, 1, players);
            if (p != _shownPlayer) { _shownPlayer = p; StopListening(); }

            // What they play with, and the button that changes it.
            string with = p == 1 && CouchPlan.Pad(1) < 0 && !CouchPlan.HasOwnKeyboard(1) && CouchPlan.OthersOnKeyboards(players)
                ? (CouchPlan.SharedWithPlayerOne(players) ? Text.CouchPcRestShared : Text.CouchPcRest)
                : CouchPlan.Describe(p);
            gui.TextField(new Rect(X, _y, 120f, 30f), Text.CouchPlaysWith, 16, Label);
            gui.TextLabel(new Rect(X + 110f, _y, 230f, 30f), with, 15, "#FFFFFF", TextAnchor.UpperLeft);
            bool listening = _listen == p;
            var changeAt = new Vector2(X + 345f, _y - 4f);
            Texture2D changeLook = gui.server_window[15];
            _changeRect = new Rect(changeAt.x, changeAt.y, changeLook != null ? changeLook.width : 64f, changeLook != null ? changeLook.height : 64f);
            SelfTest.LiveTargets.Note("change", _changeRect);
            bool change = gui.Button(changeAt, gui.server_window[14], changeLook, gui.server_window[16],
                                     listening ? Text.CouchDone : Text.CouchChange, 15, "#FFFFFF").Clicked;
            if (TestPressChange && Event.current.type == EventType.Repaint) { TestPressChange = false; change = true; }
            if (change && !running)
            {
                if (listening) StopListening();
                else StartListening(p);
            }
            _y += Step;
            if (_listen == p)
            {
                Listen(p);
                Note(gui, Text.CouchListen(p), 2);
            }

            // A gamepad's own settings; keyboards and mice use the game's own keys and mouse speed in the player's copy.
            int pad = CouchPlan.Pad(p);
            if (pad >= 0)
            {
                if (!BotsLink.HasBots) Note(gui, Text.CouchPadsNeedBots, 2);
                else PadRows(gui, p);
            }
            if (p > 1) DeviceRow(gui, p - 1, Text.PlayerSpeaker);
            if (running && p > 1)
            {
                string now = Text.CouchNow(Couch.Host.StageOf(p), Couch.Host.NickOf(p));
                if (now.Length > 0)
                {
                    gui.color = before;
                    gui.TextField(new Rect(X, _y, 440f, 30f), now, 16, Blue);
                    if (running) gui.color = new Color(1f, 1f, 1f, 0.45f);
                    _y += Step;
                }
            }
            gui.color = before;

            if (_y < 330f) Note(gui, running ? Text.CouchRunningHelp : Text.CouchHelp, 4);
            else if (pad >= 0 && _y < 400f) Note(gui, Text.PadLayoutHelp(Mathf.RoundToInt(BotsLink.Ask("GetPlayer", 0f, p, "PadLayout"))), 3);

            // Start and end, where the page's other buttons are.
            if (_startProblem.Length > 0 && !running)
                gui.TextLabel(new Rect(X, 430f, 440f, 40f), _startProblem, 14, "#e06c5c", TextAnchor.UpperLeft);
            Texture2D startLook = gui.mainMenuButtons[1];
            if (startLook != null) SelfTest.LiveTargets.Note("start", new Rect(X + 20f, 465f, startLook.width, startLook.height));
            if (gui.Button(new Vector2(X + 20f, 465f), gui.mainMenuButtons[0], startLook, gui.mainMenuButtons[1],
                           running ? Text.CouchEnd : Text.CouchStart, 15, "#FFFFFF").Clicked
                || (TestPressStart && Event.current.type == EventType.Repaint && !(TestPressStart = false)))
            {
                StopListening();
                if (running) Couch.Host.End("ended on the Players page");
                else _startProblem = Couch.Host.Start() ?? string.Empty;
            }
        }

        private static void PadRows(MainGUI gui, int p)
        {
            float look = BotsLink.Ask("GetPlayer", 1f, p, "LookSpeed");
            float newLook = Mathf.Round(Slider(gui, Text.SplitStickSpeed, look, 0.3f, 3f, "x" + look.ToString("0.0")) * 10f) / 10f;
            if (Mathf.Abs(newLook - look) > 0.001f) BotsLink.Call("SetPlayer", p, "LookSpeed", newLook);
            PlayerCheck(gui, Text.SplitInvertY, p, "InvertLook", true);
            PlayerCheck(gui, Text.SplitAimAssist, p, "AimSlowdown", true);
            string[] layouts = Text.PadLayouts;
            int layout = Mathf.Clamp(Mathf.RoundToInt(BotsLink.Ask("GetPlayer", 0f, p, "PadLayout")), 0, layouts.Length - 1);
            int newLayout = Steps(gui, Text.ControlsButtons, layout, layouts.Length, layouts[layout], 140f);
            if (newLayout != layout) BotsLink.Call("SetPlayer", p, "PadLayout", (float)newLayout);
        }

        // ---------------------------------------------------------------- handing out devices

        private static void StartListening(int player)
        {
            _listen = player;
            _gotKeyboard = _gotMouse = false;
            _listenUntil = Time.realtimeSinceStartup + ListenSeconds;
            if (!CouchRaw.Running)
            {
                // Read every keyboard and mouse on its own just while a player is picking theirs.
                CouchRaw.Start(true);
                _rawForListen = true;
            }
            CouchRaw.ClearPresses();
            for (int i = 0; i < 4; i++) PadsBefore[i] = CouchPad.Read(i);
        }

        internal static void StopListening()
        {
            _listen = 0;
            if (!_rawForListen) return;
            _rawForListen = false;
            CouchRaw.Stop();
        }

        /// <summary>Once a frame while a player is picking: the first key, click or gamepad A since CHANGE is theirs.</summary>
        private static void Listen(int p)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (Time.realtimeSinceStartup > _listenUntil) { StopListening(); return; }
            for (int i = 0; i < 4; i++)
            {
                CouchPad.State now = CouchPad.Read(i);
                bool pressed = now.Connected && (now.Pressed(CouchPad.A, PadsBefore[i]) || now.Pressed(CouchPad.Start, PadsBefore[i]));
                PadsBefore[i] = now;
                if (!pressed) continue;
                CouchPlan.Release(null, false, i, p);
                KexConfig.CouchKeyboard[p - 1].Value = string.Empty;
                KexConfig.CouchMouse[p - 1].Value = string.Empty;
                KexConfig.CouchPad[p - 1].Value = i;
                _startProblem = string.Empty;
                StopListening();
                return;
            }
            List<CouchRaw.Press> presses = CouchRaw.TakePresses();
            // A click on DONE (or CHANGE) is someone pressing the button, not a player picking that mouse.
            bool onButton = _changeRect.Contains(Event.current.mousePosition);
            foreach (CouchRaw.Press press in presses)
            {
                string path = press.Device.Path;
                if (string.IsNullOrEmpty(path)) continue;
                if (path.StartsWith("(", StringComparison.Ordinal) && !(CouchRaw.TestDevices && path.StartsWith("(test", StringComparison.Ordinal))) continue;
                if (press.Click && onButton) continue;
                if (press.Click ? _gotMouse : _gotKeyboard) continue;
                if (!_gotKeyboard && !_gotMouse)
                {
                    // A fresh pick: what the player had before goes.
                    KexConfig.CouchPad[p - 1].Value = -1;
                    KexConfig.CouchKeyboard[p - 1].Value = string.Empty;
                    KexConfig.CouchMouse[p - 1].Value = string.Empty;
                }
                if (press.Click) { CouchPlan.Release(path, true, -1, p); KexConfig.CouchMouse[p - 1].Value = path; _gotMouse = true; }
                else { CouchPlan.TakeKeyboard(p, path, press.ArrowsSide); _gotKeyboard = true; }
                _startProblem = string.Empty;
            }
            if (_gotKeyboard && _gotMouse) StopListening();
        }
    }
}
