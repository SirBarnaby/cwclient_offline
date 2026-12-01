using System;
using UnityEngine;

namespace CW.Kex.Fx
{
    /// <summary>Small textures and sounds made in code, so the effects need no asset files.</summary>
    internal static class Procedural
    {
        private static Texture2D _streak, _ring, _dot, _crown, _bead, _ripple, _beam, _clouds, _sheet, _droplet, _trail, _puddle, _haze;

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

        /// <summary>A ripple on wet ground: one broad soft ring with a fainter one inside it.</summary>
        internal static Texture2D Ripple
        {
            get
            {
                if (_ripple != null) return _ripple;
                return _ripple = Paint(64, 64, delegate(float u, float v)
                {
                    float r = Mathf.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
                    float outer = Mathf.Clamp01(1f - Mathf.Abs(r - 0.72f) / 0.26f);
                    float inner = Mathf.Clamp01(1f - Mathf.Abs(r - 0.34f) / 0.16f);
                    return new Color(1f, 1f, 1f, outer * outer * outer + inner * inner * 0.3f);
                });
            }
        }

        /// <summary>A line of light: bright along the middle, soft to both sides, the same all the way along.</summary>
        internal static Texture2D Beam
        {
            get
            {
                if (_beam != null) return _beam;
                return _beam = Paint(16, 4, delegate(float u, float v)
                {
                    float across = Mathf.Clamp01(1f - Mathf.Abs(u - 0.5f) * 2f);
                    return new Color(1f, 1f, 1f, across * across * across + Mathf.Clamp01(across * 4f - 3f));
                });
            }
        }

        /// <summary>A low deck of cloud seen from under it: soft light and dark patches that repeat without a seam.</summary>
        internal static Texture2D Clouds
        {
            get
            {
                if (_clouds != null) return _clouds;
                return _clouds = Paint(128, 128, delegate(float u, float v)
                {
                    float n = Tiled(u, v, 3f, 1.7f) * 0.6f + Tiled(u, v, 7f, 9.3f) * 0.28f + Tiled(u, v, 15f, 21.9f) * 0.12f;
                    float grey = Mathf.Lerp(0.62f, 1f, Mathf.Clamp01((n - 0.25f) * 2f));
                    return new Color(grey, grey, grey, 1f);
                }, true);
            }
        }

        /// <summary>Smooth noise that wraps: the four corners of the picture are blended so its edges meet.</summary>
        private static float Tiled(float u, float v, float scale, float seed)
        {
            float a = Mathf.PerlinNoise(seed + u * scale, seed + v * scale);
            float b = Mathf.PerlinNoise(seed + (u - 1f) * scale, seed + v * scale);
            float c = Mathf.PerlinNoise(seed + (u - 1f) * scale, seed + (v - 1f) * scale);
            float d = Mathf.PerlinNoise(seed + u * scale, seed + (v - 1f) * scale);
            return a * (1f - u) * (1f - v) + b * u * (1f - v) + c * u * v + d * (1f - u) * v;
        }

