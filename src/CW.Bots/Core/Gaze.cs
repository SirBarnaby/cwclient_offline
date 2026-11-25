using System;

namespace CW.Bots.Core
{
    /// <summary>
    /// Where the eyes rest when there is nothing to shoot at. Pitch is in degrees, positive = down.
    ///
    /// People carry the crosshair near head height: a new player lets it sag a few degrees, a good
    /// one keeps it level. Nobody walks around staring at the floor, so the resting view is capped at
    /// <see cref="MaxRestPitch"/> below level on flat ground. Slopes and stairs tilt the view with
    /// the ground, because the thing being looked at (head height further along the route) moves.
    /// </summary>
    public static class Gaze
    {
        /// <summary>Lowest resting view on flat ground, in degrees below level.</summary>
        public const float MaxRestPitch = 5f;
        private const float MinRestPitch = -2f;
        private const float MaxSlopePitch = 35f;

        /// <summary>A person's own small offset, kept for a life.</summary>
        public static float RollBias(Rng rng)
        {
            return MathX.Clamp(rng.Gauss(0f, 0.8f), -1.5f, 1.5f);
        }

        /// <summary>Resting pitch on flat ground.</summary>
        public static float RestPitch(float crosshairPlacement, float bias)
        {
            float sag = MathX.Lerp(3.2f, 0.3f, crosshairPlacement);
            return MathX.Clamp(sag + bias, MinRestPitch, MaxRestPitch);
        }

        /// <summary>
        /// Resting pitch while travelling toward a point <paramref name="run"/> metres ahead that is
        /// <paramref name="rise"/> metres higher (negative = lower) than where the bot stands.
        /// </summary>
        public static float TravelPitch(float rest, float rise, float run)
        {
            if (Math.Abs(rise) < 0.35f || run < 0.5f) return rest;
            float slope = -(float)(Math.Atan2(rise, run) * 180.0 / Math.PI);
            return MathX.Clamp(rest + slope * 0.85f, -MaxSlopePitch, MaxSlopePitch);
        }
    }
}
