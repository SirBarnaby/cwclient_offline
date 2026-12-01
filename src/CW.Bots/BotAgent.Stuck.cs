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
        private float _noRouteFor, _deadEndFor;
        private bool _noRouteMoved;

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
                        int node = dir.Grid.Nearest(Feet, 6f, true, _region);
                        if (node >= 0 && MoveBodyTo(dir.Grid.Pos[node])) { Stats.Nudges++; _ladder.Reset(); }
                    }
                    break;
                case StuckStep.Respawn:
                    RestartFromSpawn(dir, "could not get free at " + Position.ToString("F1"));
                    _ladder.Reset();
                    break;
            }

            FellOut(dir);
            LeaveDeadEnd(dir);
            NoRouteWatch(dir);

            if (now < _backOffUntil) buttons = (buttons & ~(Btn.Up | Btn.Down)) | Btn.Down;
            if (now < _sidestepUntil) buttons = (buttons & ~(Btn.Left | Btn.Right)) | (_sidestep > 0 ? Btn.Right : Btn.Left);
            if (now < _hopUntil) buttons |= Btn.Jump;
            return buttons;
        }

        /// <summary>
        /// The other way of being stuck: standing still because no route leads anywhere from here (the
        /// floor of a pit, a ledge the map never meant anyone to reach). The ladder above only runs
        /// while the feet are trying to move, so this has its own clock: after four seconds without a
        /// route the body is put on the nearest ground that does lead somewhere, if no player is
        /// looking; after nine it starts again from spawn.
        /// </summary>
        private void NoRouteWatch(BotDirector dir)
        {
            bool stranded = _noRoute && !Eyes.Noticed;
            _noRoute = false;
            if (!stranded) { _noRouteFor = 0f; _noRouteMoved = false; return; }
            _noRouteFor += _dt;
            if (_noRouteFor > 4f && !_noRouteMoved && dir.Grid != null && !dir.HumanCanSee(Muzzle))
            {
                _noRouteMoved = true;
                int node = dir.Grid.Nearest(Feet, 10f, true, _region);
                if (node >= 0 && MoveBodyTo(dir.Grid.Pos[node]))
                {
                    Stats.Nudges++;
                    _goal = Goal.None;
                }
            }
            if (_noRouteFor < 9f) return;
            RestartFromSpawn(dir, "found no way on from " + Position.ToString("F1"));
            _noRouteFor = 0f;
            _noRouteMoved = false;
        }

        /// <summary>
        /// A spawn room the walk map has no way out of (lighthouse's home bases: the bake found no door).
        /// Every goal is out of reach from in there, so a bot would wander inside it all match: after a
        /// few quiet seconds, when no player is looking, it stands just outside, as if it had walked out.
        /// </summary>
        private void LeaveDeadEnd(BotDirector dir)
        {
            Nav.NavGrid grid = dir.Grid;
            if (grid == null || Eyes.Noticed) { _deadEndFor = 0f; return; }
            _deadEndFor += _dt;
            if (_deadEndFor < 3f) return;
            // Looked at every few quiet seconds, and twice a second while a player is looking.
            _deadEndFor = 2.5f;
            // The region it last worked out a route from, or (just after a move, before any route) where it stands.
            int region = _region >= 0 ? _region : grid.RegionOf(grid.Nearest(Feet, 2f));
            if (!grid.DeadEnd(region)) { _deadEndFor = 0f; return; }
            if (dir.HumanCanSee(Muzzle)) return;
            int node = grid.NearestOpen(Feet, 45f);
            if (node < 0 || dir.HumanCanSee(grid.Pos[node] + Vector3.up * 1.5f)) return;
            Vector3 from = Position;
            if (!MoveBodyTo(grid.Pos[node])) return;
            _deadEndFor = 0f;
            Stats.Nudges++;
            _goal = Goal.None;
            Plugin.Log.LogInfo((Brain != null ? Brain.Name : "bot") + " left a room the walk map has no way out of: " + from.ToString("F1") + " to " + Position.ToString("F1"));
        }

        /// <summary>
        /// A body that slipped through the floor falls for ever (or until the game kills it, which
        /// scores a death): once it is well below the lowest walkable place, it starts again from spawn.
        /// </summary>
        private void FellOut(BotDirector dir)
        {
            if (dir.Grid == null || dir.Grid.Count == 0 || Position.y > dir.Grid.LowestY - 6f || Time.time < _fellOutAt + 3f) return;
            _fellOutAt = Time.time;
            RestartFromSpawn(dir, "fell out of the map at " + Position.ToString("F1"), FloorAbove());
        }

        /// <summary>Starts again on the team's spawn ground, nothing here being of any use, and says why in the log.</summary>
        private void RestartFromSpawn(BotDirector dir, string why, string more = "")
        {
            Stats.Respawns++;
            Plugin.Log.LogInfo((Brain != null ? Brain.Name : "bot") + " " + why + ": starting again from spawn" + more);
            Vector3 home;
            if (dir.FreshStart(this, out home)) MoveBodyTo(home);
            ClearPath();
            Destination = -1;
            _goal = Goal.None;
        }

        private float _fellOutAt = -10f;
        private static int _floorsTold;

        /// <summary>For the log, the first few times: what is above the place the body fell to, and whether the body collides with each.</summary>
        private string FloorAbove()
        {
            if (_floorsTold >= 6 || _ccTransform == null) return string.Empty;
            _floorsTold++;
            int body = _ccTransform.gameObject.layer;
            Vector3 from = new Vector3(Position.x, Position.y + 120f, Position.z);
            RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, 118f);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            var sb = new System.Text.StringBuilder(" (body layer " + body + " " + LayerMask.LayerToName(body) + "; above it:");
            int told = 0;
            for (int i = 0; i < hits.Length && told < 4; i++)
            {
                Collider c = hits[i].collider;
                if (c == null) continue;
                int floor = c.gameObject.layer;
                sb.Append(' ').Append(c.name).Append('@').Append(hits[i].point.y.ToString("F1")).Append(" layer ").Append(floor).Append(' ').Append(LayerMask.LayerToName(floor))
                  .Append(c.isTrigger ? " trigger" : string.Empty).Append(c is MeshCollider ? " mesh" : string.Empty)
                  .Append(Physics.GetIgnoreLayerCollision(body, floor) ? " passes" : " solid").Append(';');
                told++;
            }
            if (told == 0) sb.Append(" nothing;");
            return sb.Append(')').ToString();
        }

        /// <summary>The stretch of route the bot was on when it jammed gets a mark against it.</summary>
        private void BlameStretch(BotDirector dir)
        {
            if (dir.Query == null || dir.Query.Learned == null || PathIndex <= 0 || PathIndex >= Path.Count) return;
            dir.Query.Learned.Blame(Path[PathIndex - 1], Path[PathIndex]);
        }

        /// <summary>
        /// Puts the body standing on <paramref name="feet"/>. The controller's position is the middle of
        /// the body, not its feet: putting the middle where the feet go sank the body to its knees in
        /// the floor, and it fell through the map (lighthouse's home bases, every restart from spawn).
        /// </summary>
        private bool MoveBodyTo(Vector3 feet)
        {
            if (_ccTransform == null || _cc == null) return false;
            // Never onto a place with no floor under it.
            if (!Nav.NavQuery.HasFloor(feet, Refl.LevelLayers)) return false;
            // A little air under it.
            Vector3 centre = feet + Vector3.up * (BodyLift + 0.05f);
            if (!Refl.SetMovePosition(_mc, centre)) _ccTransform.position = centre;
            Position = _ccTransform.position;
            // Somewhere else now: the part of the map it was in (and what could be reached from there)
            // no longer holds. Kept, a bot moved out of a dead end still thought every goal out of reach.
            _region = -1;
            Destination = -1;
            ClearPath();
            return true;
        }
    }
}
