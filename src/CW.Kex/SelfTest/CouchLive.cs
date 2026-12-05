using System;
using System.Collections;
using System.Globalization;
using System.IO;
using CW.Kex.Couch;
using CW.Kex.ServerCreator;
using UnityEngine;

namespace CW.Kex.SelfTest
{
    /// <summary>
    /// The live split-screen test (<c>-kexonly=couchlive</c>, with <c>-kextestdevices</c>, on the PC's
    /// real desktop): everything a group of players would do, done through Windows itself. The
    /// Players page is worked with real clicks; each other player's keyboard and mouse are made-up
    /// devices whose keys and moves Windows delivers to every copy of the game like a real
    /// keyboard's and mouse's; the main menu's CREATE GAME and the create window's CREATE are
    /// clicked with player one's own cursor; in the match every player walks, turns and opens their
    /// menu while the others must not move. Pictures of the whole screen show the cursors as a
    /// person sees them, and each copy's frame rate is measured. If a person uses the PC
    /// meanwhile the test stops at once and gives it back.
    /// </summary>
    internal static partial class SelfTest
    {
        internal static bool LiveTest { get { return _dir != null && _only != null && _only.Contains("couchlive"); } }

        private static readonly int LivePlayers = Mathf.Clamp(ArgInt("-kexplayers=", 2), 2, 4);
        private static bool _liveStopped;
        private static IntPtr _liveWindow;
        private static string _ownerLogin;

        private const int VkW = 0x57, VkEscape = 0x1B, VkK = 0x4B, VkUp = 0x26, VkBack = 0x08;

        /// <summary>-kexshare: players one and two share player one's keyboard (two take its arrows side).</summary>
        private static readonly bool Share = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-kexshare") >= 0;

        /// <summary>Whose keyboard (as a test device) player <paramref name="p"/> types on.</summary>
        private static int Board(int p) { return Share && p == 2 ? 1 : p; }

        /// <summary>Player <paramref name="p"/>'s key for walking forward and for the menu.</summary>
        private static int Forward(int p) { return Share && p == 2 ? VkUp : VkW; }
        private static int MenuKey(int p) { return Share && p == 2 ? VkBack : VkEscape; }

        private static int ArgInt(string prefix, int fallback)
        {
            foreach (string a in Environment.GetCommandLineArgs())
            {
                int v;
                if (a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && int.TryParse(a.Substring(prefix.Length), out v)) return v;
            }
            return fallback;
        }

        /// <summary>A person touched the PC (or the game lost the front): the test ends here.</summary>
        private static bool LiveStop()
        {
            if (_liveStopped) return true;
            if (!LiveInput.PersonActive && LiveInput.Refused.Length == 0) return false;
            _liveStopped = true;
            Check("live test ran without a person needing the PC (" + (LiveInput.PersonActive ? LiveInput.PersonSaw : LiveInput.Refused) + ")", false);
            Line("the live test stops here and gives the PC back");
            if (Couch.Host.Running) Couch.Host.End("live test stopped");
            LiveInput.StopWatching();
            return true;
        }

