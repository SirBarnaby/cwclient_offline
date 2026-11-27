using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// The lightning you can see: a forked bolt from the cloud to the ground, far off, somewhere in
    /// the half of the sky the player is looking into. It is made anew for every strike and glows
    /// for as long as the flash lasts. It stands behind the map like the far hills do.
    /// </summary>
    internal sealed class Bolt
    {
        private const int Max = 30;

        private readonly Vector3[] _from = new Vector3[Max], _to = new Vector3[Max];
        private readonly float[] _width = new float[Max];
        private readonly Vector3[] _vertices = new Vector3[Max * 4];
        private readonly Color32[] _colors = new Color32[Max * 4];
        private readonly Mesh _mesh = QuadMesh.Make(Max);
        private readonly Material _material = FxMaterials.WorldAdd(Procedural.Beam);
        private int _count;

        /// <summary>A new strike, <paramref name="reach"/> metres being how far the view goes.</summary>
        internal void Strike(Vector3 eye, Vector3 forward, float reach)
        {
            float bearing = Mathf.Atan2(forward.z, forward.x) + Random.Range(-1.5f, 1.5f);
            float dist = Mathf.Min(reach, 900f) * Random.Range(0.5f, 0.78f);
            var away = new Vector3(Mathf.Cos(bearing), 0f, Mathf.Sin(bearing));
            var across = new Vector3(-away.z, 0f, away.x);
            Vector3 top = eye + away * dist + Vector3.up * (dist * Random.Range(0.42f, 0.6f)) + across * (dist * Random.Range(-0.12f, 0.12f));
            Vector3 foot = eye + away * dist + Vector3.down * (dist * 0.04f);
            _count = 0;
            int fork = Random.Range(5, 10);
            Vector3 at = top;
            const int steps = 16;
            for (int i = 1; i <= steps; i++)
            {
                Vector3 next = Vector3.Lerp(top, foot, i / (float)steps) + (across * Random.Range(-1f, 1f) + Vector3.up * Random.Range(-0.4f, 0.4f)) * (dist * 0.022f * (i < steps ? 1f : 0f));
                Add(at, next, dist * 0.0042f);
                if (i == fork)
                {
                    // One arm leaves the main stroke and dies in the air.
                    Vector3 arm = at;
                    float side = Random.value < 0.5f ? -1f : 1f;
                    for (int k = 0; k < 7; k++)
                    {
                        Vector3 on = arm + (across * side * Random.Range(0.4f, 1.3f) + Vector3.down * Random.Range(0.5f, 1.2f)) * (dist * 0.028f);
                        Add(arm, on, dist * 0.0022f * (1f - k / 8f));
                        arm = on;
                    }
                }
                at = next;
            }
        }

        private void Add(Vector3 from, Vector3 to, float width)
        {
            if (_count >= Max) return;
            _from[_count] = from;
            _to[_count] = to;
            _width[_count] = width;
            _count++;
        }

        /// <summary>Once a frame while the flash is on; <paramref name="flash"/> 0..1 is how bright it is this moment.</summary>
        internal void Update(Vector3 eye, float flash)
        {
            var color = new Color32(225, 232, 255, (byte)(255f * Mathf.Clamp01(flash * 1.4f)));
            for (int i = 0; i < Max; i++)
            {
                if (i >= _count)
                {
                    QuadMesh.Hide(_vertices, i, eye + Vector3.down * 900f);
                    continue;
                }
                int v = i * 4;
                Vector3 side = Vector3.Cross(_to[i] - _from[i], eye - _from[i]).normalized * _width[i];
                _vertices[v] = _from[i] - side;
                _vertices[v + 1] = _from[i] + side;
                _vertices[v + 2] = _to[i] + side;
                _vertices[v + 3] = _to[i] - side;
                _colors[v] = _colors[v + 1] = _colors[v + 2] = _colors[v + 3] = color;
            }
            _mesh.vertices = _vertices;
            _mesh.colors32 = _colors;
            _mesh.bounds = new Bounds(eye, new Vector3(2400f, 2400f, 2400f));
        }

        internal void Draw(Camera cam)
        {
            if (_count > 0) Graphics.DrawMesh(_mesh, Matrix4x4.identity, _material, 0, cam);
        }

        internal void Destroy()
        {
            Object.Destroy(_mesh);
            Object.Destroy(_material);
        }
    }
}
