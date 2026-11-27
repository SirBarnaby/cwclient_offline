using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Split
{
    /// <summary>
    /// A speaker of their own for each split-screen player, as NFM:LIT does it. The engine mixes
    /// the world once, for player one's ears. For every other player who has picked an output, the
    /// sounds placed in the world are mixed a second time here, from where that player's view is:
    /// each sound's own samples, its loudness by its distance to them, left and right by which side
    /// of them it is on. So on their headphones the fight sounds as it does from where they stand.
    /// Sounds that are not placed in the world (menus, announcer, player one's kill sounds) stay
    /// on player one's speakers.
    /// </summary>
    internal static class PlayerSpeakers
    {
        private const int MaxFrames = 2400;         // most that one frame adds (50 ms at 48 kHz)
        private const float Cushion = 0.07f;        // seconds kept waiting in the output

        private sealed class Ear
        {
            internal Transform At;
            internal SpeakerOut Out;
            internal string Wanted;
            internal float NextOpen, ReopenAt = -1f, ReopenAgainAt = -1f;
            internal int SeenChange;
            internal readonly float[] Mix = new float[MaxFrames * 2];
        }

        private sealed class Voice
        {
            internal AudioSource Source;
            internal AudioClip Clip;
            internal double Cursor;                 // where our own reading of the clip is, in its frames
            internal bool Fresh;
        }

        private static readonly Ear[] Ears = { new Ear(), new Ear(), new Ear() };       // players two to four
        private static readonly List<Voice> Voices = new List<Voice>();
        private static readonly Dictionary<int, Voice> BySource = new Dictionary<int, Voice>();
        private static readonly HashSet<int> Closed = new HashSet<int>();               // clips whose samples cannot be read
        private static readonly HashSet<int> Readable = new HashSet<int>();             // clips read at least once
        private static readonly float[] _one = new float[4096], _two = new float[8192];
        private static float _lastTime, _nextSweep;

        /// <summary>The split-screen plugin says where player <paramref name="player"/> (2 to 4) listens from; null when they leave.</summary>
        internal static void SetListener(int player, Transform at)
        {
            if (player >= 2 && player <= 4) Ears[player - 2].At = at;
        }

        /// <summary>True while any player's own speaker is open.</summary>
        internal static bool Active
        {
            get
            {
                for (int i = 0; i < Ears.Length; i++)
                    if (Ears[i].Out != null) return true;
                return false;
            }
        }

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            float dt = Mathf.Clamp(now - _lastTime, 0f, 0.05f);
            _lastTime = now;

            bool any = false;
            for (int i = 0; i < Ears.Length; i++) any |= Follow(Ears[i], Device(i), now);
            if (!any)
            {
                if (Voices.Count > 0) { Voices.Clear(); BySource.Clear(); }
                return;
            }

            if (now >= _nextSweep) { _nextSweep = now + 0.5f; Sweep(); }
            for (int i = 0; i < Ears.Length; i++)
            {
                Ear e = Ears[i];
                if (e.Out == null) continue;
                // Enough for the time that passed, a little more or less to keep the cushion steady.
                int frames = Mathf.RoundToInt(e.Out.Rate * dt);
                int cushion = Mathf.RoundToInt(e.Out.Rate * Cushion);
                frames += Mathf.Clamp(cushion - e.Out.Buffered, -frames / 2, cushion) / 4;
                frames = Mathf.Clamp(frames, 0, MaxFrames);
                if (frames == 0) continue;
                System.Array.Clear(e.Mix, 0, frames * 2);
                for (int v = Voices.Count - 1; v >= 0; v--) Add(Voices[v], e, frames);
                e.Out.Write(e.Mix, frames);
            }
            // Every voice moves on by the same stretch of time once all ears have heard it.
            for (int v = Voices.Count - 1; v >= 0; v--)
                if (!Advance(Voices[v], dt)) Forget(v);
        }

        /// <summary>A sound was just placed in the world (the game's own sound call).</summary>
        internal static void OnPlayed(AudioSource source)
        {
            if (source != null && Active) Track(source);
        }

        internal static void Shutdown()
        {
            for (int i = 0; i < Ears.Length; i++)
            {
                if (Ears[i].Out != null) Ears[i].Out.Dispose();
                Ears[i].Out = null;
                Ears[i].At = null;
            }
            Voices.Clear();
            BySource.Clear();
        }

        private static string Device(int ear)
        {
            switch (ear)
            {
                case 0: return KexConfig.SplitSpeaker2.Value;
                case 1: return KexConfig.SplitSpeaker3.Value;
                default: return KexConfig.SplitSpeaker4.Value;
            }
        }

        /// <summary>Opens, swaps or closes this ear's output to match the setting; true while it plays.</summary>
        private static bool Follow(Ear e, string wanted, float now)
        {
            bool want = FxHost.InMatch && e.At != null && !string.IsNullOrEmpty(wanted);
            // After a change of screen mode a monitor's speakers restart and an open output goes silent: open it afresh.
            if (e.SeenChange != CW.Kex.Audio.DeviceWatch.Serial)
            {
                e.SeenChange = CW.Kex.Audio.DeviceWatch.Serial;
                e.ReopenAt = CW.Kex.Audio.DeviceWatch.At + 1f;
                e.ReopenAgainAt = CW.Kex.Audio.DeviceWatch.At + 4f;
            }
            bool again = false;
            if (e.ReopenAt >= 0f && now >= e.ReopenAt) { e.ReopenAt = -1f; again = true; }
            if (e.ReopenAgainAt >= 0f && now >= e.ReopenAgainAt) { e.ReopenAgainAt = -1f; again = true; }
            if (e.Out != null && (!want || wanted != e.Out.Name || !e.Out.Running || again))
            {
                bool same = want && wanted == e.Out.Name;
                if (!same) Plugin.Log.LogInfo("player speaker: closed \"" + e.Out.Name + "\"");
                e.Out.Dispose();
                e.Out = null;
                if (same) e.NextOpen = 0f;
            }
            if (!want) return false;
            if (wanted != e.Wanted) { e.Wanted = wanted; e.NextOpen = 0f; }
            if (e.Out == null && now >= e.NextOpen)
            {
                e.NextOpen = now + 3f;
                int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;
                e.Out = SpeakerOut.Open(wanted, rate);
                if (e.Out != null) Plugin.Log.LogInfo("player speaker: playing on \"" + wanted + "\"");
            }
            return e.Out != null;
        }

        private static void Sweep()
        {
            foreach (AudioSource s in (AudioSource[])Object.FindObjectsOfType(typeof(AudioSource)))
                if (s.isPlaying) Track(s);
        }

        private static void Track(AudioSource source)
        {
            AudioClip clip = source.clip;
            if (clip == null || !Placed(source) || Closed.Contains(clip.GetInstanceID())) return;
            int id = source.GetInstanceID();
            Voice v;
            if (BySource.TryGetValue(id, out v))
            {
                if (v.Clip == clip) return;
                v.Clip = clip;      // the same sound object, reused for a new sound
                v.Fresh = true;
                return;
            }
            v = new Voice { Source = source, Clip = clip, Fresh = true };
            BySource[id] = v;
            Voices.Add(v);
        }

        private static void Forget(int index)
        {
            Voice v = Voices[index];
            if (v.Source != null) BySource.Remove(v.Source.GetInstanceID());
            Voices.RemoveAt(index);
        }

        private static bool Placed(AudioSource s)
        {
#if TYPECHECK
            return s.spatialBlend > 0.5f;
#else
            return s.panLevel > 0.5f;
#endif
        }

        /// <summary>Moves a voice's reading position on by <paramref name="dt"/>; false when the sound is over.</summary>
        private static bool Advance(Voice v, float dt)
        {
            AudioSource s = v.Source;
            if (s == null || v.Clip == null || !s.isPlaying || s.clip != v.Clip) return false;
            if (v.Fresh) return true;
            v.Cursor += dt * v.Clip.frequency * Mathf.Abs(s.pitch);
            if (v.Cursor >= v.Clip.samples)
            {
                if (!s.loop) return false;
                v.Cursor %= v.Clip.samples;
            }
            return true;
        }

        /// <summary>Adds one sound to one ear's block.</summary>
        private static void Add(Voice v, Ear e, int frames)
        {
            AudioSource s = v.Source;
            if (s == null || v.Clip == null || !s.isPlaying || s.clip != v.Clip || s.mute) return;
            AudioClip clip = v.Clip;
            // Our own position follows the engine's; a first sighting or a jump (restart, seek) lines it up again.
            double engine = s.timeSamples;
            if (v.Fresh || System.Math.Abs(engine - v.Cursor) > clip.frequency * 0.12) { v.Cursor = engine; v.Fresh = false; }

            Vector3 to = s.transform.position - e.At.position;
            float dist = to.magnitude;
            float gain = s.volume * AudioListener.volume * Falloff(s, dist);
            if (gain < 0.0015f) return;
            float side = dist > 0.05f ? Vector3.Dot(to / dist, e.At.right) : 0f;
            // Constant power: a sound dead ahead is equally loud in both ears, one to the side keeps a little in the far ear.
            float angle = (side * 0.85f + 1f) * 0.25f * Mathf.PI;
            float left = Mathf.Cos(angle) * gain, right = Mathf.Sin(angle) * gain;

            int channels = clip.channels;
            if (channels != 1 && channels != 2) return;
            double step = clip.frequency * Mathf.Abs(s.pitch) / e.Out.Rate;
            float[] temp = channels == 1 ? _one : _two;
            int capacity = temp.Length / channels;
            int need = (int)(frames * step) + 2;
            if (need > capacity) return; // far faster than real time: not worth mixing
            int start = (int)v.Cursor;
            if (start < 0 || start >= clip.samples) return;
            // A clip the engine will not hand out (streamed, or packed without its samples) leaves the
            // store untouched: a mark put there first shows it, and the clip is not asked again.
            bool firstRead = Readable.Add(clip.GetInstanceID());
            if (firstRead) temp[0] = float.NaN;
            clip.GetData(temp, start);
            if (firstRead && float.IsNaN(temp[0]))
            {
                Closed.Add(clip.GetInstanceID());
                return;
            }
            // Reading wraps round to the start of the clip; a sound that does not loop ends in silence instead.
            int valid = s.loop ? capacity : Mathf.Min(capacity, clip.samples - start);
            double frac = v.Cursor - start;
            float[] mix = e.Mix;
            for (int i = 0; i < frames; i++)
            {
                double at = frac + i * step;
                int a = (int)at;
                if (a + 1 >= valid) break;
                float t = (float)(at - a);
                float sample = channels == 1
                    ? temp[a] + (temp[a + 1] - temp[a]) * t
                    : 0.5f * (temp[a * 2] + temp[a * 2 + 1] + (temp[a * 2 + 2] + temp[a * 2 + 3] - temp[a * 2] - temp[a * 2 + 1]) * t);
                mix[i * 2] += sample * left;
                mix[i * 2 + 1] += sample * right;
            }
        }

        /// <summary>Loudness by distance, the way the sound itself is set up to fall off.</summary>
        private static float Falloff(AudioSource s, float dist)
        {
            float min = Mathf.Max(0.01f, s.minDistance), max = Mathf.Max(min + 0.01f, s.maxDistance);
            if (dist <= min) return 1f;
            if (dist >= max) return 0f;
            if (s.rolloffMode == AudioRolloffMode.Logarithmic) return min / dist;
            return 1f - (dist - min) / (max - min);
        }
    }
}
