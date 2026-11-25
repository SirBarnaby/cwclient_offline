namespace CW.Bots.Core
{
    /// <summary>One stretch of a duel: strafe one way (-1 left, 1 right) or stand (0) for a while.</summary>
    public struct Beat
    {
        public int Dir;
        public float Length;
        /// <summary>A short tap that sets up the next strafe going the same way again.</summary>
        public bool Fake;
    }

    /// <summary>
    /// The left-right dance of a gunfight. A metronome is easy to read, so the timing is uneven:
    /// each beat's length is drawn from a log-normal spread. New players strafe in long lines and
    /// often just stand; good players change direction quickly, at uneven moments, and now and then
    /// tap the other way without committing so the next strafe is not where it was expected.
    /// </summary>
    public sealed class DuelRhythm
    {
        public const float MinBeat = 0.12f;
        public const float MaxBeat = 2.2f;

        private Beat _beat;
        private float _until = -1f;
        private bool _afterFake;

        public Beat Current { get { return _beat; } }

        public void Reset() { _until = -1f; _afterFake = false; _beat = new Beat(); }

        /// <summary>The direction to strafe right now; rolls the next beat when this one is over.</summary>
        public int Tick(Rng rng, float skill, float now)
        {
            if (now >= _until)
            {
                _beat = Next(rng, skill, _beat.Dir, _afterFake);
                _afterFake = _beat.Fake;
                _until = now + _beat.Length;
            }
            return _beat.Dir;
        }

        public static Beat Next(Rng rng, float skill, int lastDir, bool afterFake)
        {
            float s = MathX.Clamp01(skill);
            var b = new Beat();

            if (!afterFake && rng.Chance(MathX.Lerp(0.25f, 0.03f, s)))
            {
                b.Dir = 0;
                b.Length = MathX.Clamp(rng.LogNormal(MathX.Lerp(0.9f, 0.25f, s), 0.35f), MinBeat, 1.6f);
                return b;
            }

            int flip = lastDir == 0 ? (rng.Chance(0.5f) ? -1 : 1) : -lastDir;
            // After a fake the strafe goes back the way it was going before the tap.
            b.Dir = flip;

            if (!afterFake && lastDir != 0 && rng.Chance(MathX.Lerp(0f, 0.2f, s)))
            {
                b.Fake = true;
                b.Length = rng.Range(MinBeat, 0.2f);
                return b;
            }

            float median = MathX.Lerp(1.15f, 0.36f, s);
            float sigma = MathX.Lerp(0.28f, 0.5f, s);
            b.Length = MathX.Clamp(rng.LogNormal(median, sigma), MinBeat, MaxBeat);
            return b;
        }
    }
}
