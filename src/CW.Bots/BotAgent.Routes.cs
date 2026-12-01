using System.Collections.Generic;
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
        }

        /// <summary>The bot's taste, handed to the route search just before it runs.</summary>
        private void RouteTaste(BotDirector dir)
        {
            NavQuery q = dir.Query;
            q.Salt = _routeSalt;
            q.Variety = _routeVariety;
            var s = Brain.Skill;
            // Keeping to cover is game sense and caution; a crash-out or a rusher just runs.
            float careful = Mathf.Clamp01(s.Positioning * 0.6f + Brain.P.Caution * 0.4f) * (1f - Brain.Mood.AggressionNow * 0.5f);
            if (Brain.Mood.Current == Episode.CrashOut) careful = 0f;
            Vector3 enemy;
            if (dir.Blackboard.Contact(Team, 12f, out enemy) && (enemy - Position).sqrMagnitude < 90f * 90f)
            {
                q.HasThreat = true;
                q.ThreatAt = enemy;
                q.Exposure = 0.6f * careful;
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
