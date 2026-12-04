using System.Collections.Generic;
using UnityEngine;

namespace CW.Bots.Nav
{
    /// <summary>
    /// Lakes, ponds and rivers. The bake lays its places on whatever floor it finds, and the floor of
    /// a lake is floor to it, so bots walked about on the bottom under the water. The water of a map
    /// is found once a load: the colliders on the game's "Water" layer (what grenades bounce off and
    /// bullets splash in) and the flat surfaces drawn with a water shader or named for water.
    /// A place lies under water where such a surface stands over it, more than wading deep, with
    /// open air between them.
    /// </summary>
    internal static class Water
    {
        /// <summary>Deeper than this (m) a place is not walked: ankle-deep water at a shore stays walkable.</summary>
        private const float WadingDepth = 0.45f;

        /// <summary>A surface thicker than this is a volume or a model, not a water surface.</summary>
        private const float Flat = 1.5f;

        /// <summary>A test for "under water", or null where the map has no water.</summary>
        internal static System.Func<Vector3, bool> Finder(int levelMask, out string surfaces)
        {
            var found = new List<Bounds>();
            var names = new List<string>();
            int layer = LayerMask.NameToLayer("Water");
            foreach (Collider c in Object.FindObjectsOfType(typeof(Collider)))
                if (c != null && c.enabled && c.gameObject.layer == layer && c.bounds.size.y < Flat) Add(found, names, c.bounds, c.name);
            foreach (Renderer r in Object.FindObjectsOfType(typeof(Renderer)))
                if (r != null && r.enabled && r.bounds.size.y < Flat && LooksLikeWater(r)) Add(found, names, r.bounds, r.name);
            surfaces = string.Join(", ", names.ToArray());
            if (found.Count == 0) return null;
            Bounds[] water = found.ToArray();
            return at => Under(water, at, levelMask);
        }

        private static void Add(List<Bounds> found, List<string> names, Bounds b, string name)
        {
            found.Add(b);
            if (names.Count < 12) names.Add(name + " at " + b.max.y.ToString("F1") + " m, " + b.size.x.ToString("F0") + "x" + b.size.z.ToString("F0"));
        }

        private static bool LooksLikeWater(Renderer r)
        {
            if (Named(r.name)) return true;
            Material m = r.sharedMaterial;
            return m != null && (Named(m.name) || (m.shader != null && Named(m.shader.name)));
        }

        private static bool Named(string name)
        {
            // Only "water": maps are named for their lakes and rivers, and so are their houses and roads.
            return name != null && name.IndexOf("water", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool Under(Bounds[] water, Vector3 at, int levelMask)
        {
            for (int i = 0; i < water.Length; i++)
            {
                Bounds b = water[i];
                if (at.x < b.min.x || at.x > b.max.x || at.z < b.min.z || at.z > b.max.z) continue;
                float depth = b.max.y - at.y;
                if (depth <= WadingDepth || depth > 60f) continue;
                // Open air up to the surface: a cellar or a tunnel under the lake is dry.
                if (!Physics.Raycast(at + Vector3.up * 0.2f, Vector3.up, depth, levelMask)) return true;
            }
            return false;
        }
    }
}
