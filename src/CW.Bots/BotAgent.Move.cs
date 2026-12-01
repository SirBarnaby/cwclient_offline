using System.Collections.Generic;
using CW.Bots.Brain;
using CW.Bots.Core;
using CW.Bots.Nav;
using UnityEngine;

namespace CW.Bots
{
    internal sealed partial class BotAgent
    {
        internal const int MoveMask = Btn.Up | Btn.Down | Btn.Left | Btn.Right;

        private enum Goal { None, Roam, Camp, Investigate, Objective, Follow, Hunt, Hold, Teabag }

        internal readonly List<int> Path = new List<int>();
        internal int PathIndex;
        internal int Destination = -1;

        private Goal _goal;
        private float _goalUntil;
        private Vector3 _goalPos;
        private float _goalRadius = 1f;
        private string _goalWhy = string.Empty;
        private int _goalStamp;
        private Spot _campSpot;
        private Spot _lastCamp;
        private float _campRestUntil;
        private bool _noRoute;
        /// <summary>A long route for this bot is being worked out (see <see cref="LongRoutes"/>).</summary>
        private bool _routePending;
        /// <summary>The region of the map the bot is in (see <see cref="NavPrune"/>); -1 on a ledge or before the first route.</summary>
        private int _region = -1;
        private float _arrivedAt = -1f;
        private float _campFor;
        private bool _campCrouch;
        private bool _planting;
        /// <summary>Set for goals finished by holding Interaction in the zone (plant, defuse): the state shown while doing it.</summary>
        private string _interactState;
        private int _steerFrame = -10;
        private int _pulledAtIndex = -1;
        private float _pullAt;

        private float _glanceAt;
        private float _glanceUntil;
        private Vector3 _glancePoint;
        private int _glanceSalt;
        private float _hopAt;
        private float _lookPitchBias;
        private float _repathAt;
        private int _repathFails;
        private Vector3 _lastRoam;
        private int _goalSerial;
        private bool _linkJump;
        private float _linkJumpAt;

        // Orders from the human's radio and from events.
        internal object FollowTarget;
        internal float FollowUntil;
        internal float HoldUntil;
        internal Vector3 HoldAt;
        internal float PushUntil;
        internal Vector3 TeabagAt;
        internal float TeabagUntil;

        internal bool WantsWalk { get; private set; }
        internal bool Camping { get { return _goal == Goal.Camp && _arrivedAt > 0f; } }
        internal Spot CampSpot { get { return _campSpot; } }

        private void ResetMovement()
        {
            _routePending = false;
            ClearPath();
            Destination = -1;
            _region = -1;
            _goal = Goal.None;
            _campSpot = null;
            _arrivedAt = -1f;
            _ladder.Reset();
            ResetPlays();
            _planting = false;
            _engaged = null;
            FollowTarget = null;
            FollowUntil = 0f;
            HoldUntil = 0f;
            TeabagUntil = 0f;
            _lookPitchBias = Brain == null ? 0f : Gaze.RollBias(Brain.Rng);
            _travelSidearm = _sidearmRolled = _sidearmLife = false;
            _fromCover = false;
            _coverFightAt = -10f;
            ResetRoutes();
        }

        /// <summary>Where the view rests when there is nothing to look at: near level, never at the floor.</summary>
        private float RestPitch { get { return Gaze.RestPitch(Brain.Skill.CrosshairPlacement, _lookPitchBias); } }

        /// <summary>Drop the current plan so the next frame picks a fresh one.</summary>
        internal void Replan() { _goal = Goal.None; }

        private int Navigate(BotDirector dir, float now)
        {
            if (_engaged != null) EndEngagement();
            Brain.Aim.ErrorScale = Brain.Mood.AimScale;
            Brain.Aim.SpeedScale = 1f;

            UpdateGoal(dir, now);

            Vector3 moveDir, lookAhead;
            bool moving = Steer(dir, now, out moveDir, out lookAhead);
            int buttons = moving ? MoveKeys(Yaw, moveDir) : 0;
            if (moving && _linkJump) buttons |= Btn.Jump;
            _linkJump = false;
            buttons |= AtGoal(dir, now, moving);
            if (moving) buttons = CornerPlays(dir, now, moveDir, buttons);
            else _cornerAim = false;
            LookAround(dir, now, moving, lookAhead);
            buttons |= Habits(now, moving);
            buttons |= BlindFire(dir, now);
            buttons |= StrayShot(now);
            WantsWalk = moving && (Sneaking(dir) || CornerWalk);
            if (moving) buttons = StrafeJump(dir, now, moveDir, buttons);
            return buttons;
        }

