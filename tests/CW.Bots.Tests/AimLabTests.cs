using System;
using System.Collections.Generic;
using System.Linq;
using CW.Bots.Core;
using Xunit;
using Xunit.Abstractions;

namespace CW.Bots.Tests
{
    /// <summary>
    /// An offline aim trainer for the bot hand: per tier, how long from an enemy appearing to the
    /// crosshair resting on it, how far the first flick lands off, how fast the hand ever turns and
    /// how well it follows a strafing target. Checked against human ranges so no tier drifts into
    /// aimbot territory (or into uselessness) when the numbers in SkillProfile are retuned.
    /// </summary>
    public class AimLabTests
    {
        private const float Dt = 1f / 120f;
        private const float Width = 1f; // a torso 30 m away, in degrees
        private readonly ITestOutputHelper _out;

        public AimLabTests(ITestOutputHelper output) { _out = output; }

        private sealed class TierResult
        {
            internal string Name;
            internal float Reaction, FirstShot, FirstShotP90, Settle, FirstLandError, PeakSpeed, TrackError;
        }

        private static float Pct(List<float> xs, float p)
        {
            var a = xs.OrderBy(x => x).ToArray();
            return a[Math.Min(a.Length - 1, (int)(a.Length * p))];
        }

        private static TierResult Measure(int tier)
        {
            float skill = SkillProfile.CentreOf(tier);
            var reactions = new List<float>();
            var shots = new List<float>();
            var settles = new List<float>();
            var landErrors = new List<float>();
            float peak = 0f;

            for (int i = 0; i < 300; i++)
            {
                var rng = new Rng((ulong)(7919 * (i + 1) + tier));
                var s = SkillProfile.For(skill);
                // An enemy steps out 30 m away, 20-60 degrees off the crosshair, inside the field of view.
                float amp = rng.Range(20f, 60f) * (rng.Chance(0.5f) ? 1f : -1f);
                var seen = new Sighting { Distance = 30f, Eccentricity = Math.Abs(amp), HalfFov = s.FovDegrees * 0.5f, TargetMoving = rng.Chance(0.5f) };
                float react = Reaction.Roll(rng, s, seen, 1f);

                var aim = new MouseAim(rng, s, false, 0f, 0f);
                aim.NewTarget();
                // Same rule as Combat.Trigger: fire once the error is inside the target, with more
                // slack for low skill (they spray early), plus a little for the weapon's bloom.
                float allowed = Width * 0.5f * MathX.Lerp(2.6f, 1.05f, skill) + 2f * 0.2f;
                float t = 0f, lastYaw = 0f, landed = float.NaN, shot = float.NaN;
                bool wasBusy = false;
                while (t < 4f)
                {
                    aim.Engage(amp, 0f, Width, Dt);
                    t += Dt;
                    peak = Math.Max(peak, Math.Abs(MathX.DeltaAngle(lastYaw, aim.Yaw)) / Dt);
                    lastYaw = aim.Yaw;
                    if (wasBusy && !aim.Busy && float.IsNaN(landed)) landed = aim.ErrorTo(amp, 0f);
                    wasBusy = aim.Busy;
                    if (float.IsNaN(shot) && aim.ErrorTo(amp, 0f) <= allowed) shot = t;
                    if (aim.SettledFor > 0.05f && !float.IsNaN(shot)) break;
                }
                reactions.Add(react);
                shots.Add(react + (float.IsNaN(shot) ? t : shot));
                settles.Add(react + t);
                if (!float.IsNaN(landed)) landErrors.Add(landed);
            }

            return new TierResult
            {
                Name = SkillProfile.NameOf(tier),
                Reaction = Pct(reactions, 0.5f),
                FirstShot = Pct(shots, 0.5f),
                FirstShotP90 = Pct(shots, 0.9f),
                Settle = Pct(settles, 0.5f),
                FirstLandError = Pct(landErrors, 0.5f),
                PeakSpeed = peak,
                TrackError = Track(skill)
            };
        }

        /// <summary>Mean crosshair error on a target strafing left and right 20 m away (an AD-spam duel).</summary>
        private static float Track(float skill)
        {
            float sum = 0f; int n = 0;
            for (int seed = 1; seed <= 20; seed++)
            {
                var aim = new MouseAim(new Rng((ulong)seed), SkillProfile.For(skill), false, 0f, 0f);
                for (int f = 0; f < 720; f++)
                {
                    float t = f * Dt;
                    // ~5 m/s strafes, direction change about every 0.6 s: +/-8 degrees at 20 m.
                    float goal = 8f * (float)Math.Sin(t * Math.PI / 0.6);
                    aim.Engage(goal, 0f, 2.4f, Dt); // the same torso at 20 m
                    if (t > 1f) { sum += aim.ErrorTo(goal, 0f); n++; }
                }
            }
            return sum / n;
        }

        [Fact]
        public void EveryTierAimsLikeAPersonOfThatLevel()
        {
            var r = Enumerable.Range(0, SkillProfile.TierCount).Select(Measure).ToArray();
            _out.WriteLine("tier      reaction  first shot (p50/p90)  settled  first-land-err  peak-turn  strafe-track-err");
            foreach (var x in r)
                _out.WriteLine(string.Format("{0,-9} {1,6:F2} s     {2,5:F2} / {3,4:F2} s    {4,5:F2} s  {5,8:F2} deg  {6,6:F0} d/s  {7,8:F2} deg",
                    x.Name, x.Reaction, x.FirstShot, x.FirstShotP90, x.Settle, x.FirstLandError, x.PeakSpeed, x.TrackError));

            for (int i = 1; i < r.Length; i++)
            {
                Assert.True(r[i].FirstShot < r[i - 1].FirstShot, r[i].Name + " does not shoot sooner than " + r[i - 1].Name);
                Assert.True(r[i].TrackError < r[i - 1].TrackError, r[i].Name + " does not track better than " + r[i - 1].Name);
            }

            // Human reference for a surprise 20-60 degree flick onto a 1 degree target: visual reaction
            // (~0.2 s for a top player, slower off-centre) plus a Fitts' law flick and a correction puts
            // a top player around half a second to well under a second, a beginner one to two seconds.
            // Bots that pre-aim an angle (crosshair placement) skip most of this in a real match.
            Assert.InRange(r[3].FirstShot, 0.3f, 0.85f);
            Assert.InRange(r[0].FirstShot, 0.9f, 2.5f);
            // The hand separates the tiers, but not by much: most of a pro's edge is movement and
            // game sense, so a recruit is slower on the flick by well under a factor of two.
            Assert.InRange(r[0].FirstShot / r[3].FirstShot, 1.3f, 2f);
            // Nobody lands a 20-60 degree flick dead centre every time, and nobody turns faster than a wrist can.
            Assert.True(r[3].FirstLandError > 0.3f, "pro flicks land too perfectly: " + r[3].FirstLandError);
            Assert.All(r, x => Assert.True(x.PeakSpeed < 2500f, x.Name + " turned at " + x.PeakSpeed + " deg/s"));
            Assert.True(r[3].TrackError > 0.2f, "pro tracking is robotic: " + r[3].TrackError);
        }
    }
}
