using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// The map as triangles in world space, read from what the engine collides with: mesh colliders,
    /// large box colliders and terrain. Things that move (anything with a rigidbody) are left out.
    /// </summary>
    internal static class SceneGeometry
    {
        /// <summary>Adds x,y,z corners and corner numbers; returns how many meshes refused to be read.</summary>
        internal static int Collect(List<float> vertices, List<int> triangles, int maxTriangles)
        {
            int unreadable = 0;
            foreach (MeshCollider mc in (MeshCollider[])Object.FindObjectsOfType(typeof(MeshCollider)))
            {
                if (triangles.Count / 3 >= maxTriangles) break;
                if (!Usable(mc)) continue;
                Mesh mesh = mc.sharedMesh;
                if (mesh == null) continue;
                Vector3[] v;
                int[] t;
                try
                {
                    v = mesh.vertices;
                    t = mesh.triangles;
                }
                catch (System.Exception)
                {
                    unreadable++;
                    continue;
                }
                if (v == null || t == null || v.Length == 0 || t.Length < 3) { unreadable++; continue; }

                int first = vertices.Count / 3;
                Transform tr = mc.transform;
                for (int i = 0; i < v.Length; i++) Add(vertices, tr.TransformPoint(v[i]));
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    triangles.Add(first + t[i]);
                    triangles.Add(first + t[i + 1]);
                    triangles.Add(first + t[i + 2]);
                }
            }

            foreach (BoxCollider box in (BoxCollider[])Object.FindObjectsOfType(typeof(BoxCollider)))
            {
                if (triangles.Count / 3 >= maxTriangles) break;
                if (!Usable(box)) continue;
                Vector3 size = Vector3.Scale(box.size, box.transform.lossyScale);
                if (Mathf.Max(Mathf.Abs(size.x), Mathf.Max(Mathf.Abs(size.y), Mathf.Abs(size.z))) < 1.5f) continue;
                AddBox(vertices, triangles, box);
            }

            foreach (TerrainCollider tc in (TerrainCollider[])Object.FindObjectsOfType(typeof(TerrainCollider)))
            {
                if (triangles.Count / 3 >= maxTriangles) break;
                if (tc.enabled && tc.terrainData != null) AddTerrain(vertices, triangles, tc);
            }
            return unreadable;
        }

        /// <summary>
        /// A cheap fingerprint of the map's solid meshes (how many, how many corners), without copying
        /// any of them: the same map in the next round gives the same number, so its scene is kept.
        /// </summary>
        internal static int Signature()
        {
            unchecked
            {
                int h = 17, n = 0;
                foreach (MeshCollider mc in (MeshCollider[])Object.FindObjectsOfType(typeof(MeshCollider)))
                {
                    if (!Usable(mc) || mc.sharedMesh == null) continue;
                    n++;
                    h += mc.sharedMesh.vertexCount * 31 + (int)(mc.transform.position.x * 4f) * 7 + (int)(mc.transform.position.z * 4f);
                }
                foreach (TerrainCollider tc in (TerrainCollider[])Object.FindObjectsOfType(typeof(TerrainCollider)))
                    if (tc.enabled && tc.terrainData != null) h += tc.terrainData.heightmapResolution * 977;
                return n == 0 ? 0 : h * 397 + n;
            }
        }

        private static bool Usable(Collider c)
        {
            return c != null && c.enabled && !c.isTrigger && c.gameObject.activeInHierarchy && c.attachedRigidbody == null && !Acoustics.Passes(c);
        }

        private static void Add(List<float> vertices, Vector3 p)
        {
            vertices.Add(p.x);
            vertices.Add(p.y);
            vertices.Add(p.z);
        }

        private static readonly int[] BoxFaces =
        {
            0, 1, 2, 0, 2, 3,   4, 6, 5, 4, 7, 6,
            0, 4, 5, 0, 5, 1,   1, 5, 6, 1, 6, 2,
            2, 6, 7, 2, 7, 3,   3, 7, 4, 3, 4, 0
        };

        private static void AddBox(List<float> vertices, List<int> triangles, BoxCollider box)
        {
            int first = vertices.Count / 3;
            Vector3 c = box.center, h = box.size * 0.5f;
            Transform tr = box.transform;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    c.x + ((((i & 1) != 0) ^ ((i & 2) != 0)) ? h.x : -h.x),
                    c.y + (i >= 4 ? h.y : -h.y),
                    c.z + ((i & 2) != 0 ? h.z : -h.z));
                Add(vertices, tr.TransformPoint(corner));
            }
            for (int i = 0; i < BoxFaces.Length; i++) triangles.Add(first + BoxFaces[i]);
        }

        /// <summary>The terrain's height field, thinned to at most 96 by 96 squares.</summary>
        private static void AddTerrain(List<float> vertices, List<int> triangles, TerrainCollider tc)
        {
            TerrainData data = tc.terrainData;
            int res = data.heightmapResolution;
            if (res < 2) return;
            int step = Mathf.Max(1, (res - 1) / 96);
            int cells = (res - 1) / step;
            Vector3 size = data.size, origin = tc.transform.position;
            int first = vertices.Count / 3;
            for (int z = 0; z <= cells; z++)
            {
                for (int x = 0; x <= cells; x++)
                {
                    int hx = Mathf.Min(res - 1, x * step), hz = Mathf.Min(res - 1, z * step);
                    float height = data.GetHeight(hx, hz);
                    Add(vertices, origin + new Vector3(hx / (float)(res - 1) * size.x, height, hz / (float)(res - 1) * size.z));
                }
            }
            int row = cells + 1;
            for (int z = 0; z < cells; z++)
            {
                for (int x = 0; x < cells; x++)
                {
                    int a = first + z * row + x, b = a + 1, c = a + row, d = c + 1;
                    triangles.Add(a); triangles.Add(c); triangles.Add(b);
                    triangles.Add(b); triangles.Add(c); triangles.Add(d);
                }
            }
        }
    }
}
