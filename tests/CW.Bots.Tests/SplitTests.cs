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

    public class KeyLookTests
    {
        [Fact]
        public void ATapTurnsGentlyAndAHeldKeyReachesFullSpeed()
        {
            Assert.InRange(PadMath.KeyTurnRamp(0f), 0.3f, 0.4f);
            Assert.Equal(1f, PadMath.KeyTurnRamp(0.45f), 3);
            Assert.Equal(1f, PadMath.KeyTurnRamp(5f), 3);
            float before = 0f;
            for (float t = 0f; t <= 1f; t += 0.05f)
            {
                float now = PadMath.KeyTurnRamp(t);
                Assert.True(now >= before, "never slows down while held");
                before = now;
            }
        }
    }

    public class RawKeyMapTests
    {
        // Unity's KeyCode numbers.
        private const int W = 119, Y = 121, Alpha2 = 50, Space = 32, Keypad0 = 256, Keypad8 = 264, KeypadEnter = 271, Return = 13,
            UpArrow = 273, LeftArrow = 276, RightShift = 303, LeftShift = 304, RightControl = 305, LeftControl = 306, F1 = 282;

        [Fact]
        public void LettersDigitsAndFunctionKeys()
        {
            Assert.Equal(W, RawKeyMap.ToKeyCode(0x57, 0x11, false));
            Assert.Equal(Y, RawKeyMap.ToKeyCode(0x59, 0x15, false));
            Assert.Equal(Alpha2, RawKeyMap.ToKeyCode(0x32, 0x03, false));
            Assert.Equal(Space, RawKeyMap.ToKeyCode(0x20, 0x39, false));
            Assert.Equal(F1, RawKeyMap.ToKeyCode(0x70, 0x3B, false));
        }

        [Fact]
        public void TheNumberPadIsToldFromTheArrowsWhateverNumLockSays()
        {
            // Num Lock on: the number pad sends its own keys.
            Assert.Equal(Keypad8, RawKeyMap.ToKeyCode(0x68, 0x48, false));
            Assert.Equal(Keypad0, RawKeyMap.ToKeyCode(0x60, 0x52, false));
            // Num Lock off: it sends the arrows' keys without the "extended" mark; the arrow block has the mark.
            Assert.Equal(Keypad8, RawKeyMap.ToKeyCode(0x26, 0x48, false));
            Assert.Equal(UpArrow, RawKeyMap.ToKeyCode(0x26, 0x48, true));
            Assert.Equal(Keypad0 + 4, RawKeyMap.ToKeyCode(0x25, 0x4B, false));
            Assert.Equal(LeftArrow, RawKeyMap.ToKeyCode(0x25, 0x4B, true));
            Assert.Equal(KeypadEnter, RawKeyMap.ToKeyCode(0x0D, 0x1C, true));
            Assert.Equal(Return, RawKeyMap.ToKeyCode(0x0D, 0x1C, false));
        }

        [Fact]
        public void LeftAndRightShiftAndControlAreToldApart()
        {
            Assert.Equal(LeftShift, RawKeyMap.ToKeyCode(0x10, 0x2A, false));
            Assert.Equal(RightShift, RawKeyMap.ToKeyCode(0x10, 0x36, false));
            Assert.Equal(LeftControl, RawKeyMap.ToKeyCode(0x11, 0x1D, false));
            Assert.Equal(RightControl, RawKeyMap.ToKeyCode(0x11, 0x1D, true));
        }

        [Fact]
        public void UnknownKeysAreNoKey()
        {
            Assert.Equal(0, RawKeyMap.ToKeyCode(0xFF, 0, false));
            Assert.Equal(0, RawKeyMap.ToKeyCode(0x5B, 0x5B, true)); // the Windows key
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
