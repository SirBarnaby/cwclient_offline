using System;
using System.IO;
using CW.Kex.Fx.Audio;
using Xunit;

namespace CW.Kex.Fx.Tests
{
    /// <summary>The Steam Audio binding, run against the real library.</summary>
    public class SteamReverbTests
    {
        private const int Rate = 44100, Block = 1024;

        private static bool LibraryHere()
        {
            string dir = AppContext.BaseDirectory;
            return File.Exists(Path.Combine(dir, "libphonon.so")) || File.Exists(Path.Combine(dir, "phonon.dll"));
        }

        /// <summary>A closed box, floor at y = 0, centred on the origin.</summary>
        private static void Box(float w, float h, float d, out float[] v, out int[] t)
        {
            float x = w / 2f, z = d / 2f;
            v = new[]
            {
                -x, 0, -z,  x, 0, -z,  x, 0, z,  -x, 0, z,
                -x, h, -z,  x, h, -z,  x, h, z,  -x, h, z
            };
            t = new[]
            {
                0, 1, 2, 0, 2, 3,   4, 6, 5, 4, 7, 6,
                0, 4, 5, 0, 5, 1,   1, 5, 6, 1, 6, 2,
                2, 6, 7, 2, 7, 3,   3, 7, 4, 3, 4, 0
            };
        }

        [Fact]
        public void Reverb_starts_and_stops()
        {
            if (!LibraryHere()) return;
            using (var r = new SteamReverb(Rate, Block))
            {
                Assert.True(r.Ready, r.Problem);
                Assert.False(r.HasScene);
            }
        }

        [Fact]
        public void A_bigger_room_rings_longer()
        {
            if (!LibraryHere()) return;
            using (var r = new SteamReverb(Rate, Block))
            {
                Assert.True(r.Ready, r.Problem);
                float[] v; int[] t;
                Box(6f, 3f, 5f, out v, out t);
                Assert.True(r.SetScene(v, t, 2));
                Assert.True(r.HasScene);
                float l1, m1, h1;
                Assert.True(r.Simulate(0f, 1.6f, 0f, 4096, 16, out l1, out m1, out h1));

                Box(40f, 12f, 30f, out v, out t);
                Assert.True(r.SetScene(v, t, 2));
                float l2, m2, h2;
                Assert.True(r.Simulate(0f, 1.6f, 0f, 4096, 16, out l2, out m2, out h2));

                Console.WriteLine("small room {0:F2}/{1:F2}/{2:F2} s, hall {3:F2}/{4:F2}/{5:F2} s", l1, m1, h1, l2, m2, h2);
                Assert.InRange(m1, 0.1f, 2.5f);
                Assert.True(m2 > m1 * 1.5f, "hall " + m2 + " s against room " + m1 + " s");
                Assert.True(h2 <= l2 + 0.05f, "highs die sooner than lows");
            }
        }

        [Fact]
        public void A_clap_leaves_a_tail_that_fades_at_the_set_rate()
        {
            if (!LibraryHere()) return;
            double shortTail = TailEnergy(0.4f), longTail = TailEnergy(1.8f);
            Console.WriteLine("energy 0.5-1.0 s after a clap: RT 0.4 s {0:E2}, RT 1.8 s {1:E2}", shortTail, longTail);
            Assert.True(longTail > shortTail * 20.0, "a longer reverb time must leave more sound half a second on");
        }

        private static double TailEnergy(float seconds)
        {
            using (var r = new SteamReverb(Rate, Block))
            {
                Assert.True(r.Ready, r.Problem);
                r.SetReverbTimes(seconds, seconds, seconds);
                var block = new float[Block * 2];
                // Let the glide to the new time settle before the clap.
                for (int i = 0; i < 40; i++) { Array.Clear(block, 0, block.Length); r.Process(block, 2, 1f, 1f, null); }

                double early = 0.0, late = 0.0;
                int blocks = (int)(1.0 * Rate / Block) + 1;
                for (int b = 0; b < blocks; b++)
                {
                    Array.Clear(block, 0, block.Length);
                    if (b == 0) { block[0] = 1f; block[1] = 1f; }
                    r.Process(block, 2, 1f, 1f, null);
                    double e = 0.0;
                    for (int i = 0; i < block.Length; i++)
                    {
                        Assert.False(float.IsNaN(block[i]));
                        e += block[i] * block[i];
                    }
                    if (b * Block < Rate / 2) early += e; else late += e;
                }
                Assert.True(early > 1.0, "the clap itself passes through");
                return late;
            }
        }