        /// <summary>
        /// Keys for an exact direction. Eight key directions are not enough to walk a straight line
        /// to a waypoint that is off to one side, so between two of them the keys alternate, weighted
        /// so the average is the direction asked for (a person does the same with small taps).
        /// </summary>
        private int MoveKeys(float yaw, Vector3 worldDir)
        {
            float rad = yaw * Mathf.Deg2Rad;
            float sin = Mathf.Sin(rad), cos = Mathf.Cos(rad);
            float fwd = worldDir.x * sin + worldDir.z * cos;
            float rgt = worldDir.x * cos - worldDir.z * sin;
            if (fwd * fwd + rgt * rgt < 0.0004f) return 0;

            float oct = Mathf.Atan2(rgt, fwd) * Mathf.Rad2Deg / 45f;
            int lo = Mathf.FloorToInt(oct);
            float frac = oct - lo;
            if (frac < KeySnap) return Btn.Octant(lo);
            if (frac > 1f - KeySnap) return Btn.Octant(lo + 1);

            _keyPhase += _dt / KeyTapSeconds;
            if (_keyPhase >= 1f) _keyPhase -= Mathf.Floor(_keyPhase);
            return Btn.Octant(_keyPhase < frac ? lo + 1 : lo);
        }

        /// <summary>Within this share of a key direction (about six degrees) the one key is held.</summary>
        private const float KeySnap = 0.14f;
        private const float KeyTapSeconds = 0.14f;
        private float _keyPhase;

        // ------------------------------------------------------------------ goals

        private void UpdateGoal(BotDirector dir, float now)
        {
            if (now < TeabagUntil && _goal != Goal.Teabag) SetGoal(Goal.Teabag, TeabagAt, TeabagUntil, 1.2f, "teabag");
            if (CoverBreak(dir, now)) return;

            // Shot by someone unseen: the bold go looking, the careful hold and turn.
            if (Hearing.RecentlyHurt(1.5f) && !Eyes.Visible && _goal != Goal.Investigate && _goal != Goal.Objective)
            {
                if (Brain.Mood.AggressionNow > 0.45f || !Camping) SetGoal(Goal.Investigate, Hearing.AttackerAt, now + 7f, 2f, "shot at");
                else return;
            }

            if (_goal != Goal.None && now < _goalUntil && GoalValid(dir)) return;
            ChooseGoal(dir, now);
        }

        private bool GoalValid(BotDirector dir)
        {
            switch (_goal)
            {
                case Goal.Follow: return FollowTarget != null && Refl.IsAlive(FollowTarget);
                case Goal.Objective: return _goalStamp == dir.ObjectiveStamp;
                case Goal.Camp: return _campSpot != null && Time.time >= _campSpot.BurnedUntil;
                default: return true;
            }
        }

        private void SetGoal(Goal g, Vector3 pos, float until, float radius, string why)
        {
            bool same = g == _goal && (pos - _goalPos).sqrMagnitude < 4f;
            _goal = g;
            _goalPos = pos;
            _goalUntil = until;
            _goalRadius = radius;
            _goalWhy = why;
            _interactState = null;
            if (!same) { _arrivedAt = -1f; _planting = false; _goalSerial++; }
            var grid = BotDirector.Instance == null ? null : BotDirector.Instance.Grid;
            if (grid != null) FocusOn(grid, pos);
        }

        private void ChooseGoal(BotDirector dir, float now)
        {
            var b = Brain;
            var mood = b.Mood;
            _goalStamp = dir.ObjectiveStamp;
            if (_goal == Goal.Camp && _campSpot != null && _arrivedAt > 0f)
            {
                // Nobody sits in one place all match: after a camp comes a walk, and the next camp is somewhere else.
                _lastCamp = _campSpot;
                _campRestUntil = now + b.Rng.Range(18f, 45f) * (b.P.Is(Archetype.Rat) ? 0.6f : 1f);
            }
            _campSpot = null;

            if (mood.Current == Episode.CrashOut)
            {
                Vector3 at;
                if (dir.FindPlayer(b.LastKillerName, out at)) { SetGoal(Goal.Hunt, at, now + 6f, 2f, "revenge"); return; }
            }

            if (mood.Current == Episode.Troll)
            {
                var human = dir.NearestHuman(Position);
                Vector3 hp;
                if (human != null && Refl.TryPosition(human, out hp))
                {
                    FollowTarget = human;
                    FollowUntil = mood.EpisodeUntil;
                    SetGoal(Goal.Follow, hp, now + 2f, 2.5f, "trolling");
                    return;
                }
            }

            if (now < HoldUntil) { SetGoal(Goal.Hold, HoldAt, HoldUntil, 1.5f, "holding (radio)"); return; }

            if (now < FollowUntil && FollowTarget != null && Refl.IsAlive(FollowTarget))
            {
                Vector3 fp;
                if (Refl.TryPosition(FollowTarget, out fp)) { SetGoal(Goal.Follow, fp, now + 1.5f, 4f, "following"); return; }
            }

            if (ObjectiveGoal(dir, now)) return;
            if (FlankGoal(dir, now)) return;

            Vector3 heard;
            float memory = b.Skill.SpotMemory;
            if (Eyes.HasMemory(memory)) { SetGoal(Goal.Investigate, Eyes.LastKnown, now + memory, 2.5f, "last seen"); return; }
            if (Hearing.HeardSomething(6f, out heard) && (mood.AggressionNow > 0.35f || (heard - Position).sqrMagnitude < 400f))
            {
                SetGoal(Goal.Investigate, heard, now + 8f, 3f, "heard");
                return;
            }
            Vector3 contact;
            if (dir.Blackboard.Contact(Team, 8f, out contact) && (StartFlank(dir, contact, now) || b.Rng.Chance(0.25f + 0.6f * b.P.Teamwork)))
            {
                if (FlankGoal(dir, now)) return;
                SetGoal(Goal.Investigate, contact, now + 10f, 4f, "callout");
                return;
            }

            if (TryCamp(dir, now)) return;

            Vector3 roam = PickRoam(dir);
            SetGoal(Goal.Roam, roam, now + 25f, 2f, "roam");
        }

