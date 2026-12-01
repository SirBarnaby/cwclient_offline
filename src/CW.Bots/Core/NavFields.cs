using System;

namespace CW.Bots.Core
{
    /// <summary>
    /// Two facts about every place on the walk map, worked out once per map load (Unity-free, so
    /// the tests run them on the maps the game really baked):
    /// <list type="bullet">
    /// <item>Shelter: metres to the nearest place with something to hide behind (0 where there is).
    /// Open ground is what a bot should not stand around on.</item>
    /// <item>Rim: 0..1, how near the outside of its region a place lies (1 on the outer edge, 0 in
    /// the middle), for lives that go round the edge of the map.</item>
    /// </list>
    /// </summary>
    internal static class NavFields
    {
        /// <summary>Walks further than this many places from cover count as "far from any".</summary>
        internal const int MaxHops = 24;
        /// <summary>Directions around a region's middle that its rim is measured in.</summary>
        internal const int Bins = 48;

        /// <summary>A walk outward from every place with a cover bit, <paramref name="cell"/> metres a step.</summary>
        internal static float[] Shelter(int n, byte[] high, byte[] low, int[] start, int[] to, float cell)
        {
            var shelter = new float[n];
            if (n == 0) return shelter;
            var hops = new int[n];
            var queue = new int[n];
            int head = 0, tail = 0;
            for (int i = 0; i < n; i++)
            {
                if ((high[i] | low[i]) != 0) { hops[i] = 0; queue[tail++] = i; }
                else hops[i] = int.MaxValue;
            }
            while (head < tail)
            {
                int cur = queue[head++];
                int next = hops[cur] + 1;
                if (next > MaxHops) continue;
                for (int l = start[cur]; l < start[cur + 1]; l++)
                {
                    int t = to[l];
                    if (hops[t] <= next) continue;
                    hops[t] = next;
                    queue[tail++] = t;
                }
            }
            for (int i = 0; i < n; i++) shelter[i] = hops[i] == int.MaxValue ? (MaxHops + 1) * cell : hops[i] * cell;
            return shelter;
        }

        /// <summary>
        /// Each place's distance from its region's middle against the furthest place of the region
        /// in that direction (the furthest of three neighbouring directions, so a ragged edge does not
        /// flicker). Places in no region (region -1) get 0.5.
        /// </summary>
        internal static float[] Rim(int n, float[] x, float[] z, int[] region, int regions)
        {
            var rim = new float[n];
            if (n == 0) return rim;
            regions = Math.Max(1, regions);
            var cx = new double[regions];
            var cz = new double[regions];
            var count = new int[regions];
            for (int i = 0; i < n; i++)
            {
                int r = region == null ? 0 : region[i];
                if (r < 0 || r >= regions) continue;
                cx[r] += x[i];
                cz[r] += z[i];
                count[r]++;
            }
            for (int r = 0; r < regions; r++)
            {
                if (count[r] == 0) continue;
                cx[r] /= count[r];
                cz[r] /= count[r];
            }
            var far = new float[regions * Bins];
            for (int i = 0; i < n; i++)
            {
                int r = region == null ? 0 : region[i];
                if (r < 0 || r >= regions || count[r] == 0) continue;
                float dx = x[i] - (float)cx[r], dz = z[i] - (float)cz[r];
                int k = r * Bins + Bin(dx, dz);
                float d = (float)Math.Sqrt(dx * dx + dz * dz);
                if (d > far[k]) far[k] = d;
            }
            for (int i = 0; i < n; i++)
            {
                int r = region == null ? 0 : region[i];
                if (r < 0 || r >= regions || count[r] == 0) { rim[i] = 0.5f; continue; }
                float dx = x[i] - (float)cx[r], dz = z[i] - (float)cz[r];
                int bin = Bin(dx, dz);
                float most = Math.Max(far[r * Bins + bin], Math.Max(far[r * Bins + (bin + 1) % Bins], far[r * Bins + (bin + Bins - 1) % Bins]));
                rim[i] = most < 1f ? 0f : Math.Min(1f, (float)Math.Sqrt(dx * dx + dz * dz) / most);
            }
            return rim;
        }

        private static int Bin(float dx, float dz)
        {
            double a = Math.Atan2(dz, dx) / (2.0 * Math.PI) + 0.5;
            return Math.Max(0, Math.Min(Bins - 1, (int)(a * Bins)));
        }
    }
}
