using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using CW.Bots.Core;
using Xunit;
using Xunit.Abstractions;

namespace CW.Bots.Tests
{
    /// <summary>
    /// The tidy-up of the walk map, run on the maps the game really baked. The files are the
    /// game's own caches (BepInEx\config\cw_bots\nav and \spots), copied next to each other into a
    /// folder named by CW_NAV_DIR. Without that folder the tests pass without doing anything.
    /// </summary>
    public class RealMapTests
    {
        private readonly ITestOutputHelper _out;
        public RealMapTests(ITestOutputHelper output) { _out = output; }

        private sealed class Map
        {
            public string Name;
            public float[] X, Y, Z;
            public byte[] High, Low;
            public int[] Start, To;
            public byte[] Flags;
            public int Count { get { return X.Length; } }
        }

        private static string Folder { get { return Environment.GetEnvironmentVariable("CW_NAV_DIR"); } }

        private static List<Map> Maps()
        {
            var maps = new List<Map>();
            string dir = Folder;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(Path.Combine(dir, "nav"))) return maps;
            foreach (string file in Directory.GetFiles(Path.Combine(dir, "nav"), "*.nav"))
            {
                using (var r = new BinaryReader(File.OpenRead(file)))
                {
                    if (new string(r.ReadChars(5)) != "CWNAV") continue;
                    r.ReadInt32();
                    r.ReadString();
                    r.ReadSingle();
                    for (int i = 0; i < 6; i++) r.ReadSingle();
                    int n = r.ReadInt32();
                    var m = new Map { Name = Path.GetFileNameWithoutExtension(file), X = new float[n], Y = new float[n], Z = new float[n], High = new byte[n], Low = new byte[n] };
                    for (int i = 0; i < n; i++) { m.X[i] = r.ReadSingle(); m.Y[i] = r.ReadSingle(); m.Z[i] = r.ReadSingle(); m.Low[i] = r.ReadByte(); m.High[i] = r.ReadByte(); }
                    int links = r.ReadInt32();
                    m.Start = new int[n + 1];
                    for (int i = 0; i <= n; i++) m.Start[i] = r.ReadInt32();
                    m.To = new int[links];
                    m.Flags = new byte[links];
                    for (int i = 0; i < links; i++) { m.To[i] = r.ReadInt32(); m.Flags[i] = r.ReadByte(); }
                    maps.Add(m);
                }
            }
            maps.Sort(delegate(Map a, Map b) { return string.CompareOrdinal(a.Name, b.Name); });
            return maps;
        }

        private static int Nearest(Map m, float x, float y, float z)
        {
            int best = -1;
            float bestD = 144f;
            for (int i = 0; i < m.Count; i++)
            {
                float dx = m.X[i] - x, dy = (m.Y[i] - y) * 2f, dz = m.Z[i] - z;
                float d = dx * dx + dy * dy + dz * dz;
                if (d < bestD) { bestD = d; best = i; }
            }
            return best;
        }

        [Fact]
        public void One_way_level_links_get_their_way_back()
        {
            foreach (var m in Maps())
            {
                bool[] keep;
                int[] before, after;
                int regionsBefore = NavPrune.Sort(m.Count, m.Start, m.To, out keep, out before);
                bool[] leadsBefore = regionsBefore > 1 ? NavPrune.Leads(m.Count, m.Start, m.To, before, regionsBefore) : null;
                int[] start = m.Start, to = m.To;
                byte[] flags = m.Flags;
                int mended = NavPrune.MendOneWay(m.Count, m.Y, ref start, ref to, ref flags);
                Assert.Equal(m.To.Length + mended, to.Length);
                // Mending twice adds nothing: every level walk now has its way back.
                Assert.Equal(0, NavPrune.MendOneWay(m.Count, m.Y, ref start, ref to, ref flags));
                int regionsAfter = NavPrune.Sort(m.Count, start, to, out keep, out after);
                bool[] leadsAfter = regionsAfter > 1 ? NavPrune.Leads(m.Count, start, to, after, regionsAfter) : null;
                _out.WriteLine("{0,-15} {1,5} one-way level links mended; regions {2} -> {3}; places that cannot reach the main region {4} -> {5}",
                    m.Name, mended, regionsBefore, regionsAfter, Stranded(m.Count, before, leadsBefore, regionsBefore), Stranded(m.Count, after, leadsAfter, regionsAfter));
                if (m.Name == "lighthouse")
                {
                    // The stretch on the bear side (x 226-264, z 212-246) had ways in and none out.
                    int n = Nearest(m, 248f, 28f, 222f);
                    Assert.True(n >= 0);
                    Assert.True(after[n] == 0 || (leadsAfter != null && after[n] > 0 && leadsAfter[after[n] * regionsAfter]),
                        "lighthouse: the bear-side stretch still cannot reach the main region");
                }
            }
        }

