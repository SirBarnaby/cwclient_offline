using System.Collections.Generic;
using System.IO;
using System.Text;
using CW.Bots.Brain;
using CW.Bots.Core;
using CW.Bots.Nav;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// What every bot reads about the match and the map beyond the nav grid: the mode's row from
    /// <see cref="ModeTable"/>, whether lives are per round, whether Source movement is on, who is
    /// in a clan stack and where their friends are, whether a human can see a spot, and the routes
    /// that got someone stuck before.
    /// </summary>
    internal sealed partial class BotDirector
    {
        /// <summary>How the current mode changes play. Refreshed with the objectives, twice a second.</summary>
        internal ModeRow Mode { get; private set; }
        /// <summary>One life per round (team elimination, target designation).</summary>
        internal bool Rounds { get; private set; }
        /// <summary>CW Kex's Source movement is on for this match (air strafing gains speed).</summary>
        internal bool SourceMovement { get; private set; }

        private readonly List<Vector3> _humanEyes = new List<Vector3>();
        private int _humanEyesFrame = -1;
        private float _nextLearnSave;

        /// <summary>What the match's weather does to how far bots see and hear (from the slow tick).</summary>
        internal WeatherSenses Senses = WeatherSenses.Clear;

        private void RefreshMode(object game)
        {
            Mode = ModeTable.For(Objectives.Mode);
            Rounds = Refl.IsRoundedGame(game);
            SourceMovement = Modes.SourceMovement;
            Senses = Plugin.WeatherSenses.Value ? WeatherSenses.For(Modes.Weather) : WeatherSenses.Clear;
            Talk.Director.Scale = Mathf.Clamp(Plugin.ChatAmount.Value, 0f, 3f) * Mode.Chatter;
        }

        // ------------------------------------------------------------------ who can see what

        /// <summary>
        /// Could a person be looking at this point right now? Living humans within 90 m with a clear
        /// line count, whichever way they face: a body is only ever moved where nobody can see it.
        /// </summary>
        internal bool HumanCanSee(Vector3 point)
        {
            if (_humanEyesFrame != Time.frameCount)
            {
                _humanEyesFrame = Time.frameCount;
                _humanEyes.Clear();
                var list = Refl.ServerPlayers(CachedGame);
                for (int i = 0; list != null && i < list.Count; i++)
                {
                    var sp = list[i];
                    if (sp == null || Refl.IsBotPlayer(sp)) continue;
                    Vector3 at;
                    // A dead or watching human follows someone else's camera: count them as seeing everything.
                    if (!Refl.IsAlive(sp)) { _humanEyes.Add(new Vector3(float.NaN, 0f, 0f)); continue; }
                    if (Refl.TryPosition(sp, out at)) _humanEyes.Add(at + Vector3.up * 1.6f);
                }
            }
            for (int i = 0; i < _humanEyes.Count; i++)
            {
                Vector3 eye = _humanEyes[i];
                if (float.IsNaN(eye.x)) return true;
                if ((eye - point).sqrMagnitude > 90f * 90f) continue;
                if (!Physics.Linecast(eye, point, Mask)) return true;
            }
            return false;
        }

        /// <summary>
        /// The last resort for a bot nothing else could free: a walkable point by its own team's
        /// spawn (anywhere on the map when the spawn is not known yet), out of every human's sight.
        /// </summary>
        internal bool FreshStart(BotAgent a, out Vector3 home)
        {
            home = Vector3.zero;
            if (Grid == null || Grid.Count == 0) return false;
            Vector3 centre = SpawnCentre(a.Team);
            for (int tries = 0; tries < 16; tries++)
            {
                // Where this team's bots really spawned (in tactical conquest the team's spawns lie far
                // apart, and their middle can be a cliff or the sea), else near the middle of them.
                Vector3 near, seen;
                if (SomeSpawn(a.Team, out seen)) near = seen + new Vector3((float)(_rng.NextDouble() * 6.0 - 3.0), 0f, (float)(_rng.NextDouble() * 6.0 - 3.0));
                else if (centre != Vector3.zero) near = centre + new Vector3((float)(_rng.NextDouble() * 16.0 - 8.0), 0f, (float)(_rng.NextDouble() * 16.0 - 8.0));
                else near = Grid.Pos[Grid.RandomNode(_rng)];
                // A place in play (not a roof or a sealed box), with floor under it.
                int node = Grid.Nearest(near, 8f, true);
                if (node < 0) continue;
                // A spawn room the walk map has no way out of (lighthouse's home base) only as a last resort.
                if (tries < 12 && !Grid.CanGo(Grid.RegionOf(node), Grid.MainRegion)) continue;
                Vector3 at = Grid.Pos[node];
                if (!NavQuery.HasFloor(at, Mask)) continue;
                if (HumanCanSee(at + Vector3.up * 1.5f)) continue;
                home = at;
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ staying together

        /// <summary>
        /// Where this bot's friends are, when it feels like going to them: a clan stack moves as a
        /// group, and in team modes people drift toward team-mates as much as the mode's row says.
        /// </summary>
        internal bool GroupPoint(BotAgent self, out Vector3 point)
        {
            point = Vector3.zero;
            if (!IsTeamGame || self.Brain == null) return false;
            var b = self.Brain;
            bool stack = b.InStack;
            float wish = stack ? 0.7f : Mode.Grouping * (0.35f + 0.65f * b.P.Teamwork);
            if (wish <= 0f || !b.Rng.Chance(wish)) return false;

            BotAgent best = null;
            float bestScore = float.MaxValue;
            foreach (var a in _agents.Values)
            {
                if (a == self || !a.Alive || a.Team != self.Team || a.Brain == null) continue;
                float d = (a.Position - self.Position).magnitude;
                if (d < 10f) { if (stack && a.Brain.InStack) return false; continue; } // already together
                if (d > 90f) continue;
                float score = d - (stack && a.Brain.InStack ? 60f : 0f);
                if (score < bestScore) { bestScore = score; best = a; }
            }
            if (best == null) return false;
            point = best.Position;
            return true;
        }

        // ------------------------------------------------------------------ routes learned the hard way

        private static string LearnPath(string map)
        {
            return Path.Combine(NavCache.Dir, NavCache.SafeName(map) + ".learn");
        }

        private void LoadLearned(NavGrid grid)
        {
            EdgeMemory m = null;
            try
            {
                string path = LearnPath(grid.Map);
                if (File.Exists(path))
                    using (var r = new StreamReader(path, Encoding.UTF8)) m = EdgeMemory.Load(r, grid.Count, grid.LinkCount);
            }
            catch (IOException e) { Plugin.Log.LogWarning("learned routes: " + e.Message); }
            catch (System.UnauthorizedAccessException e) { Plugin.Log.LogWarning("learned routes: " + e.Message); }
            Query.Learned = m ?? new EdgeMemory();
            if (Query.Learned.Count > 0) Plugin.Log.LogInfo("routes for " + grid.Map + ": " + Query.Learned.Count + " stretches marked from earlier matches");
        }

        /// <summary>Writes the learned routes when they changed: now and then during a match, and on leaving.</summary>
        internal void SaveLearned(bool force)
        {
            if (Grid == null || Query == null || Query.Learned == null || !Query.Learned.Dirty) return;
            if (!force && Time.time < _nextLearnSave) return;
            _nextLearnSave = Time.time + 30f;
            try
            {
                Directory.CreateDirectory(NavCache.Dir);
                using (var w = new StreamWriter(LearnPath(Grid.Map), false, Encoding.UTF8)) Query.Learned.Save(w, Grid.Count, Grid.LinkCount);
            }
            catch (IOException e) { Plugin.Log.LogWarning("learned routes: " + e.Message); }
            catch (System.UnauthorizedAccessException e) { Plugin.Log.LogWarning("learned routes: " + e.Message); }
        }

        /// <summary>Forget what was learned about this map ('navforget').</summary>
        internal int ForgetLearned()
        {
            if (Query == null || Query.Learned == null) return 0;
            int n = Query.Learned.Count;
            Query.Learned.Clear();
            SaveLearned(true);
            return n;
        }
    }
}