        private static IEnumerator LiveStart()
        {
            Step("live: the PC");
            LiveTargets.On = true;
            _ownerLogin = PlayerPrefs.GetString("Login");
            _liveWindow = Couch.Win32.GameWindow();
            Line("live split screen test: " + LivePlayers + " players, test devices " + (CouchRaw.TestDevices ? "on" : "OFF") + ", window " + Screen.width + "x" + Screen.height + ", " + LiveInput.Power());
            if (!Check("the made-up players' devices are switched on (-kextestdevices)", CouchRaw.TestDevices)) { _liveStopped = true; yield break; }
            if (LiveInput.Headless)
            {
                // A desktop of its own: the PC stays the owner's; nothing waits for them or watches them.
                Line("headless: every player's input goes straight into each copy's own reading of keyboards and mice");
                try { File.Delete(LiveInput.InputFile); } catch (IOException) { }
            }
            float until = Time.realtimeSinceStartup + 600f;
            while (!LiveInput.Headless && LiveInput.IdleMs() < 45000 && Time.realtimeSinceStartup < until) yield return Wait(2f);
            if (!LiveInput.Headless && !Check("nobody used the PC for 45 s before the live test (idle " + LiveInput.IdleMs() / 1000 + " s)", LiveInput.IdleMs() >= 45000))
            {
                _liveStopped = true;
                yield break;
            }
            if (!LiveInput.Headless)
            {
                Line("watching for a person at the PC");
                LiveInput.WatchPerson();
                yield return Wait(1f);
                Line("watch running");
                for (int i = 0; i < 5 && !LiveInput.GameInFront(); i++)
                {
                    LiveInput.BringToFront(_liveWindow);
                    yield return Wait(0.5f);
                }
                if (!Check("the game's window is in front", LiveInput.GameInFront())) { _liveStopped = true; LiveInput.StopWatching(); yield break; }
            }

            // ---- the Players page, with real clicks
            Step("live: players page");
            KexConfig.CouchPlayers.Value = LivePlayers;
            for (int p = 2; p <= 4; p++) CouchPlan.Clear(p);
            KexConfig.SplitSpeaker2.Value = KexConfig.SplitSpeaker3.Value = KexConfig.SplitSpeaker4.Value = string.Empty;
            EventFactory.Call("ShowSettings", null);
            yield return Wait(1.2f);
            var settings = Forms.Get(typeof(SettingsGUI)) as SettingsGUI;
            if (!Check("settings window opens", settings != null && settings.Visible)) { _liveStopped = true; yield break; }
            settings.settingsState = SettingsState.GAME;
            Settings.KexSettingsPage.ShowGroup(Settings.KexSettingsPage.PlayersGroupIndex);
            yield return Wait(0.8f);
            int stress = ArgInt("-kexstress=", 0);
            if (stress > 0)
            {
                yield return LiveStress(stress);
                _liveStopped = true;
                yield break;
            }
            for (int p = 2; p <= LivePlayers; p++)
            {
                Settings.KexSettingsPage.ShowPlayer(p);
                yield return Wait(0.6f);
                if (p == 2)
                {
                    // CHANGE and then DONE right away, both with player one's mouse: that click is the button's.
                    yield return LiveClick("change");
                    yield return Wait(0.6f);
                    Check("CHANGE (clicked) listens for player two's keyboard and mouse", Settings.KexSettingsPage.Listening);
                    yield return LiveClick("change");
                    yield return Wait(0.6f);
                    Check("DONE (clicked with player one's mouse) stops listening and gives that mouse to nobody (player two has \"" + CouchPlan.Mouse(2) + "\")",
                          !Settings.KexSettingsPage.Listening && CouchPlan.Mouse(2).Length == 0);
                    if (LiveStop()) yield break;
                }
                yield return LiveClick("change");
                yield return Wait(0.6f);
                Check("CHANGE (clicked) listens for player " + p + "'s keyboard and mouse", Settings.KexSettingsPage.Listening);
                // The player presses a key on their keyboard and clicks with their mouse, on the words beside the button.
                Rect change;
                if (LiveTargets.Find("change", out change)) yield return CursorOnWindow(change.xMin - 110f, change.center.y);
                // Sharing: player two presses an arrow on player one's keyboard to take its arrows side.
                LiveInput.Key(Board(p), Forward(p) == VkUp ? VkUp : VkK, false);
                LiveInput.Key(Board(p), Forward(p) == VkUp ? VkUp : VkK, true);
                yield return Wait(0.3f);
                LiveInput.Mouse(p, 0, 0, LiveInput.LeftDown);
                LiveInput.Mouse(p, 0, 0, LiveInput.LeftUp);
                yield return Wait(0.8f);
                if (LiveStop()) yield break;
                string board = Share && p == 2 ? KeyboardHalf.Spec(CouchRaw.TestPath(1, false), Half.Arrows) : CouchRaw.TestPath(p, false);
                Check("player " + p + " got " + (Share && p == 2 ? "the arrows side of player one's keyboard" : "their own keyboard") + " and mouse by pressing a key and clicking (" + CouchPlan.Describe(p) + ")",
                      CouchPlan.Keyboard(p) == board && CouchPlan.Mouse(p) == CouchRaw.TestPath(p, true) && !Settings.KexSettingsPage.Listening);
            }
            Settings.KexSettingsPage.ShowPlayer(1);
            yield return Wait(0.5f);
            yield return Shot("live-01-players-page");
            yield return LiveClick("start");
            yield return Wait(1f);
            if (LiveStop()) yield break;
            if (!Check("START SPLIT SCREEN (clicked) starts split screen for " + LivePlayers + " players", Couch.Host.Running)) { _liveStopped = true; yield break; }
            Settings.KexSettingsPage.Open = false;
            EventFactory.Call("HideSettings", null);

            // ---- every copy in its menu
            Step("live: split menu");
            until = Time.realtimeSinceStartup + 240f;
            while (!AllSeats("menu") && Couch.Host.Running && Time.realtimeSinceStartup < until && !LiveStop()) yield return Wait(1f);
            if (LiveStop()) yield break;
            for (int p = 2; p <= LivePlayers; p++)
                Line("player " + p + ": player one sees stage \"" + Couch.Host.StageOf(p) + "\"; the copy says \"" + SeatText(p, "stage") + "\" (" + SeatText(p, "free") + ")");
            if (!Check("every player's copy signed in and is in its main menu", AllSeats("menu"))) { _liveStopped = true; Couch.Host.End("live test"); yield break; }
            yield return Wait(4f);
            // A copy that has just got its part of the screen puts its cursor in the middle once: wait
            // until no cursor has moved for a second, so a check never takes that for another player's mouse.
            for (int i = 0; i < 10; i++)
            {
                string before = CursorsNow();
                yield return Wait(1f);
                if (CursorsNow() == before) break;
            }
            yield return LiveCursors("menu");
            if (LiveStop()) yield break;
            yield return LiveSeatClicks();
            if (LiveStop()) yield break;
            yield return LivePace("menu", 10f);
        }

