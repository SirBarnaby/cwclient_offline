using System.Collections.Generic;
using UnityEngine;

namespace CW.Bots.Nav
{
    internal static class LinkFlag
    {
        internal const byte Walk = 0;
        internal const byte Jump = 1;
        internal const byte Drop = 2;
    }

    internal static class CoverKind
    {
        internal const int None = 0;
        internal const int Crouch = 1;
        internal const int Full = 2;
    }

    internal sealed class NavGrid
    {
        internal string Map = string.Empty;
        internal float Cell = 0.75f;
        internal Vector3 Min, Max;

        private float _lowest = float.NaN;

        /// <summary>The height of the lowest walkable place on the map.</summary>
        internal float LowestY
        {
            get
            {
                if (float.IsNaN(_lowest))
                {
                    float m = float.MaxValue;
                    for (int i = 0; i < Count; i++) if (Pos[i].y < m) m = Pos[i].y;
                    _lowest = Count == 0 ? 0f : m;
                }
                return _lowest;
            }
        }

        internal Vector3[] Pos;
        internal byte[] CoverLow;
        internal byte[] CoverHigh;
        internal int[] LinkStart;
        internal int[] LinkTo;
        internal byte[] LinkFlags;

        private Dictionary<int, List<int>> _buckets;
        private const float BucketSize = 4f;

        internal int Count { get { return Pos == null ? 0 : Pos.Length; } }
        internal int LinkCount { get { return LinkTo == null ? 0 : LinkTo.Length; } }

        internal static readonly int[] DX = { 0, 1, 1, 1, 0, -1, -1, -1 };
        internal static readonly int[] DZ = { 1, 1, 0, -1, -1, -1, 0, 1 };

        internal static int Octant(float x, float z)
        {
            float deg = Mathf.Atan2(x, z) * Mathf.Rad2Deg;
            return Mathf.RoundToInt(deg / 45f) & 7;
        }

        internal int CoverAgainst(int node, Vector3 threat)
        {
            if (node < 0 || node >= Count) return CoverKind.None;
            Vector3 d = threat - Pos[node];
            if (d.x * d.x + d.z * d.z < 0.04f) return CoverKind.None;

            int o = Octant(d.x, d.z);
            int bit = 1 << o;
            if ((CoverHigh[node] & bit) != 0) return CoverKind.Full;
            if ((CoverLow[node] & bit) != 0) return CoverKind.Crouch;
            return CoverKind.None;
        }

        /// <summary>For each place its region (see <see cref="Core.NavPrune"/>), -1 for a place in none; null before <see cref="Tidy"/>.</summary>
        internal int[] Region;
        internal int Regions { get; private set; }

        /// <summary>The region with the most places (the body of the map), -1 when there are none: regions are numbered from the biggest.</summary>
        internal int MainRegion { get { return Regions > 0 ? 0 : -1; } }

        /// <summary>The region a place is in: -1 for none (a ledge, a roof), also for a place that does not exist.</summary>
        internal int RegionOf(int node)
        {
            if (node < 0 || node >= Count) return -1;
            return Region == null ? 0 : Region[node];
        }

        /// <summary>
        /// A place a bot standing in region <paramref name="from"/> may choose to go to: part of a
        /// region, so there is a way there and a way back, and the same region as the bot (someone on
        /// a ledge, in no region, may head for any).
        /// </summary>
        internal bool Goable(int node, int from = -1)
        {
            return CanGo(from, RegionOf(node));
        }

        /// <summary>Can a body in region <paramref name="from"/> (-1: in none) get to region <paramref name="to"/>?</summary>
        internal bool CanGo(int from, int to)
        {
            if (to < 0) return false;
            if (from < 0 || from == to) return true;
            return _leads != null && from < Regions && to < Regions && _leads[from * Regions + to];
        }

        private bool[] _leads;

        /// <summary>A region with no way on the walk map to the body of the map (a spawn room the bake found no door out of).</summary>
        internal bool DeadEnd(int region)
        {
            int main = MainRegion;
            return region >= 0 && main >= 0 && !CanGo(region, main);
        }

        /// <summary>Walls close on both sides, open ahead and behind: a doorway, a gap, a narrow corridor.</summary>
        internal bool Funnel(int node)
        {
            return node >= 0 && node < Count && Core.NavPrune.Funnel(CoverHigh[node]);
        }

        /// <summary>Level walking links given their way back by the last <see cref="Tidy"/> (for the nav log line).</summary>
        internal int Mended { get; private set; }

        /// <summary>Places under water at the last <see cref="Tidy"/> (they lose their links, so the tidy takes them off).</summary>
        internal int Drowned { get; private set; }