        private bool TryCamp(BotDirector dir, float now)
        {
            var spots = dir.Spots;
            if (spots == null || spots.Spots.Count == 0 || now < _campRestUntil || !Brain.Rng.Chance(CampWish(dir))) return false;

            Spot spot = null;
            Vector3 battle;
            // Players who read the game take a vantage point over where the fighting is; the others
            // settle into a favourite spot nearby.
            if (dir.Blackboard.Contact(Team, 25f, out battle) && Brain.Rng.Chance(0.3f + 0.6f * Brain.Skill.Positioning))
            {
                bool far = _weapon.IsSniper || Brain.P.Is(Archetype.Marksman);
                spot = spots.PickToward(SpotKindsFor(), SpotSeed, Position, 90f, battle, far ? 35f : 14f, far ? 90f : 42f, _lastCamp, _region);
            }
            if (spot == null) spot = spots.Pick(SpotKindsFor(), SpotSeed, Position, 90f, _lastCamp, _region);
            if (spot == null) return false;

            var p = Brain.P;
            float campFor = Mathf.Lerp(12f, 75f, p.Patience) * Brain.Rng.Range(0.7f, 1.3f) * (p.Is(Archetype.Rat) ? 1.5f : 1f);
            bool crouch = spot.Kind == SpotKind.Corner && (p.Is(Archetype.Rat) || p.Caution > 0.6f) || p.Is(Archetype.Marksman) && spot.Kind == SpotKind.Sniper;
            CampAt(spot, campFor, crouch, 40f, "camp " + spot.Kind.ToString().ToLowerInvariant(), now);
            return true;
        }

        /// <summary>Same favourite spots per person and map, until a spot keeps getting them killed (rerolls).</summary>
        private ulong SpotSeed { get { return Brain.P.Seed + (ulong)Brain.SpotRerolls; } }

        private void CampAt(Spot spot, float campFor, bool crouch, float travelTime, string why, float now)
        {
            _campFor = campFor;
            _campCrouch = crouch;
            SetGoal(Goal.Camp, spot.Pos, now + travelTime + campFor, 0.8f, why);
            _campSpot = spot;
        }

        private float CampWish(BotDirector dir)
        {
            var p = Brain.P;
            float wish = p.Patience * 0.5f + p.Caution * 0.35f - Brain.Mood.AggressionNow * 0.45f;
            switch (p.Type)
            {
                case Archetype.Rat: wish += 0.45f; break;
                case Archetype.Marksman: wish += 0.35f; break;
                case Archetype.Coward: wish += 0.3f; break;
                case Archetype.Lurker: wish += 0.15f; break;
                case Archetype.Tactician: wish += 0.1f; break;
                case Archetype.Rusher: wish -= 0.5f; break;
                case Archetype.Sweat:
                case Archetype.Clown: wish -= 0.2f; break;
            }
            if (_weapon.IsSniper) wish += 0.3f;
            var mode = dir.Mode;
            wish *= mode.Camping;
            // One life a round: people set up and wait at the start.
            if (dir.Rounds && dir.RoundAge < 25f) wish += 0.15f * mode.LifeValue;
            return Mathf.Clamp(wish, 0.02f, 0.85f);
        }

        private SpotKind[] SpotKindsFor()
        {
            var p = Brain.P;
            if (_weapon.IsSniper || p.Is(Archetype.Marksman)) return new[] { SpotKind.Sniper, SpotKind.Overwatch };
            switch (p.Type)
            {
                case Archetype.Rat: return new[] { SpotKind.Corner, SpotKind.Overwatch };
                case Archetype.Lurker: return new[] { SpotKind.Flank, SpotKind.Corner };
                case Archetype.Coward: return new[] { SpotKind.Corner, SpotKind.Flank };
                default: return new[] { SpotKind.Overwatch, SpotKind.Corner };
            }
        }