        /// <summary>The create window is opened with CREATE GAME, clicked with player one's own cursor.</summary>
        private static IEnumerator LiveOpenCreate()
        {
            Step("live: create game");
            yield return VirtualClick("creategame");
            yield return Wait(1.5f);
            var form = Forms.Get(typeof(ServerGUI)) as ServerGUI;
            Check("CREATE GAME (clicked with player one's cursor) opens the create window", form != null && form.Visible);
        }

        private static IEnumerator LivePressCreate()
        {
            yield return VirtualClick("create");
            yield return Wait(2f);
            var form = Forms.Get(typeof(ServerGUI)) as ServerGUI;
            Check("CREATE (clicked with player one's cursor) starts hosting the match", Main.IsGameLoaded || (Peer.IsHost && (form == null || !form.Visible)));
        }

        private static IEnumerator LiveMatch()
        {
            if (_liveStopped || !Couch.Host.Running) yield break;
            Step("live: in the match");
            float until = Time.realtimeSinceStartup + 180f;
            while (!AllSeatsAlive() && Time.realtimeSinceStartup < until && !LiveStop()) yield return Wait(1f);
            if (LiveStop()) yield break;
            if (!Check("every player's copy joined the match and spawned", AllSeatsAlive())) { Couch.Host.End("live test"); yield break; }
            BotsLink.Console("botstop");
            yield return Wait(3f);
            yield return Shot("live-04-player-one");
            Line("player one's in-match interface: " + Couch.HudWatch.State());
            Check("player one's in-match interface is drawn", Couch.HudWatch.Drawn > 0);
            for (int p = 2; p <= LivePlayers; p++)
            {
                CouchLink s = Seat(p);
                // A report being written at that moment reads as none: take the next one.
                for (float readBy = Time.realtimeSinceStartup + 3f; s == null && Time.realtimeSinceStartup < readBy; s = Seat(p)) yield return Wait(0.25f);
                Line("player " + p + "'s in-match interface: " + (s != null ? s["hud"] : "?"));
                Check("player " + p + "'s in-match interface is drawn", s != null && s.Float("huddrawn", 0f) > 0f);
            }
            for (int p = 2; p <= LivePlayers; p++) File.WriteAllText(Path.Combine(_dir, "seat" + p + "-shot.txt"), "live-04-player-" + p);

            for (int p = 1; p <= LivePlayers; p++)
            {
                yield return LiveWalk(p);
                if (LiveStop()) yield break;
                yield return LiveTurn(p);
                if (LiveStop()) yield break;
            }

            // A player's own menu, opened on their own keyboard, worked with their own cursor.
            for (int p = LivePlayers; p >= 1; p--)
            {
                yield return LiveMenu(p);
                if (LiveStop()) yield break;
            }

            BotsLink.Console("botstart");
            yield return Wait(4f);
            yield return LivePace("match", 20f);
            BotsLink.Console("botperf");
            yield return LivePerf();
            Line("player one was killed " + _deaths + " time(s) while the bots played and was put back in each time; now " + (LocalAlive() ? "alive" : "dead"));
            yield return Shot("live-07-player-one");
            for (int p = 2; p <= LivePlayers; p++) File.WriteAllText(Path.Combine(_dir, "seat" + p + "-shot.txt"), "live-07-player-" + p);
            yield return Wait(1.5f);
            BotsLink.Console("botstop");

            Step("live: end");
            Couch.Host.End("live test");
            until = Time.realtimeSinceStartup + 20f;
            while (Couch.Host.Running && Time.realtimeSinceStartup < until) yield return Wait(0.5f);
            Check("split screen ended and every other copy closed", !Couch.Host.Running);
            string remembered = PlayerPrefs.GetString("Login");
            Check("the PC still remembers player one's sign-in, not another player's (" + remembered + ")", remembered == _ownerLogin);
            LiveInput.StopWatching();
            LiveTargets.On = false;
        }

