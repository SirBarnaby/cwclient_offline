using System.Collections.Generic;
using CW.Bots.Brain;
using CW.Bots.Core;
using CW.Bots.Nav;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// Which way a bot goes. Every life it has its own taste in routes (see <see cref="NavQuery.Salt"/>),
    /// so a team does not walk one line; thinking players keep to cover when an enemy is about; and
    /// in target designation each attacker comes in by a lane of its own (left, middle or right of the
    /// straight line to the site), the way a team in Counter-Strike splits up, instead of everyone
    /// taking the one shortest way.
    /// </summary>
    internal sealed partial class BotAgent
    {
        private int _routeSalt;
        private float _routeVariety;

        // The approach to an objective: a place to pass on the way, and which lane it is in.
        private Vector3 _via, _viaFor;
        private bool _viaPicked, _viaDone;
        private int _lane = -1;

        private static readonly List<int> Candidates = new List<int>(256);

        // A life spent on the edge of the map (rolled at the first route of the life).
        private bool _edgeLife, _edgeRolled;
        // A flank: a place out to the side of the fight, then in on it.
        private Vector3 _flankVia, _flankAt;
        private float _flankUntil;
        private bool _flankViaDone;

        /// <summary>The lane this bot is coming in by (0 left, 1 middle, 2 right), -1 for none.</summary>
        internal int Lane { get { return _viaPicked && !_viaDone ? _lane : -1; } }

        private void ResetRoutes()
        {
            if (Brain == null) return;
            _routeSalt = Brain.Rng.Next(int.MaxValue);
            var p = Brain.P;
            // Everyone has habits; tacticians and lurkers vary their ways most, rushers least.
            _routeVariety = Mathf.Clamp(0.2f + 0.35f * Brain.Rng.Range(0f, 1f) + (p.Is(Archetype.Lurker) || p.Is(Archetype.Tactician) ? 0.15f : 0f)
                                        - (p.Is(Archetype.Rusher) ? 0.15f : 0f), 0.05f, 0.65f);
            _viaPicked = _viaDone = false;
            _lane = -1;
            _edgeRolled = _edgeLife = false;
            _flankUntil = 0f;
        }

        /// <summary>Is this a life on the map's edge? Rolled once, the first time it matters.</summary>
        private bool EdgeLife(BotDirector dir)
        {
            if (!_edgeRolled && dir.Grid != null && dir.Grid.Rim != null)
            {
                _edgeRolled = true;
                _edgeLife = TryMove(dir, Move.EdgeRoute);
            }
            return _edgeLife;
        }

        /// <summary>A place out on the rim of this part of the map, 30 to 75 m off, that there is a way to.</summary>
        private bool PickRim(BotDirector dir, out Vector3 at)
        {
            at = Vector3.zero;
            NavGrid grid = dir.Grid;
            if (grid.Shelter == null) return false;
            Candidates.Clear();
            grid.Around(Position, 75f, Candidates);
            int best = -1;
            float bestScore = float.MinValue;
            int tries = Mathf.Min(Candidates.Count, 140);
            for (int t = 0; t < tries; t++)
            {
                int n = Candidates[Brain.Rng.Next(Candidates.Count)];
                float rim = grid.RimOf(n);
                if (rim < 0.85f || grid.Funnel(n) || !grid.Goable(n, _region)) continue;
                float d = Vector3.Distance(grid.Pos[n], Position);
                if (d < 30f) continue;
                float score = rim * 20f - Mathf.Abs(d - 50f) * 0.3f + Brain.Rng.Range(0f, 8f) - grid.Shelter[n];
                if ((grid.Pos[n] - _lastRoam).sqrMagnitude < 225f) score -= 15f;
                if (score > bestScore) { bestScore = score; best = n; }
            }
            if (best < 0) return false;
            at = grid.Pos[best];
            return true;
        }

        /// <summary>
        /// A team-mate is in a fight at <paramref name="contact"/>: some go round to the side of it
        /// instead of running in on the same line. Picks a place 12 to 18 m out to the side of the
        /// fight (at right angles to the team-mate's line, on the side nearer this bot), there is a
        /// way to, and a route there that keeps out of sight. True when a flank was started.
        /// </summary>
        private bool StartFlank(BotDirector dir, Vector3 contact, float now)
        {
            NavGrid grid = dir.Grid;
            if (grid == null || !dir.IsTeamGame || now < _flankUntil) return false;
            float far = Vector3.Distance(Position, contact);
            if (far < 20f || far > 90f) return false;
            BotAgent busy = null;
            foreach (var a in dir.Agents)
                if (a != this && a.Alive && a.Team == Team && a.Eyes.Noticed && (a.Position - contact).sqrMagnitude < 2500f) { busy = a; break; }
            if (busy == null || !TryMove(dir, Move.Flank)) return false;

            Vector3 line = contact - busy.Position;
            line.y = 0f;
            if (line.sqrMagnitude < 1f) return false;
            line.Normalize();
            Vector3 side = new Vector3(-line.z, 0f, line.x);
            if (Vector3.Dot(Position - contact, side) < 0f) side = -side;
            for (int k = 0; k < 4; k++)
            {
                float r = Brain.Rng.Range(12f, 18f);
                // Out to the side, a little toward the team-mate's side of the fight.
                Vector3 want = contact + (side * 0.9f - line * 0.35f).normalized * r;
                int n = grid.Nearest(want, 6f, true, _region);
                if (n < 0 || grid.Funnel(n)) { side = k == 1 ? -side : side; continue; }
                _flankVia = grid.Pos[n];
                _flankAt = contact;
                _flankViaDone = false;
                _flankUntil = now + 35f;
                if (dir.Talk != null && Brain.Rng.Chance(0.3f + 0.4f * Brain.P.Teamwork)) dir.Talk.Radio(this, RadioCall.FollowMe);
                return true;
            }
            return false;
        }

        /// <summary>The legs of a flank under way: out to the side, then in on the fight. False when there is none.</summary>
        private bool FlankGoal(BotDirector dir, float now)
        {
            if (now >= _flankUntil) return false;
            Vector3 toVia = _flankVia - Position;
            toVia.y = 0f;
            if (!_flankViaDone && toVia.sqrMagnitude < 16f) _flankViaDone = true;
            if (!_flankViaDone)
            {
                SetGoal(Goal.Roam, _flankVia, now + 25f, 3f, "flank (going round)");
                return true;
            }
            _flankUntil = 0f;
            Vector3 contact;
            Vector3 at = dir.Blackboard.Contact(Team, 10f, out contact) && (contact - _flankAt).sqrMagnitude < 900f ? contact : _flankAt;
            SetGoal(Goal.Investigate, at, now + 10f, 3f, "flank (in)");
            PushUntil = now + 4f;
            return true;
        }

        /// <summary>The bot's taste, handed to the route search just before it runs.</summary>
        private void RouteTaste(BotDirector dir)
        {
            NavQuery q = dir.Query;
            q.Salt = _routeSalt;
            q.Variety = _routeVariety;
            bool flanking = Time.time < _flankUntil && !_flankViaDone;
            // Round the edge for an edge life; out wide and unseen on the way round a flank.
            q.RimLove = EdgeLife(dir) ? 1.4f : flanking ? 0.7f : 0f;
            var s = Brain.Skill;
            // Keeping to cover is game sense and caution; a crash-out or a rusher just runs.
            float careful = Mathf.Clamp01(s.Positioning * 0.6f + Brain.P.Caution * 0.4f) * (1f - Brain.Mood.AggressionNow * 0.5f);
            if (Brain.Mood.Current == Episode.CrashOut) careful = 0f;
            Vector3 enemy;
            if (dir.Blackboard.Contact(Team, 12f, out enemy) && (enemy - Position).sqrMagnitude < 90f * 90f)
            {
                q.HasThreat = true;
                q.ThreatAt = enemy;
                q.Exposure = Mathf.Max(0.6f * careful, flanking ? 0.8f : 0f);
            }
            else
            {
                q.Exposure = 0.2f * careful;
            }
        }

        /// <summary>
        /// On the way to <paramref name="target"/>, first through this bot's lane. True while that leg
        /// is the goal; false once it is passed, or when there is no lane worth taking.
        /// </summary>
        private bool ByLane(BotDirector dir, Vector3 target, float now, string why)
        {
            if (_viaPicked && (target - _viaFor).sqrMagnitude > 36f) _viaPicked = _viaDone = false;
            if (_viaDone) return false;
            if (!_viaPicked)
            {
                _viaPicked = true;
                _viaFor = target;
                if (!PickLane(dir, target)) { _viaDone = true; return false; }
            }
            Vector3 toVia = _via - Position, toTarget = target - Position;
            toVia.y = toTarget.y = 0f;
            // Passed it, or already nearer the target than the lane's mouth is: straight on.
            if (toVia.sqrMagnitude < 16f || toTarget.sqrMagnitude < (target - _via).sqrMagnitude * 0.6f)
            {
                _viaDone = true;
                return false;
            }
            SetGoal(Goal.Objective, _via, now + 25f, 3.5f, why + LaneName);
            return true;
        }

        private string LaneName { get { return _lane == 0 ? " (left)" : _lane == 2 ? " (right)" : " (middle)"; } }

        /// <summary>
        /// Places 15 to 40 m from the target, sorted into lanes by the side of the straight line they
        /// lie on, as seen from where the bot is. The bot takes the lane the fewest team-mates are in
        /// (lurkers like the sides), and a place in it that does not make the way much longer.
        /// </summary>
        private bool PickLane(BotDirector dir, Vector3 target)
        {
            NavGrid grid = dir.Grid;
            if (grid == null) return false;
            Vector3 back = Position - target;
            back.y = 0f;
            float direct = back.magnitude;
            if (direct < 30f) return false;
            back /= direct;

            Candidates.Clear();
            grid.Around(target, 40f, Candidates);
            if (Candidates.Count == 0) return false;

            var used = new int[3];
            dir.LanesInUse(this, used);
            float[] wish = new float[3];
            bool sides = Brain.P.Is(Archetype.Lurker) || Brain.P.Is(Archetype.Rat) || Brain.P.Is(Archetype.Tactician);
            for (int l = 0; l < 3; l++)
                wish[l] = used[l] * 1.0f + Brain.Rng.Range(0f, 0.8f) - (sides && l != 1 ? 0.6f : 0f) - (Brain.P.Is(Archetype.Rusher) && l == 1 ? 0.6f : 0f);
            int lane = 0;
            for (int l = 1; l < 3; l++) if (wish[l] < wish[lane]) lane = l;

            // Several tries: a lane may have no place on this map; then the next best.
            for (int round = 0; round < 3; round++)
            {
                int best = -1;
                float bestScore = float.MaxValue;
                int tries = Mathf.Min(Candidates.Count, 160);
                for (int t = 0; t < tries; t++)
                {
                    int n = Candidates[Brain.Rng.Next(Candidates.Count)];
                    if (!grid.Goable(n, _region)) continue;
                    Vector3 off = grid.Pos[n] - target;
                    off.y = 0f;
                    float r = off.magnitude;
                    if (r < 15f || r > 40f) continue;
                    float side = Vector3.Cross(back, off / r).y;      // + left, - right of the line, as the attacker sees it
                    float ahead = Vector3.Dot(back, off / r);         // toward the attacker
                    if (ahead < -0.2f) continue;                      // behind the target: no
                    int l = side > 0.35f ? 0 : side < -0.35f ? 2 : 1;
                    if (l != lane) continue;
                    float detour = Vector3.Distance(Position, grid.Pos[n]) + r - direct;
                    if (detour > direct * 0.7f + 20f) continue;
                    // A place with cover is a place people go through.
                    float score = detour + (grid.CoverHigh[n] == 0 ? 6f : 0f) + Brain.Rng.Range(0f, 8f);
                    if (score < bestScore) { bestScore = score; best = n; }
                }
                if (best >= 0)
                {
                    _via = grid.Pos[best];
                    _lane = lane;
                    return true;
                }
                lane = (lane + 1 + round) % 3;
            }
            return false;
        }
    }
}
