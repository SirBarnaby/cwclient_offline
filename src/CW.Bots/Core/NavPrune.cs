using System;

namespace CW.Bots.Core
{
    /// <summary>
    /// Tidies a baked navigation graph. The bake floods outwards from the spawn points and adds every
    /// place a body fits, also behind a wall it cannot get through, so the graph holds places nobody
    /// can walk to (the inside of a sealed container, the ground beyond the fence) and places one can
    /// drop into and never leave (a pit). A bot that ends up on one of those finds no route to
    /// anywhere and stands there for the rest of the match; a camping spot on one is never reached.
    ///
    /// A "region" is a part of the map in which every place can be reached from every other, big
    /// enough to be somewhere people play (<see cref="MinRegion"/> places). Most maps have one; some
    /// have a second the bake found no link to. Where the spawn points are known, only what a body
    /// can get to from one of them counts: on several maps the biggest stretch of floor the bake
    /// found is the ground outside the fence. Places that cannot get to any region are thrown away
    /// with the ways into them. Places that can get to one but are in none (a spawn ledge one drops
    /// off, a low roof) stay, so a body there still finds its way down, but they are never chosen as
    /// somewhere to go, and nobody is sent to a region other than the one they are in.
    /// </summary>
    public static class NavPrune
    {
        /// <summary>The fewest places that make a region: about a hundred square metres of floor.</summary>
        public const int MinRegion = 200;

        /// <summary>The fewest places that make a region of a group people spawn in.</summary>
        public const int MinSpawnRegion = 24;