        private static IEnumerator LiveWalk(int p)
        {
            Vector3[] before = AllFeet();
            LiveInput.Key(Board(p), Forward(p), false);
            yield return Wait(2.5f);
            LiveInput.Key(Board(p), Forward(p), true);
            yield return Wait(0.8f);
            Vector3[] after = AllFeet();
            string others = string.Empty;
            bool stillOthers = true;
            for (int q = 1; q <= LivePlayers; q++)
            {
                if (q == p) continue;
                float d = Flat(after[q] - before[q]);
                // Farther than anyone walks in 3 s: that player died and came back at a spawn point.
                bool respawned = d > 40f;
                others += " player " + q + " " + d.ToString("F1") + " m" + (respawned ? " (died and respawned)" : string.Empty);
                if (d > 0.5f && !respawned) stillOthers = false;
            }
            float mine = Flat(after[p] - before[p]);
            Check("player " + p + " walks on their own " + (Forward(p) == VkUp ? "Up arrow" : "W") + " (" + mine.ToString("F1") + " m) and nobody else moves (" + others.Trim() + ")", mine > 2f && stillOthers);
        }

        private static IEnumerator LiveTurn(int p)
        {
            float[] before = AllYaw();
            Vector3[] were = AllFeet();
            for (int i = 0; i < 15; i++)
            {
                LiveInput.Mouse(p, 20, 0, LiveInput.Move);
                yield return null;
            }
            yield return Wait(0.8f);
            float[] after = AllYaw();
            Vector3[] are = AllFeet();
            string others = string.Empty;
            bool stillOthers = true;
            for (int q = 1; q <= LivePlayers; q++)
            {
                if (q == p) continue;
                float d = Mathf.Abs(Mathf.DeltaAngle(before[q], after[q]));
                bool respawned = Flat(are[q] - were[q]) > 40f;
                others += " player " + q + " " + d.ToString("F0") + "°" + (respawned ? " (died and respawned)" : string.Empty);
                if (d > 1f && !respawned) stillOthers = false;
            }
            float mine = Mathf.Abs(Mathf.DeltaAngle(before[p], after[p]));
            Check("player " + p + " turns with their own mouse (" + mine.ToString("F0") + "°) and nobody else turns (" + others.Trim() + ")", mine > 5f && stillOthers);
        }

        private static IEnumerator LiveMenu(int p)
        {
            LiveInput.Key(Board(p), MenuKey(p), false);
            LiveInput.Key(Board(p), MenuKey(p), true);
            yield return Wait(1.2f);
            int draws0 = Draws(p);
            int[] c0 = CursorOf(p);
            for (int i = 0; i < 8; i++)
            {
                LiveInput.Mouse(p, 12, 6, LiveInput.Move);
                yield return Wait(0.03f);
            }
            yield return Wait(0.8f);
            int[] c1 = CursorOf(p);
            bool othersPlaying = true;
            string notPlaying = string.Empty;
            for (int q = 1; q <= LivePlayers; q++)
            {
                if (q == p || Locked(q)) continue;
                bool alive = q == 1 ? LocalAlive() : SeatInt(q, "alive") == 1;
                notPlaying += " player " + q + (alive ? " has a cursor" : " is dead");
                // A dead player has the respawn screen's cursor: that is the game's own, not this player's menu.
                if (alive) othersPlaying = false;
            }
            Check("player " + p + "'s " + (MenuKey(p) == VkBack ? "Backspace" : "Esc") + " opens their own menu with their own cursor drawn and moving (" + c0[0] + "," + c0[1] + " to " + c1[0] + "," + c1[1]
                  + ", drawn " + (Draws(p) - draws0) + " times, menu " + (Locked(p) ? "not open" : "open") + "); everyone else keeps playing"
                  + (notPlaying.Length > 0 ? " (" + notPlaying.Trim() + ")" : string.Empty),
                  !Locked(p) && Draws(p) > draws0 && (c1[0] != c0[0] || c1[1] != c0[1]) && othersPlaying);
            LiveInput.Key(Board(p), MenuKey(p), false);
            LiveInput.Key(Board(p), MenuKey(p), true);
            yield return Wait(1.2f);
            Check("player " + p + "'s " + (MenuKey(p) == VkBack ? "Backspace" : "Esc") + " closes their menu again", Locked(p));
        }

        /// <summary>Every player's cursor moves with their own mouse only, and each is drawn.</summary>
        private static IEnumerator LiveCursors(string where)
        {
            for (int p = 1; p <= LivePlayers; p++)
            {
                int[][] before = AllCursors();
                int[] draws = new int[5];
                for (int q = 1; q <= LivePlayers; q++) draws[q] = Draws(q);
                int sx = p == 1 ? -9 : 9, sy = p == 1 ? -6 : 6;
                for (int i = 0; i < 10; i++)
                {
                    LiveInput.Mouse(p, sx, sy, LiveInput.Move);
                    yield return Wait(0.02f);
                }
                yield return Wait(1f);
                int[][] after = AllCursors();
                string others = string.Empty;
                bool still = true;
                for (int q = 1; q <= LivePlayers; q++)
                {
                    if (q == p) continue;
                    int d = Math.Abs(after[q][0] - before[q][0]) + Math.Abs(after[q][1] - before[q][1]);
                    others += " player " + q + " " + d + " px";
                    if (d > 2) still = false;
                }
                int mx = after[p][0] - before[p][0], my = after[p][1] - before[p][1];
                Check("in the " + where + ", player " + p + "'s cursor follows their own mouse (" + mx + "," + my + " px) and no other cursor moves (" + others.Trim() + ")",
                      Math.Sign(mx) == Math.Sign(sx) && Math.Sign(my) == Math.Sign(sy) && Math.Abs(mx) >= 30 && still);
                bool drawn = true;
                string counts = string.Empty;
                for (int q = 1; q <= LivePlayers; q++)
                {
                    counts += " " + (Draws(q) - draws[q]);
                    if (Draws(q) <= draws[q]) drawn = false;
                }
                Check("in the " + where + ", every player's own cursor is drawn (draws in a second:" + counts + ")", drawn);
                if (LiveStop()) yield break;
            }
            for (int p = 1; p <= LivePlayers; p++)
            {
                yield return LiveArrow(p, where);
                if (LiveStop()) yield break;
            }
        }

