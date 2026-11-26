using System;
using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Diagnostics
{
    /// <summary>
    /// Frame times over a stretch of play, for comparing one renderer with the other: the average,
    /// the slow end (1% low) and how many frames stood out as hitches. Only the self-test asks.
    /// </summary>
    internal static class FrameClock
    {
        private static List<float> _frames;
        private static float _last;

        internal static void Begin()
        {
            _frames = new List<float>(8192);
            _last = Time.realtimeSinceStartup;
        }

        internal static void Tick()
        {
            if (_frames == null) return;
            float now = Time.realtimeSinceStartup;
            _frames.Add(now - _last);
            _last = now;
        }

        /// <summary>Ends the stretch and describes it in one line.</summary>
        internal static string End()
        {
            List<float> f = _frames;
            _frames = null;
            if (f == null || f.Count < 10) return "too few frames";
            f.RemoveAt(0);
            float total = 0f, worst = 0f;
            foreach (float t in f) { total += t; if (t > worst) worst = t; }
            var sorted = new List<float>(f);
            sorted.Sort();
            float median = sorted[sorted.Count / 2];
            float p99 = sorted[Mathf.Min(sorted.Count - 1, (int)(sorted.Count * 0.99f))];
            int hitches = 0;
            foreach (float t in f) if (t > median * 2.5f && t > 0.025f) hitches++;
            return (f.Count / total).ToString("F1") + " fps average over " + total.ToString("F0") + " s, median frame " + (median * 1000f).ToString("F1")
                 + " ms, 1% low " + (1f / p99).ToString("F1") + " fps, worst frame " + (worst * 1000f).ToString("F0") + " ms, " + hitches + " hitches";
        }
    }
}
