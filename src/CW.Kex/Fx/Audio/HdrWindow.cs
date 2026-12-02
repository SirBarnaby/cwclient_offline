using System;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// The loudness window of an HDR mix, the way Battlefield's Frostbite engine does it: the ear
    /// hears about <see cref="Range"/> decibels at a time, and the top of that window follows the
    /// loudest thing heard. A shot lifts the top at once, so everything more than the range below
    /// it (the wind, birds, footsteps, distant voices) falls out of the bottom of the window and is
    /// gone; then the top sinks back at an even rate in decibels and the quiet world fades in again
    /// over two to three seconds. A louder bang lifts the top higher and so takes longer to come
    /// back from. Many guns firing at once lift the top further (their sound adds up), so a heavy
    /// firefight keeps the window high: what is left is a choir of guns.
    ///
    /// Levels are rough sound pressure levels in dB at the ear (a rifle is about 140 dB at the
    /// shooter's ear, a footstep a metre away about 70). No Unity here, so it can be tested alone.
    /// </summary>
    internal sealed class HdrWindow
    {
        /// <summary>Where the top rests when nothing loud is heard (a quiet map with footsteps nearby).</summary>
        internal const float Rest = 76f;

        /// <summary>How many decibels below the top are still heard untouched, by default.</summary>
        internal const float DefaultRange = 42f;

        /// <summary>How many decibels below the top are still heard untouched (the setting).</summary>
        internal float Range { get; private set; } = DefaultRange;

        /// <summary>A narrower window drops more of the quiet world after every shot (20 to 60 dB).</summary>
        internal void SetRange(float db)
        {
            Range = Math.Max(20f, Math.Min(60f, db));
        }

        /// <summary>Half width of the soft edge at the bottom of the window, in dB.</summary>
        internal const float Knee = 6f;

        /// <summary>How long the top stays where a bang put it before it starts to sink.</summary>
        internal const float Hold = 0.12f;

        /// <summary>A rifle shot at the ear (140 dB) brings the window up this far above where footsteps start to drop.</summary>
        internal const float RifleSpan = 32f;

        // Shots counted for the density of gunfire fade with this time constant (seconds).
        private const float RateTime = 1.5f;
        // Shots more than this far under the top at the moment they are heard do not count as part of the firefight.
        private const float RateFloor = 12f;
        // The most a dense firefight lifts the top, in dB.
        private const float MaxBoost = 9f;

        private float _top = Rest, _hold, _rate, _boost;

        /// <summary>Decibels per second the top sinks by: the rifle span over the recovery time.</summary>
        internal float ReleasePerSecond { get; private set; } = RifleSpan / 2.5f;

        /// <summary>Seconds from a rifle shot at the ear until the quiet world is back.</summary>
        internal void SetRecovery(float seconds)
        {
            ReleasePerSecond = RifleSpan / Math.Max(0.3f, seconds);
        }

        /// <summary>The top of the window now, dense gunfire included.</summary>
        internal float Top => _top + _boost;

        /// <summary>How much dense gunfire lifts the top: about 10 log10 of shots per second over two.</summary>
        internal float Boost => _boost;

        private void Rated()
        {
            _boost = _rate <= 2f ? 0f : Math.Min(MaxBoost, 10f * (float)Math.Log10(_rate / 2f));
        }

        /// <summary>Shots per second heard lately (each shot counts as one and fades out).</summary>
        internal float Rate => _rate;

        /// <summary>A gunshot or a blast of <paramref name="level"/> dB reached the ear; it counts toward how dense the firefight is.</summary>
        internal void Push(float level)
        {
            if (level >= _top - RateFloor)
            {
                _rate += 1f / RateTime;
                Rated();
            }
            if (level > _top) _top = level;
            if (level >= _top - 1f) _hold = Hold;
        }

        /// <summary>Moves the window on by <paramref name="dt"/> seconds.</summary>
        internal void Step(float dt)
        {
            if (dt <= 0f) return;
            _rate *= (float)Math.Exp(-dt / RateTime);
            if (_rate < 0.01f) _rate = 0f;
            Rated();
            if (_hold > 0f)
            {
                _hold -= dt;
                if (_hold > 0f) return;
                dt = -_hold;
                _hold = 0f;
            }
            _top = Math.Max(Rest, _top - ReleasePerSecond * dt);
        }

        /// <summary>
        /// How many dB a sound of <paramref name="level"/> is lowered by now (0 inside the window),
        /// scaled by <paramref name="strength"/> (0 to 1) and never more than <paramref name="most"/>.
        /// </summary>
        internal float Cut(float level, float strength, float most)
        {
            if (strength <= 0f || most <= 0f) return 0f;
            float under = Top - Range - level;
            if (under <= -Knee) return 0f;
            // A soft edge: a sound just at the bottom of the window is lowered a little, not switched off.
            float cut = under < Knee ? (under + Knee) * (under + Knee) / (4f * Knee) : under;
            // Past full strength (up to 2) every cut, and each kind's floor, goes deeper in step.
            return Math.Min(most, cut) * strength;
        }

        /// <summary>Back to a quiet world (a new match).</summary>
        internal void Reset()
        {
            _top = Rest;
            _hold = 0f;
            _rate = 0f;
            _boost = 0f;
        }
    }
}
