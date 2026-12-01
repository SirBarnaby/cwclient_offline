using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CW.Bots.Core;
using Xunit;

namespace CW.Bots.Tests
{
    public class RngTests
    {
        [Fact]
        public void ConsecutiveSeedsDoNotClump()
        {
            // The old bots rolled their kit with System.Random(seed + group * 7919): neighbours all got the same archetype.
            var firsts = new HashSet<int>();
            for (ulong g = 2; g < 12; g++) firsts.Add(new Rng(1337UL + g * 7919UL).Next(5));
            Assert.True(firsts.Count >= 4, "first draws clumped: " + string.Join(",", firsts));
        }

        [Fact]
        public void GaussHasRightMoments()
        {
            var r = new Rng(7);
            var xs = Enumerable.Range(0, 20000).Select(_ => (double)r.Gauss(2f, 3f)).ToArray();
            Assert.InRange(xs.Average(), 1.9, 2.1);
            double sd = Math.Sqrt(xs.Select(x => (x - 2) * (x - 2)).Average());
            Assert.InRange(sd, 2.85, 3.15);
        }

        [Fact]
        public void WeightedRespectsZeroWeights()
        {
            var r = new Rng(3);
            for (int i = 0; i < 500; i++) Assert.NotEqual(1, r.Weighted(new[] { 1f, 0f, 2f }));
            Assert.Equal(-1, r.Weighted(new[] { 0f, 0f }));
        }

        [Fact]
        public void DeltaAngleWraps()
        {
            Assert.Equal(20f, MathX.DeltaAngle(350f, 10f), 3);
            Assert.Equal(-20f, MathX.DeltaAngle(10f, 350f), 3);
            Assert.Equal(180f, MathX.DeltaAngle(0f, 180f), 3);
        }
    }

    public class SkillTests
    {
        [Fact]
        public void HigherSkillIsFasterAndMoreAccurate()
        {
            var lo = SkillProfile.For(0.1f);
            var hi = SkillProfile.For(0.9f);
            Assert.True(hi.ReactionMedian < lo.ReactionMedian);
            Assert.True(hi.EndpointError < lo.EndpointError);
            Assert.True(hi.TrackGain > lo.TrackGain);
            Assert.True(hi.HeadBias > lo.HeadBias);
            // The hand sits in a narrow human band (see AimGapTests); skill shows elsewhere.
            Assert.InRange(SkillProfile.For(1f).ReactionMedian, 0.19f, 0.23f);
            Assert.InRange(SkillProfile.For(0f).ReactionMedian, 0.32f, 0.37f);
        }

        [Fact]
        public void FixedTierStaysInBandMixedSpreads()
        {
            var r = new Rng(11);
            for (int tier = 0; tier < 4; tier++)
            {
                for (int i = 0; i < 200; i++)
                {
                    float s = SkillProfile.Roll(r, tier, false);
                    Assert.Equal(tier, SkillProfile.TierOf(s));
                }
            }
            var tiers = new int[4];
            for (int i = 0; i < 1000; i++) tiers[SkillProfile.TierOf(SkillProfile.Roll(r, 1, true))]++;
            Assert.All(tiers, t => Assert.True(t > 30, "mixed lobby missing a tier: " + string.Join(",", tiers)));
        }
    }

    public class PersonaTests
    {
        [Fact]
        public void RoundTripsThroughRoster()
        {
            var r = new Rng(99);
            for (int i = 0; i < 50; i++)
            {
                var p = Persona.Roll(r, r.Value);
                var q = Persona.Parse(p.Serialize());
                Assert.NotNull(q);
                Assert.Equal(p.Name, q.Name);
                Assert.Equal(p.Type, q.Type);
                Assert.Equal(p.Seed, q.Seed);
                Assert.InRange(Math.Abs(p.Aggression - q.Aggression), 0f, 0.002f);
                Assert.Equal(p.LowSens, q.LowSens);
            }
        }