        /// <summary>The player's arrow is in their finished picture where their cursor is, and the engine's menus have the mouse there too.</summary>
        private static IEnumerator LiveArrow(int p, string where)
        {
            int before = p == 1 ? CouchInput.ArrowCheckCount : SeatInt(p, "arrowcount");
            if (p == 1) Couch.CouchRunner.CheckArrow();
            else File.WriteAllText(Path.Combine(_dir, "seat" + p + "-arrow.txt"), "look");
            float until = Time.realtimeSinceStartup + 4f;
            while ((p == 1 ? CouchInput.ArrowCheckCount : SeatInt(p, "arrowcount")) <= before && Time.realtimeSinceStartup < until) yield return Wait(0.1f);
            string result = p == 1 ? CouchInput.ArrowCheckResult : SeatText(p, "arrow");
            int seen = 0, all = 1;
            string[] words = (result ?? string.Empty).Split(' ');
            if (words.Length >= 2 && words[0] == "seen")
            {
                string[] parts = words[1].Split('/');
                if (parts.Length == 2) { int.TryParse(parts[0], out seen); int.TryParse(parts[1], out all); }
            }
            Check("in the " + where + ", player " + p + "'s arrow is in their picture where their cursor is (" + result + ")", seen * 10 >= all * 9);
            int[] cursor = CursorOf(p);
            int ex, ey;
            if (p == 1) { ex = (int)CouchInput.EngineMouse.x; ey = (int)CouchInput.EngineMouse.y; }
            else SeatPair(p, "engine", out ex, out ey);
            Check("in the " + where + ", the engine's menus have player " + p + "'s mouse where their arrow is (engine " + ex + "," + ey + ", arrow " + cursor[0] + "," + cursor[1] + ")",
                  Math.Abs(ex - cursor[0]) <= 2 && Math.Abs(ey - cursor[1]) <= 2);
        }

        /// <summary>Every other player opens SETTINGS in their own main menu with their own cursor and mouse.</summary>
        private static IEnumerator LiveSeatClicks()
        {
            for (int p = 2; p <= LivePlayers; p++)
            {
                int bx = 0, by = 0, bw = 0, bh = 0;
                bool known = false;
                // The copy reports its button once its menu has drawn it; give a busy copy a few seconds.
                float waitUntil = Time.realtimeSinceStartup + 6f;
                while (true)
                {
                    string[] r = SeatText(p, "settingsbutton").Split(',');
                    known = r.Length == 4 && int.TryParse(r[0], out bx) && int.TryParse(r[1], out by) && int.TryParse(r[2], out bw) && int.TryParse(r[3], out bh) && bw > 0;
                    if (known || Time.realtimeSinceStartup > waitUntil) break;
                    yield return Wait(0.25f);
                }
                if (!Check("player " + p + "'s SETTINGS button is on their screen to click", known)) continue;
                int cx = bx + bw / 2, cy = by + bh / 2;
                for (int tries = 0; tries < 12; tries++)
                {
                    int[] at = CursorOf(p);
                    int dx = cx - at[0], dy = cy - at[1];
                    if (Math.Abs(dx) <= 3 && Math.Abs(dy) <= 3) break;
                    int steps = Math.Max(1, Math.Max(Math.Abs(dx), Math.Abs(dy)) / 25);
                    for (int i = 0; i < steps; i++)
                    {
                        LiveInput.Mouse(p, dx / steps + (i == steps - 1 ? dx % steps : 0), dy / steps + (i == steps - 1 ? dy % steps : 0), LiveInput.Move);
                        yield return Wait(0.01f);
                    }
                    yield return Wait(0.5f);
                    if (LiveStop()) yield break;
                }
                int[] cur = CursorOf(p);
                LiveInput.Mouse(p, 0, 0, LiveInput.LeftDown);
                yield return Wait(0.08f);
                LiveInput.Mouse(p, 0, 0, LiveInput.LeftUp);
                float until = Time.realtimeSinceStartup + 3f;
                while (SeatInt(p, "settings") != 1 && Time.realtimeSinceStartup < until) yield return Wait(0.1f);
                Check("player " + p + " opens SETTINGS by clicking it with their own cursor (cursor " + cur[0] + "," + cur[1] + ", button " + cx + "," + cy + ", the menu saw the click at " + SeatText(p, "click") + ")",
                      SeatInt(p, "settings") == 1);
                Check("player one's menu is still closed after player " + p + "'s click", !(Forms.Get(typeof(SettingsGUI)) is SettingsGUI s1 && s1.Visible));
                File.WriteAllText(Path.Combine(_dir, "seat" + p + "-closesettings.txt"), "close");
                until = Time.realtimeSinceStartup + 3f;
                while (SeatInt(p, "settings") != 0 && Time.realtimeSinceStartup < until) yield return Wait(0.1f);
                if (LiveStop()) yield break;
            }
        }

