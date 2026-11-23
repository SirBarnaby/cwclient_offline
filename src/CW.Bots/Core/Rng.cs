using System;

namespace CW.Bots.Core
{
    /// <summary>
    /// SplitMix64 generator. Unlike System.Random, seeds that differ by a constant do not give
    /// correlated first draws, so bot N and bot N+1 roll genuinely different personalities and kits.
    /// </summary>
    public sealed class Rng
    {
        private ulong _state;
        private double _spareGauss;
        private bool _hasSpare;

        public Rng(ulong seed) { _state = Mix(seed + 0x9E3779B97F4A7C15UL); }

        public static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        public static ulong Hash(string text)
        {
            ulong h = 1469598103934665603UL;
            if (text != null)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    h ^= text[i];
                    h *= 1099511628211UL;
                }
            }
            return Mix(h);
        }

        public ulong NextULong()
        {
            _state += 0x9E3779B97F4A7C15UL;
            return Mix(_state);
        }

        /// <summary>Uniform in [0, 1).</summary>
        public double NextDouble() { return (NextULong() >> 11) * (1.0 / 9007199254740992.0); }

        public float Value { get { return (float)NextDouble(); } }

        /// <summary>Uniform integer in [0, max).</summary>
        public int Next(int max)
        {
            if (max <= 1) return 0;
            return (int)(NextULong() % (ulong)max);
        }

        public int Range(int min, int maxExclusive) { return min + Next(maxExclusive - min); }

        public float Range(float min, float max) { return min + (max - min) * Value; }

        public bool Chance(float p) { return p > 0f && Value < p; }

        public float Gauss(float mean, float sd)
        {
            if (_hasSpare)
            {
                _hasSpare = false;
                return mean + sd * (float)_spareGauss;
            }
            double u, v, s;
            do
            {
                u = NextDouble() * 2.0 - 1.0;
                v = NextDouble() * 2.0 - 1.0;
                s = u * u + v * v;
            } while (s >= 1.0 || s == 0.0);
            double m = Math.Sqrt(-2.0 * Math.Log(s) / s);
            _spareGauss = v * m;
            _hasSpare = true;
            return mean + sd * (float)(u * m);
        }

        /// <summary>Log-normal sample with the given median and spread (sigma of ln x).</summary>
        public float LogNormal(float median, float sigma)
        {
            return median * (float)Math.Exp(Gauss(0f, sigma));
        }

        public T Pick<T>(T[] items) { return items[Next(items.Length)]; }

        /// <summary>Index drawn with probability proportional to its weight. Returns -1 if all weights are zero.</summary>
        public int Weighted(float[] weights)
        {
            float total = 0f;
            for (int i = 0; i < weights.Length; i++) if (weights[i] > 0f) total += weights[i];
            if (total <= 0f) return -1;
            float r = Value * total;
            for (int i = 0; i < weights.Length; i++)
            {
                if (weights[i] <= 0f) continue;
                r -= weights[i];
                if (r < 0f) return i;
            }
            for (int i = weights.Length - 1; i >= 0; i--) if (weights[i] > 0f) return i;
            return -1;
        }
    }

    public static class MathX
    {
        public static float Clamp01(float v) { return v < 0f ? 0f : (v > 1f ? 1f : v); }

        public static float Clamp(float v, float min, float max) { return v < min ? min : (v > max ? max : v); }

        public static float Lerp(float a, float b, float t) { return a + (b - a) * Clamp01(t); }

        /// <summary>Signed shortest difference b - a in degrees, in (-180, 180].</summary>
        public static float DeltaAngle(float a, float b)
        {
            float d = (b - a) % 360f;
            if (d > 180f) d -= 360f;
            else if (d <= -180f) d += 360f;
            return d;
        }

        public static float Repeat(float v, float length)
        {
            float r = v % length;
            return r < 0f ? r + length : r;
        }

        /// <summary>Minimum-jerk position profile, 0..1 over t in 0..1.</summary>
        public static float MinJerk(float t)
        {
            t = Clamp01(t);
            return t * t * t * (10f + t * (-15f + 6f * t));
        }

        public static float Log2(float v) { return (float)(Math.Log(v) / Math.Log(2.0)); }
    }
}
