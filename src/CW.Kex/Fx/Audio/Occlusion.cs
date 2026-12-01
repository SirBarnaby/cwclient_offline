using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// Sounds behind a wall are muffled. Each positioned sound that is playing gets a line of sight
    /// check from the listener a few times a second; when something solid is in the way, a low-pass
    /// filter on that sound closes, more for thick cover than for a thin wall, and opens again when
    /// the way is clear. Part of the Steam Audio switch, with its own switch beside it.
    /// </summary>
    internal static class Occlusion
    {
        private const float Open = 22000f, ThinWall = 3200f, ThickWall = 1100f;
        private const float NearSkip = 2.5f;

        private sealed class Tracked
        {
            public AudioSource Source;
            public AudioLowPassFilter Filter;
            public KexVoice Voice;
            public float Target = Open, Now = Open;
        }

        private static readonly List<Tracked> Sounds = new List<Tracked>();
        private static readonly Dictionary<int, Tracked> ById = new Dictionary<int, Tracked>();
        private static float _nextSweep;
        private static int _cursor;
        private static Transform _ear;
        private static float _nextEar;

        private static bool On { get { return KexConfig.SteamAudio.Value && KexConfig.MuffleBehindWalls.Value && FxHost.InMatch; } }

        internal static void Tick()
        {
            if (!On)
            {
                if (Sounds.Count > 0) OpenAll();
                return;
            }
            if (!FindEar()) return;

            float now = Time.realtimeSinceStartup;
            if (now >= _nextSweep)
            {
                _nextSweep = now + 1.5f;
                Sweep();
            }

            // A slice of the list each frame: every sound is looked at about eight times a second.
            int perFrame = Mathf.Max(4, Mathf.CeilToInt(Sounds.Count * Time.deltaTime * 8f));
            for (int n = 0; n < perFrame && Sounds.Count > 0; n++)
            {
                if (_cursor >= Sounds.Count) _cursor = 0;
                Tracked t = Sounds[_cursor];
                if (t.Source == null)
                {
                    Sounds.RemoveAt(_cursor);
                    continue;
                }
                _cursor++;
                Judge(t);
            }

            float glide = 1f - Mathf.Exp(-14f * Time.deltaTime);
            for (int i = 0; i < Sounds.Count; i++) Apply(Sounds[i], glide);
        }

        /// <summary>
        /// A sound just started at a place: judged on the spot, so a shot behind a wall is muffled
        /// from its first instant and a reused sound object does not keep the last sound's filter.
        /// </summary>
        internal static void OnPlayed(AudioSource source)
        {
            if (!On || source == null || !FindEar()) return;
            Tracked t = Track(source);
            Judge(t);
            Apply(t, 1f);
        }

        private static bool FindEar()
        {
            if (_ear != null && _ear.gameObject.activeInHierarchy) return true;
            if (Time.realtimeSinceStartup < _nextEar) return false;
            _nextEar = Time.realtimeSinceStartup + 1f;
            AudioListener found = FxHost.FindListener();
            _ear = found != null ? found.transform : null;
            return _ear != null;
        }

        private static void Sweep()
        {
            for (int i = Sounds.Count - 1; i >= 0; i--)
            {
                if (Sounds[i].Source != null) continue;
                Sounds.RemoveAt(i);
            }
            if (ById.Count > Sounds.Count + 64)
            {
                ById.Clear();
                for (int i = 0; i < Sounds.Count; i++) ById[Sounds[i].Source.GetInstanceID()] = Sounds[i];
            }
            foreach (AudioSource s in (AudioSource[])Object.FindObjectsOfType(typeof(AudioSource)))
                if (s.isPlaying && Positioned(s)) Track(s);
        }

        private static Tracked Track(AudioSource source)
        {
            Tracked t;
            int id = source.GetInstanceID();
            if (ById.TryGetValue(id, out t) && t.Source == source) return t;
            t = new Tracked { Source = source, Filter = source.GetComponent<AudioLowPassFilter>() };
            ById[id] = t;
            Sounds.Add(t);
            return t;
        }

        private static bool Positioned(AudioSource s)
        {
#if TYPECHECK
            return s.spatialBlend > 0.5f;
#else
            return s.panLevel > 0.5f;
#endif
        }

        private static void Judge(Tracked t)
        {
            AudioSource s = t.Source;
            t.Target = Open;
            if (!s.isPlaying || !s.enabled || !Positioned(s)) return;
            // What happens to you and the interface stays plain.
            if (t.Voice == null) t.Voice = s.GetComponent<KexVoice>();
            if (t.Voice != null && t.Voice.Kind == SoundKind.Plain) return;
            Vector3 from = _ear.position, to = s.transform.position;
            float dist = Vector3.Distance(from, to);
            if (dist < NearSkip || dist > s.maxDistance + 5f) return;

            RaycastHit near, far;
            // Through soldiers: the listener's own head box is at the ear, and a body is not a wall.
            if (!FxHost.SoundLine(from, to, out near)) return;
            // The last stretch before the sound belongs to whatever makes it.
            if (near.distance > dist - 0.6f) return;
            float thickness = 1f;
            if (FxHost.SoundLine(to, from, out far))
                thickness = Mathf.Max(0f, dist - near.distance - far.distance);
            t.Target = Mathf.Lerp(ThinWall, ThickWall, Mathf.Clamp01(thickness / 1.2f));
        }

        private static void Apply(Tracked t, float glide)
        {
            if (t.Source == null) return;
            if (t.Filter == null)
            {
                if (t.Target >= Open) return;
                t.Filter = t.Source.gameObject.AddComponent<AudioLowPassFilter>();
                t.Now = Open;
            }
            else if (!t.Filter.enabled && t.Target >= Open)
            {
                return; // in the open and already unfiltered: nothing to glide
            }
            // Cut-off is heard in octaves, so glide in the logarithm.
            t.Now = Mathf.Exp(Mathf.Lerp(Mathf.Log(t.Now), Mathf.Log(t.Target), glide));
            bool open = t.Now > Open * 0.92f && t.Target >= Open;
            if (open) t.Now = Open;
            t.Filter.cutoffFrequency = t.Now;
            if (t.Filter.enabled == open) t.Filter.enabled = !open;
        }

        private static void OpenAll()
        {
            for (int i = 0; i < Sounds.Count; i++)
            {
                Tracked t = Sounds[i];
                if (t.Filter == null) continue;
                t.Filter.cutoffFrequency = Open;
                t.Filter.enabled = false;
            }
            Sounds.Clear();
            ById.Clear();
        }
    }
}
