using System;
using CW.Bots.Core;
using Xunit;

namespace CW.Bots.Tests
{
    public class PadMathTests
    {
        [Fact]
        public void AStickAtRestOrInsideItsDeadZoneIsExactlyZero()
        {
            float x, y;
            PadMath.Stick(0, 0, PadMath.LeftDead, out x, out y);
            Assert.Equal(0f, x);
            Assert.Equal(0f, y);
            PadMath.Stick(5000, -5000, PadMath.LeftDead, out x, out y); // 0.216 from the centre
            Assert.Equal(0f, x);
            Assert.Equal(0f, y);
        }

        [Fact]
        public void AStickStartsFromZeroAtTheDeadZoneEdgeAndReachesOneAtTheRim()
        {
            float x, y;
            PadMath.Stick((short)(32767 * 0.25f), 0, PadMath.LeftDead, out x, out y);
            Assert.InRange(x, 0.001f, 0.05f);
            PadMath.Stick(32767, 0, PadMath.LeftDead, out x, out y);
            Assert.Equal(1f, x, 3);
            PadMath.Stick(short.MinValue, 0, PadMath.LeftDead, out x, out y);
            Assert.Equal(-1f, x, 3);
            // A corner of the square range is still no more than full travel.
            PadMath.Stick(32767, 32767, PadMath.LeftDead, out x, out y);
            Assert.Equal(1f, (float)Math.Sqrt(x * x + y * y), 3);
        }

        [Fact]
        public void TheDeadZoneKeepsTheStickDirection()
        {
            float x, y;
            PadMath.Stick(12000, 24000, PadMath.RightDead, out x, out y);
            Assert.Equal(2f, y / x, 3);
        }

        [Fact]
        public void TheLookCurveIsOddRisesAllTheWayAndIsGentleNearTheCentre()
        {
            float last = -2f;
            for (int i = -100; i <= 100; i++)
            {
                float v = i / 100f, c = PadMath.LookCurve(v);
                Assert.True(c > last, "the curve turned back at " + v);
                Assert.Equal(-c, PadMath.LookCurve(-v), 5);
                last = c;
            }
            Assert.Equal(1f, PadMath.LookCurve(1f), 5);
            Assert.True(PadMath.LookCurve(0.3f) < 0.15f, "small stick moves must stay small");
        }

        [Fact]
        public void TriggersIgnoreTheFirstSlack()
        {
            Assert.Equal(0f, PadMath.Trigger(0));
            Assert.Equal(0f, PadMath.Trigger(30));
            Assert.Equal(1f, PadMath.Trigger(255));
            Assert.InRange(PadMath.Trigger(140), 0.4f, 0.6f);
        }

        [Fact]
        public void AimSlowdownOnlyWorksInsideItsBubbleAndNeverBelowItsFloor()
        {
            Assert.Equal(1f, PadMath.AssistSlowdown(6f, 5f, 0.45f));
            Assert.Equal(0.45f, PadMath.AssistSlowdown(0f, 5f, 0.45f), 4);
            Assert.InRange(PadMath.AssistSlowdown(2.5f, 5f, 0.45f), 0.6f, 0.85f);
            Assert.Equal(1f, PadMath.AssistSlowdown(0f, 0f, 0.45f));
        }

        [Fact]
        public void HoldingTheStickAtTheRimSpeedsTheTurnUpToALimit()
        {
            Assert.Equal(1f, PadMath.RimBoost(0f));
            Assert.Equal(1f, PadMath.RimBoost(0.1f));
            Assert.Equal(1.6f, PadMath.RimBoost(5f), 4);
        }

        [Theory]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(2, true)]
        [InlineData(3, false)]
        [InlineData(4, false)]
        public void ThePlayersViewsNeverOverlapAndStayOnScreen(int players, bool stacked)
        {
            var rects = new float[players][];
            float area = 0f;
            for (int i = 0; i < players; i++)
            {
                float x, y, w, h;
                PadMath.ViewRect(players, stacked, i, out x, out y, out w, out h);
                Assert.InRange(x, 0f, 1f - w + 1e-6f);
                Assert.InRange(y, 0f, 1f - h + 1e-6f);
                rects[i] = new[] { x, y, w, h };
                area += w * h;
                for (int j = 0; j < i; j++)
                {
                    float[] o = rects[j];
                    bool apart = x >= o[0] + o[2] - 1e-6f || o[0] >= x + w - 1e-6f || y >= o[1] + o[3] - 1e-6f || o[1] >= y + h - 1e-6f;
                    Assert.True(apart, "views " + i + " and " + j + " overlap");
                }
            }
            // One, two and four players fill the screen; three leave one quarter empty.
            Assert.Equal(players == 3 ? 0.75f : 1f, area, 4);
        }

        [Fact]
        public void PlayerOneIsTopOrLeft()
        {
            float x, y, w, h;
            PadMath.ViewRect(2, false, 0, out x, out y, out w, out h);
            Assert.Equal(0f, x);
            PadMath.ViewRect(2, true, 0, out x, out y, out w, out h);
            Assert.Equal(0.5f, y); // y runs up from the bottom: the top half
            PadMath.ViewRect(4, false, 0, out x, out y, out w, out h);
            Assert.Equal(0f, x);
            Assert.Equal(0.5f, y);
        }
    }

    public class WeatherSensesTests
    {
        [Fact]
        public void ClearWeatherAndUnknownNamesChangeNothing()
        {
            foreach (string w in new[] { "clear", null, "", "fog" })
            {
                WeatherSenses s = WeatherSenses.For(w);
                Assert.Equal(1f, s.Sight);
                Assert.Equal(1f, s.Gunfire);
                Assert.Equal(1f, s.Footsteps);
            }
        }

        [Fact]
        public void AStormDullsMoreThanRainAndFootstepsGoFirst()
        {
            WeatherSenses rain = WeatherSenses.For("rain"), storm = WeatherSenses.For("storm");
            Assert.True(storm.Sight < rain.Sight && rain.Sight < 1f);
            Assert.True(storm.Gunfire < rain.Gunfire && rain.Gunfire < 1f);
            Assert.True(storm.Footsteps < rain.Footsteps && rain.Footsteps < 1f);
            Assert.True(rain.Footsteps < rain.Gunfire, "rain hides footsteps before it hides gunfire");
            Assert.True(storm.Sight > 0.5f, "nobody goes blind");
        }
    }
}
