using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace CW.Bots.Nav
{
    internal enum SpotKind
    {
        /// <summary>Tight, walled-in corner covering a close lane: where rats sit.</summary>
        Corner,
        /// <summary>Backed position with a medium sightline over a busy area: holding an angle.</summary>
        Overwatch,
        /// <summary>Elevated or very long sightline: sniper nest.</summary>
        Sniper,
        /// <summary>Quiet spot off the main routes that still sees one: where lurkers wait.</summary>
        Flank
    }

    internal sealed class Spot
    {
        internal Vector3 Pos;
        internal float WatchYaw;
        internal SpotKind Kind;
        internal float Score;
        internal float SightLength;
        internal float BurnedUntil;
        /// <summary>The region of the map it is in (see <see cref="Core.NavPrune"/>); set by <see cref="SpotMap.Bind"/>.</summary>
        internal int Region;
    }

    /// <summary>
    /// Per-map tactical knowledge, worked out from the nav grid the way a player learns a map:
    /// where people walk (traffic from many random routes), which places see those routes from
    /// a protected position, and which of those are high or far. Baked once per map and cached in
    /// BepInEx/config/cw_bots/spots/.
    /// </summary>
    internal sealed class SpotMap
    {
        private const int Version = 5;
        private const int RouteSamples = 220;
        private const int MaxLanes = 90;
        private const int MaxSpots = 64;

        internal string Map = string.Empty;
        internal readonly List<Spot> Spots = new List<Spot>();
        internal readonly List<Vector3> Lanes = new List<Vector3>();
        /// <summary>The region each lane is in, in step with <see cref="Lanes"/>.</summary>
        internal readonly List<int> LaneRegion = new List<int>();
        private NavGrid _grid;
        internal string Status = "idle";
        internal bool Cancelled;

        internal static string Dir
        {
            get { return Path.Combine(BepInEx.Paths.ConfigPath, Path.Combine("cw_bots", "spots")); }
        }

        internal static string PathFor(string map)
        {
            return Path.Combine(Dir, NavCache.SafeName(map) + ".spots");
        }

        // ------------------------------------------------------------------ bake

        internal IEnumerator Bake(NavGrid grid, NavQuery query, int mask, float budgetMs)
        {
            Map = grid.Map;
            Spots.Clear();
            Lanes.Clear();
            if (grid.Count < 50) { Status = "grid too small"; yield break; }

            // A stable hash, so a map bakes the same spots on every run (string.GetHashCode is not guaranteed stable).
            var rng = new System.Random((int)Core.Rng.Hash(grid.Map));
            var traffic = new float[grid.Count];
            var path = new List<int>();
            var clock = System.Diagnostics.Stopwatch.StartNew();

            // 1. Traffic: where do routes between random places go?
            for (int r = 0; r < RouteSamples; r++)
            {
                int a = rng.Next(grid.Count), b = rng.Next(grid.Count);
                if ((grid.Pos[a] - grid.Pos[b]).sqrMagnitude < 400f) continue;
                if (query.FindPath(a, b, path))
                    for (int i = 0; i < path.Count; i++) traffic[path[i]] += 1f;
                Status = "routes " + r + "/" + RouteSamples;
                if (clock.Elapsed.TotalMilliseconds > budgetMs)
                {
                    yield return null;
                    if (Cancelled) { Status = "cancelled"; yield break; }
                    clock.Reset(); clock.Start();
                }
            }

            PickLanes(grid, traffic);
            if (Lanes.Count < 4) { Status = "no lanes"; yield break; }

            // 2. Candidate spots: protected nodes that see lanes.
            float medianY = MedianHeight(grid, rng);
            var candidates = new List<Spot>();
            int step = Math.Max(1, grid.Count / 1400);
            int start = rng.Next(step);
            float maxTraffic = Max(traffic);

            for (int n = start; n < grid.Count; n += step)
            {
                int walls = grid.Enclosure(n);
                // Not in a doorway or a narrow passage (seen from both ends, nowhere to step aside), and only where one can walk to.
                if (walls < 2 || grid.Funnel(n) || !grid.Goable(n)) continue;
                // Not in the middle of where everybody walks either.
                if (traffic[n] > maxTraffic * 0.3f) continue;
                var spot = Evaluate(grid, n, walls, traffic[n] / Math.Max(1f, maxTraffic), medianY, mask);
                if (spot != null) candidates.Add(spot);
                Status = "spots " + n * 100 / grid.Count + "%";
                if (clock.Elapsed.TotalMilliseconds > budgetMs)
                {
                    yield return null;
                    if (Cancelled) { Status = "cancelled"; yield break; }
                    clock.Reset(); clock.Start();
                }
            }

            // 3. Keep the best, spread out, with every kind represented.
            candidates.Sort((x, y) => y.Score.CompareTo(x.Score));
            foreach (SpotKind kind in Enum.GetValues(typeof(SpotKind))) TakeBest(candidates, kind, 10);
            for (int i = 0; i < candidates.Count && Spots.Count < MaxSpots; i++) TryAdd(candidates[i]);
            Bind(grid);
            Status = Spots.Count + " spots, " + Lanes.Count + " lanes";
        }

        private void PickLanes(NavGrid grid, float[] traffic)
        {
            var order = new List<int>(grid.Count);
            for (int i = 0; i < grid.Count; i++) if (traffic[i] > 0f) order.Add(i);
            order.Sort((a, b) => traffic[b].CompareTo(traffic[a]));
            for (int i = 0; i < order.Count && Lanes.Count < MaxLanes; i++)
            {
                Vector3 p = grid.Pos[order[i]];
                bool near = false;
                for (int j = 0; j < Lanes.Count; j++) if ((Lanes[j] - p).sqrMagnitude < 49f) { near = true; break; }
                if (!near) Lanes.Add(p);
            }
        }

        private Spot Evaluate(NavGrid grid, int n, int walls, float ownTraffic, float medianY, int mask)
        {
            Vector3 pos = grid.Pos[n];
            Vector3 eye = pos + Vector3.up * 1.55f;

            float sx = 0f, sz = 0f, seen = 0f, nearSeen = 0f, farthest = 0f;
            for (int i = 0; i < Lanes.Count; i++)
            {
                Vector3 lane = Lanes[i] + Vector3.up * 1.3f;
                Vector3 d = lane - eye;
                float dist = d.magnitude;
                if (dist < 6f || dist > 75f) continue;
                if (Physics.Linecast(eye, lane, mask)) continue;
                float w = dist < 30f ? 1f : 0.6f;
                seen += w;
                if (dist < 25f) nearSeen += 1f;
                if (dist > farthest) farthest = dist;
                sx += d.x / dist * w;
                sz += d.z / dist * w;
            }
            if (seen < 1.5f) return null;

            // Exposure: how many directions are open. A good spot sees a lot through few openings.
            int open = 0;
            for (int k = 0; k < 8; k++)
            {
                float a = k * 45f * Mathf.Deg2Rad;
                if (!Physics.Raycast(eye, new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)), 12f, mask)) open++;
            }

            float height = pos.y - medianY;
            var s = new Spot
            {
                Pos = pos,
                WatchYaw = Mathf.Atan2(sx, sz) * Mathf.Rad2Deg,
                SightLength = farthest
            };

            if ((height > 2.5f && farthest > 35f) || (farthest > 55f && open <= 3)) s.Kind = SpotKind.Sniper;
            else if (walls >= 5 && nearSeen >= 1f) s.Kind = SpotKind.Corner;
            else if (ownTraffic < 0.08f) s.Kind = SpotKind.Flank;
            else s.Kind = SpotKind.Overwatch;

            s.Score = seen * 2f + walls * 1.5f - open * 1.2f + Mathf.Clamp(height, 0f, 6f) - ownTraffic * 16f;
            if (s.Kind == SpotKind.Sniper) s.Score += farthest * 0.08f;
            return s;
        }

        private void TakeBest(List<Spot> sorted, SpotKind kind, int count)
        {
            int taken = 0;
            for (int i = 0; i < sorted.Count && taken < count; i++)
                if (sorted[i].Kind == kind && TryAdd(sorted[i])) taken++;
        }

        private bool TryAdd(Spot s)
        {
            if (Spots.Contains(s)) return false;
            for (int i = 0; i < Spots.Count; i++)
                if ((Spots[i].Pos - s.Pos).sqrMagnitude < 25f) return false;
            Spots.Add(s);
            return true;
        }

        private static float MedianHeight(NavGrid grid, System.Random rng)
        {
            var ys = new List<float>(256);
            for (int i = 0; i < 256; i++) ys.Add(grid.Pos[rng.Next(grid.Count)].y);
            ys.Sort();
            return ys[ys.Count / 2];
        }

        private static float Max(float[] v)
        {
            float m = 0f;
            for (int i = 0; i < v.Length; i++) if (v[i] > m) m = v[i];
            return m;
        }

        // ------------------------------------------------------------------ queries

        /// <summary>
        /// A spot this person would pick, consistently per map: the same seed gets the same favourites.
        /// skip excludes burned spots and the one currently held.
        /// </summary>
        internal Spot Pick(SpotKind[] kinds, ulong seed, Vector3 near, float maxDist, Spot avoid = null, int region = -1)
        {
            var pool = new List<Spot>();
            for (int k = 0; k < kinds.Length; k++)
            {
                for (int i = 0; i < Spots.Count; i++)
                {
                    var s = Spots[i];
                    if (s.Kind != kinds[k] || Time.time < s.BurnedUntil || s == avoid) continue;
                    if (region >= 0 && !(_grid != null ? _grid.CanGo(region, s.Region) : s.Region == region)) continue;
                    if (maxDist > 0f && (s.Pos - near).sqrMagnitude > maxDist * maxDist) continue;
                    pool.Add(s);
                }
                if (pool.Count >= 3) break;
            }
            if (pool.Count == 0) return null;
            pool.Sort((a, b) => b.Score.CompareTo(a.Score));
            int top = Math.Min(pool.Count, 5);
            int idx = (int)((seed ^ Core.Rng.Hash(Map)) % (ulong)top);
            return pool[idx];
        }

        /// <summary>
        /// A vantage point over a fight: a spot of one of <paramref name="kinds"/> that watches toward
        /// <paramref name="battle"/> (where the enemy was last seen) from a range the weapon likes,
        /// with walls around it. A player who wants to take part goes to such a place, not to the
        /// nearest corner facing nowhere.
        /// </summary>
        internal Spot PickToward(SpotKind[] kinds, ulong seed, Vector3 near, float maxDist, Vector3 battle, float idealMin, float idealMax, Spot avoid = null, int region = -1)
        {
            var pool = new List<KeyValuePair<float, Spot>>();
            for (int i = 0; i < Spots.Count; i++)
            {
                var s = Spots[i];
                if (Array.IndexOf(kinds, s.Kind) < 0 || Time.time < s.BurnedUntil || s == avoid) continue;
                if (region >= 0 && !(_grid != null ? _grid.CanGo(region, s.Region) : s.Region == region)) continue;
                if (maxDist > 0f && (s.Pos - near).sqrMagnitude > maxDist * maxDist) continue;
                Vector3 to = battle - s.Pos;
                to.y = 0f;
                float d = to.magnitude;
                if (d < idealMin * 0.6f) continue; // in the middle of it: not a vantage point
                float yaw = s.WatchYaw * Mathf.Deg2Rad;
                float facing = d > 0.1f ? (Mathf.Sin(yaw) * to.x + Mathf.Cos(yaw) * to.z) / d : 0f;
                if (facing < 0.3f) continue;
                float band = d < idealMin ? -(idealMin - d) * 0.2f : d > idealMax ? -(d - idealMax) * 0.12f : 4f;
                pool.Add(new KeyValuePair<float, Spot>(s.Score + facing * 6f + band, s));
            }
            if (pool.Count == 0) return null;
            pool.Sort((a, b) => b.Key.CompareTo(a.Key));
            int top = Math.Min(pool.Count, 4);
            int idx = (int)((seed ^ Core.Rng.Hash(Map)) % (ulong)top);
            return pool[idx].Value;
        }

        /// <summary>
        /// Ties the spots and lanes to the map as it is now: each learns its region, and one that is
        /// not on reachable ground (or stands in a doorway) is dropped, as spots kept from an earlier
        /// bake can be. Returns how many spots went.
        /// </summary>
        internal int Bind(NavGrid grid)
        {
            _grid = grid;
            int before = Spots.Count;
            for (int i = Spots.Count - 1; i >= 0; i--)
            {
                int node = grid.Nearest(Spots[i].Pos, 1.5f, true);
                if (node < 0 || grid.Funnel(node)) Spots.RemoveAt(i);
                else Spots[i].Region = grid.RegionOf(node);
            }
            LaneRegion.Clear();
            for (int i = Lanes.Count - 1; i >= 0; i--)
                if (grid.Nearest(Lanes[i], 2f, true) < 0) Lanes.RemoveAt(i);
            for (int i = 0; i < Lanes.Count; i++) LaneRegion.Add(grid.RegionOf(grid.Nearest(Lanes[i], 2f, true)));
            return before - Spots.Count;
        }

        /// <summary>The busy lane closest to the given view direction (for crosshair placement while moving).</summary>
        internal bool LaneAhead(Vector3 eye, Vector3 forward, float maxDist, int mask, int salt, out Vector3 lane)
        {
            lane = Vector3.zero;
            float best = 0f;
            int n = Lanes.Count;
            for (int k = 0; k < n; k++)
            {
                Vector3 p = Lanes[(k + salt) % n] + Vector3.up * 1.5f;
                Vector3 d = p - eye;
                float dist = d.magnitude;
                if (dist < 5f || dist > maxDist) continue;
                float facing = Vector3.Dot(forward, d / dist);
                if (facing < 0.5f) continue;
                float score = facing * (1f - dist / (maxDist * 1.5f));
                if (score <= best) continue;
                if (Physics.Linecast(eye, p, mask)) continue;
                best = score;
                lane = p;
            }
            return best > 0f;
        }

        // ------------------------------------------------------------------ cache

        internal void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var sb = new StringBuilder();
                var ci = CultureInfo.InvariantCulture;
                sb.AppendLine("CWSPOTS " + Version + " " + Map);
                foreach (var s in Spots)
                    sb.AppendLine(string.Format(ci, "S {0:F2} {1:F2} {2:F2} {3:F1} {4} {5:F2} {6:F1}", s.Pos.x, s.Pos.y, s.Pos.z, s.WatchYaw, (int)s.Kind, s.Score, s.SightLength));
                foreach (var l in Lanes)
                    sb.AppendLine(string.Format(ci, "L {0:F2} {1:F2} {2:F2}", l.x, l.y, l.z));
                File.WriteAllText(PathFor(Map), sb.ToString());
            }
            catch (IOException e) { Plugin.Log.LogWarning("spots save failed: " + e.Message); }
            catch (UnauthorizedAccessException e) { Plugin.Log.LogWarning("spots save failed: " + e.Message); }
        }

        internal static SpotMap Load(string map)
        {
            string file = PathFor(map);
            if (!File.Exists(file)) return null;
            try
            {
                var m = new SpotMap { Map = map };
                var ci = CultureInfo.InvariantCulture;
                string[] lines = File.ReadAllLines(file);
                if (lines.Length == 0 || !lines[0].StartsWith("CWSPOTS " + Version + " ", StringComparison.Ordinal)) return null;
                for (int i = 1; i < lines.Length; i++)
                {
                    var f = lines[i].Split(' ');
                    if (f[0] == "S" && f.Length >= 8)
                        m.Spots.Add(new Spot
                        {
                            Pos = new Vector3(float.Parse(f[1], ci), float.Parse(f[2], ci), float.Parse(f[3], ci)),
                            WatchYaw = float.Parse(f[4], ci),
                            Kind = (SpotKind)int.Parse(f[5], ci),
                            Score = float.Parse(f[6], ci),
                            SightLength = float.Parse(f[7], ci)
                        });
                    else if (f[0] == "L" && f.Length >= 4)
                        m.Lanes.Add(new Vector3(float.Parse(f[1], ci), float.Parse(f[2], ci), float.Parse(f[3], ci)));
                }
                m.Status = m.Spots.Count + " spots, " + m.Lanes.Count + " lanes (cached)";
                return m.Lanes.Count > 0 ? m : null;
            }
            catch (FormatException) { return null; }
            catch (IOException) { return null; }
        }

        internal static void Delete(string map)
        {
            // Best effort: a cache that cannot be deleted is overwritten by the next bake anyway.
            try { File.Delete(PathFor(map)); }
            catch (IOException) { /* see above */ }
            catch (UnauthorizedAccessException) { /* see above */ }
        }
    }
}
