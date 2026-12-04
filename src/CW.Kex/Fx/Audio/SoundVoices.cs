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
    /// How much of each kind of sound reaches the room. A footstep is a few tens of decibels under a
    /// rifle shot, so the room answers it far less; a hit marker or a menu click is not in the room
    /// at all. (How far each kind gives way to a loud moment is <see cref="Loudness"/>'s business.)
    /// </summary>
    internal static class SoundKinds
    {
        // Share of the sound sent to the reverb.
        private static readonly float[] Sends = { 0.45f, 1f, 1.1f, 0.5f, 0.15f, 0.45f, 0.14f, 0.12f, 0f, 0f };

        internal static float Send(SoundKind kind) { return Sends[(int)kind]; }
    }

    /// <summary>
    /// Sits on a sound's own object and does four things with that one sound. It lowers it while a
    /// loud moment lasts (audio HDR, through the sound's volume, see <see cref="Loudness"/>) and
    /// dulls it as it drops. It carries gunfire and blasts far: loud a long way off, losing their
    /// highs to the air. It hands the room its share for the reverb. And it scatters gunfire and
    /// blasts into the <see cref="Echoes"/> line, so they come back off the land around you.
    /// </summary>
    internal sealed class KexVoice : MonoBehaviour
    {
        internal SoundKind Kind;

        /// <summary>A gunshot through a suppressor (quieter in the loudness of the moment).</summary>
        internal bool Silenced;

        private AudioSource _source;
        private readonly HeldVolume _volume = new HeldVolume();
        private volatile float _send;
        private volatile float _gain = 1f;
        // Low-pass coefficient per sample (1 lets everything through).
        private volatile float _pass = 1f;
        private float _gainNow = 1f, _passNow = 1f;
        private float _l1, _l2, _r1, _r2;
        // The distances the game gave the sound, and the far end this voice set in their place.
        private float _gameMin = -1f, _gameMax = -1f, _setMax = -1f;
        private static int _rate;

        // What the sound playing now is, to tell when the next one starts on this (pooled) object.
        private AudioClip _clip;
        private float _clipTime;
        private bool _wasPlaying;

        // Echoes of the sound playing now: the plan and how much of the raw block goes in (sound thread).
        private volatile EchoPlan _echo;
        private volatile float _echoScale;
        private float[] _mono;
        private float _e1, _e2;

        // The first blocks of a gunshot, to learn where Unity's volume comes in (see VoiceStats).
        private volatile int _onsetBlocks = -1;
        private volatile float _onsetPeak;
        private float _onsetFalloffDb;

        private void Update()
        {
            if (_source == null) _source = GetComponent<AudioSource>();
            AudioSource s = _source;
            if (s == null || !s.isPlaying)
            {
                _send = 0f; _gain = 1f; _pass = 1f; _echo = null; _wasPlaying = false;
                return;
            }
            int rate = Rate();

            Transform ear = FxHost.Ear != null ? FxHost.Ear.transform : null;
            bool placed = ear != null && Positioned(s);
            float distance = placed ? Vector3.Distance(ear.position, transform.position) : 0f;
            bool own = !placed || distance < 2f;
            if (!_wasPlaying || s.clip != _clip || s.time < _clipTime - 0.05f) Begin();
            _clipTime = s.time;
            CountOnset(s, placed, distance);

            float far = 1f, roomFar = 1f, cutoff = 22050f;
            bool carried = placed && Carries(Kind) && FarSound.On;
            if (carried) Carry(s);
            else if (_setMax > 0f && !Carries(Kind)) Restore(s);
            // Unity's own fall-off, once the far end is set.
            float unityFalloff = placed ? Falloff(s, distance) : 1f;
            if (carried)
            {
                float wanted = FarSound.Gain(Kind, distance, _gameMin, _gameMax);
                far = unityFalloff > 0.0001f ? Mathf.Min(wanted / unityFalloff, 6f) : 0f;
                // The room keeps more of a far shot than the straight path does: far gunfire is mostly echo.
                roomFar = wanted > 0.0001f ? Mathf.Min(Mathf.Pow(wanted, -0.35f), 3f) : 0f;
                cutoff = FarSound.Cutoff(Kind, distance, _gameMin);
            }

            // Audio HDR: lowered through the volume only (works even where Unity never runs this filter).
            // It never dulls: a quieter world stays clear, the grenade's muffle is the game's alone.
            Loudness.Lower(_volume, s, Kind, distance, own, Silenced);

            // What reaches the filter: the raw sound, or (where Unity applies volume and distance first) the heard one.
            bool post = VoiceStats.PostVolume;
            float share = SoundKinds.Send(Kind);
            if (share > 0f) share *= roomFar * (post ? 1f : s.volume * unityFalloff);
            _send = share;
            _echoScale = post ? 1f / Mathf.Max(unityFalloff, 0.02f) : s.volume;

            _gain = far;
            _pass = OnePole(cutoff, rate);
        }

        /// <summary>Coefficient per sample of a one-pole low-pass at <paramref name="cutoff"/> Hz (1 lets everything through).</summary>
        internal static float OnePole(float cutoff, int rate)
        {
            return cutoff >= 20000f ? 1f : 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / rate);
        }

        /// <summary>
        /// A new sound starts on this object: its echoes are planned now. Called by the sound naming
        /// as soon as the game's call has started it, so the echoes catch the very first block.
        /// </summary>
        internal void Begin()
        {
            if (_source == null) _source = GetComponent<AudioSource>();
            AudioSource s = _source;
            _wasPlaying = s != null && s.isPlaying;
            _clip = s != null ? s.clip : null;
            _clipTime = s != null ? s.time : 0f;
            _e1 = _e2 = 0f;
            _onsetBlocks = Kind == SoundKind.Gunshot ? 0 : -1;
            _onsetPeak = 0f;
            if (s == null || !Carries(Kind))
            {
                _echo = null;
                return;
            }
            // The game's own distances: kept from before if this voice still has the sound carried, else as the game just set them.
            bool carried = _setMax > 0f && Mathf.Approximately(s.maxDistance, _setMax);
            float min = carried ? _gameMin : Mathf.Max(1f, s.minDistance);
            float max = carried ? _gameMax : Mathf.Max(min + 1f, s.maxDistance);
            Vector3 from = Positioned(s) ? transform.position : FxHost.Ear.transform.position;
            _echo = Echoes.Plan(from, Kind, min, max, Rate());
            if (_echo != null) VoiceStats.Echo();
        }

        /// <summary>Hands the first blocks' peak of a gunshot to <see cref="VoiceStats"/> once they are in.</summary>
        private void CountOnset(AudioSource s, bool placed, float distance)
        {
            if (_onsetBlocks == 0) _onsetFalloffDb = VoiceStats.Db(placed ? Falloff(s, distance) : 1f);
            if (_onsetBlocks < 4) return;
            _onsetBlocks = -1;
            VoiceStats.Gunshot(VoiceStats.Db(_onsetPeak), _onsetFalloffDb);
        }

        /// <summary>The mixer's sample rate, asked once.</summary>
        private static int Rate()
        {
            if (_rate <= 0) _rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;
            return _rate;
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
            _echo = null;
            _wasPlaying = false;
            _l1 = _l2 = _r1 = _r2 = 0f;
            // Pooled: the next sound on this object sets its own distances and volume.
            if (_source != null && _setMax > 0f) Restore(_source);
            _volume.Release(_source);
            _gameMin = _gameMax = -1f;
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            int ch = Math.Max(1, channels);
            int frames = data.Length / ch;
            VoiceStats.Block();
            if (_onsetBlocks >= 0 && _onsetBlocks < 4)
            {
                _onsetPeak = Math.Max(_onsetPeak, Peak(data));
                _onsetBlocks++;
            }
            EchoPlan echo = _echo;
            if (echo != null) Scatter(data, ch, frames, echo);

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

        /// <summary>The raw block, folded to mono, dulled by the long way round and sent off to come back as echoes.</summary>
        private void Scatter(float[] data, int ch, int frames, EchoPlan echo)
        {
            if (Echoes.Gain <= 0f) return;
            if (_mono == null || _mono.Length < frames) _mono = new float[frames];
            float scale = _echoScale / ch, a = echo.Pass, e1 = _e1, e2 = _e2, peak = 0f;
            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                for (int c = 0; c < ch; c++) sum += data[f * ch + c];
                e1 += a * (sum * scale - e1);
                e2 += a * (e1 - e2);
                _mono[f] = e2;
                float m = Math.Abs(e2);
                if (m > peak) peak = m;
            }
            _e1 = e1;
            _e2 = e2;
            // The silent tail of a clip has nothing to echo (about -70 dB and under).
            if (peak > 0.0003f) Echoes.Line.Scatter(_mono, frames, echo.Taps, echo.Count);
        }

        private static float Peak(float[] data)
        {
            float peak = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float a = Math.Abs(data[i]);
                if (a > peak) peak = a;
            }
            return peak;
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
            var v = holder.GetComponent<KexVoice>();
            if (v == null)
            {
                // The second speaker's tap goes on with the voice, before the object's first sound:
                // Unity wires a sound's filters in when it first plays, and a filter added to an
                // object that already has one is never handed any sound (the tap then heard nothing
                // and the kill and XP sounds stayed on the main speakers).
                if (holder.GetComponent<PoolItem>() != null && holder.GetComponent<CW.Kex.Audio.SpeakerTap>() == null) holder.AddComponent<CW.Kex.Audio.SpeakerTap>();
                v = holder.AddComponent<KexVoice>();
            }
            v.Kind = kind;
            v.Silenced = false;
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
