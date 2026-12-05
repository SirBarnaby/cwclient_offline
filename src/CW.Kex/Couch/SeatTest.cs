using System;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// Only in a self-test run (player one's self-test starts this copy with <c>-kexseattest</c>):
    /// once this player is in player one's match, a made-up keyboard and mouse hold forward and turn
    /// right for a few seconds, through the same path as a real player's own keyboard and mouse
    /// (raw device, the window's own key and mouse messages, the game's own key and mouse reading).
    /// The soldier's motion goes to <c>kex-selftest\seat&lt;N&gt;-motion.csv</c> and what came of it to
    /// <c>seat&lt;N&gt;.txt</c>, which player one's self-test reads.
    /// </summary>
    internal static class SeatTest
    {
        /// <summary>The made-up device's name: no real keyboard or mouse has a path like it.</summary>
        internal const string Device = "(self-test)";

        internal static readonly bool Requested = Couch.IsSeat && Array.IndexOf(Environment.GetCommandLineArgs(), "-kexseattest") >= 0;

        /// <summary>
        /// Player one's live self-test started this copy (<c>-kexseatlive</c>): it plays with the made-up
        /// devices that test drives through Windows, and four times a second writes what this player
        /// sees and does to <c>kex-selftest\seat&lt;N&gt;-live.txt</c> (and takes a picture when asked).
        /// </summary>
        internal static readonly bool Live = Couch.IsSeat && Array.IndexOf(Environment.GetCommandLineArgs(), "-kexseatlive") >= 0;

        private static float _nextLive;
        private static long _inputRead;

        /// <summary>
        /// A headless live test's input line ("k player vk make up extended" or "m player dx dy buttons
        /// wheel"), given to this copy's reading of keyboards and mice as from made-up player's device.
        /// </summary>
        internal static void Play(string line)
        {
            if (!CouchRaw.Running) return;
            string[] w = line.Split(' ');
            int[] n = new int[w.Length];
            for (int i = 1; i < w.Length; i++) int.TryParse(w[i], out n[i]);
            if (w[0] == "k" && w.Length >= 6) CouchRaw.InjectKey(CouchRaw.TestPath(n[1], false), n[2], n[3], n[4] != 0, n[5] != 0);
            else if (w[0] == "m" && w.Length >= 6) CouchRaw.InjectMouse(CouchRaw.TestPath(n[1], true), n[2], n[3], n[4], n[5]);
        }

        /// <summary>A headless test's other players: the input lines written since the last frame.</summary>
        private static void TakeInput()
        {
            string file = SelfTest.LiveInput.InputFile;
            try
            {
                if (!File.Exists(file)) return;
                using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (f.Length < _inputRead) _inputRead = 0;
                    if (f.Length == _inputRead) return;
                    f.Position = _inputRead;
                    var bytes = new byte[f.Length - _inputRead];
                    int got = f.Read(bytes, 0, bytes.Length);
                    string text = Encoding.ASCII.GetString(bytes, 0, got);
                    int end = text.LastIndexOf('\n');
                    if (end < 0) return;
                    _inputRead += end + 1;
                    foreach (string line in text.Substring(0, end).Split('\n'))
                        if (line.Length > 0) Play(line);
                }
            }
            catch (IOException) { }
        }
        private static int _perfDone;

        internal static void LiveTick()
        {
            SelfTest.LiveTargets.On = true;
            if (SelfTest.LiveInput.Headless) TakeInput();
            float now = Time.realtimeSinceStartup;
            if (Me != null && !Alive() && now >= _nextSpawn) { _nextSpawn = now + 2f; Spawn(); }
            if (now < _nextLive) return;
            _nextLive = now + 0.25f;
            CultureInfo c = CultureInfo.InvariantCulture;
            Vector3 feet = Feet();
            var r = new StringBuilder();
            r.Append("cursor=").Append(CouchRaw.CursorX).Append(',').Append(CouchRaw.CursorY).Append('\n');
            r.Append("draws=").Append(CouchInput.CursorDraws).Append('\n');
            r.Append("locked=").Append(CouchInput.CursorLocked ? 1 : 0).Append('\n');
            r.Append("alive=").Append(Alive() ? 1 : 0).Append('\n');
            r.Append("feet=").Append(feet.x.ToString("F2", c)).Append(',').Append(feet.z.ToString("F2", c)).Append('\n');
            r.Append("yaw=").Append(Yaw().ToString("F1", c)).Append('\n');
            r.Append("fps=").Append(CouchPace.Fps.ToString("F1", c)).Append('\n');
            r.Append("low=").Append(CouchPace.Low.ToString("F1", c)).Append('\n');
            r.Append("worst=").Append(CouchPace.WorstMs.ToString("F0", c)).Append('\n');
            r.Append("hitches=").Append(CouchPace.Hitches).Append('\n');
            r.Append("gcs=").Append(CouchPace.Collections).Append('\n');
            r.Append("perf=").Append(CouchPerfProbe.State).Append('\n');
            r.Append("perfdone=").Append(_perfDone).Append('\n');
            r.Append("mice=").Append(CouchRaw.MiceSeen).Append('\n');
            r.Append("messages=").Append(CouchMessages.Counts).Append('\n');
            r.Append("screen=").Append(Screen.width).Append('x').Append(Screen.height).Append('\n');
            r.Append("nick=").Append(Nick()).Append('\n');
            r.Append("stage=").Append(SeatSide.StageNow).Append('\n');
            r.Append("free=").Append(SeatSide.FreeNow).Append('\n');
            Vector2 engine = CouchInput.EngineMouse;
            r.Append("engine=").Append((int)engine.x).Append(',').Append((int)engine.y).Append('\n');
            r.Append("click=").Append((int)CouchInput.LastClickAt.x).Append(',').Append((int)CouchInput.LastClickAt.y).Append('\n');
            r.Append("arrow=").Append(CouchInput.ArrowCheckResult).Append('\n');
            r.Append("arrowcount=").Append(CouchInput.ArrowCheckCount).Append('\n');
            r.Append("answered=").Append(CouchCursorPos.Answered).Append('\n');
            Rect button;
            if (SelfTest.LiveTargets.Find("menu:" + Language.Settings, out button))
                r.Append("settingsbutton=").Append((int)button.x).Append(',').Append((int)button.y).Append(',').Append((int)button.width).Append(',').Append((int)button.height).Append('\n');
            r.Append("settings=").Append(SettingsOpen() ? 1 : 0).Append('\n');
            r.Append("hud=").Append(HudWatch.State()).Append('\n');
            r.Append("huddrawn=").Append(HudWatch.Drawn).Append('\n');
            r.Append("time=").Append(DateTime.Now.Ticks).Append('\n');
            r.Append("end=1\n");
            try
            {
                Directory.CreateDirectory(Dir);
                string file = Path.Combine(Dir, "seat" + Couch.Seat + "-live.txt"), side = file + ".new";
                File.WriteAllText(side, r.ToString());
                if (File.Exists(file)) File.Delete(file);
                File.Move(side, file);
                string arrow = Path.Combine(Dir, "seat" + Couch.Seat + "-arrow.txt");
                if (File.Exists(arrow))
                {
                    File.Delete(arrow);
                    CouchRunner.CheckArrow();
                }
                string close = Path.Combine(Dir, "seat" + Couch.Seat + "-closesettings.txt");
                if (File.Exists(close))
                {
                    File.Delete(close);
                    EventFactory.Call("HideSettings", null);
                }
                string perf = Path.Combine(Dir, "seat" + Couch.Seat + "-perf.txt");
                if (File.Exists(perf))
                {
                    string[] commands = File.ReadAllLines(perf);
                    File.Delete(perf);
                    foreach (string command in commands) CouchPerfProbe.Apply(command.Trim());
                    _perfDone++;
                }
                string ask = Path.Combine(Dir, "seat" + Couch.Seat + "-shot.txt");
                if (File.Exists(ask))
                {
                    string name = File.ReadAllText(ask).Trim();
                    File.Delete(ask);
                    if (name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                        Application.CaptureScreenshot(Path.Combine(Dir, name + ".png"));
                }
            }
            catch (IOException) { /* the next quarter second writes it again */ }
            catch (UnauthorizedAccessException) { /* read by player one's test right now */ }
        }

        private const int VkW = 0x57, ScanW = 0x11;
        private static int _phase;           // 0 waiting, 1 settling, 2 moving, 3 done
        private static float _at, _nextSpawn;
        private static Vector3 _from;
        private static float _yawFrom, _turned, _lastYaw;
        private static int _keysSeen, _frames;
        private static readonly StringBuilder Report = new StringBuilder();

        private static string Dir { get { return Path.Combine(Paths.BepInExRootPath, "kex-selftest"); } }

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            switch (_phase)
            {
                case 0:
                    if (!Alive())
                    {
                        if (Me != null && now >= _nextSpawn) { _nextSpawn = now + 2f; Spawn(); }
                        return;
                    }
                    _phase = 1;
                    _at = now + 3f;
                    Note("in player one's match and alive as " + Nick());
                    return;
                case 1:
                    if (now < _at) return;
                    _phase = 2;
                    _at = now + 4f;
                    _from = Feet();
                    _lastYaw = _yawFrom = Yaw();
                    _turned = 0f;
                    Diagnostics.MotionLog.Begin();
                    CouchRaw.InjectKey(Device, VkW, ScanW, false);
                    Note("forward held, mouse turning right");
                    return;
                case 2:
                    Diagnostics.MotionLog.Frame();
                    // The mouse moves 8 counts a frame to the right, a steady hand.
                    CouchRaw.InjectMouse(Device, 8, 0, 0);
                    float yaw = Yaw();
                    _turned += Mathf.DeltaAngle(_lastYaw, yaw);
                    _lastYaw = yaw;
                    _frames++;
                    if (CouchInput.GetKey(KeyCode.W)) _keysSeen++;
                    if (now < _at && Alive()) return;
                    CouchRaw.InjectKey(Device, VkW, ScanW, true);
                    _phase = 3;
                    Finish();
                    return;
            }
        }

        private static void Finish()
        {
            float ran = Vector3.Distance(Flat(Feet()), Flat(_from));
            Note(Diagnostics.MotionLog.End(Path.Combine(Dir, "seat" + Couch.Seat + "-motion.csv")));
            CultureInfo c = CultureInfo.InvariantCulture;
            Report.Append("moved=").Append(ran.ToString("F2", c)).Append('\n');
            Report.Append("turned=").Append(_turned.ToString("F1", c)).Append('\n');
            Report.Append("wframes=").Append(_keysSeen).Append(" of ").Append(_frames).Append('\n');
            Report.Append("messages=").Append(CouchMessages.Counts).Append('\n');
            Report.Append("screen=").Append(Screen.width).Append('x').Append(Screen.height).Append('\n');
            ClientNetPlayer me = Me;
            int id = me != null ? (int)me.ID : -1;
            Report.Append("gungame=").Append(GunGame.GunGameView.Active && id >= 0 ? GunGame.GunGameView.LevelOf(id) : -1).Append('\n');
            Report.Append("end=1\n");
            try
            {
                Directory.CreateDirectory(Dir);
                // What this player sees, for a person to look at afterwards (saved at the end of the frame).
                Application.CaptureScreenshot(Path.Combine(Dir, "seat" + Couch.Seat + "-view.png"));
                File.WriteAllText(Path.Combine(Dir, "seat" + Couch.Seat + ".txt"), Report.ToString());
            }
            catch (IOException e) { Plugin.Log.LogWarning("split screen test: report not saved: " + e.Message); }
            Plugin.Log.LogInfo("split screen test: player " + Couch.Seat + " ran " + ran.ToString("F1") + " m, turned " + _turned.ToString("F0") + " degrees");
        }

        private static bool SettingsOpen()
        {
            try { var settings = Forms.Get(typeof(SettingsGUI)) as SettingsGUI; return settings != null && settings.Visible; }
            catch (Exception) { return false; }   // the game's windows are not made yet
        }

        private static void Note(string what)
        {
            Report.Append("note=").Append(what.Replace('\n', ' ')).Append('\n');
            Diagnostics.MotionLog.Note(what);
        }

        private static ClientNetPlayer Me
        {
            get
            {
                try { return Peer.ClientGame != null ? Peer.ClientGame.LocalPlayer : null; }
                catch (Exception) { return null; }   // the game's network object is not up yet
            }
        }

        // playerInfo, never IsAlive: the game reacts when code outside it reads IsAlive.
        private static bool Alive()
        {
            try { ClientNetPlayer me = Me; return me != null && me.playerInfo != null && !me.playerInfo.dead && me.PlayerTransform != null; }
            catch (Exception) { return false; }
        }

        private static void Spawn()
        {
            try
            {
                ClientNetPlayer me = Me;
                if (me == null || me.playerInfo == null || (!me.playerInfo.dead && !me.IsSpectactor)) return;
                if (me.loadingState != LoadingState.clientFinishedLoading) return;
                // The player presses READY on the loading card first, as a person would.
                if (!SingletoneForm<Loader>.Instance.IsGameLoadedAndClicked) SelfTest.SelfTest.ContinueFromLoading();
                if (!me.IsTeamChoosed) me.ChooseTeam(PlayerType.bear);
                me.Spawn();
            }
            catch (Exception e) { Plugin.Log.LogWarning("split screen test: spawn: " + e.Message); }
        }

        private static string Nick()
        {
            try { return Main.UserInfo.nick; }
            catch (Exception) { return "?"; }
        }

        private static Vector3 Feet()
        {
            ClientNetPlayer me = Me;
            return me != null && me.PlayerTransform != null ? me.PlayerTransform.position : Vector3.zero;
        }

        private static Vector3 Flat(Vector3 v) { return new Vector3(v.x, 0f, v.z); }

        private static float Yaw()
        {
            ClientNetPlayer me = Me;
            var mover = me != null ? me.Controller as ClientMoveController : null;
            return mover != null && mover.state != null ? mover.state.euler.y : 0f;
        }
    }
}