        /// <summary>
        /// <paramref name="keep"/>: the places to keep (null: keep all). <paramref name="region"/>:
        /// for each place the number of its region (0 is the biggest), or -1 when it is in none.
        /// Returns how many regions there are; 0 means the graph has none and nothing should change.
        /// <paramref name="spawns"/>: the places people come into the map at (null when not known).
        /// </summary>
        public static int Sort(int count, int[] linkStart, int[] linkTo, out bool[] keep, out int[] region, int minRegion = MinRegion, int[] spawns = null)
        {
            keep = null;
            region = new int[count];
            if (count == 0) return 0;

            // The same links, backwards.
            var backStart = new int[count + 1];
            for (int i = 0; i < linkTo.Length; i++) backStart[linkTo[i] + 1]++;
            for (int i = 0; i < count; i++) backStart[i + 1] += backStart[i];
            var backTo = new int[linkTo.Length];
            var filled = new int[count];
            for (int n = 0; n < count; n++)
                for (int k = linkStart[n]; k < linkStart[n + 1]; k++)
                {
                    int t = linkTo[k];
                    backTo[backStart[t] + filled[t]++] = n;
                }

            // Groups of places that all reach each other (Kosaraju, without recursion: a map has tens of thousands of places).
            var order = new int[count];
            int ordered = 0;
            var state = new int[count];          // next link to look at, or -1 when finished
            var stack = new int[count];
            for (int root = 0; root < count; root++)
            {
                if (state[root] != 0) continue;
                int top = 0;
                stack[top++] = root;
                state[root] = linkStart[root] + 1;
                while (top > 0)
                {
                    int n = stack[top - 1];
                    int k = state[n] - 1;
                    if (k < linkStart[n + 1])
                    {
                        state[n] = k + 2;
                        int t = linkTo[k];
                        if (state[t] == 0) { state[t] = linkStart[t] + 1; stack[top++] = t; }
                    }
                    else
                    {
                        state[n] = -1;
                        order[ordered++] = n;
                        top--;
                    }
                }
            }

            var group = new int[count];
            for (int n = 0; n < count; n++) group[n] = -1;
            var sizes = new System.Collections.Generic.List<int>();
            for (int i = count - 1; i >= 0; i--)
            {
                int root = order[i];
                if (group[root] >= 0) continue;
                int id = sizes.Count, size = 0, top = 0;
                stack[top++] = root;
                group[root] = id;
                while (top > 0)
                {
                    int n = stack[--top];
                    size++;
                    for (int k = backStart[n]; k < backStart[n + 1]; k++)
                    {
                        int t = backTo[k];
                        if (group[t] >= 0) continue;
                        group[t] = id;
                        stack[top++] = t;
                    }
                }
                sizes.Add(size);
            }

            // What a body can get to from a spawn point, and the groups that hold one.
            bool[] reached = null;
            bool[] spawnGroup = null;
            if (spawns != null)
            {
                var seen = new bool[count];
                var home = new bool[sizes.Count];
                int top = 0;
                for (int i = 0; i < spawns.Length; i++)
                {
                    int s = spawns[i];
                    if (s < 0 || s >= count) continue;
                    home[group[s]] = true;
                    if (seen[s]) continue;
                    seen[s] = true;
                    stack[top++] = s;
                }
                bool any = top > 0;
                while (top > 0)
                {
                    int n = stack[--top];
                    for (int k = linkStart[n]; k < linkStart[n + 1]; k++)
                    {
                        int t = linkTo[k];
                        if (seen[t]) continue;
                        seen[t] = true;
                        stack[top++] = t;
                    }
                }
                if (any) { reached = seen; spawnGroup = home; }
            }

            // The big groups are the regions, numbered from the biggest. A group people spawn in
            // counts when it is small too (a spawn room with one way out, or none the bake found).
            int need = Math.Min(minRegion, Math.Max(1, count / 4));
            int needHome = Math.Min(need, MinSpawnRegion);
            var big = new System.Collections.Generic.List<int>();
            var first = new int[sizes.Count];
            for (int n = count - 1; n >= 0; n--) first[group[n]] = n;
            for (int pass = 0; pass < 2 && big.Count == 0; pass++)
            {
                // If nothing a spawn point leads to is big enough, the spawn points were read wrong: go without them.
                if (pass == 1) { if (reached == null) break; reached = null; spawnGroup = null; }
                for (int g = 0; g < sizes.Count; g++)
                {
                    if (reached != null && !reached[first[g]]) continue;
                    if (sizes[g] >= need || (spawnGroup != null && spawnGroup[g] && sizes[g] >= needHome)) big.Add(g);
                }
            }
            big.Sort(delegate(int a, int b) { return sizes[b].CompareTo(sizes[a]); });
            if (big.Count == 0)
            {
                for (int n = 0; n < count; n++) region[n] = 0;
                return 0;
            }
            var number = new int[sizes.Count];
            for (int g = 0; g < number.Length; g++) number[g] = -1;
            for (int r = 0; r < big.Count; r++) number[big[r]] = r;

            // Everything that can get to a region stays.
            var stay = new bool[count];
            int queued = 0;
            for (int n = 0; n < count; n++)
            {
                region[n] = number[group[n]];
                if (region[n] >= 0) { stay[n] = true; stack[queued++] = n; }
            }
            while (queued > 0)
            {
                int n = stack[--queued];
                for (int k = backStart[n]; k < backStart[n + 1]; k++)
                {
                    int t = backTo[k];
                    if (stay[t] || (reached != null && !reached[t])) continue;
                    stay[t] = true;
                    stack[queued++] = t;
                }
            }
            for (int n = 0; n < count; n++) if (!stay[n]) { keep = stay; break; }
            return big.Count;
        }

        /// <summary>
        /// Is a place a funnel: walls close on both sides and open ahead and behind, as in a doorway,
        /// a gap between two crates or a narrow corridor? <paramref name="walls"/> has one bit per
        /// compass direction (eight of them, 45 degrees apart) that is set where a wall stands within
        /// arm's reach at chest height. Standing in a funnel means being seen from both ends with
        /// nowhere to step aside: where good players never stop.
        /// </summary>
        public static bool Funnel(int walls) { return FunnelAxis(walls) >= 0; }

        /// <summary>The compass direction (0 to 7) a funnel runs along, one of its two ways; -1 where there is none.</summary>
        public static int FunnelAxis(int walls)
        {
            for (int d = 0; d < 4; d++)
            {
                bool sides = (walls & (1 << d)) != 0 && (walls & (1 << (d + 4))) != 0;
                bool through = (walls & (1 << ((d + 2) & 7))) == 0 && (walls & (1 << ((d + 6) & 7))) == 0;
                if (sides && through) return (d + 2) & 7;
            }
            return -1;
        }
    }
}
