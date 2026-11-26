using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// Rain on the lens. Drops land on the screen while you are out in the rain, more when you look
    /// up or run into it. Each one is a small lens: it shows the scene behind it upside down and
    /// squeezed, as a real drop does, with a dark rim and a glint. Small drops sit still; a drop
    /// that has grown heavy runs down, picks up the ones in its way, leaves a trail of small ones
    /// and is pushed sideways when you turn. Under a roof no new drops land and the old ones dry.
    ///
    /// Drawn after the finished frame: the frame is copied through, then all drops go out as one
    /// mesh of little fans that sample the same frame at bent coordinates. While the lens is dry
    /// the effect switches itself off, so a clear day costs no extra copy of the frame.
    /// </summary>
    internal sealed class ScreenDrops : MonoBehaviour
    {
        private const int MaxDrops = 70;
        private const int Segments = 14;

        private sealed class Drop
        {
            public Vector2 At;          // 0..1 across and up the screen
            public float Radius;        // as a share of the screen's height
            public float Speed;         // screen heights a second, downwards
            public float Drift;
            public float TrailIn;
            public float Seed;
        }

        // One drop: a centre point and four rings of Segments points.
        private const int Rings = 4, PerDrop = 1 + Rings * Segments;

        private readonly List<Drop> _drops = new List<Drop>(MaxDrops);
        private Material _lens, _glint;
        private Mesh _lensMesh, _glintMesh;
        private readonly Vector3[] _vertices = new Vector3[MaxDrops * PerDrop], _glintVertices = new Vector3[MaxDrops * 4];
        private readonly Vector2[] _uv = new Vector2[MaxDrops * PerDrop];
        private readonly Color32[] _colors = new Color32[MaxDrops * PerDrop], _glintColors = new Color32[MaxDrops * 4];
        private int _built;
        private float _debt;
        private float _lastYaw, _lastPitch;
        private bool _hasLast;

        /// <summary>0..1: how much rain reaches the lens right now (rain strength times open sky).</summary>
        internal float Wet;

        /// <summary>Set by the weather each frame; cleared drops fade out on their own.</summary>
        internal bool Raining;

        private void OnEnable()
        {
            if (_lens == null) _lens = FxMaterials.ScreenBlend(null);
            if (_glint == null) _glint = FxMaterials.ScreenAdd(Procedural.Dot);
            if (_lensMesh == null) BuildMeshes();
            _hasLast = false;
        }

        private void OnDestroy()
        {
            if (_lens != null) Destroy(_lens);
            if (_glint != null) Destroy(_glint);
            if (_lensMesh != null) Destroy(_lensMesh);
            if (_glintMesh != null) Destroy(_glintMesh);
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            Vector3 euler = transform.eulerAngles;
            float yawRate = 0f, pitchRate = 0f;
            if (_hasLast && dt > 0.0001f)
            {
                yawRate = Mathf.DeltaAngle(_lastYaw, euler.y) / dt;
                pitchRate = Mathf.DeltaAngle(_lastPitch, euler.x) / dt;
            }
            _lastYaw = euler.y;
            _lastPitch = euler.x;
            _hasLast = true;

            bool landing = Raining && Wet > 0.02f;
            if (!landing && _drops.Count == 0)
            {
                // Dry: nothing to draw until the weather switches this back on.
                enabled = false;
                return;
            }
            if (landing)
            {
                // Looking up catches more rain than looking at your feet.
                float tilt = Mathf.Clamp01(0.55f + transform.forward.y * 0.9f);
                _debt += Wet * tilt * 9f * dt;
                while (_debt >= 1f)
                {
                    _debt -= 1f;
                    Land();
                }
            }

            for (int i = _drops.Count - 1; i >= 0; i--)
            {
                Drop d = _drops[i];
                // Dry air shrinks a drop; in the rain it slowly gathers water.
                d.Radius += (Raining ? Wet * 0.0012f - 0.0006f : -0.004f) * dt * (0.5f + d.Seed);
                if (d.Radius < 0.0035f) { _drops.RemoveAt(i); continue; }

                // Heavy enough to break loose: it runs, and runs faster as it grows.
                float heavy = Mathf.Clamp01((d.Radius - 0.016f) / 0.012f);
                d.Speed = Mathf.Lerp(d.Speed, heavy * (0.25f + d.Radius * 14f), 4f * dt);
                d.Drift = Mathf.Lerp(d.Drift, Mathf.Sin(Time.time * 3f + d.Seed * 40f) * 0.03f * heavy, 3f * dt);
                d.At.y -= d.Speed * dt;
                d.At.x += (d.Drift * d.Speed * 4f - yawRate * 0.00035f * (0.3f + heavy)) * dt;
                d.At.y += pitchRate * 0.0002f * (0.3f + heavy) * dt;

                if (d.Speed > 0.08f)
                {
                    d.TrailIn -= dt;
                    if (d.TrailIn <= 0f && _drops.Count < MaxDrops)
                    {
                        d.TrailIn = Random.Range(0.05f, 0.14f);
                        d.Radius *= 0.985f;
                        _drops.Add(new Drop { At = d.At + new Vector2(Random.Range(-0.004f, 0.004f), d.Radius * 0.8f), Radius = Random.Range(0.004f, 0.0075f), Seed = Random.value });
                    }
                }
                if (d.At.y < -0.06f || d.At.x < -0.06f || d.At.x > 1.06f) _drops.RemoveAt(i);
            }
            Merge();
        }

        private void Land()
        {
            if (_drops.Count >= MaxDrops) return;
            _drops.Add(new Drop
            {
                At = new Vector2(Random.value, Random.Range(0.05f, 1f)),
                Radius = Random.value < 0.25f ? Random.Range(0.014f, 0.022f) : Random.Range(0.006f, 0.013f),
                Seed = Random.value
            });
        }

        /// <summary>Two drops that touch become one with the water of both.</summary>
        private void Merge()
        {
            float aspect = Screen.height / (float)Mathf.Max(1, Screen.width);
            for (int i = 0; i < _drops.Count; i++)
            {
                Drop a = _drops[i];
                for (int j = _drops.Count - 1; j > i; j--)
                {
                    Drop b = _drops[j];
                    float dx = (a.At.x - b.At.x) / aspect, dy = a.At.y - b.At.y;
                    float reach = (a.Radius + b.Radius) * 0.8f;
                    if (dx * dx + dy * dy > reach * reach) continue;
                    Drop big = a.Radius >= b.Radius ? a : b;
                    a.At = big.At;
                    a.Speed = Mathf.Max(a.Speed, b.Speed);
                    a.Radius = Mathf.Min(0.034f, Mathf.Sqrt(a.Radius * a.Radius + b.Radius * b.Radius));
                    _drops.RemoveAt(j);
                }
            }
        }

        private void BuildMeshes()
        {
            _lensMesh = new Mesh();
            _lensMesh.hideFlags = HideFlags.HideAndDontSave;
            _lensMesh.MarkDynamic();
            // Per drop: a fan from the centre to the first ring, then a band between each pair of rings.
            var tris = new int[MaxDrops * Segments * (3 + (Rings - 1) * 6)];
            int t = 0;
            for (int d = 0; d < MaxDrops; d++)
            {
                int centre = d * PerDrop;
                for (int s = 0; s < Segments; s++)
                {
                    int s1 = (s + 1) % Segments;
                    tris[t++] = centre;
                    tris[t++] = centre + 1 + s;
                    tris[t++] = centre + 1 + s1;
                    for (int r = 0; r < Rings - 1; r++)
                    {
                        int a = centre + 1 + r * Segments, b = a + Segments;
                        tris[t++] = a + s; tris[t++] = b + s; tris[t++] = b + s1;
                        tris[t++] = a + s; tris[t++] = b + s1; tris[t++] = a + s1;
                    }
                }
            }
            _lensMesh.vertices = _vertices;
            _lensMesh.uv = _uv;
            _lensMesh.colors32 = _colors;
            _lensMesh.triangles = tris;
            _glintMesh = QuadMesh.Make(MaxDrops);
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            Graphics.Blit(source, destination);
            int count = Mathf.Min(_drops.Count, MaxDrops);
            if (count == 0 || _lens == null || _lensMesh == null) return;

            float aspect = source.height / (float)Mathf.Max(1, source.width);
            var glint = new Color32(255, 255, 255, 82);
            for (int i = 0; i < count; i++)
            {
                Drop d = _drops[i];
                Lens(d, i * PerDrop, aspect);
                var at = new Vector3(d.At.x - d.Radius * 0.32f * aspect, d.At.y + d.Radius * 0.34f, 0f);
                QuadMesh.Set(_glintVertices, _glintColors, i, at, Vector3.right, Vector3.up, d.Radius * 0.42f * aspect, d.Radius * 0.42f, glint);
            }
            // Drops that dried since the last frame are folded away off screen.
            var away = new Vector3(-1f, -1f, 0f);
            for (int v = count * PerDrop; v < _built * PerDrop; v++) _vertices[v] = away;
            for (int i = count; i < _built; i++) QuadMesh.Hide(_glintVertices, i, away);
            _built = count;

            _lensMesh.vertices = _vertices;
            _lensMesh.uv = _uv;
            _lensMesh.colors32 = _colors;
            _glintMesh.vertices = _glintVertices;
            _glintMesh.colors32 = _glintColors;

            RenderTexture.active = destination;
            _lens.mainTexture = source;
            GL.PushMatrix();
            GL.LoadOrtho();
            if (_lens.SetPass(0)) Graphics.DrawMeshNow(_lensMesh, Matrix4x4.identity);
            if (_glint.SetPass(0)) Graphics.DrawMeshNow(_glintMesh, Matrix4x4.identity);
            GL.PopMatrix();
        }

        // What the drop shows at each ring: the centre looks at the scene upside down (bend below
        // zero), the bend eases back toward the rim, and the last thin ring is see-through so the
        // edge is soft. Running drops are stretched into a teardrop.
        private static readonly float[] RingAt = { 0.45f, 0.8f, 1f, 1.1f };
        private static readonly float[] RingBend = { -1.5f, -0.6f, 0.55f, 1f };
        private static readonly Color32[] RingColor =
        {
            new Color32(247, 247, 247, 255), new Color32(230, 230, 230, 255), new Color32(158, 158, 158, 235), new Color32(158, 158, 158, 0)
        };

        private void Lens(Drop d, int first, float aspect)
        {
            float stretch = 1f + Mathf.Clamp01(d.Speed * 2f) * 0.7f;
            Corner(first, d.At, Vector2.zero, 0f, new Color32(255, 255, 255, 255), aspect);
            for (int s = 0; s < Segments; s++)
            {
                Vector2 rim = Rim(s / (float)Segments * 6.2832f, d.Radius, stretch, d.Seed);
                for (int r = 0; r < Rings; r++)
                    Corner(first + 1 + r * Segments + s, d.At, rim * RingAt[r], RingBend[r], RingColor[r], aspect);
            }
        }

        /// <summary>The drop's outline at an angle: round, a little uneven, longer above when it runs.</summary>
        private static Vector2 Rim(float angle, float radius, float stretch, float seed)
        {
            float wobble = 1f + 0.07f * Mathf.Sin(angle * 3f + seed * 31f) + 0.04f * Mathf.Sin(angle * 5f + seed * 17f);
            float x = Mathf.Cos(angle) * radius * wobble, y = Mathf.Sin(angle) * radius * wobble;
            if (y > 0f) { y *= stretch; x *= 1f - 0.25f * (stretch - 1f) * (y / (radius * stretch)); }
            return new Vector2(x, y);
        }

        private void Corner(int v, Vector2 centre, Vector2 offset, float bend, Color32 color, float aspect)
        {
            // The lens also magnifies what it shows a little: the bend is taken over a wider patch.
            _uv[v] = new Vector2(Mathf.Clamp(centre.x + offset.x * aspect * bend * 2.2f, 0.002f, 0.998f),
                Mathf.Clamp(centre.y + offset.y * bend * 2.2f, 0.002f, 0.998f));
            _vertices[v] = new Vector3(centre.x + offset.x * aspect, centre.y + offset.y, 0f);
            _colors[v] = color;
        }
    }
}
