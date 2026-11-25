using System;
using UnityEngine;

namespace CW.Kex.Fx
{
    /// <summary>Small textures and sounds made in code, so the effects need no asset files.</summary>
    internal static class Procedural
    {
        private static Texture2D _streak, _ring, _dot, _crown, _white;

        /// <summary>A rain streak: thin, bright in the middle, fading to both ends.</summary>
        internal static Texture2D Streak
        {
            get
            {
                if (_streak != null) return _streak;
                return _streak = Paint(8, 64, delegate(float u, float v)
                {
                    float across = 1f - Mathf.Abs(u - 0.5f) * 2f;
                    float along = Mathf.Sin(v * Mathf.PI);
                    return new Color(1f, 1f, 1f, across * across * along * (0.55f + 0.45f * v));
                });
            }
        }

        /// <summary>A ripple: a thin soft ring.</summary>
        internal static Texture2D Ring
        {
            get
            {
                if (_ring != null) return _ring;
                return _ring = Paint(64, 64, delegate(float u, float v)
                {
                    float r = Mathf.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                    float band = Mathf.Clamp01(1f - Mathf.Abs(r - 0.8f) / 0.14f);
                    return new Color(1f, 1f, 1f, band * band);
                });
            }
        }

        /// <summary>A soft round glow.</summary>
        internal static Texture2D Dot
        {
            get
            {
                if (_dot != null) return _dot;
                return _dot = Paint(64, 64, delegate(float u, float v)
                {
                    float r = Mathf.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                    float a = Mathf.Clamp01(1f - r);
                    return new Color(1f, 1f, 1f, a * a);
                });
            }
        }

        /// <summary>The little crown of water a drop throws up, seen from the side.</summary>
        internal static Texture2D Crown
        {
            get
            {
                if (_crown != null) return _crown;
                return _crown = Paint(64, 32, delegate(float u, float v)
                {
                    float x = (u - 0.5f) * 2f;
                    // A bowl: thin walls leaning outwards, open at the top.
                    float wall = Mathf.Abs(Mathf.Abs(x) - (0.35f + 0.45f * v));
                    float a = Mathf.Clamp01(1f - wall / 0.12f) * (1f - v) * Mathf.Clamp01(v * 6f);
                    return new Color(1f, 1f, 1f, a);
                });
            }
        }

        internal static Texture2D White
        {
            get
            {
                if (_white != null) return _white;
                return _white = Paint(2, 2, delegate { return Color.white; });
            }
        }

        private delegate Color Pixel(float u, float v);

        private static Texture2D Paint(int w, int h, Pixel pixel)
        {
            var tex = new Texture2D(w, h, TextureFormat.ARGB32, false);
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = pixel((x + 0.5f) / w, (y + 0.5f) / h);
            tex.SetPixels(px);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.HideAndDontSave;
            tex.Apply(false, true);
            return tex;
        }

        // ------------------------------------------------------------------ sounds

        private const int Rate = 44100;

        /// <summary>Steady rain, four seconds that loop without a seam.</summary>
        internal static AudioClip RainLoop()
        {
            int n = Rate * 4;
            var data = new float[n];
            var rng = new System.Random(7);
            float low = 0f, band = 0f;
            for (int i = 0; i < n; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                // Hiss with the lows taken out, plus a slower patter underneath.
                low += (white - low) * 0.02f;
                band += ((white - low) - band) * 0.45f;
                data[i] = band * 0.5f + low * 1.6f;
            }
            // Cross-fade the end into the start so the loop point cannot be heard.
            int fade = Rate / 4;
            for (int i = 0; i < fade; i++)
            {
                float t = i / (float)fade;
                data[i] = data[i] * t + data[n - fade + i] * (1f - t);
            }
            var loop = new float[n - fade];
            Array.Copy(data, loop, loop.Length);
            Normalize(loop, 0.5f);
            return Clip("kex rain", loop);
        }

        /// <summary>Thunder: a crack and a long low roll. Each seed sounds different.</summary>
        internal static AudioClip Thunder(int seed)
        {
            int n = Rate * 5;
            var data = new float[n];
            var rng = new System.Random(seed);
            float low = 0f, lower = 0f;
            double wobble = rng.NextDouble() * 6.0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                low += (white - low) * 0.05f;
                lower += (low - lower) * 0.01f;
                float crack = Mathf.Exp(-t * 9f) * low * 3f;
                float roll = Mathf.Exp(-t * 0.9f) * lower * 22f * (0.6f + 0.4f * Mathf.Sin((float)(wobble + t * 5.0)));
                data[i] = (crack + roll) * Mathf.Clamp01(t * 200f);
            }
            Normalize(data, 0.9f);
            return Clip("kex thunder", data);
        }

        /// <summary>A brass casing touching the floor.</summary>
        internal static AudioClip Tink(int seed)
        {
            int n = Rate / 5;
            var data = new float[n];
            var rng = new System.Random(seed);
            float f1 = 3800f + (float)rng.NextDouble() * 900f, f2 = f1 * 2.71f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                data[i] = (Mathf.Sin(t * f1 * 6.2832f) * Mathf.Exp(-t * 38f) + 0.5f * Mathf.Sin(t * f2 * 6.2832f) * Mathf.Exp(-t * 60f)) * 0.5f;
            }
            return Clip("kex tink", data);
        }

        private static void Normalize(float[] data, float peak)
        {
            float max = 0.0001f;
            for (int i = 0; i < data.Length; i++) max = Mathf.Max(max, Mathf.Abs(data[i]));
            float gain = peak / max;
            for (int i = 0; i < data.Length; i++) data[i] *= gain;
        }

        private static AudioClip Clip(string name, float[] mono)
        {
#if TYPECHECK
            AudioClip clip = AudioClip.Create(name, mono.Length, 1, Rate, false);
#else
            AudioClip clip = AudioClip.Create(name, mono.Length, 1, Rate, true, false);
#endif
            clip.SetData(mono, 0);
            clip.hideFlags = HideFlags.HideAndDontSave;
            return clip;
        }
    }
}
