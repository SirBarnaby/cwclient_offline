using CW.Bots.Core;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// Getting unstuck. <see cref="StuckLadder"/> decides which step is due; this file does the step:
    /// a sidestep, a hop, backing off, a new route (blaming the stretch that failed so routes avoid
    /// it from now on), a new destination, a quiet move onto the nearest walkable point when nobody
    /// can see it, and as the last resort a fresh start at the team's spawn.
    /// </summary>
    internal sealed partial class BotAgent
    {
        private readonly StuckLadder _ladder = new StuckLadder();
        private int _sidestep = 1;
        private float _sidestepUntil, _backOffUntil, _hopUntil;
        private float _topSpeed;

        private int StuckLogic(BotDirector dir, int buttons, float now)
        {
            bool wantsMove = (buttons & MoveMask) != 0 && !Eyes.Noticed;
            Vector3 v = _cc != null ? _cc.velocity : Vector3.zero;
            float speed = new Vector2(v.x, v.z).magnitude;
            // What "moving properly" means for this body: its own recent best, so walking, crouching
            // and any movement mod are all judged against themselves.
            _topSpeed = Mathf.Max(speed, _topSpeed - 1.5f * _dt);
            float expected = Mathf.Clamp(_topSpeed, 1.2f, 6f);
            if (_ladder.JamFor > Stats.LongestJam) Stats.LongestJam = _ladder.JamFor;

            switch (_ladder.Tick(_dt, Position.x, Position.y, Position.z, wantsMove, speed, expected))
            {
                case StuckStep.Sidestep:
                    _sidestep = -_sidestep;
                    _sidestepUntil = now + 0.45f;
                    break;
                case StuckStep.Hop:
                    _hopUntil = now + 0.12f;
                    break;
                case StuckStep.BackOff:
                    _backOffUntil = now + 0.4f;
                    _sidestepUntil = now + 0.7f;
                    break;
                case StuckStep.Repath:
                    Stats.Stucks++;
                    BlameStretch(dir);
                    _repathAt = 0f;
                    ClearPath();
                    break;
                case StuckStep.NewGoal:
                    BlameStretch(dir);
                    ClearPath();
                    Destination = -1;
                    _goal = Goal.None;
                    _strafeDir = -_strafeDir;
                    break;
                case StuckStep.Nudge:
                    if (dir.Grid != null && !dir.HumanCanSee(Muzzle))
                    {
                        int node = dir.Grid.Nearest(Position, 6f);
                        if (node >= 0 && MoveBodyTo(dir.Grid.Pos[node])) { Stats.Nudges++; _ladder.Reset(); }
                    }
                    break;
                case StuckStep.Respawn:
                    Stats.Respawns++;
                    Plugin.Log.LogInfo((Brain != null ? Brain.Name : "bot") + " could not get free at " + Position.ToString("F1") + ": starting again from spawn");
                    Vector3 home;
                    if (dir.FreshStart(this, out home)) MoveBodyTo(home);
                    ClearPath();
                    Destination = -1;
                    _goal = Goal.None;
                    _ladder.Reset();
                    break;
            }

            if (now < _backOffUntil) buttons = (buttons & ~(Btn.Up | Btn.Down)) | Btn.Down;
            if (now < _sidestepUntil) buttons = (buttons & ~(Btn.Left | Btn.Right)) | (_sidestep > 0 ? Btn.Right : Btn.Left);
            if (now < _hopUntil) buttons |= Btn.Jump;
            return buttons;
        }

        /// <summary>The stretch of route the bot was on when it jammed gets a mark against it.</summary>
        private void BlameStretch(BotDirector dir)
        {
            if (dir.Query == null || dir.Query.Learned == null || PathIndex <= 0 || PathIndex >= Path.Count) return;
            dir.Query.Learned.Blame(Path[PathIndex - 1], Path[PathIndex]);
        }

        private bool MoveBodyTo(Vector3 feet)
        {
            if (_ccTransform == null) return false;
            _ccTransform.position = feet + Vector3.up * 0.1f;
            Position = _ccTransform.position;
            return true;
        }
    }
}