        [Fact]
        public void NoobsAndProsGetDifferentCrowds()
        {
            var r = new Rng(5);
            int timmyLow = 0, timmyHigh = 0, sweatLow = 0, sweatHigh = 0;
            for (int i = 0; i < 2000; i++)
            {
                var a = Persona.Roll(r, 0.1f).Type;
                var b = Persona.Roll(r, 0.9f).Type;
                if (a == Archetype.Timmy) timmyLow++;
                if (b == Archetype.Timmy) timmyHigh++;
                if (a == Archetype.Sweat) sweatLow++;
                if (b == Archetype.Sweat) sweatHigh++;
            }
            Assert.True(timmyLow > timmyHigh * 5);
            Assert.True(sweatHigh > sweatLow * 5);
        }

        [Fact]
        public void NamesAreValidAndVaried()
        {
            var r = new Rng(1);
            var names = new HashSet<string>();
            for (int i = 0; i < 300; i++)
            {
                var p = Persona.Roll(r, r.Value);
                Assert.InRange(p.Name.Length, 2, 16);
                Assert.NotEqual("Player", p.Name);
                Assert.DoesNotContain("|", p.Name);
                names.Add(p.Name);
            }
            Assert.True(names.Count > 200);
        }
    }

    public class MoodTests
    {
        [Fact]
        public void DeathsTiltKillsCalm()
        {
            var p = Persona.Roll(new Rng(2), 0.5f);
            p.Composure = 0.2f;
            var m = new Mood(p);
            for (int i = 0; i < 5; i++) m.OnDeath("Hero", false, 4f, i);
            Assert.True(m.Tilt > 0.6f);
            Assert.Equal("Hero", m.Nemesis);
            float before = m.Tilt;
            m.OnKill("Hero", true, 10f);
            Assert.True(m.Tilt < before);
        }

        [Fact]
        public void TiltedToxicBotCrashesOutEventually()
        {
            var p = Persona.Roll(new Rng(4), 0.5f);
            p.Composure = 0.05f; p.Toxicity = 0.9f;
            var m = new Mood(p) { Tilt = 0.95f };
            var r = new Rng(8);
            bool crashed = false;
            for (int i = 0; i < 300 && !crashed; i++) crashed = m.RollEpisode(r, 100f + i * 3f, true, false, false) == Episode.CrashOut;
            Assert.True(crashed);
            var calm = new Mood(p) { Tilt = 0.95f };
            for (int i = 0; i < 300; i++) Assert.Equal(Episode.None, calm.RollEpisode(r, 100f + i * 3f, false, false, false));
        }
    }

    public class MouseAimTests
    {
        private static float TimeToAcquire(float skill, float amplitude, int seed, float width = 2f)
        {
            var aim = new MouseAim(new Rng((ulong)seed), SkillProfile.For(skill), false, 0f, 0f);
            aim.NewTarget();
            float t = 0f, dt = 1f / 60f;
            while (t < 5f)
            {
                aim.Engage(amplitude, 0f, width, dt);
                t += dt;
                if (aim.SettledFor > 0.05f) return t;
            }
            return t;
        }

        private static float Median(IEnumerable<float> xs)
        {
            var a = xs.OrderBy(x => x).ToArray();
            return a[a.Length / 2];
        }

        [Fact]
        public void FittsLawBiggerFlicksTakeLonger()
        {
            float small = Median(Enumerable.Range(0, 60).Select(i => TimeToAcquire(0.5f, 10f, i)));
            float big = Median(Enumerable.Range(0, 60).Select(i => TimeToAcquire(0.5f, 120f, i)));
            Assert.True(big > small * 1.2f, "10deg " + small + "s vs 120deg " + big + "s");
        }

        [Fact]
        public void ProsAcquireFasterThanRecruitsAndHumanlyFast()
        {
            float noob = Median(Enumerable.Range(0, 60).Select(i => TimeToAcquire(0.05f, 60f, i)));
            float pro = Median(Enumerable.Range(0, 60).Select(i => TimeToAcquire(0.95f, 60f, i)));
            Assert.True(pro < noob * 0.75f, "pro " + pro + " noob " + noob);
            Assert.InRange(pro, 0.12f, 0.68f);
            Assert.InRange(noob, 0.35f, 2.5f);
        }