        private static string HostPart(string both) { int bar = both.IndexOf('|'); return bar < 0 ? both : both.Substring(0, bar); }

        private static string SeatPart(string both) { int bar = both.IndexOf('|'); return bar < 0 ? both : both.Substring(bar + 1); }

        private static int SeatInt(int p, string key)
        {
            CouchLink s = Seat(p);
            return s != null ? s.Int(key, 0) : 0;
        }

        private static string SeatText(int p, string key)
        {
            CouchLink s = Seat(p);
            return s != null ? s[key] ?? string.Empty : string.Empty;
        }

        private static void SeatPair(int p, string key, out int x, out int y)
        {
            x = y = -1;
            string[] xy = SeatText(p, key).Split(',');
            if (xy.Length == 2) { int.TryParse(xy[0], out x); int.TryParse(xy[1], out y); }
        }

        /// <summary>Where a split-screen frame's time goes: the same match measured with parts of the drawing switched off.</summary>
        private static IEnumerator LivePerf()
        {
            // Every copy changes the same way at once, so each line says what that part costs the whole split screen.
            // The same two set-ups taken in turn, so a laptop warming up as it goes counts against both alike.
            string[][] steps =
            {
                new[] { "the default (one frame rate for every copy)", "reset" },
                new[] { "each copy at its own rate (as before)", "fair=0|reset" },
                new[] { "the default, again", "fair=1|reset" },
                new[] { "each copy at its own rate, again", "fair=0|reset" },
                new[] { "the default, a third time", "fair=1|reset" },
            };
            foreach (string[] step in steps)
            {
                int[] done = new int[5];
                for (int p = 2; p <= LivePlayers; p++)
                {
                    done[p] = SeatInt(p, "perfdone");
                    File.WriteAllText(Path.Combine(_dir, "seat" + p + "-perf.txt"), SeatPart(step[1]));
                }
                foreach (string command in HostPart(step[1]).Split('\n')) CouchPerfProbe.Apply(command);
                float until = Time.realtimeSinceStartup + 3f;
                for (int p = 2; p <= LivePlayers; p++)
                    while (SeatInt(p, "perfdone") <= done[p] && Time.realtimeSinceStartup < until) yield return Wait(0.1f);
                yield return PlayFor(12f);
                string line = "frame rate, " + step[0] + ": player one " + CouchPace.Fps.ToString("F0") + " fps (1% low " + CouchPace.Low.ToString("F0") + ", longest " + CouchPace.WorstMs.ToString("F0")
                              + " ms, " + CouchPace.Hitches + " frames over 100 ms, " + CouchPace.Collections + " heap collections)";
                for (int p = 2; p <= LivePlayers; p++)
                {
                    CouchLink s = Seat(p);
                    line += ", player " + p + " " + (s != null ? s["fps"] + " fps (1% low " + s["low"] + ", longest " + s["worst"] + " ms, " + s["hitches"] + " over 100 ms, " + s["gcs"] + " collections)" : "?");
                }
                Line(line);
                if (LiveStop()) yield break;
            }
        }

        /// <summary>Waits while the match plays, putting player one back in when a bot has killed them (the other players' copies do that themselves).</summary>
        private static IEnumerator PlayFor(float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < until)
            {
                if (MatchRunning() && !LocalAlive())
                {
                    if (!_wasDead) _deaths++;
                    _wasDead = true;
                    TrySpawn();
                }
                else _wasDead = false;
                yield return Wait(0.5f);
            }
        }

        private static int _deaths;
        private static bool _wasDead;

