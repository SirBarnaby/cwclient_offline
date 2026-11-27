using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// The sky in the rain: a low deck of grey cloud that closes over the map's own sky as the rain
    /// builds, the colour of the mist at the horizon so the far end of the map melts into it, darker
    /// overhead, drifting with the wind and lit from inside by lightning. It is a dome around the
    /// camera drawn after the map's sky and before anything see-through, so every wall and tree
    /// stands in front of it. While the cloud is thick the sun is behind it: the game's sun disc,
    /// its glare on the lens and its shafts are switched off, and put back when the weather clears.
    /// </summary>
    internal sealed class Overcast
    {
        private const int Rings = 9, Segments = 24;

        private readonly Mesh _mesh;
        private readonly Material _material;
        private readonly Vector3[] _dirs = new Vector3[Rings * Segments];
        private readonly Vector2[] _flat = new Vector2[Rings * Segments], _uv = new Vector2[Rings * Segments];
        private readonly float[] _height = new float[Rings * Segments];
        private readonly Color32[] _colors = new Color32[Rings * Segments];
        private Vector2 _drift;

        private Behaviour _glare, _shafts;
        private Renderer _disc;
        private bool _glareWas, _shaftsWas, _discWas, _sunHidden;
        private Camera _sunFor;

        internal Overcast()
        {
            var tris = new int[(Rings - 1) * Segments * 6];
            int t = 0;
            for (int r = 0; r < Rings; r++)
            {
                // From a little under the horizon to straight up.
                float elevation = Mathf.Lerp(-12f, 90f, r / (float)(Rings - 1)) * Mathf.Deg2Rad;
                float y = Mathf.Sin(elevation), flat = Mathf.Cos(elevation);
                for (int s = 0; s < Segments; s++)
                {
                    float a = s / (float)Segments * 6.2832f;
                    int v = r * Segments + s;
                    _dirs[v] = new Vector3(Mathf.Cos(a) * flat, y, Mathf.Sin(a) * flat);
                    // The deck is flat and overhead: its pattern is large above and crowds together toward the horizon.
                    float spread = 0.4f / (Mathf.Max(0f, y) + 0.35f);
                    _flat[v] = new Vector2(_dirs[v].x * spread, _dirs[v].z * spread);
                    _height[v] = Mathf.Clamp01(y);
                    if (r == Rings - 1) continue;
                    int s1 = (s + 1) % Segments, up = v + Segments, up1 = (r + 1) * Segments + s1, next = r * Segments + s1;
                    tris[t++] = v; tris[t++] = up; tris[t++] = up1;
                    tris[t++] = v; tris[t++] = up1; tris[t++] = next;
                }
            }
            _mesh = new Mesh();
            _mesh.hideFlags = HideFlags.HideAndDontSave;
            _mesh.MarkDynamic();
            _mesh.vertices = _dirs;
            _mesh.uv = _uv;
            _mesh.colors32 = _colors;
            _mesh.triangles = tris;
            _mesh.bounds = new Bounds(Vector3.zero, new Vector3(4f, 4f, 4f));
            _material = FxMaterials.Sky(Procedural.Clouds);
        }

        /// <summary>The colour of the wet air: fog, the horizon and the base of the cloud all take it.</summary>
        internal static Color Mist(float storm, float flash)
        {
            Color mist = Color.Lerp(new Color(0.52f, 0.56f, 0.6f), new Color(0.3f, 0.33f, 0.38f), storm);
            return Color.Lerp(mist, Color.white, flash * 0.6f);
        }

        /// <summary>Once a frame, before the views are drawn: the deck drifts and takes the light of the moment.</summary>
        internal void Update(float amount, float storm, float flash, Vector3 wind, float dt)
        {
            _drift += new Vector2(wind.x, wind.z) * (0.0035f * dt);
            Color low = Mist(storm, flash);
            Color high = low * Mathf.Lerp(0.82f, 0.58f, storm) + Color.white * (flash * 0.35f);
            float cover = Mathf.Clamp01(amount * 1.15f) * Mathf.Lerp(0.86f, 0.97f, storm);
            for (int v = 0; v < _colors.Length; v++)
            {
                Color c = Color.Lerp(low, high, Mathf.Sqrt(_height[v]));
                c.a = cover;
                _colors[v] = c;
                _uv[v] = _flat[v] + _drift;
            }
            _mesh.colors32 = _colors;
            _mesh.uv = _uv;
        }

        /// <summary>Draws the deck for one view.</summary>
        internal void Draw(Camera cam)
        {
            float reach = cam.farClipPlane * 0.9f;
            Graphics.DrawMesh(_mesh, Matrix4x4.TRS(cam.transform.position, Quaternion.identity, new Vector3(reach, reach, reach)), _material, 0, cam);
        }

        /// <summary>The sun goes in when the cloud has closed (<paramref name="hide"/>) and comes back out when it opens.</summary>
        internal void Sun(Camera cam, bool hide)
        {
            if (_sunHidden && (!hide || cam != _sunFor)) ShowSun();
            if (!hide || _sunHidden || cam == null) return;
            _sunFor = cam;
            _sunHidden = true;
            _glare = cam.GetComponent("SunOnGlass") as Behaviour;
            _shafts = cam.GetComponent("SunShafts") as Behaviour;
            GameObject disc = GameObject.Find("SunSprite");
            _disc = disc != null ? disc.renderer : null;
            if (_glare != null) { _glareWas = _glare.enabled; _glare.enabled = false; }
            if (_shafts != null) { _shaftsWas = _shafts.enabled; _shafts.enabled = false; }
            if (_disc != null) { _discWas = _disc.enabled; _disc.enabled = false; }
        }

        private void ShowSun()
        {
            _sunHidden = false;
            if (_glare != null) _glare.enabled = _glareWas;
            if (_shafts != null) _shafts.enabled = _shaftsWas;
            if (_disc != null) _disc.enabled = _discWas;
            _glare = _shafts = null;
            _disc = null;
            _sunFor = null;
        }

        internal void Destroy()
        {
            if (_sunHidden) ShowSun();
            Object.Destroy(_mesh);
            Object.Destroy(_material);
        }
    }
}
