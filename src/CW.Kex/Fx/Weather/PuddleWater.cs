using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// The puddles as mirrors: each one a small grid lying on the ground that shows the mirrored
    /// world (<see cref="PuddleMirror"/>) where it lies on screen. Water reflects little seen from
    /// above and nearly everything at a low angle, so each corner of the grid takes as much of the
    /// picture as the angle to the eye says. Rain on the water makes the reflection wobble: the
    /// corners look a little to the side, by small waves that run across the pool.
    /// </summary>
    internal sealed class PuddleWater
    {
        private const int Grid = 6, Side = Grid + 1, PerPuddle = Side * Side;

        private readonly int _max;
        private readonly Vector3[] _vertices;
        private readonly Vector2[] _onScreen;
        private readonly Color32[] _colors;
        private readonly Mesh _mesh;
        private readonly Material _material;
        private int _count, _shown;

        /// <summary>How much the ground under the water darkens (alpha) and toward what colour.</summary>
        private static readonly Color Deep = new Color(0.04f, 0.045f, 0.05f, 0.62f);

        internal PuddleWater(int puddles)
        {
            _max = puddles;
            _vertices = new Vector3[puddles * PerPuddle];
            _onScreen = new Vector2[puddles * PerPuddle];
            var shape = new Vector2[puddles * PerPuddle];
            _colors = new Color32[puddles * PerPuddle];
            var tris = new int[puddles * Grid * Grid * 6];
            int t = 0;
            for (int p = 0; p < puddles; p++)
            {
                int b = p * PerPuddle;
                for (int z = 0; z < Grid; z++)
                    for (int x = 0; x < Grid; x++)
                    {
                        int a = b + z * Side + x;
                        tris[t++] = a; tris[t++] = a + Side; tris[t++] = a + Side + 1;
                        tris[t++] = a; tris[t++] = a + Side + 1; tris[t++] = a + 1;
                    }
                for (int z = 0; z < Side; z++)
                    for (int x = 0; x < Side; x++)
                        shape[b + z * Side + x] = new Vector2(x / (float)Grid, z / (float)Grid);
            }
            _mesh = new Mesh();
            _mesh.hideFlags = HideFlags.HideAndDontSave;
            _mesh.MarkDynamic();
            _mesh.vertices = _vertices;
            _mesh.uv = _onScreen;
            _mesh.uv2 = shape;
            _mesh.colors32 = _colors;
            _mesh.triangles = tris;
            _material = FxMaterials.Puddle(Procedural.Puddle);
            _material.color = Deep;
            // Nothing mirrored yet: black adds nothing.
            _material.mainTexture = Procedural.Black;
        }

        internal int Max { get { return _max; } }

        /// <summary>The card runs the water's shader (fixed-function, two passes).</summary>
        internal bool Drawable { get { return _material.shader != null && _material.shader.isSupported; } }

        /// <summary>Puddles placed this frame.</summary>
        internal int Count { get { return _count; } }

        internal void Begin()
        {
            _count = 0;
        }

        /// <summary>
        /// One puddle this frame: its centre on the water's surface, its two directions on the ground
        /// and half-sizes along them; <paramref name="alpha"/> 0..1 how much of it there is (filling,
        /// fading with distance); <paramref name="mirrored"/> false where the water is too far above or
        /// below the mirror to show it (it is only dark then).
        /// </summary>
        internal void Add(Vector3 centre, Vector3 right, Vector3 across, float halfX, float halfZ, Vector3 eye, float alpha, float brightness, bool mirrored)
        {
            if (_count >= _max) return;
            int b = _count * PerPuddle;
            _count++;
            byte a = (byte)(255f * Mathf.Clamp01(alpha));
            for (int z = 0; z < Side; z++)
                for (int x = 0; x < Side; x++)
                {
                    int v = b + z * Side + x;
                    Vector3 p = centre + right * (halfX * (x / (float)Grid * 2f - 1f)) + across * (halfZ * (z / (float)Grid * 2f - 1f));
                    _vertices[v] = p;
                    // Water's reflection with the angle: about two fifths looking down at your feet, nearly all of it far off.
                    Vector3 to = eye - p;
                    float d = to.magnitude;
                    float cos = d > 0.001f ? Mathf.Clamp01(to.y / d) : 1f;
                    float grazing = 1f - cos;
                    float reflects = mirrored ? (0.4f + 0.6f * grazing * grazing * Mathf.Sqrt(grazing)) * brightness : 0f;
                    byte k = (byte)(255f * Mathf.Clamp01(reflects));
                    _colors[v] = new Color32(k, k, k, a);
                }
        }

        /// <summary>Queues this frame's puddles for <paramref name="cam"/>; the picture in them is put in by <see cref="Project"/>.</summary>
        internal void Draw(Camera cam, Vector3 eye)
        {
            Vector3 hidden = eye + Vector3.down * 500f;
            for (int v = _count * PerPuddle; v < _shown * PerPuddle; v++) _vertices[v] = hidden;
            bool any = _count > 0 || _shown > 0;
            _shown = _count;
            if (!any) return;
            _mesh.vertices = _vertices;
            _mesh.colors32 = _colors;
            _mesh.bounds = new Bounds(eye, new Vector3(120f, 120f, 120f));
            Graphics.DrawMesh(_mesh, Matrix4x4.identity, _material, 0, cam);
        }

        /// <summary>
        /// Right before the view is drawn: each corner looks up the mirrored picture where it lies on
        /// screen (<paramref name="worldToScreen"/> is the view's projection times its world-to-camera
        /// matrix), shifted a little by the waves the rain makes.
        /// </summary>
        internal void Project(Texture picture, Matrix4x4 worldToScreen, float rain, float time)
        {
            if (_count == 0 || picture == null) return;
            _material.mainTexture = picture;
            float wave = 0.0025f + 0.006f * rain;
            int n = _count * PerPuddle;
            for (int v = 0; v < n; v++)
            {
                Vector3 p = _vertices[v];
                Vector4 c = worldToScreen * new Vector4(p.x, p.y, p.z, 1f);
                float w = Mathf.Max(c.w, 0.05f);
                // Waves: a few crossing ripples, smaller far away (they are the size of the water, not of the screen).
                float scale = wave / Mathf.Max(1f, w * 0.35f);
                float du = (Mathf.Sin(p.x * 9.1f + time * 3.3f) + Mathf.Sin(p.z * 6.7f - time * 2.6f + p.x * 2.1f)) * scale;
                float dv = (Mathf.Sin(p.z * 8.3f + time * 2.9f) + Mathf.Sin(p.x * 7.4f + time * 3.7f - p.z * 1.7f)) * scale;
                _onScreen[v] = new Vector2(c.x / w * 0.5f + 0.5f + du, c.y / w * 0.5f + 0.5f + dv);
            }
            _mesh.uv = _onScreen;
        }

        internal void Destroy()
        {
            Object.Destroy(_mesh);
            Object.Destroy(_material);
        }
    }
}