        /// <summary>Unlinks every place under water: nothing leads there and nothing leads out.</summary>
        private int CutOffUnderWater(System.Func<Vector3, bool> underWater)
        {
            if (Count == 0 || LinkTo == null) return 0;
            var wet = new bool[Count];
            int drowned = 0;
            for (int i = 0; i < wet.Length; i++)
                if (underWater(Pos[i])) { wet[i] = true; drowned++; }
            if (drowned == 0) return 0;
            var start = new int[Count + 1];
            var to = new List<int>(LinkTo.Length);
            var flags = new List<byte>(LinkTo.Length);
            for (int i = 0; i < Count; i++)
            {
                start[i] = to.Count;
                if (wet[i]) continue;
                for (int k = LinkStart[i]; k < LinkStart[i + 1]; k++)
                {
                    if (wet[LinkTo[k]]) continue;
                    to.Add(LinkTo[k]);
                    flags.Add(LinkFlags[k]);
                }
            }
            start[Count] = to.Count;
            LinkStart = start;
            LinkTo = to.ToArray();
            LinkFlags = flags.ToArray();
            return drowned;
        }

        /// <summary>Gives every level walking link its way back (see <see cref="Core.NavPrune.MendOneWay"/>).</summary>
        private int MendOneWay()
        {
            if (Count == 0 || LinkTo == null) return 0;
            var y = new float[Count];
            for (int i = 0; i < y.Length; i++) y[i] = Pos[i].y;
            return Core.NavPrune.MendOneWay(Count, y, ref LinkStart, ref LinkTo, ref LinkFlags);
        }

        /// <summary>
        /// Takes away the places nobody can walk out of or to, and numbers the regions. Done for a
        /// fresh bake and for a grid read from the cache alike (it is quick). Returns how many places went.
        /// </summary>
        internal int Tidy(IList<Vector3> spawns = null, System.Func<Vector3, bool> underWater = null)
        {
            _lowest = float.NaN;
            Mended = MendOneWay();
            Drowned = underWater == null ? 0 : CutOffUnderWater(underWater);
            bool[] keep;
            int[] region;
            int[] from = null;
            if (spawns != null && spawns.Count > 0)
            {
                // The bake put a place on the ground right under every spawn point.
                from = new int[spawns.Count];
                for (int i = 0; i < from.Length; i++) from[i] = Nearest(spawns[i], 3f);
            }
            Regions = Core.NavPrune.Sort(Count, LinkStart, LinkTo, out keep, out region, Core.NavPrune.MinRegion, from);
            if (Regions == 0 || keep == null)
            {
                Region = region;
                _leads = Regions > 1 ? Core.NavPrune.Leads(Count, LinkStart, LinkTo, Region, Regions) : null;
                Fields();
                return 0;
            }
            int n = Count, kept = 0;
            var remap = new int[n];
            for (int i = 0; i < n; i++) remap[i] = keep[i] ? kept++ : -1;

            var pos = new Vector3[kept];
            var low = new byte[kept];
            var high = new byte[kept];
            var regionOf = new int[kept];
            var start = new int[kept + 1];
            var to = new List<int>(LinkTo.Length);
            var flags = new List<byte>(LinkTo.Length);
            for (int i = 0; i < n; i++)
            {
                int j = remap[i];
                if (j < 0) continue;
                pos[j] = Pos[i];
                low[j] = CoverLow[i];
                high[j] = CoverHigh[i];
                regionOf[j] = region[i];
                start[j] = to.Count;
                for (int k = LinkStart[i]; k < LinkStart[i + 1]; k++)
                {
                    int t = remap[LinkTo[k]];
                    if (t < 0) continue;
                    to.Add(t);
                    flags.Add(LinkFlags[k]);
                }
            }
            start[kept] = to.Count;
            Pos = pos;
            CoverLow = low;
            CoverHigh = high;
            Region = regionOf;
            LinkStart = start;
            LinkTo = to.ToArray();
            LinkFlags = flags.ToArray();
            _leads = Regions > 1 ? Core.NavPrune.Leads(Count, LinkStart, LinkTo, Region, Regions) : null;
            BuildIndex();
            Fields();
            return n - kept;
        }

        /// <summary>Metres from each place to the nearest one with something to hide behind (0 where there is); null before <see cref="Fields"/>.</summary>
        internal float[] Shelter;

        /// <summary>0..1 for each place: how near the outside of its region it lies (1 on the outer edge, 0 in the middle).</summary>
        internal float[] Rim;

        /// <summary>Open ground: nothing to hide behind within <paramref name="metres"/>.</summary>
        internal bool Open(int node, float metres = 3f)
        {
            return Shelter != null && node >= 0 && node < Count && Shelter[node] > metres;
        }