        private Vector3 PickRoam(BotDirector dir)
        {
            var spots = dir.Spots;
            var b = Brain;

            // Hunters head for the latest fight or, in round modes, away from their own spawn.
            Vector3 contact;
            if (b.Mood.AggressionNow * dir.Mode.Aggression > 0.55f && dir.Blackboard.Contact(Team, 15f, out contact)) return contact;

            // Friends who queued together stay together, and in team modes people drift toward team-mates.
            Vector3 mate;
            if (dir.GroupPoint(this, out mate)) return mate;

            // A life spent going round the edge of the map: the next place is out on the rim.
            Vector3 rim;
            if (EdgeLife(dir) && b.Rng.Chance(0.75f) && PickRim(dir, out rim)) { _lastRoam = rim; return rim; }

            if (spots != null && spots.Lanes.Count > 0)
            {
                Vector3 best = Vector3.zero;
                bool found = false;
                float bestScore = float.MinValue;
                Vector3 home = dir.SpawnCentre(Team);
                bool round = dir.Rounds;
                for (int i = 0; i < 10; i++)
                {
                    int pick = b.Rng.Next(spots.Lanes.Count);
                    // Only lanes of the part of the map the bot is in: there is no way to the others.
                    if (_region >= 0 && pick < spots.LaneRegion.Count && !dir.Grid.CanGo(_region, spots.LaneRegion[pick])) continue;
                    Vector3 lane = spots.Lanes[pick];
                    float d = Vector3.Distance(lane, Position);
                    if (d < 12f) continue;
                    float score = -Mathf.Abs(d - 45f) * 0.5f + b.Rng.Range(0f, 10f);
                    if ((lane - _lastRoam).sqrMagnitude < 100f) score -= 20f;
                    if (round && home != Vector3.zero) score += Vector3.Distance(lane, home) * 0.3f;
                    if (score > bestScore) { bestScore = score; best = lane; found = true; }
                }
                if (found)
                {
                    _lastRoam = best;
                    return best;
                }
            }

            if (dir.Grid != null)
            {
                int n = dir.PickRoamTarget(dir.Grid, Position, _region);
                if (n >= 0) return dir.Grid.Pos[n];
            }
            return Position + new Vector3(b.Rng.Range(-20f, 20f), 0f, b.Rng.Range(-20f, 20f));
        }

        // ------------------------------------------------------------------ objectives

        private bool ObjectiveGoal(BotDirector dir, float now)
        {
            var o = dir.Objectives;
            if (o.Mode == Modes.TargetDesignation && o.HasSite) return SiteGoal(dir, o, now);
            if (o.Mode == Modes.TacticalConquest && o.Points.Count > 0) return PointGoal(dir, o, now);
            return false;
        }

        private bool SiteGoal(BotDirector dir, Objectives o, float now)
        {
            bool attack = o.Attacking(Team);
            bool planted = o.SiteState == Refl.PlacementPlanted || o.SiteState == Refl.PlacementDefusing;
            bool open = o.SiteState == Refl.PlacementReady || o.SiteState == Refl.PlacementPlacing;
            var b = Brain;

            if (attack && open)
            {
                if (dir.Planter == this)
                {
                    // The planter comes in by its lane too, then goes straight for the spot.
                    if (ByLane(dir, o.SitePos, now, "to plant")) return true;
                    SetGoal(Goal.Objective, o.SitePos, now + 30f, 1.5f, "plant");
                    _interactState = "planting";
                    return true;
                }
                if (ByLane(dir, o.SitePos, now, "push site")) return true;
                if (TryGuard(dir, o.SitePos, 28f, now, "escort site")) return true;
                SetGoal(Goal.Objective, o.SitePos + Jitter(6f), now + 20f, 3f, "push site");
                return true;
            }
            if (!attack && planted && o.BeaconUp)
            {
                if (dir.Defuser == this) { SetGoal(Goal.Objective, o.BeaconPos, now + 30f, 0.9f, "defuse"); _interactState = "defusing"; return true; }
                if (ByLane(dir, o.BeaconPos, now, "retake")) return true;
                SetGoal(Goal.Objective, o.BeaconPos + Jitter(7f), now + 12f, 3f, "retake");
                return true;
            }
            if (attack && planted && o.BeaconUp)
            {
                if (TryGuard(dir, o.BeaconPos, 25f, now, "post-plant")) return true;
                SetGoal(Goal.Objective, o.BeaconPos + Jitter(8f), now + 15f, 3f, "guard beacon");
                return true;
            }
            if (!attack && open)
            {
                if (b.Rng.Chance(0.45f + 0.4f * b.P.Caution) && TryGuard(dir, o.SitePos, 32f, now, "hold site")) return true;
                return false; // roam toward the attackers
            }
            return false;
        }

        private static readonly SpotKind[] AnySpot = { SpotKind.Overwatch, SpotKind.Corner, SpotKind.Sniper, SpotKind.Flank };

        private bool TryGuard(BotDirector dir, Vector3 around, float radius, float now, string why)
        {
            var spots = dir.Spots;
            if (spots == null) return false;
            var spot = spots.Pick(SpotKindsFor(), SpotSeed, around, radius, _lastCamp, _region)
                       ?? spots.Pick(AnySpot, Brain.P.Seed, around, radius, _lastCamp, _region);
            if (spot == null) return false;
            CampAt(spot, Mathf.Lerp(15f, 45f, Brain.P.Patience), spot.Kind == SpotKind.Corner && Brain.P.Caution > 0.5f, 30f, why, now);
            return true;
        }

