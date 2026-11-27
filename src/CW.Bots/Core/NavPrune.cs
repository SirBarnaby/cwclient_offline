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
    /// have a second the bake found no link to. Where the spawn points are known, a region must hold
    /// one, or be where at least half of them lead (an arena under spawn ledges): on several maps the
    /// biggest stretch of floor the bake found is the ground outside the fence, which one spawn point
    /// on a high deck "leads" to by a drop over it. Places that cannot get to any region, or that no
    /// spawn point leads to, are thrown away with the ways into them. Places that can get to one but are in none (a spawn ledge one drops
    /// off, a low roof) stay, so a body there still finds its way down, but they are never chosen as
    /// somewhere to go, and nobody is sent to a region other than the one they are in.
    /// </summary>
    public static class NavPrune
    {
        /// <summary>The fewest places that make a region: about a hundred square metres of floor.</summary>
        public const int MinRegion = 200;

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

            // From each spawn point: what a body can get to, the group it stands in, and the groups it leads to.
            bool[] reached = null;
            bool[] home = null;
            int[] votes = null;
            int voters = 0;
            if (spawns != null)
            {
                var stamp = new int[count];
                var groupStamp = new int[sizes.Count];
                home = new bool[sizes.Count];
                votes = new int[sizes.Count];
                for (int i = 0; i < spawns.Length; i++)
                {
                    int s = spawns[i];
                    if (s < 0 || s >= count) continue;
                    home[group[s]] = true;
                    int mark = ++voters, top = 0;
                    stamp[s] = mark;
                    stack[top++] = s;
                    while (top > 0)
                    {
                        int n = stack[--top];
                        int g = group[n];
                        if (groupStamp[g] != mark) { groupStamp[g] = mark; votes[g]++; }
                        for (int k = linkStart[n]; k < linkStart[n + 1]; k++)
                        {
                            int t = linkTo[k];
                            if (stamp[t] == mark) continue;
                            stamp[t] = mark;
                            stack[top++] = t;
                        }
                    }
                }
                if (voters > 0)
                {
                    reached = new bool[count];
                    for (int n = 0; n < count; n++) reached[n] = stamp[n] != 0;
                }
            }

            // The big groups are the regions, numbered from the biggest.
            int need = Math.Min(minRegion, Math.Max(1, count / 4));
            var big = new System.Collections.Generic.List<int>();
            for (int pass = 0; pass < 2 && big.Count == 0; pass++)
            {
                // If nowhere people spawn is big enough, the spawn points were read wrong: go without them.
                if (pass == 1) { if (reached == null) break; reached = null; }
                for (int g = 0; g < sizes.Count; g++)
                {
                    if (sizes[g] < need) continue;
                    if (reached != null && !home[g] && votes[g] * 2 < voters) continue;
                    big.Add(g);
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
        /// Which regions lead to which: entry [a * regions + b] says a body in region a can get to
        /// region b (a spawn deck one drops off into the yard leads to the yard, not the other way).
        /// </summary>
        public static bool[] Leads(int count, int[] linkStart, int[] linkTo, int[] region, int regions)
        {
            var leads = new bool[regions * regions];
            if (regions < 2) { if (regions == 1) leads[0] = true; return leads; }
            var stamp = new int[count];
            var stack = new int[count];
            for (int r = 0; r < regions; r++)
            {
                int mark = r + 1, top = 0;
                for (int n = 0; n < count; n++) if (region[n] == r) { stamp[n] = mark; stack[top++] = n; }
                while (top > 0)
                {
                    int n = stack[--top];
                    if (region[n] >= 0) leads[r * regions + region[n]] = true;
                    for (int k = linkStart[n]; k < linkStart[n + 1]; k++)
                    {
                        int t = linkTo[k];
                        if (stamp[t] == mark) continue;
                        stamp[t] = mark;
                        stack[top++] = t;
                    }
                }
            }
            return leads;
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
