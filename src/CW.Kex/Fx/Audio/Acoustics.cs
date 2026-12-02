using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// Which of the map's colliders sound goes through. Maps are fenced in by invisible walls (on
    /// station 25 m tall boxes named "Restricted" right behind the fence) and dotted with wind and
    /// shadow volumes; the player cannot pass them, but they are air, and a room estimate or a Steam
    /// Audio scene that counts them hears a courtyard where there is open sky. Foliage and other
    /// see-through cut-out surfaces let sound through too.
    /// </summary>
    internal static class Acoustics
    {
        /// <summary>What a collider is to sound.</summary>
        internal enum Surface : byte
        {
            /// <summary>A volume of air: invisible fences, triggers, wind zones.</summary>
            Air,
            /// <summary>Leaves, bushes, nets: sound goes through, but a stand of trees still scatters an echo back.</summary>
            Soft,
            /// <summary>Walls, rock, ground: sound stops and reflects.</summary>
            Hard
        }

        // Lower case parts of object names that mark volumes rather than surfaces.
        private static readonly string[] AirNames =
        {
            "restrict", "shadowzone", "windzone", "trigger", "boundary", "border", "invisible", "invis_",
            "killzone", "deadzone", "outofmap", "out_of_map", "noclip", "playerclip", "clipbrush"
        };

        private static readonly string[] SoftNames = { "tree", "leaf", "leaves", "bush", "grass", "foliage", "listva", "kust", "derevo" };

        private static readonly Dictionary<int, Surface> Known = new Dictionary<int, Surface>();
        private static int _knownFor = -1;

        /// <summary>True when sound passes <paramref name="c"/> as if it were not there.</summary>
        internal static bool Passes(Collider c)
        {
            return Of(c) != Surface.Hard;
        }

        /// <summary>What <paramref name="c"/> is to sound (remembered per collider for the match).</summary>
        internal static Surface Of(Collider c)
        {
            if (c == null) return Surface.Air;
            if (_knownFor != FxHost.MatchSerial)
            {
                _knownFor = FxHost.MatchSerial;
                Known.Clear();
            }
            int id = c.GetInstanceID();
            Surface surface;
            if (Known.TryGetValue(id, out surface)) return surface;
            surface = Decide(c);
            Known[id] = surface;
            return surface;
        }

        private static Surface Decide(Collider c)
        {
            if (c.isTrigger) return Surface.Air;
            string name = c.name.ToLowerInvariant();
            if (Has(name, AirNames)) return Surface.Air;
            if (StartsWord(name, SoftNames)) return Surface.Soft;
            // Wind volumes are named "wind", "wind_2" and so on; windows are walls.
            if (name.StartsWith("wind", System.StringComparison.Ordinal) && !name.StartsWith("window", System.StringComparison.Ordinal)) return Surface.Air;

            Renderer shown = c.GetComponent<Renderer>();
            if (shown == null || !shown.enabled) return IsInvisibleFence(c) ? Surface.Air : Surface.Hard;

            // Cut-out surfaces (leaves, chain-link, nets) are mostly holes. Glass is not: it is drawn
            // as plain transparent and stops sound well enough, so only cut-outs count.
            Material m = shown.sharedMaterial;
            if (m != null && m.shader != null)
            {
                string shader = m.shader.name;
                if (shader.IndexOf("Cutout", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || shader.IndexOf("Particles", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || shader.IndexOf("Tree", System.StringComparison.OrdinalIgnoreCase) >= 0) return Surface.Soft;
            }
            return Surface.Hard;
        }

        /// <summary>
        /// A drawn-nowhere box far taller than anything a player climbs and only a step thick: a fence of
        /// air at the map's edge. Invisible boxes that stand in for drawn props (crates, car bodies,
        /// building walls) are lower or thicker and stay solid.
        /// </summary>
        private static bool IsInvisibleFence(Collider c)
        {
            var box = c as BoxCollider;
            if (box == null) return false;
            Vector3 size = Vector3.Scale(box.size, box.transform.lossyScale);
            float x = Mathf.Abs(size.x), y = Mathf.Abs(size.y), z = Mathf.Abs(size.z);
            float thin = Mathf.Min(x, z), wide = Mathf.Max(x, z);
            return y >= 15f && thin <= 3f && wide >= 6f;
        }

        /// <summary>A word of the name (letters between other characters) starts with one of the parts: "tree_02" yes, "street" no.</summary>
        private static bool StartsWord(string name, string[] parts)
        {
            for (int i = 0; i < name.Length; i++)
            {
                if (!char.IsLetter(name[i]) || (i > 0 && char.IsLetter(name[i - 1]))) continue;
                for (int p = 0; p < parts.Length; p++)
                    if (string.CompareOrdinal(name, i, parts[p], 0, parts[p].Length) == 0) return true;
            }
            return false;
        }

        private static bool Has(string name, string[] parts)
        {
            for (int i = 0; i < parts.Length; i++)
                if (name.IndexOf(parts[i], System.StringComparison.Ordinal) >= 0) return true;
            return false;
        }
    }
}