        private bool PointGoal(BotDirector dir, Objectives o, float now)
        {
            int best = -1;
            float bestScore = float.MaxValue;
            for (int i = 0; i < o.Points.Count; i++)
            {
                var pt = o.Points[i];
                if (pt.IsBase) continue;
                // A point nobody can walk to from here (up a tower, or out of a closed-off spawn room) is no goal.
                if (dir.Grid != null && dir.Grid.Nearest(pt.Pos, 12f, true, _region) < 0) continue;
                float d = Vector3.Distance(pt.Pos, Position);
                float score;
                if (pt.Owner != Team) score = d;
                else if (pt.UnderAttack) score = d * 0.6f - 25f;
                else continue;
                score += dir.HeadingTo(i, this) * 18f + Brain.Rng.Range(0f, 12f);
                if (score < bestScore) { bestScore = score; best = i; }
            }

            if (best < 0)
            {
                // Everything taken: hold one of ours near a busy lane.
                for (int i = 0; i < o.Points.Count; i++)
                    if (!o.Points[i].IsBase && Brain.Rng.Chance(0.5f) && TryGuard(dir, o.Points[i].Pos, 25f, now, "defend point")) return true;
                return false;
            }

            var target = o.Points[best];
            dir.SetHeading(this, best);
            SetGoal(Goal.Objective, target.Pos, now + 45f, target.Radius, target.Owner == Team ? "defend point" : "capture");
            return true;
        }

        private Vector3 Jitter(float r)
        {
            return new Vector3(Brain.Rng.Range(-r, r), 0f, Brain.Rng.Range(-r, r));
        }

        // ------------------------------------------------------------------ steering

        private bool Steer(BotDirector dir, float now, out Vector3 moveDir, out Vector3 lookAhead)
        {
            moveDir = Vector3.zero;
            lookAhead = Vector3.zero;
            if (_goal == Goal.None) return false;

            if (_goal == Goal.Follow && FollowTarget != null)
            {
                Vector3 fp;
                if (Refl.TryPosition(FollowTarget, out fp) && (fp - _goalPos).sqrMagnitude > 9f) SetGoal(Goal.Follow, fp, _goalUntil, _goalRadius, _goalWhy);
            }

            Vector3 toGoal = _goalPos - Position;
            toGoal.y = 0f;
            if (toGoal.magnitude <= _goalRadius && Mathf.Abs(_goalPos.y - Position.y) < 2.2f)
            {
                if (_arrivedAt < 0f) OnArrived(now);
                State = _goalWhy;
                return false;
            }

            var grid = dir.Grid;
            if (grid == null)
            {
                State = "no nav";
                moveDir = toGoal.normalized;
                lookAhead = _goalPos;
                return true;
            }

            if (Destination < 0) FocusOn(grid, _goalPos);
            if (Destination < 0) { State = "no route"; _goal = Goal.None; _noRoute = true; return false; }

            if (Path.Count == 0 || PathIndex >= Path.Count)
            {
                if (!Repath(dir, grid))
                {
                    // Waiting for a long route is not being stranded.
                    State = _routePending ? "working out the way" : "repathing";
                    if (!_routePending) _noRoute = true;
                    return false;
                }
            }
            AdvanceWaypoint(dir, grid);
            if (PathIndex >= Path.Count)
            {
                // End of the node path: walk the last bit straight.
                ClearPath();
                moveDir = toGoal.normalized;
                lookAhead = _goalPos;
                return true;
            }

            Vector3 wp = grid.Pos[Path[PathIndex]];
            Vector3 flat = new Vector3(wp.x - Position.x, 0f, wp.z - Position.z);
            float d = flat.magnitude;
            if (d < 0.01f) return false;
            moveDir = flat / d;

            // A ledge on the route is jumped as it is reached, not after bumping into it.
            if (d < 1.6f && wp.y - Position.y > 0.3f && now >= _linkJumpAt && PathIndex > 0
                && dir.Query.LinkKind(Path[PathIndex - 1], Path[PathIndex]) == LinkFlag.Jump)
            {
                _linkJump = true;
                _linkJumpAt = now + 0.5f;
            }
            lookAhead = LookAlong(grid, moveDir);
            State = _goalWhy;
            _steerFrame = Time.frameCount;
            return true;
        }

