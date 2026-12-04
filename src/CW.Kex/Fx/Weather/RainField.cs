using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// The rain you see in the air and where it lands. Every drop is its own point with its own
    /// speed, pushed by the wind; it is drawn as a streak along its motion as seen from the moving
    /// camera, so running into the rain tilts it toward you and standing still lets it fall straight.
    /// A drop ends on the first surface under it (see <see cref="RoofMap"/>) and throws up a splash:
    /// a ring that spreads on the surface and a small crown of water.
    /// </summary>
    internal sealed class RainField
    {
        private const float HalfWidth = 18f, Below = 7f, Above = 13f;
        private const float StreakSeconds = 0.046f;
        private const int MaxSplashes = 480;

        private readonly RoofMap _roof;
        private readonly int _max;
        private readonly Vector3[] _pos;
        private readonly float[] _speed;
        private readonly Vector3[] _vertices;
        private readonly Color32[] _colors;
        private readonly Mesh _mesh, _glowMesh;
        private readonly Material _material, _glowMaterial;
        private const int MaxGlow = 900;
        private readonly Vector3[] _glowVertices = new Vector3[MaxGlow * 4];
        private readonly Color32[] _glowColors = new Color32[MaxGlow * 4];
        private int _glowUsed;

        private readonly Vector3[] _splashAt = new Vector3[MaxSplashes];
        private readonly float[] _splashAge = new float[MaxSplashes];
        private readonly float[] _splashLife = new float[MaxSplashes];
        private readonly float[] _splashSize = new float[MaxSplashes];
        private readonly Vector3[] _splashVertices = new Vector3[MaxSplashes * 8];
        private readonly Color32[] _splashColors = new Color32[MaxSplashes * 8];
        private readonly Mesh _ringMesh, _crownMesh;
        private readonly Material _ringMaterial, _crownMaterial;
        private int _splashNext;

        private Vector3 _lastCamera;
        private bool _hasLast;
        private float _splashDebt;

        internal RainField(RoofMap roof, int drops)
        {
            _roof = roof;
            _max = drops;
            _pos = new Vector3[drops];
            _speed = new float[drops];
            _vertices = new Vector3[drops * 4];
            _colors = new Color32[drops * 4];
            for (int i = 0; i < drops; i++)
            {
                _pos[i] = new Vector3(Random.Range(-HalfWidth, HalfWidth), Random.Range(-Below, Above), Random.Range(-HalfWidth, HalfWidth));
                _speed[i] = Random.Range(9f, 14f);
            }
            _mesh = QuadMesh.Make(drops);
            _material = FxMaterials.WorldBlend(Procedural.Streak);
            _glowMesh = QuadMesh.Make(MaxGlow);
            _glowMaterial = FxMaterials.WorldAdd(Procedural.Streak);
            _ringMesh = QuadMesh.Make(MaxSplashes);
            _crownMesh = QuadMesh.Make(MaxSplashes);
            _ringMaterial = FxMaterials.WorldBlend(Procedural.Ripple);
            _crownMaterial = FxMaterials.WorldBlend(Procedural.Crown);
            for (int i = 0; i < MaxSplashes; i++) _splashAge[i] = 99f;
        }

        /// <summary>
        /// One frame. <paramref name="amount"/> 0..1 is how hard it rains, <paramref name="wind"/> the
        /// sideways push in metres a second, <paramref name="flash"/> 0..1 lights the drops in lightning.
        /// </summary>
        internal void Draw(Camera cam, float amount, Vector3 wind, float flash, float dt)
        {
            Vector3 eye = cam.transform.position;
            // First frame, or the camera jumped (a respawn): put the whole cloud around the new place.
            if (!_hasLast || (eye - _lastCamera).sqrMagnitude > 25f * 25f)
            {
                for (int i = 0; i < _max; i++)
                    _pos[i] = eye + new Vector3(Random.Range(-HalfWidth, HalfWidth), Random.Range(-Below, Above), Random.Range(-HalfWidth, HalfWidth));
                _hasLast = false;
            }
            Vector3 camVelocity = _hasLast && dt > 0.0001f ? (eye - _lastCamera) / dt : Vector3.zero;
            _lastCamera = eye;
            _hasLast = true;

            int live = Mathf.Clamp(Mathf.RoundToInt(_max * amount), 0, _max);
            // Faint on its own: rain is mostly seen where light catches it.
            byte grey = (byte)Mathf.Lerp(180f, 255f, flash);
            float baseAlpha = Mathf.Lerp(78f, 190f, flash);
            Vector3 hidden = eye + Vector3.down * 500f;
            int glowWas = _glowUsed;
            _glowUsed = 0;
            bool lit = RainLights.Count > 0;

            for (int i = 0; i < _max; i++)
            {
                int v = i * 4;
                if (i >= live)
                {
                    _vertices[v] = _vertices[v + 1] = _vertices[v + 2] = _vertices[v + 3] = hidden;
                    continue;
                }

                Vector3 p = _pos[i];
                var velocity = new Vector3(wind.x, -_speed[i], wind.z);
                p += velocity * dt;

                // The cloud of drops follows the camera: one that leaves the box on a side comes back on the other.
                float dx = p.x - eye.x, dz = p.z - eye.z;
                if (dx > HalfWidth) p.x -= HalfWidth * 2f; else if (dx < -HalfWidth) p.x += HalfWidth * 2f;
                if (dz > HalfWidth) p.z -= HalfWidth * 2f; else if (dz < -HalfWidth) p.z += HalfWidth * 2f;

                float top;
                bool known = _roof.TopAt(p.x, p.z, out top);
                float floor = known ? top : eye.y - Below;
                if (p.y < floor || p.y < eye.y - Below - 2f)
                {
                    if (known && p.y < floor && (i & 3) == 0) Splash(new Vector3(p.x, top, p.z), eye);
                    p.y = eye.y + Above + Random.Range(0f, 3f);
                    p.x = eye.x + Random.Range(-HalfWidth, HalfWidth);
                    p.z = eye.z + Random.Range(-HalfWidth, HalfWidth);
                    _speed[i] = Random.Range(9f, 14f);
                }
                else if (p.y > eye.y + Above + 4f) p.y = eye.y + Above;
                _pos[i] = p;

                // Under a roof seen from above: the drop is still falling toward the roof, draw it only above it.
                Vector3 seen = velocity - camVelocity;
                Vector3 toEye = eye - p;
                float dist = toEye.magnitude;
                // Drops close to the eye cross the view fast and blur into long streaks.
                Vector3 tail = p - seen * (StreakSeconds * (1f + 0.9f * Mathf.Clamp01((5f - dist) / 4f)));
                Vector3 side = Vector3.Cross(seen, toEye);
                float sideLen = side.magnitude;
                if (sideLen < 0.0001f || dist < 0.35f)
                {
                    _vertices[v] = _vertices[v + 1] = _vertices[v + 2] = _vertices[v + 3] = hidden;
                    continue;
                }
                // Far drops are drawn a little wider so they do not vanish between pixels.
                side *= (0.0052f + dist * 0.0011f) / sideLen;
                _vertices[v] = tail - side;
                _vertices[v + 1] = tail + side;
                _vertices[v + 2] = p + side;
                _vertices[v + 3] = p - side;

                // No two drops alike: some catch the light, most are only just there.
                float fade = Mathf.Clamp01((dist - 0.35f) / 1.2f) * Mathf.Clamp01((HalfWidth - dist) / 5f + 0.25f) * (0.45f + 0.55f * ((i * 37) % 100) * 0.01f);
                var c = new Color32(grey, grey, (byte)Mathf.Min(255, grey + 14), (byte)(baseAlpha * fade));
                _colors[v] = _colors[v + 1] = _colors[v + 2] = _colors[v + 3] = c;
                if (lit && dist < 24f && _glowUsed < MaxGlow) Glow(p, tail, side, toEye / dist, fade);
            }
            for (int g = _glowUsed; g < glowWas; g++) QuadMesh.Hide(_glowVertices, g, hidden);
            if (_glowUsed > 0 || glowWas > 0)
            {
                _glowMesh.vertices = _glowVertices;
                _glowMesh.colors32 = _glowColors;
                _glowMesh.bounds = new Bounds(eye, new Vector3(120f, 120f, 120f));
                Graphics.DrawMesh(_glowMesh, Matrix4x4.identity, _glowMaterial, 0, cam);
            }

            _mesh.vertices = _vertices;
            _mesh.colors32 = _colors;
            _mesh.bounds = new Bounds(eye, new Vector3(120f, 120f, 120f));
            Graphics.DrawMesh(_mesh, Matrix4x4.identity, _material, 0, cam);

            // Extra splashes close to the player, where they are looked at: on the ground and on low roofs.
            _splashDebt = Mathf.Min(_splashDebt + amount * 380f * dt, 60f);
            while (_splashDebt >= 1f)
            {
                _splashDebt -= 1f;
                Vector2 r = Random.insideUnitCircle * 11f;
                Vector3 ahead = cam.transform.forward;
                float x = eye.x + r.x + ahead.x * 5f, z = eye.z + r.y + ahead.z * 5f, top;
                if (_roof.TopAt(x, z, out top) && top < eye.y + 3f) Splash(new Vector3(x, top, z), eye);
            }
            DrawSplashes(cam, eye, dt, flash);
        }

        /// <summary>A drop in the light of a flash, a lamp or a flashlight: the same streak again, added as light in the lamp's colour.</summary>
        private void Glow(Vector3 head, Vector3 tail, Vector3 side, Vector3 toEye, float fade)
        {
            float r, g, b;
            float k = RainLights.At(head, toEye, out r, out g, out b);
            if (k < 0.04f) return;
            float most = Mathf.Max(r, Mathf.Max(g, b));
            if (most <= 0f) return;
            float a = Mathf.Clamp01(k) * (0.4f + 0.6f * fade);
            int q = _glowUsed++, v = q * 4;
            Vector3 wide = side * 1.7f;
            _glowVertices[v] = tail - wide;
            _glowVertices[v + 1] = tail + wide;
            _glowVertices[v + 2] = head + wide;
            _glowVertices[v + 3] = head - wide;
            var c = new Color32((byte)(255f * r / most), (byte)(255f * g / most), (byte)(255f * b / most), (byte)(255f * a));
            _glowColors[v] = _glowColors[v + 1] = _glowColors[v + 2] = _glowColors[v + 3] = c;
        }

        /// <summary>A splash on any surface (a rain drop landing, a bullet in a puddle).</summary>
        internal void Splash(Vector3 at, Vector3 eye)
        {
            if ((at - eye).sqrMagnitude > 20f * 20f) return;
            int i = _splashNext;
            _splashNext = (_splashNext + 1) % MaxSplashes;
            _splashAt[i] = at + Vector3.up * 0.015f;
            _splashAge[i] = 0f;
            _splashLife[i] = Random.Range(0.22f, 0.4f);
            _splashSize[i] = Random.Range(0.7f, 1.3f);
        }

        private void DrawSplashes(Camera cam, Vector3 eye, float dt, float flash)
        {
            Vector3 hidden = eye + Vector3.down * 500f;
            Vector3 right = cam.transform.right;
            right.y = 0f;
            right.Normalize();
            byte grey = (byte)Mathf.Lerp(215f, 255f, flash);
            for (int i = 0; i < MaxSplashes; i++)
            {
                int v = i * 4;
                _splashAge[i] += dt;
                float t = _splashAge[i] / _splashLife[i];
                if (t >= 1f)
                {
                    _splashVertices[v] = _splashVertices[v + 1] = _splashVertices[v + 2] = _splashVertices[v + 3] = hidden;
                    _splashVertices[MaxSplashes * 4 + v] = _splashVertices[MaxSplashes * 4 + v + 1] = _splashVertices[MaxSplashes * 4 + v + 2] = _splashVertices[MaxSplashes * 4 + v + 3] = hidden;
                    continue;
                }
                Vector3 p = _splashAt[i];
                float size = _splashSize[i];

                // The ring lies on the surface and spreads.
                float r = (0.03f + 0.16f * t) * size;
                _splashVertices[v] = p + new Vector3(-r, 0f, -r);
                _splashVertices[v + 1] = p + new Vector3(r, 0f, -r);
                _splashVertices[v + 2] = p + new Vector3(r, 0f, r);
                _splashVertices[v + 3] = p + new Vector3(-r, 0f, r);
                var ring = new Color32(grey, grey, grey, (byte)(95f * (1f - t) * (1f - t)));
                _splashColors[v] = _splashColors[v + 1] = _splashColors[v + 2] = _splashColors[v + 3] = ring;

                // The crown stands up, facing the camera, and is gone in the first half of the splash.
                int c = MaxSplashes * 4 + v;
                float ct = Mathf.Clamp01(t * 2f);
                float w = (0.04f + 0.07f * ct) * size, h = (0.05f + 0.12f * Mathf.Sin(ct * Mathf.PI)) * size;
                _splashVertices[c] = p - right * w;
                _splashVertices[c + 1] = p + right * w;
                _splashVertices[c + 2] = p + right * w + Vector3.up * h;
                _splashVertices[c + 3] = p - right * w + Vector3.up * h;
                var crown = new Color32(grey, grey, grey, (byte)(225f * (1f - ct)));
                _splashColors[c] = _splashColors[c + 1] = _splashColors[c + 2] = _splashColors[c + 3] = crown;
            }
            var bounds = new Bounds(eye, new Vector3(120f, 120f, 120f));
            System.Array.Copy(_splashVertices, 0, _ringScratch, 0, MaxSplashes * 4);
            System.Array.Copy(_splashColors, 0, _ringColorScratch, 0, MaxSplashes * 4);
            _ringMesh.vertices = _ringScratch;
            _ringMesh.colors32 = _ringColorScratch;
            _ringMesh.bounds = bounds;
            System.Array.Copy(_splashVertices, MaxSplashes * 4, _ringScratch, 0, MaxSplashes * 4);
            System.Array.Copy(_splashColors, MaxSplashes * 4, _ringColorScratch, 0, MaxSplashes * 4);
            _crownMesh.vertices = _ringScratch;
            _crownMesh.colors32 = _ringColorScratch;
            _crownMesh.bounds = bounds;
            Graphics.DrawMesh(_ringMesh, Matrix4x4.identity, _ringMaterial, 0, cam);
            Graphics.DrawMesh(_crownMesh, Matrix4x4.identity, _crownMaterial, 0, cam);
        }

        private readonly Vector3[] _ringScratch = new Vector3[MaxSplashes * 4];
        private readonly Color32[] _ringColorScratch = new Color32[MaxSplashes * 4];

        internal void Destroy()
        {
            Object.Destroy(_mesh);
            Object.Destroy(_glowMesh);
            Object.Destroy(_glowMaterial);
            Object.Destroy(_ringMesh);
            Object.Destroy(_crownMesh);
            Object.Destroy(_material);
            Object.Destroy(_ringMaterial);
            Object.Destroy(_crownMaterial);
        }
    }
}