        /// <summary>
        /// A sheet of falling rain: many thin streaks of different lengths and strengths, wrapping
        /// at every edge so the sheet can be laid side by side and run downwards without end.
        /// </summary>
        internal static Texture2D RainSheet
        {
            get
            {
                if (_sheet != null) return _sheet;
                const int w = 256, h = 256;
                var alpha = new float[w * h];
                var rng = new System.Random(1913);
                for (int s = 0; s < 150; s++)
                {
                    int x = rng.Next(w), y0 = rng.Next(h), length = 22 + rng.Next(70);
                    float strength = 0.25f + 0.75f * (float)rng.NextDouble();
                    strength *= strength;
                    for (int i = 0; i < length; i++)
                    {
                        float along = Mathf.Sin((i + 0.5f) / length * Mathf.PI);
                        int row = ((y0 + i) % h) * w;
                        alpha[row + x] = Mathf.Max(alpha[row + x], along * strength);
                        int side = row + (x + 1) % w;
                        alpha[side] = Mathf.Max(alpha[side], along * strength * 0.3f);
                    }
                }
                var tex = new Texture2D(w, h, TextureFormat.ARGB32, false);
                var px = new Color[w * h];
                for (int i = 0; i < px.Length; i++) px[i] = new Color(1f, 1f, 1f, alpha[i]);
                return _sheet = Finish(tex, px, true);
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

        /// <summary>
        /// A bead of water sitting on a surface, lit from above: nearly clear, a dark edge at the top
        /// where it shades itself, a bright edge at the bottom where the light comes back out, and one
        /// small glint.
        /// </summary>
        internal static Texture2D Bead
        {
            get
            {
                if (_bead != null) return _bead;
                return _bead = Paint(32, 32, delegate(float u, float v)
                {
                    float x = (u - 0.5f) * 2f, y = (v - 0.5f) * 2f;
                    float r = Mathf.Sqrt(x * x + y * y);
                    float edge = Mathf.Clamp01((1f - r) / 0.2f);
                    float rim = Mathf.Clamp01(1f - Mathf.Abs(r - 0.78f) / 0.22f);
                    float body = 0.2f;
                    float shade = rim * Mathf.Clamp01(y * 1.2f + 0.15f) * 0.5f;
                    float glow = rim * Mathf.Clamp01(-y * 1.3f) * 0.6f;
                    float gx = x + 0.3f, gy = y - 0.34f;
                    float glint = Mathf.Clamp01(1f - Mathf.Sqrt(gx * gx + gy * gy) / 0.32f);
                    glint *= glint;
                    float all = body + shade + glow + glint;
                    float white = (body * 0.7f + shade * 0.06f + glow * 0.95f + glint) / all;
                    return new Color(white, white, white, Mathf.Clamp01(all) * edge);
                });
            }
        }

        /// <summary>
        /// A drop of water lying on a surface, seen from straight above; v = 1 is uphill, toward the
        /// sky. Mostly clear (a faint darkening where it bends the light), a thin dark edge on the
        /// downhill side, a bright crescent where the sky shines into it and one sharp glint.
        /// </summary>
        internal static Texture2D Droplet
        {
            get
            {
                if (_droplet != null) return _droplet;
                return _droplet = Paint(64, 64, delegate(float u, float v)
                {
                    float x = (u - 0.5f) * 2f, y = (v - 0.5f) * 2f;
                    float r = Mathf.Sqrt(x * x + y * y);
                    if (r >= 1f) return new Color(1f, 1f, 1f, 0f);
                    float edge = Mathf.Clamp01((1f - r) / 0.12f);
                    // The lens: it shows the sky through its dome, lighter than the dull metal under it,
                    // with a dark line round its foot where it bends the light away.
                    float body = 0.2f + 0.18f * r * r;
                    float rim = Mathf.Clamp01(1f - Mathf.Abs(r - 0.88f) / 0.12f) * Mathf.Clamp01(-y * 0.8f + 0.6f);
                    // The sky in it: a crescent toward the top, and a glint off centre.
                    float crescent = Mathf.Clamp01(1f - Mathf.Abs(r - 0.64f) / 0.2f) * Mathf.Clamp01(y * 1.4f + 0.1f);
                    float gx = x + 0.24f, gy = y - 0.32f;
                    // Broad enough to survive a bead a few pixels across: at 720p that glint is the bead.
                    float glint = Mathf.Clamp01(1f - Mathf.Sqrt(gx * gx + gy * gy) / 0.36f);
                    glint = glint * (0.6f + 0.4f * glint);
                    // Light that came through the drop gathers on the downhill side.
                    float caustic = Mathf.Clamp01(1f - Mathf.Abs(r - 0.55f) / 0.2f) * Mathf.Clamp01(-y * 1.2f - 0.2f) * 0.6f;
                    float dark = rim * 0.5f;
                    float bright = body + crescent * 1.1f + glint * 1.5f + caustic;
                    float a = Mathf.Clamp01(dark + bright) * edge;
                    float white = a <= 0.0001f ? 0f : Mathf.Clamp01((bright * (0.55f + 0.45f * Mathf.Clamp01(glint + crescent)) + dark * 0.05f) / (dark + bright));
                    return new Color(white, white, Mathf.Min(1f, white * 1.04f + 0.02f), a);
                });
            }
        }

        /// <summary>The wet line a running drop leaves: soft at the sides, fading toward its start (v = 0).</summary>
        internal static Texture2D WetTrail
        {
            get
            {
                if (_trail != null) return _trail;
                return _trail = Paint(16, 64, delegate(float u, float v)
                {
                    float across = 1f - Mathf.Abs(u - 0.5f) * 2f;
                    float sheen = Mathf.Clamp01(1f - Mathf.Abs(u - 0.62f) / 0.12f);
                    float a = Mathf.Clamp01(across * 1.6f) * (0.15f + 0.85f * v) * (1f - Mathf.Clamp01((v - 0.9f) / 0.1f) * 0.6f);
                    float white = 0.2f + 0.7f * sheen;
                    return new Color(white, white, white, a * (0.35f + 0.4f * sheen));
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

        /// <summary>
        /// A puddle seen from above: a pool with a ragged shore, solid in the middle and thinning to
        /// wet ground at the edge (white; the colour comes from the vertex).
        /// </summary>
        internal static Texture2D Puddle
        {
            get
            {
                if (_puddle != null) return _puddle;
                return _puddle = Paint(128, 128, delegate(float u, float v)
                {
                    float x = (u - 0.5f) * 2f, y = (v - 0.5f) * 2f;
                    float angle = Mathf.Atan2(y, x);
                    // The shore wanders in and out a few times around.
                    float shore = 0.72f + 0.1f * Mathf.Sin(angle * 3f + 1.3f) + 0.06f * Mathf.Sin(angle * 7f + 0.4f) + 0.04f * Mathf.Sin(angle * 13f);
                    float r = Mathf.Sqrt(x * x + y * y) / shore;
                    float pool = Mathf.Clamp01((1f - r) / 0.18f);
                    float wet = Mathf.Clamp01((1.25f - r) / 0.25f) * 0.35f;
                    return new Color(1f, 1f, 1f, Mathf.Max(pool * pool * (3f - 2f * pool), wet));
                });
            }
        }

        /// <summary>A soft puff for spray hanging over the ground.</summary>
        internal static Texture2D Haze
        {
            get
            {
                if (_haze != null) return _haze;
                return _haze = Paint(64, 64, delegate(float u, float v)
                {
                    float x = (u - 0.5f) * 2f, y = (v - 0.5f) * 2f;
                    float a = Mathf.Exp(-(x * x + y * y * 2.2f) * 3f);
                    return new Color(1f, 1f, 1f, a);
                });
            }
        }

        private delegate Color Pixel(float u, float v);

        private static Texture2D Paint(int w, int h, Pixel pixel, bool repeat = false)
        {
            var tex = new Texture2D(w, h, TextureFormat.ARGB32, false);
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    px[y * w + x] = pixel((x + 0.5f) / w, (y + 0.5f) / h);
            return Finish(tex, px, repeat);
        }

        private static Texture2D Finish(Texture2D tex, Color[] px, bool repeat)
        {
            tex.SetPixels(px);
            tex.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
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

        /// <summary>A drop falling into water: a short plip that rises in pitch as the bubble rings.</summary>
        internal static AudioClip Drip(int seed)
        {
            int n = Rate / 12;
            var data = new float[n];
            var rng = new System.Random(seed);
            float f0 = 900f + (float)rng.NextDouble() * 900f;
            double phase = 0.0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float f = f0 * (1f + t * 22f);
                phase += f * 6.2832 / Rate;
                float tap = i < 40 ? (float)(rng.NextDouble() * 2.0 - 1.0) * (1f - i / 40f) * 0.4f : 0f;
                data[i] = (float)Math.Sin(phase) * Mathf.Exp(-t * 70f) * Mathf.Clamp01(t * 3000f) + tap;
            }
            Normalize(data, 0.8f);
            return Clip("kex drip", data);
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