        internal float RimOf(int node)
        {
            return Rim == null || node < 0 || node >= Count ? 0.5f : Rim[node];
        }

        /// <summary>Works out <see cref="Shelter"/> and <see cref="Rim"/> (see <see cref="Core.NavFields"/>). Quick: once per map load.</summary>
        internal void Fields()
        {
            int n = Count;
            var x = new float[n];
            var z = new float[n];
            for (int i = 0; i < n; i++) { x[i] = Pos[i].x; z[i] = Pos[i].z; }
            Shelter = Core.NavFields.Shelter(n, CoverHigh, CoverLow, LinkStart, LinkTo, Cell);
            Rim = Core.NavFields.Rim(n, x, z, Region, Regions);
        }

        internal int Enclosure(int node)
        {
            if (node < 0 || node >= Count) return 0;
            int m = CoverHigh[node];
            int n = 0;
            while (m != 0) { n += m & 1; m >>= 1; }
            return n;
        }

        internal void BuildIndex()
        {
            _buckets = new Dictionary<int, List<int>>(Count / 4 + 16);
            for (int i = 0; i < Count; i++)
            {
                int key = BucketKey(Pos[i]);
                List<int> list;
                if (!_buckets.TryGetValue(key, out list))
                {
                    list = new List<int>(8);
                    _buckets[key] = list;
                }
                list.Add(i);
            }
        }

        private static int Key(int bx, int bz) { return (bx * 73856093) ^ (bz * 19349663); }

        private static int BucketKey(Vector3 p)
        {
            return Key(Mathf.FloorToInt(p.x / BucketSize), Mathf.FloorToInt(p.z / BucketSize));
        }

        internal void Around(Vector3 p, float radius, List<int> outv)
        {
            outv.Clear();
            if (_buckets == null) return;

            int rings = Mathf.Max(1, Mathf.CeilToInt(radius / BucketSize));
            int cx = Mathf.FloorToInt(p.x / BucketSize);
            int cz = Mathf.FloorToInt(p.z / BucketSize);
            float sq = radius * radius;

            for (int dx = -rings; dx <= rings; dx++)
            {
                for (int dz = -rings; dz <= rings; dz++)
                {
                    List<int> list;
                    if (!_buckets.TryGetValue(Key(cx + dx, cz + dz), out list)) continue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        int n = list[i];
                        if ((Pos[n] - p).sqrMagnitude <= sq) outv.Add(n);
                    }
                }
            }
        }

        /// <summary>
        /// The nearest place within reach. With <paramref name="goable"/> only places one may choose
        /// to go to from region <paramref name="from"/> (see <see cref="Goable"/>).
        /// </summary>
        internal int Nearest(Vector3 p, float maxDist = 12f, bool goable = false, int from = -1)
        {
            return Find(p, maxDist, goable ? Pick.Goable : Pick.Any, from);
        }

        /// <summary>The nearest place within reach that leads to the body of the map (not in a <see cref="DeadEnd"/>).</summary>
        internal int NearestOpen(Vector3 p, float maxDist)
        {
            return Find(p, maxDist, Pick.Open, -1);
        }

        private enum Pick { Any, Goable, Open }

        private int Find(Vector3 p, float maxDist, Pick pick, int from)
        {
            if (_buckets == null || Count == 0) return -1;
            int best = -1;
            float bestD = maxDist * maxDist;
            int rings = Mathf.Max(1, Mathf.CeilToInt(maxDist / BucketSize));
            int cx = Mathf.FloorToInt(p.x / BucketSize);
            int cz = Mathf.FloorToInt(p.z / BucketSize);

            for (int r = 0; r <= rings; r++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    for (int dz = -r; dz <= r; dz++)
                    {
                        if (r > 0 && Mathf.Abs(dx) != r && Mathf.Abs(dz) != r) continue;
                        List<int> list;
                        if (!_buckets.TryGetValue(Key(cx + dx, cz + dz), out list)) continue;
                        for (int i = 0; i < list.Count; i++)
                        {
                            int n = list[i];
                            if ((pick == Pick.Goable && !Goable(n, from)) || (pick == Pick.Open && DeadEnd(RegionOf(n)))) continue;
                            Vector3 d = Pos[n] - p;
                            d.y *= 2f;
                            float sq = d.sqrMagnitude;
                            if (sq < bestD) { bestD = sq; best = n; }
                        }
                    }
                }
                if (best >= 0 && r >= 1) break;
            }
            return best;
        }

        internal int RandomNode(System.Random rng)
        {
            return Count == 0 ? -1 : rng.Next(Count);
        }
    }
}