        [Fact]
        public void The_room_answers_loud_enough_to_hear()
        {
            if (!LibraryHere()) return;
            foreach (float seconds in new[] { 0.3f, 0.6f, 1.2f, 2.4f })
            {
                using (var r = new SteamReverb(Rate, Block))
                {
                    r.SetReverbTimes(seconds, seconds, seconds);
                    var block = new float[Block * 2];
                    for (int i = 0; i < 40; i++) { Array.Clear(block, 0, block.Length); r.Process(block, 2, 1f, 1f, null); }
                    var rng = new Random(5);
                    double dry = 0.0, wet = 0.0, peak = 0.0;
                    int blocks = (int)(5.0 * Rate / Block);
                    for (int b = 0; b < blocks; b++)
                    {
                        var input = new float[Block * 2];
                        // Half a second of noise, then silence: a burst of fire.
                        if (b * Block < Rate / 2)
                            for (int i = 0; i < Block; i++) { float x = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.3f; input[i * 2] = x; input[i * 2 + 1] = x; }
                        Array.Copy(input, block, block.Length);
                        r.Process(block, 2, 1f, 1f, null);
                        for (int i = 0; i < block.Length; i++)
                        {
                            double w = block[i] - input[i];
                            dry += input[i] * input[i];
                            wet += w * w;
                            peak = Math.Max(peak, Math.Abs(w));
                        }
                    }
                    Console.WriteLine("RT {0:F1} s: room energy / dry energy = {1:F4} ({2:F1} dB), room peak {3:F3} against dry 0.3", seconds, wet / dry, 10.0 * Math.Log10(wet / dry), peak);
                    // Between an eighth and three quarters of the sound's own energy: plainly heard, never louder than the sound.
                    Assert.InRange(wet / dry, 0.125, 0.75);
                }
            }
        }

        [Fact]
        public void A_block_of_the_wrong_length_is_left_alone()
        {
            if (!LibraryHere()) return;
            using (var r = new SteamReverb(Rate, Block))
            {
                var odd = new float[512 * 2];
                odd[0] = 0.5f;
                r.Process(odd, 2, 1f, 1f, null);
                Assert.Equal(0.5f, odd[0]);
                Assert.Equal(0f, odd[100]);
            }
        }
    }

    public class RoomAcousticsTests
    {
        private static RoomEstimate Probe(Func<float, float, float, float> distance, int rays = 64)
        {
            float[] dirs = RoomAcoustics.Directions(rays);
            var dist = new float[rays];
            for (int i = 0; i < rays; i++) dist[i] = distance(dirs[i * 3], dirs[i * 3 + 1], dirs[i * 3 + 2]);
            return RoomAcoustics.Estimate(dirs, dist, 0.15f);
        }

        [Fact]
        public void Directions_cover_the_sphere_evenly()
        {
            float[] d = RoomAcoustics.Directions(64);
            double sx = 0, sy = 0, sz = 0;
            for (int i = 0; i < 64; i++)
            {
                double len = Math.Sqrt(d[i * 3] * d[i * 3] + d[i * 3 + 1] * d[i * 3 + 1] + d[i * 3 + 2] * d[i * 3 + 2]);
                Assert.InRange(len, 0.999, 1.001);
                sx += d[i * 3]; sy += d[i * 3 + 1]; sz += d[i * 3 + 2];
            }
            Assert.InRange(Math.Abs(sx) + Math.Abs(sy) + Math.Abs(sz), 0.0, 2.0);
        }

        [Fact]
        public void Open_ground_is_dry_and_a_room_is_wet()
        {
            RoomEstimate field = Probe((x, y, z) => y < -0.05f ? 1.7f / -y : -1f);
            RoomEstimate room = Probe((x, y, z) => 4f);
            RoomEstimate yard = Probe((x, y, z) => y > 0.3f ? -1f : 6f);
            Assert.InRange(RoomAcoustics.WetLevel(field), 0.05f, 0.2f);
            Assert.True(RoomAcoustics.WetLevel(room) > 0.9f, "closed room: " + RoomAcoustics.WetLevel(room));
            Assert.InRange(RoomAcoustics.WetLevel(yard), 0.18f, 0.5f); // walls under open sky: a slap, not a room
            Console.WriteLine("level: open ground {0:F2}, walled yard {1:F2}, closed room {2:F2}", RoomAcoustics.WetLevel(field), RoomAcoustics.WetLevel(yard), RoomAcoustics.WetLevel(room));
            Assert.Equal(0f, field.Roof);
            Assert.Equal(1f, room.Roof);
        }

        [Fact]
        public void A_hall_rings_longer_than_a_corridor()
        {
            RoomEstimate corridor = Probe((x, y, z) => 1.5f);
            RoomEstimate hall = Probe((x, y, z) => 14f);
            Assert.True(hall.ReverbTime > corridor.ReverbTime * 2f);
            Assert.InRange(corridor.ReverbTime, 0.15f, 0.8f);
            Assert.InRange(hall.ReverbTime, 1.2f, 3f);
        }
    }
}
