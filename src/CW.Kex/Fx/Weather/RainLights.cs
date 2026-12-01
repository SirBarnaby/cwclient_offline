using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// The lights that make rain shine: muzzle flashes and blasts as they happen, and the lamps and
    /// flashlights that are on near the player. The rain itself stays faint; a drop near one of these
    /// catches its light, most of all when the light is behind it, the way rain glows in a headlight
    /// or around a siren.
    /// </summary>
    internal static class RainLights
    {
        private const int Most = 8;
        private const int Flashes = 6;

        internal struct Lamp
        {
            internal Vector3 At, Dir;
            internal float Range, InvRange, Strength, CosOuter, CosInner;
            internal float R, G, B;
            internal bool Spot;
        }

        private struct Flash
        {
            internal Vector3 At;
            internal float Born, Life, Range, Strength, R, G, B;
        }

        private static readonly Flash[] FlashList = new Flash[Flashes];
        private static int _nextFlash;
        private static readonly List<Light> Scene = new List<Light>();
        private static float _nextSceneLook;

        /// <summary>This frame's lights, nearest first; <see cref="Count"/> of them are in use.</summary>
        internal static readonly Lamp[] Now = new Lamp[Most];
        internal static int Count;

        /// <summary>A gun fired: a short warm light.</summary>
        internal static void Gunshot(Vector3 muzzle, bool own)
        {
            Add(muzzle, own ? 6f : 5f, own ? 2.6f : 2f, 0.07f, 1f, 0.8f, 0.5f);
        }

        internal static void Explosion(Vector3 at, float radius)
        {
            Add(at + Vector3.up * 0.5f, Mathf.Max(14f, radius * 3f), 4f, 0.4f, 1f, 0.7f, 0.38f);
        }

        private static void Add(Vector3 at, float range, float strength, float life, float r, float g, float b)
        {
            FlashList[_nextFlash] = new Flash { At = at, Born = Time.time, Life = life, Range = range, Strength = strength, R = r, G = g, B = b };
            _nextFlash = (_nextFlash + 1) % Flashes;
        }

        /// <summary>Gathers this frame's lights around <paramref name="eye"/>.</summary>
        internal static void Gather(Vector3 eye)
        {
            Count = 0;
            float now = Time.time;
            for (int i = 0; i < Flashes && Count < Most; i++)
            {
                Flash f = FlashList[i];
                float age = now - f.Born;
                if (f.Life <= 0f || age < 0f || age >= f.Life) continue;
                if ((f.At - eye).sqrMagnitude > (f.Range + 25f) * (f.Range + 25f)) continue;
                float left = 1f - age / f.Life;
                Now[Count++] = new Lamp
                {
                    At = f.At, Range = f.Range, InvRange = 1f / f.Range, Strength = f.Strength * left * left,
                    R = f.R, G = f.G, B = f.B
                };
            }

            if (now >= _nextSceneLook) LookForLamps(eye, now);
            for (int i = 0; i < Scene.Count && Count < Most; i++)
            {
                Light l = Scene[i];
                if (l == null || !l.enabled || !l.gameObject.activeInHierarchy || l.intensity <= 0.01f) continue;
                Transform t = l.transform;
                var lamp = new Lamp
                {
                    At = t.position, Dir = t.forward, Range = l.range, InvRange = 1f / Mathf.Max(0.5f, l.range),
                    Strength = Mathf.Min(l.intensity, 3f) * 0.8f, R = l.color.r, G = l.color.g, B = l.color.b,
                    Spot = l.type == LightType.Spot
                };
                if (lamp.Spot)
                {
                    float half = Mathf.Clamp(l.spotAngle, 1f, 170f) * 0.5f * Mathf.Deg2Rad;
                    lamp.CosOuter = Mathf.Cos(half);
                    lamp.CosInner = Mathf.Cos(half * 0.6f);
                }
                Now[Count++] = lamp;
            }
        }

        /// <summary>Twice a second: the lamps and flashlights that are on within reach, nearest first.</summary>
        private static void LookForLamps(Vector3 eye, float now)
        {
            _nextSceneLook = now + 0.5f;
            Scene.Clear();
            foreach (Light l in (Light[])Object.FindObjectsOfType(typeof(Light)))
            {
                if (l == null || !l.enabled || !l.gameObject.activeInHierarchy || l.intensity <= 0.01f) continue;
                if (l.type != LightType.Spot && l.type != LightType.Point) continue;
                if (l.name.StartsWith("Kex", System.StringComparison.Ordinal)) continue; // our own flash lights are counted above
                if ((l.transform.position - eye).sqrMagnitude > (l.range + 22f) * (l.range + 22f)) continue;
                Scene.Add(l);
            }
            Scene.Sort(delegate(Light a, Light b)
            {
                return (a.transform.position - eye).sqrMagnitude.CompareTo((b.transform.position - eye).sqrMagnitude);
            });
            if (Scene.Count > Most) Scene.RemoveRange(Most, Scene.Count - Most);
        }

        /// <summary>
        /// Light caught by a drop at <paramref name="p"/> seen along <paramref name="toEye"/> (unit,
        /// from the drop to the eye): 0 for none, about 1 for a drop in a flashlight beam.
        /// </summary>
        internal static float At(Vector3 p, Vector3 toEye, out float r, out float g, out float b)
        {
            r = g = b = 0f;
            float sum = 0f;
            for (int i = 0; i < Count; i++)
            {
                Lamp l = Now[i];
                float dx = p.x - l.At.x, dy = p.y - l.At.y, dz = p.z - l.At.z;
                float d2 = dx * dx + dy * dy + dz * dz;
                if (d2 >= l.Range * l.Range) continue;
                float d = Mathf.Sqrt(d2) + 0.0001f;
                float fall = 1f - d * l.InvRange;
                float k = fall * fall * l.Strength;
                float ux = dx / d, uy = dy / d, uz = dz / d;
                if (l.Spot)
                {
                    float cos = ux * l.Dir.x + uy * l.Dir.y + uz * l.Dir.z;
                    if (cos <= l.CosOuter) continue;
                    float t = Mathf.Clamp01((cos - l.CosOuter) / Mathf.Max(0.001f, l.CosInner - l.CosOuter));
                    k *= t * t * (3f - 2f * t);
                }
                // Water throws light forward: a drop between the light and the eye shines most.
                float ahead = ux * toEye.x + uy * toEye.y + uz * toEye.z;
                k *= 0.35f + 1.65f * (ahead > 0f ? ahead * ahead : 0f);
                r += l.R * k;
                g += l.G * k;
                b += l.B * k;
                sum += k;
            }
            return sum;
        }
    }
}
