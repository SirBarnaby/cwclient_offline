using System;
using CW.Kex.Fx.Audio;
using Xunit;

namespace CW.Kex.Fx.Tests
{
    /// <summary>The audio HDR loudness window and the echo line: no Unity needed.</summary>
    public class AudioHdrTests
    {
        private const float Footstep = 68.5f; // your own, about a metre and a half off
        private const float Ambient = 62f;
        private const float OwnRifle = 140f;

        private static float Run(HdrWindow w, float seconds, float level)
        {
            for (float t = 0f; t < seconds; t += 0.01f) w.Step(0.01f);
            return w.Cut(level, 1f, 45f);
        }

        [Fact]
        public void Quiet_world_is_left_alone()
        {
            var w = new HdrWindow();
            Assert.Equal(HdrWindow.Rest, w.Top);
            Assert.Equal(0f, w.Cut(Ambient, 1f, 45f));
            Assert.Equal(0f, w.Cut(40f, 1f, 45f));
        }

        [Fact]
        public void A_rifle_shot_wipes_the_quiet_world_then_it_fades_back_in()
        {
            var w = new HdrWindow();
            w.SetRecovery(2.5f);
            w.Push(OwnRifle);
            Assert.True(w.Cut(Footstep, 1f, 45f) > 25f, "footsteps gone right after the shot");
            Assert.True(w.Cut(Ambient, 1f, 45f) > 30f, "wind gone right after the shot");

            float at1 = Run(w, 1f, Footstep);
            Assert.InRange(at1, 5f, 25f); // coming back, still clearly lower
            float at2 = Run(w, 1f, Footstep);
            Assert.True(at2 < at1);
            Assert.True(Run(w, 0.7f, Footstep) < 1f, "footsteps back about 2.5 s after the shot");
            Assert.True(Run(w, 1.5f, Ambient) < 0.5f, "everything back a little later");
        }

        [Fact]
        public void A_louder_bang_takes_longer_to_come_back_from()
        {
            float Back(float bang)
            {
                var w = new HdrWindow();
                w.Push(bang);
                float t = 0f;
                while (w.Cut(Footstep, 1f, 45f) > 1f && t < 10f) { w.Step(0.01f); t += 0.01f; }
                return t;
            }
            float rifle = Back(OwnRifle), blast = Back(150f);
            Assert.InRange(rifle, 1.8f, 3f);
            Assert.True(blast > rifle + 0.5f);
        }

        [Fact]
        public void A_far_shot_only_dulls_the_quietest_things_a_little()
        {
            var w = new HdrWindow();
            w.Push(OwnRifle - 46f); // a rifle 200 m off
            Assert.Equal(0f, w.Cut(Footstep, 1f, 45f));
            Assert.InRange(w.Cut(Ambient, 1f, 45f), 0f, 6f);
        }

        [Fact]
        public void Heavy_gunfire_keeps_the_quiet_world_down_until_it_stops()
        {
            var w = new HdrWindow();
            const float shot = 108f; // rifles some 25 m off
            float worst = 0f;
            for (int i = 0; i < 60; i++)
            {
                w.Push(shot);
                for (int s = 0; s < 8; s++) w.Step(0.01f); // twelve shots a second
                worst = Math.Max(worst, w.Cut(Ambient, 1f, 45f));
            }
            Assert.True(w.Boost > 4f, "many guns add up");
            Assert.True(w.Cut(Ambient, 1f, 45f) > 9f, "the wind stays down while the guns go on");
            Assert.True(w.Cut(shot - 6f, 1f, 18f) <= 0.01f, "the other guns are the choir: never lowered");
            Assert.True(Run(w, 5f, Ambient) < 0.5f, "and it all comes back after");
        }

        [Fact]
        public void Strength_and_limits_scale_the_cut()
        {
            var w = new HdrWindow();
            w.Push(OwnRifle);
            float full = w.Cut(Footstep, 1f, 45f);
            Assert.Equal(full * 0.5f, w.Cut(Footstep, 0.5f, 45f), 3);
            Assert.Equal(0f, w.Cut(Footstep, 0f, 45f));
            Assert.Equal(14f, w.Cut(Footstep, 1f, 14f));
        }

        [Fact]
        public void An_echo_comes_out_late_and_on_its_side()
        {
            var line = new EchoLine(4096);
            var taps = new EchoTap[2];
            float l, r;
            EchoLine.Pan(1f, 0.5f, out l, out r);
            taps[0] = new EchoTap { Delay = 300, Left = l, Right = r };
            var block = new float[256];
            block[0] = 1f;
            line.Scatter(block, 256, taps, 1);

            var heard = new float[256 * 2 * 3];
            for (int b = 0; b < 3; b++)
            {
                var data = new float[512];
                line.MixInto(data, 2, 1f);
                Array.Copy(data, 0, heard, b * 512, 512);
            }
            Assert.Equal(0f, heard[600], 4); // left of frame 300
            Assert.Equal(0.5f, heard[601], 4); // right of frame 300
            for (int i = 0; i < heard.Length; i++)
                if (i != 601) Assert.Equal(0f, heard[i], 5);

            // Read once: the line is empty again a whole turn later.
            for (int b = 0; b < 32; b++)
            {
                var data = new float[512];
                Assert.Equal(0f, line.MixInto(data, 2, 1f));
            }
        }

        [Fact]
        public void Nothing_piles_up_while_no_one_reads()
        {
            var line = new EchoLine(1024);
            var taps = new[] { new EchoTap { Delay = 10, Left = 1f, Right = 1f } };
            var block = new float[64];
            for (int i = 0; i < block.Length; i++) block[i] = 1f;
            for (int n = 0; n < 5000; n++) line.Scatter(block, 64, taps, 1);
            var data = new float[64 * 2];
            float peak = line.MixInto(data, 2, 1f);
            Assert.True(peak <= 400f, "scattering stops when the output is not reading: " + peak);
        }

        [Fact]
        public void A_narrower_window_drops_more_and_full_strength_twice_cuts_twice_as_deep()
        {
            var wide = new HdrWindow();
            var narrow = new HdrWindow();
            narrow.SetRange(24f);
            wide.Push(OwnRifle);
            narrow.Push(OwnRifle);
            float atWide = wide.Cut(Footstep, 1f, 45f), atNarrow = narrow.Cut(Footstep, 1f, 45f);
            Assert.True(atNarrow > atWide, "narrow " + atNarrow + " dB, wide " + atWide + " dB");
            Assert.Equal(2f * wide.Cut(90f, 1f, 45f), wide.Cut(90f, 2f, 45f), 3);
            narrow.SetRange(5f);
            Assert.Equal(20f, narrow.Range);
        }

        [Fact]
        public void Pan_keeps_power()
        {
            float l, r;
            for (float x = -1f; x <= 1f; x += 0.25f)
            {
                EchoLine.Pan(x, 1f, out l, out r);
                Assert.Equal(1f, l * l + r * r, 4);
            }
        }
    }
}