        /// <summary>Places in a region with no way to region 0, the biggest.</summary>
        private static int Stranded(int count, int[] region, bool[] leads, int regions)
        {
            int n = 0;
            for (int i = 0; i < count; i++)
                if (region[i] > 0 && (leads == null || !leads[region[i] * regions])) n++;
            return n;
        }

        [Fact]
        public void On_day7_the_ground_outside_the_fence_goes()
        {
            Map m = Maps().Find(delegate(Map x) { return x.Name == "day7"; });
            if (m == null) return;
            // As the game does on load: level walks get their way back first.
            NavPrune.MendOneWay(m.Count, m.Y, ref m.Start, ref m.To, ref m.Flags);
            // The map's spawn points as the game logged them (x, y, z). One stands on a deck 7 m up,
            // from where the bake has a drop over the fence.
            float[] at =
            {
                15, -0.2f, 24, 28, -0.2f, 0, 46, -0.2f, 22, 29, -0.2f, -16, -6, -0.2f, -3, 5, -0.2f, 10, 14, -0.2f, 14, 38, -0.2f, -11, 35, -0.2f, 6,
                27, -0.2f, 19, 55, 6.9f, -4, 5, -0.1f, -18, -6, -0.2f, -3, 1, -0.1f, -11, 28, -0.2f, -11, -20, -0.2f, 27, 35, -0.2f, 21
            };
            var spawns = new int[at.Length / 3];
            for (int i = 0; i < spawns.Length; i++) spawns[i] = Nearest(m, at[i * 3], at[i * 3 + 1], at[i * 3 + 2]);

            bool[] keep;
            int[] region;
            int regions = NavPrune.Sort(m.Count, m.Start, m.To, out keep, out region, NavPrune.MinRegion, spawns);
            Assert.Equal(1, regions);
            int kept = 0, yard = 0, outside = 0;
            for (int i = 0; i < m.Count; i++)
            {
                if (!keep[i]) continue;
                kept++;
                if (region[i] == 0) yard++;
                // The yard lies inside x -22..58, z -18..38; the ground beyond (at -0.2) runs to the edge of the bake.
                if (m.Y[i] < 1f && (m.X[i] < -27f || m.X[i] > 63f || m.Z[i] < -30f || m.Z[i] > 60f)) outside++;
            }
            _out.WriteLine("day7 with its spawn points: " + kept + " of " + m.Count + " places kept, " + yard + " in the yard");
            Assert.Equal(0, outside);
            Assert.InRange(yard, 2900, 3200);
            Assert.InRange(kept, yard, yard + 800);
        }

        [Fact]
        public void Real_maps_have_open_ground_cover_and_a_rim()
        {
            foreach (Map m in Maps())
            {
                bool[] keep;
                int[] region;
                int regions = NavPrune.Sort(m.Count, m.Start, m.To, out keep, out region);
                float[] shelter = NavFields.Shelter(m.Count, m.High, m.Low, m.Start, m.To, 0.75f);
                float[] rim = NavFields.Rim(m.Count, m.X, m.Z, region, regions);
                int places = 0, open = 0, covered = 0, edge = 0, middle = 0;
                for (int i = 0; i < m.Count; i++)
                {
                    if (region[i] < 0) continue;
                    places++;
                    Assert.InRange(rim[i], 0f, 1f);
                    if (shelter[i] <= 0f) covered++;
                    if (shelter[i] > 2.5f) open++;
                    if (rim[i] > 0.8f) edge++;
                    if (rim[i] < 0.3f) middle++;
                }
                _out.WriteLine(m.Name + ": " + places + " places, open " + (100 * open / Math.Max(1, places)) + "%, by cover " + (100 * covered / Math.Max(1, places))
                               + "%, on the rim " + (100 * edge / Math.Max(1, places)) + "%, in the middle " + (100 * middle / Math.Max(1, places)) + "%");
                Assert.True(covered > places / 20, m.Name + ": almost nothing to hide behind");
                Assert.True(open < places * 9 / 10, m.Name + ": nearly all of it counts as open");
                Assert.True(edge > places / 50, m.Name + ": no rim");
                Assert.True(middle > places / 50, m.Name + ": no middle");
            }
        }

