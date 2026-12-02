using System.Threading;
using UnityEngine;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// What the voices' filters have been handed, for the log, and one thing worked out from it:
    /// whether Unity hands a sound's filter the sound before or after its volume and distance
    /// fall-off. Gunshots right next to the ear and far away start about equally loud in the
    /// filter if it comes before; if it comes after, the far ones arrive as much quieter as the
    /// fall-off says. The reverb send and the echoes scale by volume and distance only in the
    /// first case.
    /// </summary>
    internal static class VoiceStats
    {
        private const int Needed = 6;

        private static int _blocks;
        private static int _echoes;
        private static int _nearCount, _farCount;
        private static float _nearSum, _farSum, _farFalloffSum;
        private static bool _decided;

        /// <summary>True once the gunshots showed that filters hear sounds after volume and fall-off.</summary>
        internal static volatile bool PostVolume;

        internal static void Block() { Interlocked.Increment(ref _blocks); }

        internal static void Echo() { Interlocked.Increment(ref _echoes); }

        /// <summary>A gunshot started with a peak of <paramref name="peakDb"/> in its filter while Unity's fall-off for it was <paramref name="falloffDb"/>.</summary>
        internal static void Gunshot(float peakDb, float falloffDb)
        {
            if (_decided || peakDb < -80f) return;
            if (falloffDb > -3f) { _nearCount++; _nearSum += peakDb; }
            else if (falloffDb < -12f) { _farCount++; _farSum += peakDb; _farFalloffSum += falloffDb; }
            if (_nearCount < Needed || _farCount < Needed) return;
            _decided = true;
            float near = _nearSum / _nearCount, far = _farSum / _farCount, falloff = _farFalloffSum / _farCount;
            PostVolume = near - far > -0.5f * falloff;
            Plugin.Log.LogInfo("audio: close gunshots reach their filters at " + near.ToString("F1") + " dB, far ones at " + far.ToString("F1")
                               + " dB with a fall-off of " + falloff.ToString("F1") + " dB: filters hear sounds "
                               + (PostVolume ? "after" : "before") + " their volume");
        }

        /// <summary>A new match: counts start again (what was worked out stays).</summary>
        internal static void Reset()
        {
            _blocks = 0;
            _echoes = 0;
        }

        internal static string Describe()
        {
            string order = PostVolume ? "after" : "before";
            if (!_decided) order = "(not yet known) " + order;
            return "voice filters ran " + _blocks + " blocks" + (_blocks == 0 ? " (lowering by volume only, no dulling or echoes)" : string.Empty)
                   + ", " + _echoes + " echoing sounds, filters hear sounds " + order + " volume";
        }

        /// <summary>Decibels of a linear level, floored at -100.</summary>
        internal static float Db(float linear)
        {
            return linear > 0.00001f ? 20f * Mathf.Log10(linear) : -100f;
        }
    }
}
