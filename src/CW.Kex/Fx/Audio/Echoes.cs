using System;
using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// Gunfire echoes off the land around you. A ray fan from the ear finds the walls, hillsides and
    /// stands of trees within a few hundred metres; when a gun goes off, each of them that the shot
    /// can reach sends it back to you later by the extra way the sound travelled, quieter and duller
    /// for the longer path, from its own side. Trees scatter (a smeared echo), walls and rock clap
    /// back hard, and in open country a rolling tail stands in for the treelines and hills further
    /// out. A shot far away is mostly echo by the time it gets to you, so distant gunfire rolls
    /// around the map instead of arriving as one dry crack.
    /// </summary>
    internal static class Echoes
    {
        internal const string ObjectName = "CW Kex echoes";

        private const float Reach = 260f, SpeedOfSound = 343f, MinDelay = 0.035f, Nearest = 2f;
        private const int Rays = 32, LowRays = 24, RaysPerFrame = 4, Strongest = 10;
        internal const int MostTaps = 32;

        /// <summary>Echoes on their way to the ear, up to about five seconds.</summary>
        internal static readonly EchoLine Line = new EchoLine(1 << 18);

        // The ray fan from the ear and what each ray last met (Reflect 0: nothing there).
        private static readonly Vector3[] Directions = Fan();
        private static readonly Vector3[] HitPoint = new Vector3[Rays], HitNormal = new Vector3[Rays];
        private static readonly float[] Reflect = new float[Rays];
        private static readonly bool[] Scatters = new bool[Rays];
        private static int _probeAt, _matchSeen = -1;
        private static float _openness, _fanAt = -10f;
        private static Vector3 _fanFrom;

        // Plans for recent shots, reused while the shooter and the ear stay put (an automatic rifle).
        private sealed class Cached
        {
            public long Spot;
            public float Until;
            public EchoPlan Echoes;
        }

        private static readonly Cached[] Recent = new Cached[16];
        private static int _recentNext;

        private static readonly List<int> Picked = new List<int>(Rays);
        private static readonly float[] Gains = new float[Rays];
        private static readonly Comparison<int> Louder = (a, b) => Gains[b].CompareTo(Gains[a]);

        private static GameObject _out;
        private static AudioSource _outSource;

        /// <summary>Blocks the echo output has been handed (for the self-test and the log).</summary>
        internal static volatile int OutBlocks;

        /// <summary>How loud the echoes are mixed (the setting); read on the sound thread.</summary>
        internal static volatile float Gain;

        /// <summary>How long the rolling tail of open country lasts, as a share of the plain one (the setting).</summary>
        private static float Tail = 1f;

        internal static bool On => FxHost.InMatch && KexConfig.GunfireEchoes.Value;

        internal static void Tick()
        {
            if (!On)
            {
                if (_out != null) Stop();
                return;
            }
            Gain = Mathf.Clamp(KexConfig.EchoLevel.Value, 0f, 4f);
            Tail = Mathf.Clamp(KexConfig.EchoTail.Value, 0.5f, 3f);
            if (_matchSeen != FxHost.MatchSerial)
            {
                _matchSeen = FxHost.MatchSerial;
                for (int i = 0; i < Rays; i++) Reflect[i] = 0f;
                for (int i = 0; i < Recent.Length; i++)
                    if (Recent[i] != null) Recent[i].Until = 0f;
                Line.Clear();
            }
            EnsureOutput();
            Probe();
        }

        internal static void Shutdown() { Stop(); }

        private static void Stop()
        {
            if (_out != null) UnityEngine.Object.Destroy(_out);
            _out = null;
            _outSource = null;
            Line.Clear();
        }

        /// <summary>
        /// The echoes come out of a sound of their own: flat (not placed), silent but for what the
        /// line hands its filter. The filter goes on before the sound starts, so Unity wires it in.
        /// </summary>
        private static void EnsureOutput()
        {
            if (_outSource != null && _outSource.isPlaying) return;
            if (_out == null)
            {
                _out = new GameObject(ObjectName);
                _out.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(_out);
                _outSource = _out.AddComponent<AudioSource>();
                _outSource.clip = AudioClip.Create(ObjectName, 44100, 2, 44100, false, false);
                _outSource.loop = true;
                _outSource.volume = 1f;
                _outSource.priority = 0;
                _outSource.dopplerLevel = 0f;
#if !TYPECHECK
                _outSource.panLevel = 0f;
#endif
                _out.AddComponent<EchoOut>();
                Loudness.Leave(_outSource);
            }
            if (_outSource != null && _outSource.enabled) _outSource.Play();
        }

        private static Vector3[] Fan()
        {
            var d = new Vector3[Rays];
            for (int i = 0; i < LowRays; i++) d[i] = Quaternion.Euler(-4f, i * 360f / LowRays, 0f) * Vector3.forward;
            for (int i = LowRays; i < Rays; i++) d[i] = Quaternion.Euler(-22f, (i - LowRays) * 45f + 22.5f, 0f) * Vector3.forward;
            return d;
        }

        /// <summary>
        /// A few rays of the fan each frame: the whole fan is fresh about every eight frames while you
        /// move, and is looked at again only once a second while you stand still.
        /// </summary>
        private static void Probe()
        {
            if (FxHost.Ear == null) return;
            Vector3 ear = FxHost.Ear.transform.position;
            if (_probeAt == 0)
            {
                float now = Time.realtimeSinceStartup;
                if ((ear - _fanFrom).sqrMagnitude < 0.75f * 0.75f && now < _fanAt + 1f) return;
                _fanFrom = ear;
                _fanAt = now;
            }
            int open = 0;
            for (int n = 0; n < RaysPerFrame; n++)
            {
                int i = _probeAt;
                _probeAt = (_probeAt + 1) % Rays;
                RaycastHit hit;
                Acoustics.Surface surface;
                if (FxHost.EchoRay(ear, Directions[i], Reach, out hit, out surface) && hit.distance >= Nearest)
                {
                    HitPoint[i] = hit.point;
                    HitNormal[i] = hit.normal;
                    Scatters[i] = surface == Acoustics.Surface.Soft;
                    Reflect[i] = Reflectance(surface, hit.collider);
                }
                else
                {
                    Reflect[i] = 0f;
                }
            }
            for (int i = 0; i < LowRays; i++)
                if (Reflect[i] <= 0f) open++;
            _openness = open / (float)LowRays;
        }

        /// <summary>How much of the sound a surface throws back: trees scatter most of it away, open hillsides less, walls and rock least.</summary>
        private static float Reflectance(Acoustics.Surface surface, Collider c)
        {
            if (surface == Acoustics.Surface.Soft) return 0.4f;
            return c is TerrainCollider ? 0.55f : 0.7f;
        }

        /// <summary>
        /// The echoes of a sound of <paramref name="kind"/> starting at <paramref name="from"/>, with the
        /// game's near and far distances for it. Null when there is nothing to echo off.
        /// </summary>
        internal static EchoPlan Plan(Vector3 from, SoundKind kind, float min, float max, int rate)
        {
            if (!On || FxHost.Ear == null || rate <= 0) return null;
            Transform ear = FxHost.Ear.transform;
            Vector3 e = ear.position;
            long key = Key(from, e, kind);
            float now = Time.realtimeSinceStartup;
            for (int i = 0; i < Recent.Length; i++)
            {
                Cached c = Recent[i];
                if (c != null && c.Spot == key && now < c.Until) return c.Echoes;
            }

            var plan = new EchoPlan();
            float direct = Mathf.Max(1f, Vector3.Distance(from, e));
            float weighedPath = 0f, weight = 0f;

            // The strongest reflectors the fan found, for a sound from here.
            Picked.Clear();
            for (int i = 0; i < Rays; i++)
            {
                Gains[i] = ReflectorGain(i, from, e, direct, kind, min, max);
                if (Gains[i] > 0.002f) Picked.Add(i);
            }
            Picked.Sort(Louder);
            if (Picked.Count > Strongest) Picked.RemoveRange(Strongest, Picked.Count - Strongest);

            for (int n = 0; n < Picked.Count; n++)
            {
                int i = Picked[n];
                Vector3 p = HitPoint[i];
                Vector3 toward = p - from;
                float reach = toward.magnitude;
                float g = Gains[i];
                // Something between the gun and the reflector: only what bends round it gets there.
                RaycastHit block;
                if (reach > 3f && FxHost.SoundRay(from, toward / reach, reach - 1.5f, out block)) g *= 0.3f;
                float back = Vector3.Distance(p, e);
                float path = reach + back;
                float delay = (path - direct) / SpeedOfSound;
                float side = Vector3.Dot((p - e) / Mathf.Max(back, 0.01f), ear.right);
                if (Scatters[i])
                {
                    // A stand of trees: a softer echo smeared over a few tens of milliseconds.
                    plan.Add(delay, side, g * 0.7f, rate);
                    plan.Add(delay + 0.011f + 0.006f * (i % 4), side * 0.7f, g * 0.45f, rate);
                }
                else
                {
                    plan.Add(delay, side, g, rate);
                }
                weighedPath += path * g;
                weight += g;
            }

            // Open country: the land further out than the fan reaches rolls the shot on.
            if (_openness > 0.15f)
            {
                uint h = (uint)key;
                // A longer tail stretches the roll and lets more of the far land answer; it also
                // keeps each answer a little louder, the way Battlefield's open maps rumble on.
                float lift = Mathf.Sqrt(Tail);
                for (int k = 0; k < Roll.Length; k++)
                {
                    if (Roll[k] > PlainTail * Tail) break;
                    h = h * 1664525u + 1013904223u;
                    float t = Roll[k] * Mathf.Lerp(1f, Tail, 0.35f) * (0.9f + 0.2f * (h >> 8) / 16777216f);
                    float path = direct + SpeedOfSound * t;
                    float g = 0.18f * lift * _openness * FarSound.Gain(kind, path, min, max);
                    plan.Add(t, (k % 2 == 0 ? 0.55f : -0.55f) + 0.3f * ((h >> 4) % 100 / 100f - 0.5f), g, rate);
                    weighedPath += path * g;
                    weight += g;
                }
            }
            if (plan.Count == 0) return null;

            // The air takes the highs of the long way round, and a reflection takes some more.
            float meanPath = weight > 0f ? weighedPath / weight : direct;
            float cutoff = Mathf.Clamp(FarSound.Cutoff(kind, meanPath, min) * 0.55f, 450f, 9000f);
            plan.Pass = KexVoice.OnePole(cutoff, rate);

            Cached slot = Recent[_recentNext] ?? (Recent[_recentNext] = new Cached());
            slot.Spot = key;
            slot.Until = now + 0.6f;
            slot.Echoes = plan;
            _recentNext = (_recentNext + 1) % Recent.Length;
            return plan;
        }

        /// <summary>How loud reflector <paramref name="i"/> sends back a sound from <paramref name="from"/> (0 when it is too close to be heard apart).</summary>
        private static float ReflectorGain(int i, Vector3 from, Vector3 ear, float direct, SoundKind kind, float min, float max)
        {
            if (Reflect[i] <= 0f) return 0f;
            Vector3 p = HitPoint[i];
            float back = Vector3.Distance(p, ear);
            float path = Vector3.Distance(from, p) + back;
            if ((path - direct) / SpeedOfSound < MinDelay) return 0f;
            float facing = 0.55f + 0.45f * Mathf.Abs(Vector3.Dot(HitNormal[i], (ear - p) / Mathf.Max(back, 0.01f)));
            return Reflect[i] * facing * FarSound.Gain(kind, path, min, max);
        }

        // Seconds after the sound for the rolling tail of open country.
        private static readonly float[] Roll = { 0.17f, 0.29f, 0.44f, 0.63f, 0.86f, 1.12f, 1.41f, 1.74f, 2.12f, 2.55f, 3.05f, 3.6f };

        // The plain tail (EchoTail 100%) ends here, in seconds; the setting stretches it.
        private const float PlainTail = 1.15f;

        /// <summary>The shooter and the ear to the nearest two metres, and the kind of sound.</summary>
        private static long Key(Vector3 from, Vector3 ear, SoundKind kind)
        {
            long k = (int)kind;
            k = k * 4099 + Mathf.RoundToInt(from.x * 0.5f);
            k = k * 4099 + Mathf.RoundToInt(from.y * 0.5f);
            k = k * 4099 + Mathf.RoundToInt(from.z * 0.5f);
            k = k * 4099 + Mathf.RoundToInt(ear.x * 0.5f);
            k = k * 4099 + Mathf.RoundToInt(ear.y * 0.5f);
            return k * 4099 + Mathf.RoundToInt(ear.z * 0.5f);
        }
    }

    /// <summary>The echoes of one sound: where they come from and how much the long way dulls them.</summary>
    internal sealed class EchoPlan
    {
        internal readonly EchoTap[] Taps = new EchoTap[Echoes.MostTaps];
        internal int Count;

        /// <summary>Low-pass coefficient per sample for the echoes.</summary>
        internal float Pass = 1f;

        internal void Add(float seconds, float side, float gain, int rate)
        {
            if (Count >= Taps.Length || gain <= 0.002f) return;
            float l, r;
            EchoLine.Pan(side, gain, out l, out r);
            Taps[Count++] = new EchoTap { Delay = Mathf.RoundToInt(seconds * rate), Left = l, Right = r };
        }
    }

    /// <summary>Sits on the echoes' own silent sound and lets the line out into it, block by block.</summary>
    internal sealed class EchoOut : MonoBehaviour
    {
        private void OnAudioFilterRead(float[] data, int channels)
        {
            Echoes.OutBlocks++;
            Echoes.Line.MixInto(data, channels, Echoes.Gain);
        }
    }
}
