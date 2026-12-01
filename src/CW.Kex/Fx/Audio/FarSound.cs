using UnityEngine;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// How gunfire and blasts carry. A rifle shot is around 160 dB at the muzzle: a few hundred
    /// metres off it is still a hard crack, but the air has taken its highs, so what arrives is a
    /// dull thump with a long echo. The game let a shot fade out at the gun's hearing radius; here
    /// it loses about 4 dB for each doubling of distance (a real shot loses 6, but a game's mix has
    /// to fit 160 dB into what a speaker plays), keeps sounding to several times that radius, and
    /// is low-passed by the distance it travelled.
    /// </summary>
    internal static class FarSound
    {
        internal static bool On => KexConfig.FarGunfire == null || KexConfig.FarGunfire.Value;

        /// <summary>How far the sound is heard at all, in metres, from the game's own distances.</summary>
        internal static float Reach(SoundKind kind, float min, float max)
        {
            return kind == SoundKind.Explosion ? Mathf.Max(max * 4f, 650f) : Mathf.Max(max * 3.5f, 450f);
        }

        /// <summary>Loudness (0 to 1) at <paramref name="distance"/>; full inside the game's near distance.</summary>
        internal static float Gain(SoundKind kind, float distance, float min, float max)
        {
            if (distance <= min) return 1f;
            float exponent = kind == SoundKind.Explosion ? 0.62f : 0.72f;
            float g = Mathf.Pow(min / distance, exponent);
            float reach = Reach(kind, min, max);
            float edge = Mathf.Clamp01((reach - distance) / (reach * 0.35f));
            return g * edge * edge * (3f - 2f * edge);
        }

        /// <summary>The highest frequency (Hz) the air leaves of the sound after <paramref name="distance"/>.</summary>
        internal static float Cutoff(SoundKind kind, float distance, float min)
        {
            if (distance <= min) return 22050f;
            float power = kind == SoundKind.Explosion ? 0.85f : 0.95f;
            return Mathf.Clamp(20000f * Mathf.Pow(min / distance, power), 650f, 22050f);
        }
    }
}
