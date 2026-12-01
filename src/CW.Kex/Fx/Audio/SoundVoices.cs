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
    /// Also lowers and dulls the sound while a loud moment lasts, when its kind gives way, and
    /// carries gunfire and blasts far: loud a long way off, losing their highs to the air.
    /// </summary>
    internal sealed class KexVoice : MonoBehaviour
    {
        internal SoundKind Kind;

        private AudioSource _source;
        private volatile float _send;
        private volatile float _gain = 1f;
        // Low-pass coefficient per sample (1 lets everything through).
        private volatile float _pass = 1f;
        private float _gainNow = 1f, _passNow = 1f;
        private float _l1, _l2, _r1, _r2;
        // The distances the game gave the sound, and the far end this voice set in their place.
        private float _gameMin = -1f, _gameMax = -1f, _setMax = -1f;
        private static int _rate;

        private void Update()
        {
            if (_source == null) _source = GetComponent<AudioSource>();
            AudioSource s = _source;
            if (s == null || !s.isPlaying) { _send = 0f; _gain = 1f; _pass = 1f; return; }
            if (_rate <= 0) _rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;

            Transform ear = FxHost.Ear != null ? FxHost.Ear.transform : null;
            bool placed = ear != null && Positioned(s);
            float distance = placed ? Vector3.Distance(ear.position, transform.position) : 0f;
            bool own = !placed || distance < 2f;

            float far = 1f, roomFar = 1f, cutoff = 22050f;
            if (placed && Carries(Kind) && FarSound.On)
            {
                Carry(s);
                float wanted = FarSound.Gain(Kind, distance, _gameMin, _gameMax);
                float unity = Falloff(s, distance);
                far = unity > 0.0001f ? Mathf.Min(wanted / unity, 6f) : 0f;
                // The room keeps more of a far shot than the straight path does: far gunfire is mostly echo.
                roomFar = wanted > 0.0001f ? Mathf.Min(Mathf.Pow(wanted, -0.35f), 3f) : 0f;
                cutoff = FarSound.Cutoff(Kind, distance, _gameMin);
            }
            else if (_setMax > 0f && !Carries(Kind))
            {
                Restore(s);
            }

            float share = SoundKinds.Send(Kind);
            if (share > 0f)
            {
                share *= s.volume * roomFar;
                if (placed) share *= Falloff(s, distance);
            }
            _send = share;

            float yield = Loudness.YieldOf(Kind, own);
            _gain = far * Loudness.Gain(yield);
            cutoff = Mathf.Min(cutoff, Loudness.Cutoff(yield));
            _pass = cutoff >= 20000f ? 1f : 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / _rate);
        }

        internal static bool Carries(SoundKind kind) { return kind == SoundKind.Gunshot || kind == SoundKind.Explosion; }

        /// <summary>
        /// Hands the sound's distance fall-off to this voice: Unity's own stays 1/distance all the way
        /// out, and the voice shapes it from there. The game's distances are kept for the shape.
        /// </summary>
        private void Carry(AudioSource s)
        {
            if (_setMax > 0f && Mathf.Approximately(s.maxDistance, _setMax) && s.rolloffMode == AudioRolloffMode.Logarithmic) return;
            // The game set (or set again) its own distances.
            _gameMin = Mathf.Max(1f, s.minDistance);
            _gameMax = Mathf.Max(_gameMin + 1f, s.maxDistance);
            _setMax = FarSound.Reach(Kind, _gameMin, _gameMax);
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.maxDistance = _setMax;
        }

        private void Restore(AudioSource s)
        {
            if (_gameMax > 0f && Mathf.Approximately(s.maxDistance, _setMax)) s.maxDistance = _gameMax;
            _setMax = -1f;
        }

        private void OnDisable()
        {
            _send = 0f;
            _gain = 1f;
            _pass = 1f;
            _l1 = _l2 = _r1 = _r2 = 0f;
            // Pooled: the next sound on this object sets its own distances.
            if (_source != null && _setMax > 0f) Restore(_source);
            _gameMin = _gameMax = -1f;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            int ch = Math.Max(1, channels);
            int frames = data.Length / ch;
            float gain = _gain, pass = _pass;
            if (pass < 0.999f || _passNow < 0.999f)
            {
                // Two gentle poles: the air and a stunned ear take the highs off smoothly.
                float from = _passNow, step = frames > 0 ? (pass - from) / frames : 0f;
                float l1 = _l1, l2 = _l2, r1 = _r1, r2 = _r2;
                for (int f = 0; f < frames; f++)
                {
                    float a = from + step * f;
                    int i = f * ch;
                    l1 += a * (data[i] - l1);
                    l2 += a * (l1 - l2);
                    data[i] = l2;
                    if (ch > 1)
                    {
                        r1 += a * (data[i + 1] - r1);
                        r2 += a * (r1 - r2);
                        data[i + 1] = r2;
                    }
                }
                _l1 = l1; _l2 = l2; _r1 = r1; _r2 = r2;
                _passNow = pass;
            }
            if (Mathf.Abs(gain - 1f) > 0.001f || Mathf.Abs(_gainNow - 1f) > 0.001f)
            {
                // Glide across the block, so a sudden change does not click.
                float from = _gainNow, step = frames > 0 ? (gain - from) / frames : 0f;
                for (int f = 0; f < frames; f++)
                {
                    float g = from + step * f;
                    for (int c = 0; c < ch; c++) data[f * ch + c] *= g;
                }
                _gainNow = gain;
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
