using System;
using CW.Bots.Core;
using Xunit;

namespace CW.Bots.Tests
{
    public class LookTests
    {
        /// <summary>A way ahead that bends a few degrees at a time is followed smoothly: the view never jumps by more than a little in a frame.</summary>
        [Fact]
        public void SmallDriftsAreFollowedWithoutStrokes()
        {
            var rng = new Rng(7);
            var aim = new MouseAim(rng, SkillProfile.For(0.6f), false, 0f, 2f);
            float goal = 0f, biggestStep = 0f, last = aim.Yaw;
            for (int f = 0; f < 600; f++)
            {
                if (f % 30 == 0) goal += 6f; // a bend every half second
                aim.Look(goal, 2f, 1f / 60f, 0.35f);
                biggestStep = Math.Max(biggestStep, Math.Abs(MathX.DeltaAngle(last, aim.Yaw)));
                last = aim.Yaw;
            }
            Assert.True(biggestStep < 1.6f, "largest step per frame " + biggestStep);
            Assert.True(Math.Abs(MathX.DeltaAngle(aim.Yaw, goal)) < 8f, "kept up with the way: off by " + MathX.DeltaAngle(aim.Yaw, goal));
        }

        /// <summary>A check of an angle at full urgency is a quick stroke: there inside a third of a second.</summary>
        [Fact]
        public void ChecksAreQuickFlicks()
        {
            var aim = new MouseAim(new Rng(3), SkillProfile.For(0.9f), false, 0f, 2f);
            float t = 0f;
            while (Math.Abs(MathX.DeltaAngle(aim.Yaw, 70f)) > 6f && t < 2f)
            {
                aim.Look(70f, 2f, 1f / 60f, 0.95f);
                t += 1f / 60f;
            }
            Assert.True(t < 0.35f, "took " + t + " s");
        }

        [Fact]
        public void LosingMakesPlayersPush()
        {
            var p = Persona.Roll(new Rng(11), 0.5f);
            p.Caution = 0.2f;
            var m = new Mood(p);
            float calm = m.AggressionNow;
            for (int i = 0; i < 6; i++) m.OnDeath("x" + i, false, 20f, i * 30f);
            m.Tilt = 0f; // only the losing, not the anger
            Assert.True(m.Desperation > 0.5f, "desperation " + m.Desperation);
            Assert.True(m.AggressionNow > calm + 0.15f, calm + " -> " + m.AggressionNow);
            m.OnKill("y", false, 200f);
            Assert.True(m.Desperation < 0.5f);
        }
    }
}
