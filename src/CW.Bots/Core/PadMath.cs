using System;

namespace CW.Bots.Core
{
    /// <summary>
    /// The arithmetic of playing with a gamepad: dead zones, the look curve, aim slowdown near a
    /// target, and how the screen is cut up between players. No engine types, so it is tested.
    /// </summary>
    public static class PadMath
    {
        /// <summary>Microsoft's recommended dead zones, as a fraction of full travel.</summary>
        public const float LeftDead = 0.24f, RightDead = 0.265f;

        /// <summary>
        /// A stick with its dead zone taken out as a circle: nothing inside it, then a smooth start
        /// from zero at its edge up to one at the rim, direction unchanged.
        /// </summary>
        public static void Stick(short rawX, short rawY, float dead, out float x, out float y)
        {
            float fx = MathX.Clamp(rawX / 32767f, -1f, 1f), fy = MathX.Clamp(rawY / 32767f, -1f, 1f);
            float m = (float)Math.Sqrt(fx * fx + fy * fy);
            if (m <= dead) { x = 0f; y = 0f; return; }
            float scaled = (Math.Min(m, 1f) - dead) / (1f - dead);
            x = fx / m * scaled;
            y = fy / m * scaled;
        }

        /// <summary>A trigger from 0 to 1, with the first slack ignored.</summary>
        public static float Trigger(byte raw)
        {
            const float slack = 30f;
            return raw <= slack ? 0f : (raw - slack) / (255f - slack);
        }

        /// <summary>
        /// Look speed for a stick position: gentle around the centre for small corrections, the full
        /// turn only near the rim. Odd and rising all the way, so nothing ever turns backwards.
        /// </summary>
        public static float LookCurve(float v)
        {
            float a = Math.Abs(v);
            float shaped = 0.3f * a + 0.7f * a * a * a;
            return v < 0f ? -shaped : shaped;
        }

        /// <summary>Extra turn speed after the stick has been held at the rim for a while (a quick 180).</summary>
        public static float RimBoost(float secondsAtRim)
        {
            return 1f + 0.6f * MathX.Clamp01((secondsAtRim - 0.15f) / 0.35f);
        }

        /// <summary>
        /// Looking with keys: a tap turns gently (small corrections), a key held down speeds up to the
        /// full turn within half a second. Never below 0.35, never above 1.
        /// </summary>
        public static float KeyTurnRamp(float secondsHeld)
        {
            return 0.35f + 0.65f * MathX.Clamp01(secondsHeld / 0.45f);
        }

        /// <summary>
        /// Aim slowdown: the turn speed factor when the crosshair is <paramref name="degreesOff"/> from
        /// a target. Full speed outside the bubble, down to <paramref name="floor"/> on the target.
        /// </summary>
        public static float AssistSlowdown(float degreesOff, float bubbleDegrees, float floor)
        {
            if (bubbleDegrees <= 0f || degreesOff >= bubbleDegrees) return 1f;
            return MathX.Lerp(floor, 1f, degreesOff / bubbleDegrees);
        }

        /// <summary>
        /// The part of the screen player <paramref name="index"/> (0 is player one) gets, as fractions
        /// with y going up from the bottom. Two players share the screen side by side or stacked;
        /// three and four take a quarter each.
        /// </summary>
        public static void ViewRect(int players, bool stacked, int index, out float x, out float y, out float w, out float h)
        {
            if (players <= 1) { x = 0f; y = 0f; w = 1f; h = 1f; return; }
            if (players == 2)
            {
                if (stacked) { x = 0f; w = 1f; h = 0.5f; y = index == 0 ? 0.5f : 0f; }
                else { y = 0f; h = 1f; w = 0.5f; x = index == 0 ? 0f : 0.5f; }
                return;
            }
            w = 0.5f;
            h = 0.5f;
            x = (index & 1) == 0 ? 0f : 0.5f;
            y = index < 2 ? 0.5f : 0f;
        }
    }
}
