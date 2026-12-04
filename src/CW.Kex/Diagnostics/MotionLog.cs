using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace CW.Kex.Diagnostics
{
    /// <summary>
    /// For the self-test's recording: once a frame, after it is drawn, where the view and every
    /// player stood, as a CSV for <c>tests/harness/cw_motion.py</c>, which looks at how evenly each of
    /// them moves from frame to frame. One line a thing a frame:
    /// <c>frame,t,what,id,x,y,z,pitch,yaw,roll,fov,dead</c> (<c>what</c>: view, me or player;
    /// <c>t</c> in seconds since the start, read when the frame was finished). Notes on the recording
    /// (when the clip ended, when the soldier died or came back) go to <c>&lt;csv&gt;.notes.txt</c>.
    /// </summary>
    internal static class MotionLog
    {
        private static StringBuilder _csv, _notes;
        private static int _frames;
        private static float _start, _last, _worstGap;

        internal static void Begin()
        {
            _csv = new StringBuilder(1 << 20);
            _csv.Append("frame,t,what,id,x,y,z,pitch,yaw,roll,fov,dead\n");
            _notes = new StringBuilder();
            _frames = 0;
            _start = _last = Time.realtimeSinceStartup;
            _worstGap = 0f;
        }

        /// <summary>Notes the frame just drawn. Reads only Unity's transforms and the fields the self-test already reads.</summary>
        internal static void Frame()
        {
            if (_csv == null) return;
            float now = Time.realtimeSinceStartup;
            if (_frames > 0) _worstGap = Mathf.Max(_worstGap, now - _last);
            _last = now;
            string head = _frames.ToString(CultureInfo.InvariantCulture) + "," + (now - _start).ToString("F5", CultureInfo.InvariantCulture) + ",";
            Camera view = Fx.FxHost.View != null ? Fx.FxHost.View : Camera.main;
            if (view != null)
            {
                Transform t = view.transform;
                Append(head, "view", 0, t.position, t.eulerAngles, view.fieldOfView, false);
            }
            var game = Peer.ClientGame;
            if (game == null) { _frames++; return; }
            // The local player is not in the game's list of players: the list holds an entity standing in for them.
            ClientNetPlayer me = game.LocalPlayer;
            if (me != null && me.playerInfo != null) Body(head, "me", me);
            object stand = me != null ? (object)me.Entity : null;
            if (game.AllPlayers != null)
            {
                foreach (EntityNetPlayer p in game.AllPlayers)
                {
                    if (p == null || p.playerInfo == null || ReferenceEquals(p, stand)) continue;
                    string nick = p.playerInfo.Nick;
                    if (nick != null && nick.StartsWith("Player_", StringComparison.Ordinal) && nick.EndsWith("]", StringComparison.Ordinal)) continue;
                    Body(head, "player", p);
                }
            }
            _frames++;
        }

        /// <summary>
        /// A player's body. The player itself sits on a holder at the world's origin; what moves is
        /// <c>PlayerTransform</c> (none while there is no body). The angles are the view's as the game
        /// keeps them (a pitch of 270 is level, hence the 90).
        /// </summary>
        private static void Body(string head, string what, BaseNetPlayer p)
        {
            Transform body = p.PlayerTransform;
            if (body == null) return;
            BaseMoveController c = p.Controller;
            Vector3 turn = c != null && c.state != null
                ? new Vector3(Mathf.DeltaAngle(0f, c.state.euler.x + 90f), c.state.euler.y, c.state.euler.z)
                : body.eulerAngles;
            Append(head, what, p.ID, body.position, turn, 0f, p.playerInfo.dead);
        }

        /// <summary>Adds a line to the notes, stamped with the time since the start.</summary>
        internal static void Note(string what)
        {
            if (_notes == null) return;
            _notes.Append((Time.realtimeSinceStartup - _start).ToString("F3", CultureInfo.InvariantCulture)).Append(' ').Append(what).Append('\n');
        }

        private static void Append(string head, string what, int id, Vector3 at, Vector3 turn, float fov, bool dead)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            _csv.Append(head).Append(what).Append(',').Append(id.ToString(c)).Append(',')
                .Append(at.x.ToString("F4", c)).Append(',').Append(at.y.ToString("F4", c)).Append(',').Append(at.z.ToString("F4", c)).Append(',')
                .Append(turn.x.ToString("F3", c)).Append(',').Append(turn.y.ToString("F3", c)).Append(',').Append(turn.z.ToString("F3", c)).Append(',')
                .Append(fov.ToString("F2", c)).Append(',').Append(dead ? '1' : '0').Append('\n');
        }

        /// <summary>Writes the log to <paramref name="path"/> and the notes beside it; one line on it.</summary>
        internal static string End(string path)
        {
            if (_csv == null) return "motion: not recorded";
            string about = "motion: " + _frames + " frames in " + (_last - _start).ToString("F1") + " s, longest gap "
                           + (_worstGap * 1000f).ToString("F0") + " ms";
            try
            {
                File.WriteAllText(path, _csv.ToString());
                File.WriteAllText(path + ".notes.txt", _notes.ToString());
            }
            catch (IOException e) { about += " (not saved: " + e.Message + ")"; }
            _csv = _notes = null;
            return about + ", saved " + Path.GetFileName(path);
        }
    }
}
