using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// Loud moments. A shot or a blast close by takes over the ear: right after the bang everything
    /// quieter drops away and goes dull, then comes back over one to two seconds, the way a game
    /// mixer with a high dynamic range (or a real ear) recovers. The drop comes back evenly in
    /// decibels, so the return is heard as a slope and not a snap. Your own gun and blasts are never
    /// lowered, nor bullets passing you and what happens to you; other people's gunfire gives way a
    /// little, so your own shooting stands over a firefight further off.
    /// </summary>
    internal static class Loudness
    {
        /// <summary>Deepest drop at the strongest setting, in decibels.</summary>
        private const float DepthDb = 18f;
        private const float Hold = 0.08f;
        /// <summary>Seconds from a full-strength moment back to nothing (a blast next to you runs longer).</summary>
        private const float Recover = 1.6f;

        private static float _level, _holdUntil, _lastTick;
        private static volatile float _depth;

        private sealed class Loop
        {
            public AudioSource Source;
            public float Base, Applied;
        }

        private static readonly List<Loop> Loops = new List<Loop>();
        private static readonly Dictionary<int, Loop> LoopById = new Dictionary<int, Loop>();

        /// <summary>How far a sound of <paramref name="kind"/> gives way (0 never, 1 fully); <paramref name="own"/>: at the ear.</summary>
        internal static float YieldOf(SoundKind kind, bool own)
        {
            if (kind == SoundKind.Gunshot) return own ? 0f : 0.45f;
            return SoundKinds.Yield(kind);
        }

        /// <summary>How much of a sound that gives way by <paramref name="yield"/> is let through now (0 to 1).</summary>
        internal static float Gain(float yield)
        {
            float d = _depth * yield;
            return d <= 0.0001f ? 1f : Mathf.Pow(10f, -DepthDb * d / 20f);
        }

        internal static float Gain(SoundKind kind) { return Gain(YieldOf(kind, false)); }

        /// <summary>The highest frequency (Hz) a stunned ear hears of a sound that gives way by <paramref name="yield"/>.</summary>
        internal static float Cutoff(float yield)
        {
            float d = Mathf.Clamp01(_depth * yield);
            if (d <= 0.02f) return 22050f;
            // Glides on a log scale from full range down to about 1.8 kHz at the deepest.
            return Mathf.Exp(Mathf.Lerp(Mathf.Log(22050f), Mathf.Log(1800f), d * d));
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
            if (own) { Hit(0.85f); return; }
            float d = EarDistance(at);
            if (d >= 0f) Hit(Near(d, 3f, 0.9f));
        }

        internal static void Explosion(Vector3 at)
        {
            float d = EarDistance(at);
            if (d >= 0f) Hit(Near(d, 6f, 1.3f));
        }

        /// <summary>How hard a bang <paramref name="d"/> metres off hits: full within <paramref name="close"/>, nothing below a third of it.</summary>
        internal static float Near(float d, float close, float full)
        {
            float heard = Mathf.Sqrt(close / Mathf.Max(d, close));
            return Mathf.Clamp01((heard - 0.3f) / 0.7f) * full;
        }

        private static float EarDistance(Vector3 at)
        {
            return FxHost.Ear != null ? Vector3.Distance(at, FxHost.Ear.transform.position) : -1f;
        }

        /// <summary>Steps the moment: hold, then an even return in decibels (testable without Unity's clock).</summary>
        internal static float Step(float level, float dt, bool holding)
        {
            if (holding || level <= 0f) return level;
            // Stronger moments take longer to come back from: 1.6 s for a rifle, about 2 s for a blast.
            float span = Recover * (0.75f + 0.25f * Mathf.Max(level, 1f));
            level -= dt / span;
            return level < 0.002f ? 0f : level;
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
            _level = Step(_level, dt, now <= _holdUntil);
            _depth = strength * Mathf.Clamp(_level, 0f, 1.3f);

            float loopGain = Gain(SoundKinds.Yield(SoundKind.Ambient));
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