        /// <summary>
        /// Where to look while walking a route: the next corner of it (where the way turns by more
        /// than about 35 degrees, which is where somebody could be waiting), or a point some 12 m
        /// down it on a straight stretch. Never the next step on the grid: those zig-zag, and the
        /// view would swing with every one.
        /// </summary>
        private Vector3 LookAlong(NavGrid grid, Vector3 heading)
        {
            Vector3 last = Position;
            Vector3 lastDir = heading;
            float run = 0f;
            int end = Mathf.Min(Path.Count, PathIndex + 24);
            for (int i = PathIndex; i < end; i++)
            {
                Vector3 p = grid.Pos[Path[i]];
                Vector3 step = p - last;
                step.y = 0f;
                float len = step.magnitude;
                if (len < 0.05f) continue;
                step /= len;
                if (run > 2.5f && Vector3.Dot(step, lastDir) < 0.82f) return last;
                run += len;
                if (run >= 12f) return p;
                // The general way, not the last cell's wobble.
                lastDir = (lastDir * 2f + step).normalized;
                last = p;
            }
            return Path.Count > 0 ? grid.Pos[Path[end - 1]] : _goalPos;
        }

        private void OnArrived(float now)
        {
            _arrivedAt = now;
            switch (_goal)
            {
                case Goal.Camp: _goalUntil = now + _campFor; Stats.Camps++; break;
                case Goal.Investigate:
                case Goal.Hunt: _goalUntil = now + Brain.Rng.Range(1f, 3.5f); break;
                case Goal.Roam: _goalUntil = now + Brain.Rng.Range(0.2f, 1.5f); break;
                case Goal.Follow: _goalUntil = now + 1f; break;
            }
            bool looking = _goal == Goal.Investigate || _goal == Goal.Hunt || _goal == Goal.Roam;
            // Arrived in a doorway or a narrow gap: no stopping to look around here, on to the next place.
            if (looking && StandingInFunnel()) _goalUntil = now;
            // Arrived out in the open: nobody who knows the game looks around from there. They step
            // over to the nearest cover to look from, or else keep going.
            else if (looking && StandingInOpen(3.5f)) Tuck(now);
        }

        /// <summary>Is the bot out in the open, with nothing to hide behind within <paramref name="metres"/>?</summary>
        private bool StandingInOpen(float metres)
        {
            var dir = BotDirector.Instance;
            var grid = dir == null ? null : dir.Grid;
            return grid != null && grid.Open(grid.Nearest(Position, 1.2f), metres);
        }

        /// <summary>Off the open ground: to a place with cover a few steps away to look around from, or straight on.</summary>
        private void Tuck(float now)
        {
            var dir = BotDirector.Instance;
            var grid = dir.Grid;
            if (_goal == Goal.Roam || Brain.Skill.Positioning < 0.2f) { _goalUntil = Mathf.Min(_goalUntil, now + Brain.Rng.Range(0f, 0.3f)); return; }
            Candidates.Clear();
            grid.Around(Position, 8f, Candidates);
            int best = -1;
            float bestScore = float.MaxValue;
            for (int i = 0; i < Candidates.Count; i++)
            {
                int n = Candidates[i];
                if (grid.Shelter[n] > 0.01f || grid.Funnel(n) || !grid.Goable(n, _region)) continue;
                Vector3 d = grid.Pos[n] - Position;
                if (Mathf.Abs(d.y) > 1.5f) continue;
                float score = d.magnitude + Brain.Rng.Range(0f, 1.5f) - (grid.CoverHigh[n] != 0 ? 1f : 0f);
                if (score < bestScore) { bestScore = score; best = n; }
            }
            if (best < 0) { _goalUntil = now; return; }
            Stats.Tucks++;
            SetGoal(Goal.Hold, grid.Pos[best], now + bestScore * 0.4f + Brain.Rng.Range(1.5f, 3.5f), 0.7f, "to cover to look around");
        }

        /// <summary>Is the bot standing in a doorway, a gap between two things or a narrow passage?</summary>
        private bool StandingInFunnel()
        {
            var dir = BotDirector.Instance;
            var grid = dir == null ? null : dir.Grid;
            return grid != null && grid.Funnel(grid.Nearest(Position, 1.2f));
        }

        /// <summary>What to do once there: plant, defuse, hold a capture zone, crouch in a camp spot, teabag.</summary>
        private int AtGoal(BotDirector dir, float now, bool moving)
        {
            _planting = false;
            if (moving || _arrivedAt < 0f) return 0;

            switch (_goal)
            {
                case Goal.Objective:
                    if (_interactState != null && Refl.InPlacementZone(Server))
                    {
                        _planting = true;
                        if (now - _arrivedAt < 0.2f && dir.IsTeamGame) dir.Talk.Radio(this, RadioCall.CoverMe);
                        State = _interactState;
                        return Btn.Interaction | (Brain.P.Caution > 0.5f ? Btn.Sit : 0);
                    }
                    return 0;
                case Goal.Camp:
                    return _campCrouch ? Btn.Sit : 0;
                case Goal.Teabag:
                    return Mathf.Repeat(now * 6f, 2f) < 1f ? Btn.Sit : 0;
                default:
                    return 0;
            }
        }

        // ------------------------------------------------------------------ looking

