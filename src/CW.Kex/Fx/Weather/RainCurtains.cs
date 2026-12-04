using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// The rain you look through: three sheets of falling streaks standing around the camera at
    /// five, eleven and twenty-one metres. The single drops of <see cref="RainField"/> are the rain
    /// near you; these fill the air behind them, so a street in the rain is grey with it all the way
    /// down and not empty past a few metres. The sheets lean with the wind like the drops do, and
    /// walls and roofs hide them like anything else, so from indoors they are seen through doors and
    /// windows. The near ones thin out when there is a roof overhead, so a big hall stays dry.
    /// </summary>
    internal sealed class RainCurtains
    {
        private const int Layers = 3, Segments = 20, Rows = 4, PerLayer = Rows * (Segments + 1);

        private static readonly float[] Radius = { 5f, 11f, 21f };
        private static readonly float[] HalfHeight = { 7f, 10f, 15f };
        // How much of the world one copy of the streak picture covers, across and down.
        private static readonly float[] Across = { 3f, 5f, 9f }, Down = { 4f, 6.5f, 11f };
        private static readonly float[] Fall = { 11.5f, 10.5f, 9.5f };
        private static readonly float[] Alpha = { 58f, 80f, 104f };
        private static readonly float[] RowAt = { -1f, -0.45f, 0.5f, 1f };

        private readonly Mesh _mesh;
        private readonly Material _material;
        private readonly Vector3[] _vertices = new Vector3[Layers * PerLayer];
        private readonly Vector2[] _uv = new Vector2[Layers * PerLayer];
        private readonly Color32[] _colors = new Color32[Layers * PerLayer];
        private readonly float[] _scroll = new float[Layers];

        internal RainCurtains()
        {
            var tris = new int[Layers * (Rows - 1) * Segments * 6];
            int t = 0;
            for (int l = 0; l < Layers; l++)
                for (int r = 0; r < Rows - 1; r++)
                    for (int s = 0; s < Segments; s++)
                    {
                        int a = l * PerLayer + r * (Segments + 1) + s, b = a + Segments + 1;
                        tris[t++] = a; tris[t++] = b; tris[t++] = b + 1;
                        tris[t++] = a; tris[t++] = b + 1; tris[t++] = a + 1;
                    }
            _mesh = new Mesh();
            _mesh.hideFlags = HideFlags.HideAndDontSave;
            _mesh.MarkDynamic();
            _mesh.vertices = _vertices;
            _mesh.uv = _uv;
            _mesh.colors32 = _colors;
            _mesh.triangles = tris;
            _material = FxMaterials.WorldBlend(Procedural.RainSheet);
        }

        /// <summary>
        /// One frame for one view. <paramref name="amount"/> 0..1 how hard it rains,
        /// <paramref name="openSky"/> 0..1 how much sky is over the viewer.
        /// </summary>
        internal void Draw(Camera cam, float amount, float openSky, Vector3 wind, float flash, float dt)
        {
            Vector3 eye = cam.transform.position;
            byte grey = (byte)Mathf.Lerp(190f, 255f, flash);
            for (int l = 0; l < Layers; l++)
            {
                _scroll[l] = Mathf.Repeat(_scroll[l] + Fall[l] / Down[l] * dt, 1f);
                // A roof overhead: the near sheets would hang inside the room, the far one is outside most rooms.
                float roofed = l == 0 ? openSky * openSky : (l == 1 ? openSky : Mathf.Lerp(0.55f, 1f, openSky));
                float alpha = Alpha[l] * amount * roofed * Mathf.Lerp(1f, 1.9f, flash);
                float tiles = Mathf.Round(6.2832f * Radius[l] / Across[l]);
                // The sheet leans the way the drops fall.
                Vector3 lean = new Vector3(-wind.x, 0f, -wind.z) / Fall[l];
                for (int r = 0; r < Rows; r++)
                {
                    float h = RowAt[r] * HalfHeight[l];
                    var c = new Color32(grey, grey, (byte)Mathf.Min(255, grey + 12), (byte)((r == 0 || r == Rows - 1) ? 0f : Mathf.Min(255f, alpha)));
                    for (int s = 0; s <= Segments; s++)
                    {
                        int v = l * PerLayer + r * (Segments + 1) + s;
                        float a = s / (float)Segments * 6.2832f + l * 1.3f;
                        _vertices[v] = eye + new Vector3(Mathf.Cos(a) * Radius[l], h, Mathf.Sin(a) * Radius[l]) + lean * h;
                        _uv[v] = new Vector2(s / (float)Segments * tiles + l * 0.37f, h / Down[l] + _scroll[l]);
                        _colors[v] = c;
                    }
                }
            }
            _mesh.vertices = _vertices;
            _mesh.uv = _uv;
            _mesh.colors32 = _colors;
            _mesh.bounds = new Bounds(eye, new Vector3(80f, 80f, 80f));
            Graphics.DrawMesh(_mesh, Matrix4x4.identity, _material, 0, cam);
        }

        internal void Destroy()
        {
            Object.Destroy(_mesh);
            Object.Destroy(_material);
        }
    }
}