        /// <summary>
        /// Menus must keep 30 frames a second. In a match every copy draws a whole game on one GPU: on
        /// the test PC (Intel UHD 620) a single copy with bots plays at about 30, so a split match is
        /// held to 20 (player one also hosts the match and its bots).
        /// </summary>
        private static IEnumerator LivePace(string where, float seconds)
        {
            float need = where == "match" ? 20f : 30f;
            yield return PlayFor(seconds);
            string line = "frame rate in the " + where + ": player one " + CouchPace.Fps.ToString("F0") + " fps (1% low " + CouchPace.Low.ToString("F0") + ", longest " + CouchPace.WorstMs.ToString("F0") + " ms)";
            bool ok = CouchPace.Fps >= need;
            for (int p = 2; p <= LivePlayers; p++)
            {
                CouchLink s = Seat(p);
                float fps = s != null ? s.Float("fps", 0f) : 0f;
                line += ", player " + p + " " + fps.ToString("F0") + " fps (1% low " + (s != null ? s["low"] : "?") + ", longest " + (s != null ? s["worst"] : "?") + " ms)";
                if (fps < need) ok = false;
            }
            Line(line);
            Check("every copy plays at " + need.ToString("F0") + " frames a second or more in the " + where, ok);
        }

        // ---------------------------------------------------------------- clicks

        /// <summary>Before split screen: the real cursor onto a button and a click with player one's mouse.</summary>
        /// <summary>
        /// -kexstress=N: CHANGE, a key and a click of player two's devices, DONE, N times over (the
        /// moment the game once crashed at); -kexrawoff=kbd|mice|pads leaves one part of it out.
        /// </summary>
        private static IEnumerator LiveStress(int rounds)
        {
            Step("live: stress CHANGE");
            Settings.KexSettingsPage.ShowPlayer(2);
            yield return Wait(0.6f);
            Line("stress: " + rounds + " rounds of CHANGE, key, click, DONE; left out: " + (CouchRaw.TestLeftOut.Length > 0 ? CouchRaw.TestLeftOut : "nothing"));
            for (int i = 1; i <= rounds; i++)
            {
                yield return LiveClick("change");
                LiveInput.Key(2, VkK, false);
                LiveInput.Key(2, VkK, true);
                for (int m = 0; m < 10; m++) { LiveInput.Mouse(2, 7, 3, LiveInput.Move); LiveInput.Mouse(1, -3, 2, LiveInput.Move); yield return null; }
                yield return Wait(0.2f);
                if (Settings.KexSettingsPage.Listening) yield return LiveClick("change");
                yield return Wait(0.2f);
                if (LiveStop()) yield break;
                if (i % 10 == 0) Line("stress: " + i + " rounds done");
            }
            Check("the game came through " + rounds + " rounds of CHANGE and DONE", true);
        }

        private static IEnumerator LiveClick(string name)
        {
            Rect r;
            if (!LiveTargets.Find(name, out r)) { Check("button \"" + name + "\" is on screen to click", false); yield break; }
            if (LiveInput.Headless)
            {
                // Before the screen is split, player one's clicks are the engine's own Windows mouse, which
                // a desktop of its own does not have: the button is pressed as the page's own click would.
                if (name == "change") Settings.KexSettingsPage.TestPressChange = true;
                else if (name == "start") Settings.KexSettingsPage.TestPressStart = true;
                yield return Wait(0.4f);
                yield break;
            }
            yield return CursorOnWindow(r.center.x, r.center.y);
            LiveInput.Mouse(1, 0, 0, LiveInput.LeftDown);
            yield return Wait(0.08f);
            LiveInput.Mouse(1, 0, 0, LiveInput.LeftUp);
            yield return Wait(0.3f);
        }

        private static IEnumerator CursorOnWindow(float x, float y)
        {
            if (LiveInput.Headless) yield break;
            int dx, dy;
            LiveInput.ClientToDesktop(_liveWindow, x, y, out dx, out dy);
            LiveInput.CursorTo(dx, dy);
            yield return null;
            yield return null;
            yield return Wait(0.15f);
        }

        /// <summary>While split: player one's own cursor is moved onto a button by their mouse, then clicks.</summary>
        private static IEnumerator VirtualClick(string name)
        {
            Rect r = default(Rect);
            float until = Time.realtimeSinceStartup + 5f;
            while (!LiveTargets.Find(name, out r) && Time.realtimeSinceStartup < until) yield return null;
            if (!Check("button \"" + name + "\" is on player one's screen to click", LiveTargets.Find(name, out r))) yield break;
            for (int tries = 0; tries < 6; tries++)
            {
                int ex = (int)r.center.x - CouchRaw.CursorX, ey = (int)r.center.y - CouchRaw.CursorY;
                if (Math.Abs(ex) <= 3 && Math.Abs(ey) <= 3) break;
                int steps = Math.Max(1, Math.Max(Math.Abs(ex), Math.Abs(ey)) / 25);
                for (int i = 0; i < steps; i++)
                {
                    LiveInput.Mouse(1, ex / steps + (i == steps - 1 ? ex % steps : 0), ey / steps + (i == steps - 1 ? ey % steps : 0), LiveInput.Move);
                    yield return Wait(0.01f);
                }
                yield return Wait(0.3f);
                if (LiveStop()) yield break;
            }
            Line("player one's cursor at " + CouchRaw.CursorX + "," + CouchRaw.CursorY + " for \"" + name + "\" at " + r.center.x.ToString("F0") + "," + r.center.y.ToString("F0")
                 + "; the engine has the mouse at " + CouchInput.EngineMouse.x.ToString("F0") + "," + CouchInput.EngineMouse.y.ToString("F0"));
            LiveInput.Mouse(1, 0, 0, LiveInput.LeftDown);
            yield return Wait(0.08f);
            LiveInput.Mouse(1, 0, 0, LiveInput.LeftUp);
            yield return Wait(0.2f);
            Line("the game's menus saw the click at " + CouchInput.LastClickAt.x.ToString("F0") + "," + CouchInput.LastClickAt.y.ToString("F0"));
        }