        [Fact]
        public void RecruitsUndershootPrimaryFlick()
        {
            int under = 0, n = 200;
            for (int i = 0; i < n; i++)
            {
                var aim = new MouseAim(new Rng((ulong)(i + 1000)), SkillProfile.For(0.05f), false, 0f, 0f);
                float dt = 1f / 120f;
                float lastYaw = 0f;
                for (int f = 0; f < 240; f++)
                {
                    aim.Engage(90f, 0f, 2f, dt);
                    if (!aim.Busy && f > 2) break;
                    lastYaw = aim.Yaw;
                }
                if (lastYaw < 90f) under++;
            }
            Assert.True(under > n * 0.6, "undershoots " + under + "/" + n);
        }

        [Fact]
        public void TrackingLagsStrafingTargetMoreForRecruits()
        {
            float Err(float skill)
            {
                var aim = new MouseAim(new Rng(42), SkillProfile.For(skill), false, 0f, 0f);
                float dt = 1f / 60f, sum = 0f; int n = 0;
                for (int f = 0; f < 600; f++)
                {
                    float t = f * dt;
                    float goal = 40f * (float)Math.Sin(t * 2.2);
                    aim.Engage(goal, 0f, 2f, dt);
                    if (t > 1.5f) { sum += aim.ErrorTo(goal, 0f); n++; }
                }
                return sum / n;
            }
            float noob = Err(0.05f), pro = Err(0.95f);
            Assert.True(pro < noob, "pro " + pro + " noob " + noob);
            Assert.True(pro > 0.05f, "pro tracking is robotic: " + pro);
        }

        [Fact]
        public void LowSensSplitsBigTurns()
        {
            var aim = new MouseAim(new Rng(3), SkillProfile.For(0.5f), true, 0f, 0f);
            float dt = 1f / 120f;
            int strokes = 0; bool wasBusy = false;
            for (int f = 0; f < 600; f++)
            {
                aim.Engage(175f, 0f, 2f, dt);
                if (aim.Busy && !wasBusy) strokes++;
                wasBusy = aim.Busy;
            }
            Assert.True(strokes >= 2);
        }

        [Fact]
        public void FreeLookReachesGoalWithoutSnapping()
        {
            var aim = new MouseAim(new Rng(9), SkillProfile.For(0.5f), false, 0f, 0f);
            float dt = 1f / 60f, maxStep = 0f, prev = 0f;
            for (int f = 0; f < 240; f++)
            {
                aim.Look(100f, 10f, dt, 0.5f);
                maxStep = Math.Max(maxStep, Math.Abs(MathX.DeltaAngle(prev, aim.Yaw)));
                prev = aim.Yaw;
            }
            Assert.True(aim.ErrorTo(100f, 10f) < 4f);
            Assert.True(maxStep < 30f, "teleport-like turn: " + maxStep);
        }

        [Theory]
        [InlineData(10f)]
        [InlineData(370f)]
        [InlineData(-350f)]
        public void GlanceAcrossNorthTurnsTheShortWay(float goal)
        {
            var aim = new MouseAim(new Rng(5), SkillProfile.For(0.5f), false, 350f, 0f);
            float dt = 1f / 120f, travel = 0f, prev = aim.Yaw;
            for (int f = 0; f < 240; f++)
            {
                aim.Look(goal, 0f, dt, 0.8f);
                travel += Math.Abs(MathX.DeltaAngle(prev, aim.Yaw));
                prev = aim.Yaw;
            }
            Assert.True(aim.ErrorTo(10f, 0f) < 4f, "ended at " + aim.Yaw);
            Assert.True(travel < 60f, "spun the long way round: " + travel + " deg for a 20 deg glance");
        }

        [Fact]
        public void NoStrokeBeatsTheHandsTopSpeed()
        {
            const float window = 0.05f;
            foreach (float skill in new[] { 0.05f, 0.5f, 0.95f })
            foreach (float speedScale in new[] { 1f, 1.15f })
            foreach (float amp in new[] { 30f, 90f, 170f })
            for (int seed = 0; seed < 20; seed++)
            {
                var s = SkillProfile.For(skill);
                var aim = new MouseAim(new Rng((ulong)(seed + 77)), s, false, 0f, 0f) { SpeedScale = speedScale };
                float dt = 1f / 240f, winYaw = aim.Yaw, winT = 0f, max = 0f;
                bool look = seed % 2 == 1;
                for (int f = 0; f < 480; f++)
                {
                    if (look) aim.Look(amp, 0f, dt, 1f);
                    else aim.Engage(amp, 0f, 2f, dt);
                    winT += dt;
                    if (winT >= window)
                    {
                        max = Math.Max(max, Math.Abs(MathX.DeltaAngle(winYaw, aim.Yaw)) / winT);
                        winYaw = aim.Yaw;
                        winT = 0f;
                    }
                }
                Assert.True(max <= s.MaxTurnSpeed * 1.05f + 60f,
                    "skill " + skill + " x" + speedScale + " " + amp + " deg " + (look ? "look" : "flick") + ": " + max + " deg/s over a hand cap of " + s.MaxTurnSpeed);
            }
        }
    }

