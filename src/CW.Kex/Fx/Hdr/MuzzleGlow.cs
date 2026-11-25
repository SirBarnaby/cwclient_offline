using UnityEngine;

namespace CW.Kex.Fx.Hdr
{
    /// <summary>
    /// Light from gunfire and explosions. A shot throws a short warm light on the walls around it
    /// and, seen from outside, a glow brighter than white at the muzzle that the bloom picks up.
    /// A few lights at a time, the nearest shots first, so a full lobby firing costs nothing extra.
    /// </summary>
    internal static class MuzzleGlow
    {
        private const int Slots = 6;
        private static readonly Light[] Lights = new Light[Slots];
        private static readonly float[] Born = new float[Slots];
        private static readonly float[] Life = new float[Slots];
        private static readonly float[] Peak = new float[Slots];
        private static readonly float[] Size = new float[Slots];
        private static readonly bool[] Sprite = new bool[Slots];
        private static GameObject _root;
        private static Mesh _mesh;
        private static Material _material;
        private static readonly Vector3[] Vertices = new Vector3[Slots * 3 * 4];
        private static readonly Color32[] Colors = new Color32[Slots * 3 * 4];

        private static bool On { get { return HdrPipeline.Active && KexConfig.HdrMuzzleFlash.Value; } }

        internal static void Flash(Vector3 muzzle, Vector3 forward, bool own)
        {
            if (!On || FxHost.View == null) return;
            float dist = Vector3.Distance(muzzle, FxHost.View.transform.position);
            if (!own && dist > 45f) return;
            // The player's own flash is drawn by the game on the gun; only its light on the world is added.
            Start(muzzle + forward * 0.15f, own ? 2.4f : Mathf.Lerp(2.2f, 1.2f, dist / 45f), 8f, 0.06f, new Color(1f, 0.78f, 0.46f), own ? 0f : 0.45f, dist);
        }

        internal static void Blast(Vector3 point, float radius)
        {
            if (!On || FxHost.View == null) return;
            Start(point + Vector3.up * 0.4f, 4.5f, Mathf.Max(10f, radius * 2.5f), 0.28f, new Color(1f, 0.72f, 0.4f), Mathf.Max(2f, radius * 0.6f), 0f);
        }

        private static void Start(Vector3 at, float intensity, float range, float life, Color color, float sprite, float dist)
        {
            Ensure();
            float now = Time.time;
            // A free slot, else the one that has burnt down furthest.
            int pick = 0;
            float best = float.MaxValue;
            for (int i = 0; i < Slots; i++)
            {
                float left = now - Born[i] >= Life[i] ? -1f : Peak[i] * (1f - (now - Born[i]) / Life[i]);
                if (left < best) { best = left; pick = i; }
            }
            if (best > intensity && dist > 15f) return; // everything alight is brighter and this one is far: skip it

            Light l = Lights[pick];
            l.transform.position = at;
            l.color = color;
            l.range = range;
            l.intensity = intensity;
            l.enabled = true;
            Born[pick] = now;
            Life[pick] = life;
            Peak[pick] = intensity;
            Size[pick] = sprite;
            Sprite[pick] = sprite > 0f;
        }

        /// <summary>
        /// Every frame while HDR runs: fades the lights and draws the glows, for <paramref name="cam"/>
        /// alone or, with <paramref name="everyView"/>, for every camera on screen (split-screen).
        /// </summary>
        internal static void Draw(Camera cam, bool everyView)
        {
            if (_root == null) return;
            float now = Time.time;
            Vector3 right = cam.transform.right, up = cam.transform.up;
            Vector3 hidden = cam.transform.position + Vector3.down * 900f;
            bool any = false;
            for (int i = 0; i < Slots; i++)
            {
                float t = Life[i] <= 0f ? 1f : (now - Born[i]) / Life[i];
                Light l = Lights[i];
                bool alive = t < 1f;
                if (l.enabled != alive) l.enabled = alive;
                float glow = alive ? (1f - t) * (1f - t) : 0f;
                if (alive) l.intensity = Peak[i] * glow;

                // Three stacked layers: together they add up to well over white, which is what blooms.
                for (int layer = 0; layer < 3; layer++)
                {
                    int v = (i * 3 + layer) * 4;
                    if (!alive || !Sprite[i])
                    {
                        Vertices[v] = Vertices[v + 1] = Vertices[v + 2] = Vertices[v + 3] = hidden;
                        continue;
                    }
                    any = true;
                    float r = Size[i] * (0.5f + 0.5f * layer) * (0.7f + 0.3f * glow);
                    Vector3 p = l.transform.position;
                    Vertices[v] = p - right * r - up * r;
                    Vertices[v + 1] = p + right * r - up * r;
                    Vertices[v + 2] = p + right * r + up * r;
                    Vertices[v + 3] = p - right * r + up * r;
                    var c = new Color32(255, (byte)(200 - layer * 30), (byte)(120 - layer * 30), (byte)(255f * glow));
                    Colors[v] = Colors[v + 1] = Colors[v + 2] = Colors[v + 3] = c;
                }
            }
            if (!any) return;
            _mesh.vertices = Vertices;
            _mesh.colors32 = Colors;
            _mesh.bounds = new Bounds(cam.transform.position, new Vector3(400f, 400f, 400f));
            Graphics.DrawMesh(_mesh, Matrix4x4.identity, _material, 0, everyView ? null : cam);
        }