        /// <summary>
        /// Where the crosshair goes when nobody is in sight: good players keep it at head height on
        /// the angles an enemy could appear from, newcomers look where they walk, often at the floor.
        /// </summary>
        private void LookAround(BotDirector dir, float now, bool moving, Vector3 lookAhead)
        {
            var aim = Brain.Aim;
            float urgency = 0.35f;
            Vector3 heard;
            Vector3 point;
            bool havePoint = true;

            // A known threat is looked at exactly. A glance down a lane is a direction: its height is
            // only trusted from a distance, so a nearby point on the ground never drags the view down.
            bool exact = true;
            if (Hearing.RecentlyHurt(2.5f)) { point = Hearing.AttackerAt + Vector3.up * 1.4f; urgency = 1f; }
            else if (Hearing.HeardSomething(3.5f, out heard) && (heard - Position).sqrMagnitude < 2500f) { point = heard + Vector3.up * 1.3f; urgency = 0.75f; }
            else if (_cornerAim) { point = _goalPos + Vector3.up * 1.3f; urgency = 0.8f; }
            else if (Eyes.HasMemory(2.5f)) { point = Eyes.LastKnown; urgency = 0.7f; }
            else if (_planting && Brain.Rng.Chance(0.02f)) { point = Muzzle + Quaternion.Euler(0f, Brain.Rng.Range(0f, 360f), 0f) * Vector3.forward * 10f; }
            else
            {
                exact = false;
                if (now < _glanceUntil) point = _glancePoint;
                else havePoint = PickGlance(dir, now, moving, lookAhead, out point);
                // A good player checks an angle with a quick flick and is back; a newcomer turns their head slowly.
                if (havePoint) urgency = Mathf.Lerp(0.45f, 0.95f, Brain.Skill.CornerChecking);
            }

            float rest = RestPitch;
            float yaw, pitch;
            if (havePoint)
            {
                yaw = YawTo(Muzzle, point);
                bool near = new Vector2(point.x - Muzzle.x, point.z - Muzzle.z).sqrMagnitude < 64f;
                pitch = exact || !near ? PitchTo(Muzzle, point) : rest;
            }
            else
            {
                if (Camping && _campSpot != null) yaw = _campSpot.WatchYaw;
                else if (moving && lookAhead != Vector3.zero) yaw = YawTo(Position, lookAhead);
                else yaw = aim.Yaw;
                pitch = rest;
                if (moving && lookAhead != Vector3.zero)
                    pitch = Gaze.TravelPitch(rest, lookAhead.y - Position.y, new Vector2(lookAhead.x - Position.x, lookAhead.z - Position.z).magnitude);
            }
            aim.Look(yaw, pitch, _dt, urgency);
        }

        private bool PickGlance(BotDirector dir, float now, bool moving, Vector3 lookAhead, out Vector3 point)
        {
            point = Vector3.zero;
            if (now < _glanceAt) return false;
            var s = Brain.Skill;
            _glanceAt = now + Brain.Rng.Range(0.7f, 1.8f) * Mathf.Lerp(1.6f, 0.8f, s.CornerChecking);
            if (!Brain.Rng.Chance(s.CornerChecking * 0.85f + 0.1f)) return false;

            Vector3 facing;
            bool still = Camping || !moving;
            // Holding a spot, the ones who know the game now and then check the way behind them.
            if (still && Brain.Rng.Chance(0.25f * s.CornerChecking * s.GameSense))
                facing = Quaternion.Euler(0f, (Camping && _campSpot != null ? _campSpot.WatchYaw : Yaw) + 180f + Brain.Rng.Range(-45f, 45f), 0f) * Vector3.forward;
            else if (Camping && _campSpot != null) facing = Quaternion.Euler(0f, _campSpot.WatchYaw + Brain.Rng.Range(-50f, 50f), 0f) * Vector3.forward;
            else if (moving && lookAhead != Vector3.zero) facing = (lookAhead - Position).normalized;
            else facing = Quaternion.Euler(0f, Yaw + Brain.Rng.Range(-120f, 120f), 0f) * Vector3.forward;
            facing.y = 0f;

            float sight = s.SightRange * 0.6f;
            bool found = dir.Blackboard.HotAngle(Muzzle, facing, sight, 20f, out point);
            if (found) point += Vector3.up * 0.3f;
            else if (dir.Spots != null) found = dir.Spots.LaneAhead(Muzzle, facing, sight, dir.Mask, _glanceSalt++, out point);
            if (!found) return false;

            _glancePoint = point;
            _glanceUntil = now + Brain.Rng.Range(0.4f, 1.3f) * Mathf.Lerp(1.1f, 0.35f, s.CornerChecking);
            return true;
        }

        // ------------------------------------------------------------------ habits

        private int Habits(float now, bool moving)
        {
            var p = Brain.P;
            int buttons = 0;
            if (moving && p.JumpHabit > 0.05f && now >= _hopAt)
            {
                _hopAt = now + Brain.Rng.Range(1.5f, 6f) / Mathf.Max(0.15f, p.JumpHabit);
                if (Brain.Rng.Chance(p.JumpHabit * 0.6f)) buttons |= Btn.Jump;
            }
            if (Brain.Mood.Current == Episode.Troll) buttons |= TrollHabits(now);
            return buttons;
        }

