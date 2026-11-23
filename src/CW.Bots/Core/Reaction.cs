namespace CW.Bots.Core
{
    public struct Sighting
    {
        public float Distance;
        public float Eccentricity;
        public float HalfFov;
        public bool TargetMoving;
        public bool TargetFiring;
        public bool TargetCrouchedStill;
        public bool Expected;
        public bool SelfBusy;
    }

    /// <summary>
    /// Time from an enemy becoming visible to the bot knowing it is there. Log-normal around the
    /// skill's median (human visual reaction is right-skewed), slower in peripheral vision and at
    /// range, faster for muzzle flashes and for an angle the bot was already holding.
    /// </summary>
    public static class Reaction
    {
        public static float Roll(Rng rng, SkillProfile s, Sighting w, float moodScale)
        {
            float t = rng.LogNormal(s.ReactionMedian, s.ReactionSpread);

            if (w.Distance > 20f) t *= 1f + MathX.Clamp01((w.Distance - 20f) / 90f) * 0.7f;

            float ecc = w.HalfFov > 1f ? MathX.Clamp01(w.Eccentricity / w.HalfFov) : 0f;
            t *= 1f + ecc * ecc * 1.1f;

            if (w.TargetFiring) t *= 0.7f;
            else if (w.TargetMoving) t *= 0.88f;
            else if (w.TargetCrouchedStill) t *= 1.3f;

            if (w.Expected) t *= 0.72f;
            if (w.SelfBusy) t *= 1.15f;
            return MathX.Clamp(t * moodScale, 0.09f, 2.5f);
        }
    }
}