        private static void Ensure()
        {
            if (_root != null) return;
            _root = new GameObject("CW Kex muzzle light");
            _root.hideFlags = HideFlags.HideAndDontSave;
            for (int i = 0; i < Slots; i++)
            {
                var go = new GameObject("light " + i);
                go.hideFlags = HideFlags.HideAndDontSave;
                go.transform.parent = _root.transform;
                Light l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.shadows = LightShadows.None;
                l.enabled = false;
                Lights[i] = l;
                Born[i] = -10f;
            }
            _material = FxMaterials.WorldAdd(Procedural.Dot);
            _mesh = QuadMesh.Make(Slots * 3);
        }

        internal static void Clear()
        {
            if (_root != null) Object.Destroy(_root);
            _root = null;
            if (_mesh != null) Object.Destroy(_mesh);
            if (_material != null) Object.Destroy(_material);
            _mesh = null;
            _material = null;
        }
    }

    /// <summary>The sun as a light source you can look at: a glow in the sky that hides behind buildings and blooms.</summary>
    internal static class SunGlow
    {
        private static Mesh _mesh;
        private static Material _material;
        private static readonly Vector3[] Vertices = new Vector3[12];
        private static readonly Color32[] Colors = new Color32[12];

        internal static void Draw(Camera cam, bool everyView)
        {
            if (!KexConfig.HdrSunGlow.Value) return;
            Light sun = SceneLights.Main;
            if (sun == null) return;
            Vector3 toSun = -sun.transform.forward;
            if (toSun.y < 0.03f) return;
            // Rain and storm clouds cover it.
            float clear = 1f - Weather.WeatherDirector.Amount;
            if (clear <= 0.02f) return;

            if (_mesh == null)
            {
                _mesh = QuadMesh.Make(3);
                _material = FxMaterials.WorldAdd(Procedural.Dot);
            }
            float far = cam.farClipPlane * 0.85f;
            Vector3 centre = cam.transform.position + toSun * far;
            Vector3 right = Vector3.Cross(Vector3.up, toSun).normalized, up = Vector3.Cross(toSun, right);
            for (int layer = 0; layer < 3; layer++)
            {
                float r = far * (0.035f + 0.05f * layer);
                int v = layer * 4;
                Vertices[v] = centre - right * r - up * r;
                Vertices[v + 1] = centre + right * r - up * r;
                Vertices[v + 2] = centre + right * r + up * r;
                Vertices[v + 3] = centre - right * r + up * r;
                Color sc = sun.color;
                var c = new Color32((byte)(255f * sc.r), (byte)(240f * sc.g), (byte)(210f * sc.b), (byte)(255f * clear * (layer == 0 ? 1f : 0.45f)));
                Colors[v] = Colors[v + 1] = Colors[v + 2] = Colors[v + 3] = c;
            }
            _mesh.vertices = Vertices;
            _mesh.colors32 = Colors;
            _mesh.bounds = new Bounds(cam.transform.position, Vector3.one * far * 3f);
            Graphics.DrawMesh(_mesh, Matrix4x4.identity, _material, 0, everyView ? null : cam);
        }
    }

    /// <summary>A mesh of loose quads whose corners and colours are rewritten every frame.</summary>
    internal static class QuadMesh
    {
        internal static Mesh Make(int quads)
        {
            var mesh = new Mesh();
            mesh.hideFlags = HideFlags.HideAndDontSave;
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
    }
}