        [Fact]
        public void Every_place_left_on_a_real_map_has_a_way_into_play()
        {
            foreach (Map m in Maps())
            {
                bool[] keep;
                int[] region;
                int regions = NavPrune.Sort(m.Count, m.Start, m.To, out keep, out region);
                Assert.True(regions >= 1, m.Name + " has no region");

                int kept = 0, inRegion = 0, biggest = 0, funnels = 0;
                for (int i = 0; i < m.Count; i++)
                {
                    if (keep != null && !keep[i]) continue;
                    kept++;
                    if (region[i] >= 0) inRegion++;
                    if (region[i] == 0) biggest++;
                    if (region[i] >= 0 && NavPrune.Funnel(m.High[i])) funnels++;
                }
                // Most of what the bake found is real floor: the tidy-up may not eat the map.
                Assert.True(kept >= m.Count / 2, m.Name + " keeps only " + kept + " of " + m.Count);
                Assert.True(biggest >= kept / 3, m.Name + ": the main region is only " + biggest + " of " + kept);

                // Walking only along kept links, every kept place gets to a region.
                var reach = new bool[m.Count];
                var stack = new Stack<int>();
                var back = new List<int>[m.Count];
                for (int i = 0; i < m.Count; i++)
                    for (int k = m.Start[i]; k < m.Start[i + 1]; k++)
                    {
                        int t = m.To[k];
                        if (keep != null && (!keep[i] || !keep[t])) continue;
                        if (back[t] == null) back[t] = new List<int>();
                        back[t].Add(i);
                    }
                for (int i = 0; i < m.Count; i++) if ((keep == null || keep[i]) && region[i] >= 0) { reach[i] = true; stack.Push(i); }
                while (stack.Count > 0)
                {
                    int n = stack.Pop();
                    if (back[n] == null) continue;
                    foreach (int p in back[n]) if (!reach[p]) { reach[p] = true; stack.Push(p); }
                }
                for (int i = 0; i < m.Count; i++) if (keep == null || keep[i]) Assert.True(reach[i], m.Name + ": place " + i + " is kept and leads nowhere");

                // The camping spots the game had picked before: how many stood where nobody can go, or in a funnel.
                int spots = 0, lost = 0, inFunnel = 0;
                string spotFile = Path.Combine(Path.Combine(Folder, "spots"), m.Name + ".spots");
                if (File.Exists(spotFile))
                    foreach (string line in File.ReadAllLines(spotFile))
                    {
                        string[] f = line.Split(' ');
                        if (f[0] != "S" || f.Length < 4) continue;
                        var ci = CultureInfo.InvariantCulture;
                        int n = Nearest(m, float.Parse(f[1], ci), float.Parse(f[2], ci), float.Parse(f[3], ci));
                        spots++;
                        if (n < 0 || region[n] < 0) lost++;
                        else if (NavPrune.Funnel(m.High[n])) inFunnel++;
                    }

                _out.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "{0,-15} {1,6} places, {2,5} taken off ({3,4:P0}), {4} region(s), main {5,6}, {6,4} drop-only, {7,5} funnel places; old spots {8,3}: {9,2} nowhere, {10,2} in funnels",
                    m.Name, m.Count, m.Count - kept, (m.Count - kept) / (float)m.Count, regions, biggest, kept - inRegion, funnels, spots, lost, inFunnel));
            }
        }
    }
}
