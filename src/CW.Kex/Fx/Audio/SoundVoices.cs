using System;
using UnityEngine;

namespace CW.Kex.Fx.Audio
{
    /// <summary>What a sound is, as far as the room and the loudness of the moment care.</summary>
    internal enum SoundKind
    {
        /// <summary>A placed sound nobody named: a fair share of reverb.</summary>
        Unknown,
        Gunshot,
        Explosion,
        /// <summary>Bullets striking things.</summary>
        Impact,
        /// <summary>A bullet passing close by.</summary>
        Whiz,
        /// <summary>Cries and death sounds.</summary>
        Voice,
        /// <summary>Footsteps, landing, crouching.</summary>
        Movement,
        /// <summary>Reloads, weapon changes, aiming, shell casings.</summary>
        Handling,
        /// <summary>Things that happen to you and the interface: no room, no muffling, never ducked.</summary>
        Plain,
        /// <summary>Loops of the place itself: wind, rain, distant hum.</summary>
        Ambient
    }

    /// <summary>
    /// How much of each kind of sound reaches the room, and how much each gives way when something
    /// loud happens. A footstep is a few tens of decibels under a rifle shot, so the room answers it
    /// far less; a hit marker or a menu click is not in the room at all.
    /// </summary>
    internal static class SoundKinds
    {
        // Share of the sound sent to the reverb.
        private static readonly float[] Sends = { 0.45f, 1f, 1.1f, 0.5f, 0.15f, 0.45f, 0.14f, 0.12f, 0f, 0f };

        // How far each kind gives way under a loud moment (0 never, 1 fully).
        private static readonly float[] Yields = { 0.7f, 0f, 0f, 0.5f, 0f, 0.3f, 0.5f, 0.6f, 0f, 1f };

        internal static float Send(SoundKind kind) { return Sends[(int)kind]; }

        internal static float Yield(SoundKind kind) { return Yields[(int)kind]; }
    }

    /// <summary>
    /// Sits on a sound's own object and hands the room its share of that one sound. Unity runs a
    /// sound's filters before it places the sound in space and sets its volume, so the share is
    /// scaled here by the sound's volume and by how far it is (the same fall-off Unity applies).
    /// Also lowers the sound itself while a loud moment lasts, when its kind gives way.
    /// </summary>
    internal sealed class KexVoice : MonoBehaviour
    {
        internal SoundKind Kind;

        private AudioSource _source;
        private volatile float _send;
        private volatile float _duck = 1f;
        private float _duckNow = 1f;

        private void Update()
        {
            if (_source == null) _source = GetComponent<AudioSource>();
            AudioSource s = _source;
            if (s == null || !s.isPlaying) { _send = 0f; _duck = 1f; return; }
            float share = SoundKinds.Send(Kind);
            if (share > 0f)
            {
                share *= s.volume;
                Transform ear = FxHost.Ear != null ? FxHost.Ear.transform : null;
                if (ear != null && Positioned(s)) share *= Falloff(s, Vector3.Distance(ear.position, transform.position));
            }
            _send = share;
            _duck = Loudness.Gain(Kind);
        }

        private void OnDisable()
        {
            _send = 0f;
            _duck = 1f;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            float duck = _duck;
            if (duck < 0.999f || _duckNow < 0.999f)
            {
                // Glide across the block, so a sudden duck does not click.
                int frames = data.Length / Math.Max(1, channels);
                float from = _duckNow, step = frames > 0 ? (duck - from) / frames : 0f;
                for (int f = 0; f < frames; f++)
                {
                    float g = from + step * f;
                    for (int c = 0; c < channels; c++) data[f * channels + c] *= g;
                }
                _duckNow = duck;
            }
            SoundBus.Add(data, channels, _send);
        }

        internal static bool Positioned(AudioSource s)
        {
#if TYPECHECK
            return s.spatialBlend > 0.5f;
#else
            return s.panLevel > 0.5f;
#endif
        }

        /// <summary>Unity's own distance fall-off for the source's roll-off mode.</summary>
        internal static float Falloff(AudioSource s, float distance)
        {
            float min = Mathf.Max(0.01f, s.minDistance), max = Mathf.Max(min, s.maxDistance);
            if (s.rolloffMode == AudioRolloffMode.Linear)
                return max <= min ? 1f : Mathf.Clamp01((max - distance) / (max - min));
            // Logarithmic (and custom curves, which the game does not use): 1/distance, held past the far end.
            return Mathf.Min(1f, min / Mathf.Clamp(distance, min, max));
        }

        /// <summary>Gives <paramref name="holder"/> a voice of <paramref name="kind"/>, or renames the one it has.</summary>
        internal static KexVoice On(GameObject holder, SoundKind kind)
        {
            if (holder == null) return null;
            var v = holder.GetComponent<KexVoice>() ?? holder.AddComponent<KexVoice>();
            v.Kind = kind;
            return v;
        }
    }

    /// <summary>
    /// The sound sent to the room, summed from every voice, block by block on the sound thread. The
    /// listener's reverb takes it in place of the full mix once voices are heard; until then (or if
    /// Unity hands voices blocks of another size) the reverb keeps hearing the full mix.
    /// </summary>
    internal static class SoundBus
    {
        private static readonly object Gate = new object();
        private static float[] _filling, _spare;
        private static int _channels;
        private static int _writes, _misfits;
        private static bool _misfitSaid;

        /// <summary>A voice adds its block, scaled by <paramref name="gain"/>.</summary>
        internal static void Add(float[] data, int channels, float gain)
        {
            if (gain <= 0.0001f || channels < 1) return;
            lock (Gate)
            {
                float[] bus = _filling;
                int bc = _channels;
                if (bus == null || bc < 1) return;
                int frames = data.Length / channels;
                if (frames * bc != bus.Length) { _misfits++; return; }
                _writes++;
                if (channels == bc)
                {
                    for (int i = 0; i < bus.Length; i++) bus[i] += data[i] * gain;
                }
                else
                {
                    float share = gain / channels;
                    for (int f = 0; f < frames; f++)
                    {
                        float sum = 0f;
                        for (int c = 0; c < channels; c++) sum += data[f * channels + c];
                        sum *= share;
                        for (int c = 0; c < bc; c++) bus[f * bc + c] += sum;
                    }
                }
            }
        }

        /// <summary>
        /// The listener takes what the voices summed since its last block and clears the bus for the
        /// next one. Null while the voices are not (yet) working: use the full mix then.
        /// </summary>
        internal static float[] Take(int length, int channels, bool wanted)
        {
            lock (Gate)
            {
                if (!wanted) { _filling = null; return null; }
                if (_filling == null || _filling.Length != length || _channels != channels)
                {
                    _filling = new float[length];
                    _spare = new float[length];
                    _channels = channels;
                    return null;
                }
                float[] full = _filling;
                Array.Clear(_spare, 0, _spare.Length);
                _filling = _spare;
                _spare = full;

                if (_misfits > 200 && _misfits > _writes)
                {
                    if (!_misfitSaid) { _misfitSaid = true; Misfit = true; }
                    return null;
                }
                return _writes > 0 ? full : null;
            }
        }

        /// <summary>Voices were handed blocks of another size than the listener: the reverb hears the full mix.</summary>
        internal static volatile bool Misfit;
    }
}