    public class ReactionTests
    {
        [Fact]
        public void PeripheryAndRangeSlowDetection()
        {
            var r = new Rng(1);
            var s = SkillProfile.For(0.5f);
            float Avg(Sighting w) => Enumerable.Range(0, 2000).Select(_ => Reaction.Roll(r, s, w, 1f)).Average();
            float centre = Avg(new Sighting { Distance = 10, Eccentricity = 0, HalfFov = 50 });
            float edge = Avg(new Sighting { Distance = 10, Eccentricity = 48, HalfFov = 50 });
            float far = Avg(new Sighting { Distance = 100, Eccentricity = 0, HalfFov = 50 });
            float flash = Avg(new Sighting { Distance = 10, Eccentricity = 0, HalfFov = 50, TargetFiring = true });
            Assert.True(edge > centre * 1.5f);
            Assert.True(far > centre * 1.3f);
            Assert.True(flash < centre);
        }
    }

    public class ChatTests
    {
        private static string Defaults()
        {
            using (var s = typeof(ChatBook).Assembly.GetManifestResourceStream("CW.Bots.ChatDefaults.txt"))
            using (var rd = new StreamReader(s)) return rd.ReadToEnd();
        }

        [Fact]
        public void DefaultsParseWithEveryCategory()
        {
            var book = ChatBook.Parse(Defaults());
            foreach (var cat in new[] { "hello", "kill", "death", "streak", "human_streak", "round_win", "round_lose", "match_end", "crash_out", "rage_quit", "leave", "teabag", "afk_start", "afk_end", "gungame_last", "gungame_win", "team_last", "reply_hello", "reply_gg", "reply_ez", "reply_insult", "reply_bot", "reply_question", "reply_laugh", "reply_sorry", "reply_nice", "reply_thanks", "reply_taunt", "reply_bye", "reply_name" })
                Assert.True(book.Count(cat) > 0, cat);
        }

        [Fact]
        public void TaggedLinesOnlyReachMatchingSpeakers()
        {
            var book = ChatBook.Parse("[x]\nnoob: newbie line\npro: pro line\n");
            var r = new Rng(1);
            var noob = Persona.Roll(r, 0.05f);
            var pro = Persona.Roll(r, 0.95f);
            Assert.Equal("newbie line", book.Pick(r, "x", new Speaker { P = noob }));
            Assert.Equal("pro line", book.Pick(r, "x", new Speaker { P = pro }));
            var mid = Persona.Roll(r, 0.4f);
            Assert.Null(book.Pick(r, "x", new Speaker { P = mid }));
        }

        [Fact]
        public void ColonsInTextAreNotTags()
        {
            var book = ChatBook.Parse("[x]\nscore: 10 to 2 lol\n");
            Assert.Equal("score: 10 to 2 lol", book.Pick(new Rng(1), "x", new Speaker { P = Persona.Roll(new Rng(2), 0.5f) }));
        }

        [Fact]
        public void RageLinesNeedTilt()
        {
            var book = ChatBook.Parse("[x]\nrage: AAA\n");
            var p = Persona.Roll(new Rng(3), 0.5f);
            Assert.Null(book.Pick(new Rng(1), "x", new Speaker { P = p, Tilt = 0.1f }));
            Assert.Equal("AAA", book.Pick(new Rng(1), "x", new Speaker { P = p, Tilt = 0.9f }));
        }

