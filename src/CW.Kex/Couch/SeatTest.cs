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
