using UnityEngine;

namespace CW.Kex.Fx
{
    /// <summary>A mesh of loose quads whose corners and colours are rewritten every frame.</summary>
    internal static class QuadMesh
    {
        internal static Mesh Make(int quads)
        {
            var mesh = new Mesh();
            mesh.hideFlags = HideFlags.HideAndDontSave;
            mesh.MarkDynamic();
            var uv = new Vector2[quads * 4];
            var tris = new int[quads * 6];
            for (int i = 0; i < quads; i++)
            {
                uv[i * 4] = new Vector2(0f, 0f);
                uv[i * 4 + 1] = new Vector2(1f, 0f);
                uv[i * 4 + 2] = new Vector2(1f, 1f);
                uv[i * 4 + 3] = new Vector2(0f, 1f);
                tris[i * 6] = i * 4;
                tris[i * 6 + 1] = i * 4 + 1;
                tris[i * 6 + 2] = i * 4 + 2;
                tris[i * 6 + 3] = i * 4;
                tris[i * 6 + 4] = i * 4 + 2;
                tris[i * 6 + 5] = i * 4 + 3;
            }
            mesh.vertices = new Vector3[quads * 4];
            mesh.uv = uv;
            mesh.colors32 = new Color32[quads * 4];
            mesh.triangles = tris;
            return mesh;
        }

        /// <summary>Hands this frame's corners and colours to the mesh, drawn wherever <paramref name="bounds"/> is in view.</summary>
        internal static void Upload(Mesh mesh, Vector3[] vertices, Color32[] colors, Bounds bounds)
        {
            mesh.vertices = vertices;
            mesh.colors32 = colors;
            mesh.bounds = bounds;
        }

        /// <summary>Writes quad <paramref name="quad"/> as a square of half-size <paramref name="rx"/> by <paramref name="ry"/> around <paramref name="centre"/>, in one colour.</summary>
        internal static void Set(Vector3[] vertices, Color32[] colors, int quad, Vector3 centre, Vector3 right, Vector3 up, float rx, float ry, Color32 color)
        {
            int v = quad * 4;
            Vector3 r = right * rx, u = up * ry;
            vertices[v] = centre - r - u;
            vertices[v + 1] = centre + r - u;
            vertices[v + 2] = centre + r + u;
            vertices[v + 3] = centre - r + u;
            colors[v] = colors[v + 1] = colors[v + 2] = colors[v + 3] = color;
        }

        /// <summary>Folds quad <paramref name="quad"/> into one point so it draws nothing.</summary>
        internal static void Hide(Vector3[] vertices, int quad, Vector3 at)
        {
            int v = quad * 4;
            vertices[v] = vertices[v + 1] = vertices[v + 2] = vertices[v + 3] = at;
        }
    }
}
