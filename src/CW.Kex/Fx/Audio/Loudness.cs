using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// Loud moments. A shot or a blast close by takes over the ear for a moment: the storm, the rain,
    /// the hum of the place and the small sounds around you drop away at once and come back over about
    /// a second, the way a game mixer with a high dynamic range (or a real ear) handles it.
    /// Gunfire, blasts, passing bullets and what happens to you are never lowered.
    /// </summary>
    internal static class Loudness
    {
        /// <summary>Deepest drop at the strongest setting: about 14 dB.</summary>
        private const float Depth = 0.8f;
        private const float Hold = 0.12f, Release = 0.55f;

        private static float _level, _holdUntil, _lastTick;
        private static volatile float _duck = 1f;

        private sealed class Loop
        {
            public AudioSource Source;
            public float Base, Applied;
        }

        private static readonly List<Loop> Loops = new List<Loop>();
        private static readonly Dictionary<int, Loop> LoopById = new Dictionary<int, Loop>();

        /// <summary>How much of a sound of <paramref name="kind"/> is let through right now (0 to 1).</summary>
        internal static float Gain(SoundKind kind)
        {
            return 1f - (1f - _duck) * SoundKinds.Yield(kind);
        }

        /// <summary>Something loud reached the ear: 1 is your own rifle, more for a blast next to you.</summary>
        internal static void Hit(float amount)
        {
            if (amount <= 0f) return;
            if (amount > _level) _level = Mathf.Min(1.3f, amount);
            _holdUntil = Time.realtimeSinceStartup + Hold;
        }

        /// <summary>A shot at <paramref name="at"/>; <paramref name="own"/> for the player's own gun.</summary>
        internal static void Gunshot(Vector3 at, bool own)
        {
            if (own) { Hit(1f); return; }
            float d = EarDistance(at);
            if (d >= 0f) Hit(Mathf.Clamp01(1f - d / 45f) * 0.9f);
        }

        internal static void Explosion(Vector3 at)
        {
            float d = EarDistance(at);
            if (d >= 0f) Hit(Mathf.Clamp01(1f - d / 80f) * 1.3f);
        }

        private static float EarDistance(Vector3 at)
        {
            return FxHost.Ear != null ? Vector3.Distance(at, FxHost.Ear.transform.position) : -1f;
        }

        /// <summary>A loop of the place (wind, rain, ambience) gives way under loud moments from now on.</summary>
        internal static void Ambient(AudioSource source)
        {
            if (source == null) return;
            int id = source.GetInstanceID();
            Loop l;
            if (LoopById.TryGetValue(id, out l) && l.Source == source) return;
            l = new Loop { Source = source, Base = source.volume, Applied = source.volume };
            LoopById[id] = l;
            Loops.Add(l);
        }

        internal static void Tick()
        {
            float strength = FxHost.InMatch ? Mathf.Clamp01(KexConfig.AudioHdr.Value) : 0f;
            float now = Time.realtimeSinceStartup;
            float dt = Mathf.Clamp(now - _lastTick, 0f, 0.25f);
            _lastTick = now;
            if (now > _holdUntil) _level *= Mathf.Exp(-dt / Release);
            if (_level < 0.002f) _level = 0f;
            _duck = 1f - Depth * strength * Mathf.Clamp01(_level);

            float loopGain = Gain(SoundKind.Ambient);
            for (int i = Loops.Count - 1; i >= 0; i--)
            {
                Loop l = Loops[i];
                if (l.Source == null) { Loops.RemoveAt(i); continue; }
                // Someone else set the volume since (the game's settings, the weather): that is the new level.
                if (Mathf.Abs(l.Source.volume - l.Applied) > 0.0005f) l.Base = l.Source.volume;
                l.Applied = l.Base * loopGain;
                l.Source.volume = l.Applied;
            }
            if (LoopById.Count > Loops.Count + 32) Rebuild();
        }

        private static void Rebuild()
        {
            LoopById.Clear();
            for (int i = 0; i < Loops.Count; i++) LoopById[Loops[i].Source.GetInstanceID()] = Loops[i];
        }
    }
}
