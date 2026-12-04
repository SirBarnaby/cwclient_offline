using System;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// How smoothly this copy of the game runs while the screen is split: the frame times of the last
    /// few seconds, written to the log every half minute (and given to the live self-test).
    /// </summary>
    internal static class CouchPace
    {
        private const int Size = 512;
        private static readonly float[] Frames = new float[Size];
        private static int _count, _next;
        private static float _last = -1f, _nextLog, _windowStart;
        private static int _miceAtLog, _logged;

        /// <summary>Average frames a second over the frames kept (up to the last 512).</summary>
        internal static float Fps { get; private set; }
        /// <summary>The slowest one in a hundred frames, as frames a second.</summary>
        internal static float Low { get; private set; }
        /// <summary>The longest frame kept, in milliseconds.</summary>
        internal static float WorstMs { get; private set; }

        /// <summary>Frames over 100 ms, and the script heap's collections, since the last <see cref="Reset"/>.</summary>
        internal static int Hitches { get; private set; }
        internal static int Collections { get { return System.GC.CollectionCount(0) - _gcAtReset; } }
        private static int _gcAtReset;

        /// <summary>Starts counting afresh (tests measure one stretch at a time).</summary>
        internal static void Reset()
        {
            _count = 0;
            _next = 0;
            Hitches = 0;
            _gcAtReset = System.GC.CollectionCount(0);
            Fps = Low = WorstMs = 0f;
        }

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (!Couch.Running) { _last = -1f; _count = 0; return; }
            if (_last >= 0f)
            {
                Frames[_next] = now - _last;
                if (now - _last > 0.1f) Hitches++;
                if (now - _last > 0.3f && _logged < 12)
                {
                    _logged++;
                    Plugin.Log.LogInfo("split screen: " + (Couch.IsSeat ? "player " + Couch.Seat : "player one") + " had a frame of " + ((now - _last) * 1000f).ToString("F0")
                                       + " ms (frame " + Time.frameCount + ", " + System.GC.CollectionCount(0) + " heap collections so far)");
                }
                _next = (_next + 1) % Size;
                if (_count < Size) _count++;
            }
            else
            {
                _nextLog = now + 30f;
                _windowStart = now;
                _miceAtLog = CouchRaw.MiceSeen;
            }
            _last = now;
            if (Time.frameCount % 30 == 0) Measure();
            if (now < _nextLog) return;
            int mice = CouchRaw.MiceSeen;
            float span = Mathf.Max(0.001f, now - _windowStart);
            Plugin.Log.LogInfo("split screen: " + (Couch.IsSeat ? "player " + Couch.Seat : "player one") + " at " + Fps.ToString("F0") + " fps (1% low "
                               + Low.ToString("F0") + ", longest frame " + WorstMs.ToString("F0") + " ms), " + Screen.width + "x" + Screen.height
                               + ", raw mouse messages " + ((mice - _miceAtLog) / span).ToString("F0") + "/s");
            _miceAtLog = mice;
            _windowStart = now;
            _nextLog = now + 30f;
        }

        private static void Measure()
        {
            if (_count < 10) return;
            var sorted = new float[_count];
            float total = 0f, worst = 0f;
            for (int i = 0; i < _count; i++)
            {
                float t = Frames[i];
                sorted[i] = t;
                total += t;
                if (t > worst) worst = t;
            }
            Array.Sort(sorted);
            float p99 = sorted[Mathf.Min(_count - 1, (int)(_count * 0.99f))];
            Fps = _count / Mathf.Max(0.001f, total);
            Low = 1f / Mathf.Max(0.0001f, p99);
            WorstMs = worst * 1000f;
        }
    }
}