        [Theory]
        [InlineData("hi all", Intent.Greeting)]
        [InlineData("gg wp", Intent.GoodGame)]
        [InlineData("ez", Intent.Easy)]
        [InlineData("gg ez", Intent.Easy)]
        [InlineData("you are all noobs", Intent.Insult)]
        [InlineData("are you bots?", Intent.BotAccusation)]
        [InlineData("bot?", Intent.BotAccusation)]
        [InlineData("where is everyone?", Intent.Question)]
        [InlineData("lol", Intent.Laugh)]
        [InlineData("sorry", Intent.Apology)]
        [InlineData("nice shot", Intent.Compliment)]
        [InlineData("thx", Intent.Thanks)]
        [InlineData("history", Intent.None)]
        [InlineData("whatever", Intent.None)]
        public void ClassifiesPlayerChat(string msg, Intent expected)
        {
            Assert.Equal(expected, ChatBrain.Classify(msg));
        }

        [Fact]
        public void NameMentionsMatchLooseSpelling()
        {
            Assert.True(ChatBrain.Mentions("lol xx_destroyer you suck", "xX_Destroyer_Xx"));
            Assert.True(ChatBrain.Mentions("viper77 nice", "Viper77"));
            Assert.False(ChatBrain.Mentions("nice", "Viper77"));
        }

        [Fact]
        public void StyleKeepsMeaningAndAddsHumanNoise()
        {
            var r = new Rng(5);
            var p = Persona.Roll(r, 0.2f);
            p.Lowercase = true; p.Punctuates = false; p.TextSpeak = true; p.TypoRate = 0f;
            string fix;
            string s = ChatStyle.Apply(r, "Are you okay because you are bad.", p, false, out fix);
            Assert.DoesNotContain(".", s);
            Assert.Equal(s.ToLowerInvariant(), s);
            Assert.True(s.Length < "Are you okay because you are bad.".Length);
            p.CapsWhenAngry = 1f;
            Assert.Equal("WHY", ChatStyle.Apply(r, "why", p, true, out fix));
        }

        [Fact]
        public void TyposGetCorrectedSometimes()
        {
            var r = new Rng(6);
            var p = Persona.Roll(r, 0.9f);
            p.TypoRate = 1f;
            int fixes = 0;
            for (int i = 0; i < 100; i++)
            {
                string fix;
                string s = ChatStyle.Apply(r, "nobody expected that", p, false, out fix);
                Assert.NotEqual("nobody expected that", s);
                if (fix != null) { fixes++; Assert.StartsWith("*", fix); }
            }
            Assert.InRange(fixes, 20, 95);
        }
    }

    public class NavFieldsTests
    {
        [Fact]
        public void Shelter_counts_steps_from_the_nearest_cover()
        {
            // A line of six places, 1-2-3-4-5-6, with a wall beside the first only.
            int n = 6;
            var start = new int[n + 1];
            var to = new System.Collections.Generic.List<int>();
            for (int i = 0; i < n; i++)
            {
                start[i] = to.Count;
                if (i > 0) to.Add(i - 1);
                if (i < n - 1) to.Add(i + 1);
            }
            start[n] = to.Count;
            var high = new byte[n];
            var low = new byte[n];
            high[0] = 1;
            float[] s = NavFields.Shelter(n, high, low, start, to.ToArray(), 0.75f);
            for (int i = 0; i < n; i++) Assert.Equal(i * 0.75f, s[i], 3);
        }

        [Fact]
        public void Rim_is_one_on_the_outside_and_near_zero_in_the_middle()
        {
            // A filled disc of radius 20: the ring at 20 m is the rim, the middle is 0.
            var xs = new System.Collections.Generic.List<float>();
            var zs = new System.Collections.Generic.List<float>();
            for (int r = 0; r <= 20; r += 2)
                for (int a = 0; a < 96; a++)
                {
                    xs.Add((float)(r * System.Math.Cos(a * System.Math.PI / 48)));
                    zs.Add((float)(r * System.Math.Sin(a * System.Math.PI / 48)));
                }
            int n = xs.Count;
            float[] rim = NavFields.Rim(n, xs.ToArray(), zs.ToArray(), null, 1);
            for (int i = 0; i < n; i++)
            {
                float d = (float)System.Math.Sqrt(xs[i] * xs[i] + zs[i] * zs[i]);
                Assert.InRange(rim[i], d / 20f - 0.05f, d / 20f + 0.05f);
            }
        }
    }
}
