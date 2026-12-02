using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// Audio HDR. Every sound gets a rough loudness at the ear (its kind's level a metre away, less
    /// 6 dB for each doubling of distance) and the <see cref="HdrWindow"/> decides how far it drops:
    /// right after a shot the quiet world (wind, birds, footsteps, reloads, far voices) is gone and
    /// comes back over two to three seconds, longer after a louder bang; in a heavy firefight only
    /// the guns are left. Sounds are lowered through their own volume, so this works whether or not
    /// Unity runs the voices' filters; where it does, a lowered sound is also dulled.
    /// </summary>
    internal static class Loudness
    {
        // Rough level of each kind a metre away, in dB (SoundKind order). Plain is never touched.
        private static readonly float[] AtOneMetre = { 84f, 140f, 150f, 98f, 104f, 94f, 72f, 72f, 0f, 62f };

        // The most each kind is lowered by, in dB: guns and blasts stay in the choir, the quiet world can vanish.
        private static readonly float[] MostCut = { 36f, 18f, 12f, 30f, 6f, 30f, 42f, 42f, 0f, 45f };

        /// <summary>Your own reloads and weapon changes stay within reach, so you can still tell your gun is ready.</summary>
        private const float OwnHandlingCut = 14f;

        /// <summary>A silenced shot at the shooter's ear, in dB (an open rifle is 140).</summary>
        private const float SilencedShot = 118f;

        private static readonly HdrWindow Window = new HdrWindow();
        private static float _lastTick, _strength;
        private static int _matchSeen = -1;
        private static float _reportAt;

        /// <summary>A sound of the place (not a <see cref="KexVoice"/>) that is lowered with the rest.</summary>
        private sealed class World
        {
            public AudioSource Source;
            public SoundKind Kind;
            public readonly HeldVolume Volume = new HeldVolume();
        }

        private static readonly List<World> Worlds = new List<World>();
        private static readonly Dictionary<int, World> WorldById = new Dictionary<int, World>();

        /// <summary>Rough loudness at the ear of a sound of <paramref name="kind"/>, <paramref name="distance"/> metres off.</summary>
        internal static float Level(SoundKind kind, float distance, bool own, bool silenced)
        {
            float at = silenced && kind == SoundKind.Gunshot ? SilencedShot : AtOneMetre[(int)kind];
            // A loop of the place is heard the same wherever you stand.
            if (kind == SoundKind.Ambient) return at;
            float d = own ? 1.5f : Mathf.Max(distance, 1f);
            return at - 20f * Mathf.Log10(d);
        }

        /// <summary>How many dB a sound of <paramref name="kind"/> at <paramref name="level"/> is lowered by now.</summary>
        internal static float CutDb(SoundKind kind, float level, bool own)
        {
            float most = own && kind == SoundKind.Handling ? OwnHandlingCut : MostCut[(int)kind];
            return Window.Cut(level, _strength, most);
        }

        /// <summary>The highest frequency (Hz) left of a sound lowered by <paramref name="cutDb"/>: a stunned ear loses the highs first.</summary>
        internal static float Dull(float cutDb)
        {
            float d = Mathf.Clamp01(cutDb / 36f);
            if (d <= 0.02f) return 22050f;
            return Mathf.Exp(Mathf.Lerp(LogFull, LogDull, d * d));
        }

        private static readonly float LogFull = Mathf.Log(22050f), LogDull = Mathf.Log(1800f);

        /// <summary>
        /// Lowers <paramref name="source"/> (kept in <paramref name="volume"/>) for the loudness of the
        /// moment; returns the cut in dB. One rule for the voices and the sounds of the place.
        /// </summary>
        internal static float Lower(HeldVolume volume, AudioSource source, SoundKind kind, float distance, bool own, bool silenced)
        {
            float cut = kind == SoundKind.Plain ? 0f : CutDb(kind, Level(kind, distance, own, silenced), own);
            volume.Apply(source, cut);
            return cut;
        }

        /// <summary>How far the wind and rain of the place are dulled now (Hz).</summary>
        internal static float AmbientCutoff => Dull(CutDb(SoundKind.Ambient, AtOneMetre[(int)SoundKind.Ambient], false));

        /// <summary>A shot at <paramref name="at"/>; <paramref name="own"/> for the player's own gun, <paramref name="silenced"/> with a suppressor on.</summary>
        internal static void Gunshot(Vector3 at, bool own, bool silenced)
        {
            float d = own ? 0f : EarDistance(at);
            if (d < 0f) return;
            Window.Push(Level(SoundKind.Gunshot, d, own, silenced));
        }

        internal static void Explosion(Vector3 at)
        {
            float d = EarDistance(at);
            if (d >= 0f) Window.Push(Level(SoundKind.Explosion, d, false, false));
        }

        private static float EarDistance(Vector3 at)
        {
            return FxHost.Ear != null ? Vector3.Distance(at, FxHost.Ear.transform.position) : -1f;
        }

        // Sounds of the plugin's own (the echoes, the self-test's probe) that are not sounds of the place.
        private static readonly HashSet<int> Left = new HashSet<int>();

        /// <summary><paramref name="source"/> is the plugin's own and is never lowered as a sound of the place.</summary>
        internal static void Leave(AudioSource source)
        {
            if (source != null) Left.Add(source.GetInstanceID());
        }

        /// <summary>True when <paramref name="source"/> is already looked after here or is to be left alone.</summary>
        internal static bool Knows(AudioSource source)
        {
            int id = source.GetInstanceID();
            return Left.Contains(id) || WorldById.ContainsKey(id);
        }

        /// <summary>A sound of the place (a loop, or a positioned sound of the map) is lowered with the rest from now on.</summary>
        internal static void Ambient(AudioSource source)
        {
            if (source == null || Knows(source)) return;
            int id = source.GetInstanceID();
            var w = new World { Source = source, Kind = source.loop ? SoundKind.Ambient : SoundKind.Unknown };
            w.Volume.Take(source);
            WorldById[id] = w;
            Worlds.Add(w);
        }

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            float dt = Mathf.Clamp(now - _lastTick, 0f, 0.25f);
            _lastTick = now;
            if (_matchSeen != FxHost.MatchSerial)
            {
                // A new match starts in a quiet world.
                _matchSeen = FxHost.MatchSerial;
                Window.Reset();
                _reportAt = now + 60f;
                VoiceStats.Reset();
            }
            _strength = FxHost.InMatch ? Mathf.Clamp(KexConfig.AudioHdr.Value, 0f, 2f) : 0f;
            Window.SetRecovery(KexConfig.HdrRecovery.Value);
            Window.SetRange(KexConfig.HdrRange.Value);
            Window.Step(dt);

            Transform ear = FxHost.Ear != null ? FxHost.Ear.transform : null;
            for (int i = Worlds.Count - 1; i >= 0; i--)
            {
                World w = Worlds[i];
                AudioSource s = w.Source;
                if (s == null || !s.isPlaying)
                {
                    // Stopped: its own volume back, and the sweep takes it up again if it plays again.
                    w.Volume.Release(s);
                    Worlds.RemoveAt(i);
                    if (s != null) WorldById.Remove(s.GetInstanceID());
                    continue;
                }
                float d = ear != null && KexVoice.Positioned(s) ? Vector3.Distance(ear.position, s.transform.position) : 0f;
                Lower(w.Volume, s, w.Kind, d, false, false);
            }
            if (WorldById.Count > Worlds.Count + 32) Rebuild();

            if (FxHost.InMatch && now >= _reportAt)
            {
                _reportAt = float.MaxValue;
                Plugin.Log.LogInfo(Report());
            }
        }

        /// <summary>What the mix has seen this match, in one line (written to the log a minute into a match).</summary>
        internal static string Report()
        {
            var b = new StringBuilder("audio HDR: strength ").Append((_strength * 100f).ToString("F0")).Append("%, top ").Append(Window.Top.ToString("F0"))
                .Append(" dB, ").Append(Window.Rate.ToString("F1")).Append(" shots/s; ").Append(VoiceStats.Describe())
                .Append("; echo output ").Append(Echoes.OutBlocks).Append(" blocks; ").Append(Worlds.Count).Append(" sounds of the place");
            int named = 0;
            for (int i = 0; i < Worlds.Count && named < 6; i++)
            {
                AudioSource s = Worlds[i].Source;
                if (s == null || s.clip == null) continue;
                b.Append(named == 0 ? " (" : ", ").Append(s.clip.name);
                named++;
            }
            if (named > 0) b.Append(')');
            return b.ToString();
        }

        private static void Rebuild()
        {
            WorldById.Clear();
            for (int i = 0; i < Worlds.Count; i++) WorldById[Worlds[i].Source.GetInstanceID()] = Worlds[i];
        }
    }

    /// <summary>
    /// The volume a sound was given by whoever started it, and what the HDR mix made of it. When the
    /// game (or the weather, or the settings) sets the volume again, that is the new level to lower from.
    /// </summary>
    internal sealed class HeldVolume
    {
        private float _base = -1f, _applied = -1f;

        internal void Take(AudioSource s)
        {
            _base = s.volume;
            _applied = s.volume;
        }

        /// <summary>Sets the sound to its own volume lowered by <paramref name="cutDb"/>.</summary>
        internal void Apply(AudioSource s, float cutDb)
        {
            if (_base < 0f || Mathf.Abs(s.volume - _applied) > 0.0005f) _base = s.volume;
            float v = cutDb <= 0.01f ? _base : _base * Mathf.Pow(10f, -cutDb / 20f);
            if (Mathf.Abs(v - s.volume) > 0.0001f) s.volume = v;
            _applied = s.volume;
        }

        /// <summary>Gives the sound its own volume back (it stops being looked after).</summary>
        internal void Release(AudioSource s)
        {
            if (s != null && _base >= 0f && Mathf.Abs(s.volume - _applied) <= 0.0005f) s.volume = _base;
            _base = _applied = -1f;
        }
    }
}