        private bool Sneaking(BotDirector dir)
        {
            var p = Brain.P;
            if (Brain.Mood.Current == Episode.CrashOut) return false;
            if (_goal == Goal.Follow || _interactState != null) return false;
            if (p.WalkHabit * dir.Mode.Sneak < 0.35f && !p.Is(Archetype.Lurker)) return false;
            Vector3 c, heard;
            bool near = (dir.Blackboard.Contact(Team, 8f, out c) && (c - Position).sqrMagnitude < 900f)
                        || (Hearing.HeardSomething(8f, out heard) && (heard - Position).sqrMagnitude < 900f)
                        || (_goal == Goal.Camp && (_goalPos - Position).sqrMagnitude < 100f);
            return near;
        }

        // ------------------------------------------------------------------ path plumbing

        private void FocusOn(NavGrid grid, Vector3 focus)
        {
            if (Destination >= 0 && Destination < grid.Count && (grid.Pos[Destination] - focus).sqrMagnitude < 9f) return;
            // Somewhere there is a way to: not a roof or a ledge that can only be dropped from.
            int node = grid.Nearest(focus, 12f, true, _region);
            if (node < 0 || node == Destination) return;
            Destination = node;
            _repathFails = 0;
            ClearPath();
        }

        private bool Repath(BotDirector dir, NavGrid grid)
        {
            if (Time.time < _repathAt) return false;

            int start = grid.Nearest(Position);
            if (start < 0) { State = "off mesh"; _repathAt = Time.time + 0.35f; return false; }
            int region = grid.RegionOf(start);
            if (region >= 0 && region != _region)
            {
                // Dropped off a ledge into the map, or carried to another part of it: a goal there is no way to from
                // here goes. (Walking past a ledge's edge, a place in no region, changes nothing.)
                _region = region;
                if (!grid.Goable(Destination, region)) { Destination = -1; _goal = Goal.None; return false; }
            }
            if (Destination < 0) return false;

            // A long route being worked out over the last few frames.
            int waited = dir.Long != null ? dir.Long.Take(this, Destination, Path) : LongRoutes.NotAsked;
            if (waited == NavQuery.Searching) { _routePending = true; return false; }
            _routePending = false;
            if (waited == NavQuery.NoWay)
            {
                _repathAt = Time.time + 0.35f;
                RouteFailed();
                return false;
            }

            if (waited != NavQuery.Found)
            {
                RouteTaste(dir);
                bool found = dir.Query.FindPath(start, Destination, Path);
                // Too far to search in one go: worked out over the next frames, taste and all.
                bool tooLong = !found && dir.Query.RanOut && dir.Long != null;
                if (tooLong) dir.Long.Ask(this, start, Destination, dir.Query);
                dir.Query.ClearTaste();
                if (tooLong) { _routePending = true; return false; }
                if (!found)
                {
                    _repathAt = Time.time + 0.35f;
                    RouteFailed();
                    return false;
                }
                if (dir.Long != null) dir.Long.Forget(this);
            }

            _repathFails = 0;
            PathIndex = Mathf.Min(1, Path.Count - 1);
            return true;
        }

        private void AdvanceWaypoint(BotDirector dir, NavGrid grid)
        {
            while (PathIndex < Path.Count)
            {
                Vector3 wp = grid.Pos[Path[PathIndex]];
                Vector3 d = new Vector3(wp.x - Position.x, 0f, wp.z - Position.z);
                if (d.sqrMagnitude > 0.55f * 0.55f && Mathf.Abs(wp.y - Position.y) < 2.5f) break;
                PathIndex++;
            }

            // String-pulling sweeps capsules; do it when the bot reaches a waypoint or every quarter second.
            if (PathIndex < Path.Count && (PathIndex != _pulledAtIndex || Time.time >= _pullAt))
            {
                _pullAt = Time.time + 0.25f;
                // Good players cut the corner early; new ones follow the wall round.
                int reach = Mathf.RoundToInt(Mathf.Lerp(3f, 8f, Brain.Skill.PathSmoothing));
                int pulled = dir.Query.StringPull(Path, PathIndex, Position, dir.Radius, dir.Height, dir.Mask, reach);
                if (pulled > PathIndex) PathIndex = pulled;
                _pulledAtIndex = PathIndex;
            }
        }

        /// <summary>Three failed routes in a row: this goal is unreachable, so drop it and choose again.</summary>
        private void RouteFailed()
        {
            ClearPath();
            if (++_repathFails < 3) return;
            // A camping spot nobody can get to is no use to anyone for a while.
            if (_goal == Goal.Camp && _campSpot != null) { _campSpot.BurnedUntil = Time.time + 180f; _lastCamp = _campSpot; }
            Destination = -1;
            _repathFails = 0;
            _goal = Goal.None;
        }

        internal void ClearPath()
        {
            Path.Clear();
            PathIndex = 0;
            _pulledAtIndex = -1;
        }
    }
}