        // ---------------------------------------------------------------- what each player's copy says

        /// <summary>What player <paramref name="p"/>'s copy last wrote; a file caught half written is read again.</summary>
        private static CouchLink Seat(int p)
        {
            string path = Path.Combine(_dir, "seat" + p + "-live.txt");
            for (int i = 0; i < 10; i++)
            {
                CouchLink link = CouchLink.Read(path);
                if (link != null || !File.Exists(path)) return link;
                System.Threading.Thread.Sleep(5);
            }
            return null;
        }

        private static bool AllSeats(string stage)
        {
            for (int p = 2; p <= LivePlayers; p++) if (Couch.Host.StageOf(p) != stage) return false;
            return true;
        }

        private static bool AllSeatsAlive()
        {
            if (!LocalAlive())
            {
                if (MatchRunning()) TrySpawn();
                return false;
            }
            for (int p = 2; p <= LivePlayers; p++)
            {
                CouchLink s = Seat(p);
                if (s == null || s.Int("alive", 0) != 1 || !Fresh(s)) return false;
            }
            return true;
        }

        /// <summary>The copy wrote this in the last two seconds (a copy still loading the map writes nothing).</summary>
        private static bool Fresh(CouchLink s)
        {
            long ticks;
            return s != null && long.TryParse(s["time"], out ticks) && Math.Abs(DateTime.Now.Ticks - ticks) < TimeSpan.TicksPerSecond * 2;
        }

        private static string CursorsNow()
        {
            var b = new System.Text.StringBuilder();
            for (int p = 1; p <= LivePlayers; p++) { int[] c = CursorOf(p); b.Append(c[0]).Append(',').Append(c[1]).Append(' '); }
            return b.ToString();
        }

        private static int[] CursorOf(int p)
        {
            if (p == 1) return new[] { CouchRaw.CursorX, CouchRaw.CursorY };
            CouchLink s = Seat(p);
            string[] xy = s != null ? s["cursor"].Split(',') : new string[0];
            int x, y;
            if (xy.Length == 2 && int.TryParse(xy[0], out x) && int.TryParse(xy[1], out y)) return new[] { x, y };
            return new[] { -1, -1 };
        }

        private static int[][] AllCursors()
        {
            var all = new int[5][];
            for (int p = 1; p <= 4; p++) all[p] = p <= LivePlayers ? CursorOf(p) : new[] { 0, 0 };
            return all;
        }

        private static int Draws(int p)
        {
            if (p == 1) return CouchInput.CursorDraws;
            CouchLink s = Seat(p);
            return s != null ? s.Int("draws", 0) : 0;
        }

        private static bool Locked(int p)
        {
            if (p == 1) return CouchInput.CursorLocked;
            CouchLink s = Seat(p);
            return s != null && s.Int("locked", 0) == 1;
        }

        private static Vector3[] AllFeet()
        {
            var all = new Vector3[5];
            all[1] = Feet();
            for (int p = 2; p <= LivePlayers; p++)
            {
                CouchLink s = Seat(p);
                string[] xz = s != null ? s["feet"].Split(',') : new string[0];
                float x, z;
                if (xz.Length == 2 && float.TryParse(xz[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) && float.TryParse(xz[1], NumberStyles.Float, CultureInfo.InvariantCulture, out z))
                    all[p] = new Vector3(x, 0f, z);
            }
            return all;
        }

        private static float[] AllYaw()
        {
            var all = new float[5];
            ClientNetPlayer me = Peer.ClientGame != null ? Peer.ClientGame.LocalPlayer : null;
            var mover = me != null ? me.Controller as ClientMoveController : null;
            all[1] = mover != null && mover.state != null ? mover.state.euler.y : 0f;
            for (int p = 2; p <= LivePlayers; p++)
            {
                CouchLink s = Seat(p);
                all[p] = s != null ? s.Float("yaw", 0f) : 0f;
            }
            return all;
        }

        private static float Flat(Vector3 v) { return new Vector2(v.x, v.z).magnitude; }
    }
}
