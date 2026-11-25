using UnityEngine;

namespace CW.Kex.Fx.Debris
{
    /// <summary>
    /// Loose pieces simulated by the engine's own PhysX: chips knocked out of whatever a bullet hits,
    /// brass that drops from the gun, bounces and rings on the floor, and rubble thrown by an
    /// explosion (which also shoves every piece already lying nearby). All pieces come from one pool
    /// made once; the oldest piece is reused when the pool is out, so the cost has a fixed ceiling.
    /// </summary>
    internal static class DebrisField
    {
        private const float ChipLife = 5f, CasingLife = 7f, FadeTime = 0.4f, FarAway = 70f;

        private static Piece[] _pool;
        private static int _next, _layer = -1, _level, _alive;
        private static Mesh _chipMesh, _casingMesh;
        private static Material[] _palette;
        private static Material _brass;
        private static PhysicMaterial _bounce;
        private static AudioClip[] _tinks;
        private static float _nextTink;

        /// <summary>0 off, 1 low, 2 high (the "PhysX effects" setting).</summary>
        private static int Wanted { get { return FxHost.InMatch ? Mathf.Clamp(KexConfig.PhysXEffects.Value, 0, 2) : 0; } }

        internal static int Alive { get { return _alive; } }

        internal static void Tick()
        {
            int level = Wanted;
            if (level != _level)
            {
                _level = level;
                if (level == 0) { Sleep(); return; }
                Build(level == 1 ? 48 : 160);
            }
            if (_pool == null || level == 0) return;

            float now = Time.time;
            Vector3 eye = FxHost.View.transform.position;
            int alive = 0;
            for (int i = 0; i < _pool.Length; i++)
            {
                Piece p = _pool[i];
                if (!p.Live) continue;
                float left = p.DieAt - now;
                if (left <= 0f || (p.Body.position - eye).sqrMagnitude > FarAway * FarAway) { p.Stop(); continue; }
                alive++;
                // The last moments: shrink away instead of popping out.
                if (left < FadeTime) p.transform.localScale = p.Size * (left / FadeTime);
            }
            _alive = alive;
        }

        /// <summary>A bullet struck the world: chips fly off the surface.</summary>
        internal static void Impact(Vector3 point, Vector3 normal)
        {
            if (_level == 0 || _pool == null || TooFar(point, 45f)) return;
            Material look = Look(point, normal);
            int count = _level == 1 ? Random.Range(2, 4) : Random.Range(4, 8);
            for (int i = 0; i < count; i++)
            {
                Vector3 dir = (normal * Random.Range(1.2f, 3.6f) + Random.insideUnitSphere * 1.6f);
                float size = Random.Range(0.018f, 0.05f);
                Throw(point + normal * 0.04f, dir, new Vector3(size, size * Random.Range(0.4f, 1f), size * Random.Range(0.6f, 1.4f)), look, false, ChipLife);
            }
        }

        /// <summary>A shot was fired: the empty case leaves the gun to the right.</summary>
        internal static void Casing(Vector3 muzzle, Vector3 forward, bool own)
        {
            if (_level == 0 || _pool == null || !KexConfig.PhysXCasings.Value) return;
            // Other players' brass only on high, and only close by.
            if (!own && (_level < 2 || TooFar(muzzle, 22f))) return;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            if (right.sqrMagnitude < 0.01f) right = Vector3.right;
            right.Normalize();
            Vector3 port = muzzle - forward * (own ? 0.42f : 0.5f) + right * 0.05f;
            Vector3 dir = right * Random.Range(1.6f, 2.5f) + Vector3.up * Random.Range(1.1f, 1.9f) - forward * Random.Range(0f, 0.5f);
            Piece p = Throw(port, dir, new Vector3(0.011f, 0.011f, 0.04f), _brass, true, CasingLife);
            if (p != null) p.transform.rotation = Quaternion.LookRotation(forward);
        }

        /// <summary>A grenade or shell: rubble from the ground, and a shove for everything lying around.</summary>
        internal static void Explosion(Vector3 point, float radius)
        {
            if (_level == 0 || _pool == null || TooFar(point, 80f)) return;
            radius = Mathf.Clamp(radius, 3f, 12f);
            Vector3 ground = point, normal = Vector3.up;
            RaycastHit hit;
            if (Physics.Raycast(point + Vector3.up * 0.5f, Vector3.down, out hit, 3f, FxHost.SolidMask)) { ground = hit.point; normal = hit.normal; }
            Material look = Look(ground, normal);
            int count = _level == 1 ? 12 : 30;
            for (int i = 0; i < count; i++)
            {
                Vector3 flat = Random.insideUnitSphere;
                flat.y = 0f;
                Vector3 dir = flat * Random.Range(2f, 6f) + Vector3.up * Random.Range(3f, 8f);
                float size = Random.Range(0.03f, 0.09f);
                Throw(ground + normal * 0.08f + flat * 0.4f, dir, new Vector3(size, size * Random.Range(0.5f, 1f), size * Random.Range(0.6f, 1.5f)), look, false, ChipLife + 1.5f);
            }
            for (int i = 0; i < _pool.Length; i++)
            {
                Piece p = _pool[i];
                if (p.Live) p.Body.AddExplosionForce(0.9f, point, radius, 0.4f, ForceMode.Impulse);
            }
        }

        /// <summary>A casing touched something for the first time: it rings.</summary>
        internal static void Landed(Piece piece, float speed)
        {
            if (_tinks == null || speed < 0.8f || Time.time < _nextTink || FxHost.View == null) return;
            _nextTink = Time.time + 0.05f;
            Vector3 at = piece.transform.position;
            float dist = Vector3.Distance(at, FxHost.View.transform.position);
            if (dist > 14f) return;
            AudioSource.PlayClipAtPoint(_tinks[Random.Range(0, _tinks.Length)], at, Mathf.Clamp01(speed / 4f) * 0.35f);
        }

        internal static void Shutdown()
        {
            if (_pool != null)
                for (int i = 0; i < _pool.Length; i++)
                    if (_pool[i] != null) Object.Destroy(_pool[i].gameObject);
            _pool = null;
            _level = 0;
            _alive = 0;
        }

        private static bool TooFar(Vector3 point, float reach)
        {
            return FxHost.View == null || (point - FxHost.View.transform.position).sqrMagnitude > reach * reach;
        }

        private static void Sleep()
        {
            if (_pool == null) return;
            for (int i = 0; i < _pool.Length; i++)
                if (_pool[i].Live) _pool[i].Stop();
            _alive = 0;
        }

        private static Piece Throw(Vector3 from, Vector3 velocity, Vector3 size, Material look, bool casing, float life)
        {
            Piece p = _pool[_next];
            _next = (_next + 1) % _pool.Length;
            p.Begin(from, velocity, size, casing ? _casingMesh : _chipMesh, look, casing, Time.time + life);
            return p;
        }

        /// <summary>
        /// The chip colour for a surface: the surface's own material colour when it has one, matched
        /// to the nearest of a few fixed chip materials (so the pool never makes materials in play).
        /// </summary>
        private static Material Look(Vector3 point, Vector3 normal)
        {
            Color surface = new Color(0.5f, 0.5f, 0.48f);
            RaycastHit hit;
            if (Physics.Raycast(point + normal * 0.15f, -normal, out hit, 0.4f, FxHost.SolidMask))
            {
                Renderer r = hit.collider.GetComponent<Renderer>();
                Material m = r != null ? r.sharedMaterial : null;
                if (m != null && m.HasProperty("_Color")) surface = Color.Lerp(surface, m.color, 0.6f);
            }
            int best = 0;
            float bestGap = float.MaxValue;
            for (int i = 0; i < _palette.Length; i++)
            {
                Color c = _palette[i].color;
                float gap = Mathf.Abs(c.r - surface.r) + Mathf.Abs(c.g - surface.g) + Mathf.Abs(c.b - surface.b);
                if (gap < bestGap) { bestGap = gap; best = i; }
            }
            return _palette[best];
        }

        private static void Build(int size)
        {
            if (_chipMesh == null)
            {
                _chipMesh = Box();
                _casingMesh = _chipMesh;
                _palette = new[]
                {
                    FxMaterials.Lit(new Color(0.62f, 0.61f, 0.58f)),  // concrete
                    FxMaterials.Lit(new Color(0.34f, 0.34f, 0.35f)),  // asphalt, dark metal
                    FxMaterials.Lit(new Color(0.42f, 0.32f, 0.22f)),  // earth, wood
                    FxMaterials.Lit(new Color(0.68f, 0.58f, 0.42f)),  // sand, plaster
                    FxMaterials.Lit(new Color(0.5f, 0.28f, 0.2f)),    // brick, rust
                    FxMaterials.Lit(new Color(0.85f, 0.85f, 0.83f)),  // white wall, snow
                };
                _brass = FxMaterials.Lit(new Color(0.8f, 0.62f, 0.25f));
                _bounce = new PhysicMaterial("kex debris");
                _bounce.bounciness = 0.38f;
                _bounce.dynamicFriction = 0.55f;
                _bounce.staticFriction = 0.6f;
                _tinks = new[] { Procedural.Tink(1), Procedural.Tink(2), Procedural.Tink(3), Procedural.Tink(4) };
                PickLayer();
            }
            if (_pool != null && _pool.Length == size) return;
            Shutdown();
            _level = Wanted;
            _pool = new Piece[size];
            for (int i = 0; i < size; i++) _pool[i] = Piece.Make(_layer, _chipMesh, _palette[0], _bounce);
            _next = 0;
        }

        /// <summary>
        /// Pieces live on a layer the game does not use, so they can be told to collide with the world
        /// and nothing else: not with each other (cheaper), not with trigger zones (so no game script
        /// ever hears about a chip), and never in the way of the effects' own rays.
        /// </summary>
        private static void PickLayer()
        {
            _layer = 1; // "TransparentFX": the fallback when every layer has a name
            for (int i = 31; i >= 8; i--)
                if (string.IsNullOrEmpty(LayerMask.LayerToName(i))) { _layer = i; break; }
            Physics.IgnoreLayerCollision(_layer, _layer, true);
            Physics.IgnoreLayerCollision(_layer, 2, true);
            int triggers = LayerMask.NameToLayer("triggers");
            if (triggers >= 0) Physics.IgnoreLayerCollision(_layer, triggers, true);
            FxHost.ExcludeFromSolid(_layer);
        }

        private static Mesh Box()
        {
            var mesh = new Mesh();
            mesh.hideFlags = HideFlags.HideAndDontSave;
            // Four corners per face so every face has its own normal and catches the light flat.
            Vector3[] axes = { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
            var v = new Vector3[24];
            var n = new Vector3[24];
            var uv = new Vector2[24];
            var t = new int[36];
            for (int f = 0; f < 6; f++)
            {
                Vector3 a = axes[f];
                Vector3 b = Mathf.Abs(a.y) > 0.5f ? Vector3.forward : Vector3.up;
                Vector3 c = Vector3.Cross(a, b);
                int o = f * 4;
                v[o] = (a - b - c) * 0.5f;
                v[o + 1] = (a + b - c) * 0.5f;
                v[o + 2] = (a + b + c) * 0.5f;
                v[o + 3] = (a - b + c) * 0.5f;
                for (int k = 0; k < 4; k++) { n[o + k] = a; uv[o + k] = new Vector2(k == 1 || k == 2 ? 1f : 0f, k >= 2 ? 1f : 0f); }
                int q = f * 6;
                t[q] = o; t[q + 1] = o + 1; t[q + 2] = o + 2;
                t[q + 3] = o; t[q + 4] = o + 2; t[q + 5] = o + 3;
            }
            mesh.vertices = v;
            mesh.normals = n;
            mesh.uv = uv;
            mesh.triangles = t;
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>One pooled piece: a small box with a rigid body.</summary>
    internal sealed class Piece : MonoBehaviour
    {
        internal Rigidbody Body;
        internal bool Live;
        internal float DieAt;
        internal Vector3 Size;

        private MeshFilter _filter;
        private MeshRenderer _renderer;
        private bool _casing, _rang;

        internal static Piece Make(int layer, Mesh mesh, Material look, PhysicMaterial bounce)
        {
            var go = new GameObject("CW Kex debris");
            go.hideFlags = HideFlags.HideAndDontSave;
            go.layer = layer;
            Piece p = go.AddComponent<Piece>();
            p._filter = go.AddComponent<MeshFilter>();
            p._filter.sharedMesh = mesh;
            p._renderer = go.AddComponent<MeshRenderer>();
            p._renderer.sharedMaterial = look;
#if !TYPECHECK
            p._renderer.castShadows = false;
#endif
            p._renderer.receiveShadows = false;
            BoxCollider box = go.AddComponent<BoxCollider>();
            box.sharedMaterial = bounce;
            p.Body = go.AddComponent<Rigidbody>();
            p.Body.mass = 0.05f;
            p.Body.drag = 0.05f;
            p.Body.angularDrag = 0.4f;
            go.SetActive(false);
            return p;
        }

        internal void Begin(Vector3 from, Vector3 velocity, Vector3 size, Mesh mesh, Material look, bool casing, float dieAt)
        {
            Size = size;
            DieAt = dieAt;
            _casing = casing;
            _rang = false;
            Live = true;
            transform.position = from;
            transform.rotation = Random.rotation;
            transform.localScale = size;
            _filter.sharedMesh = mesh;
            _renderer.sharedMaterial = look;
            gameObject.SetActive(true);
            Body.velocity = velocity;
            Body.angularVelocity = Random.insideUnitSphere * (casing ? 30f : 18f);
        }

        internal void Stop()
        {
            Live = false;
            gameObject.SetActive(false);
        }

        private void OnCollisionEnter(Collision hit)
        {
            if (!_casing || _rang) return;
            _rang = true;
            DebrisField.Landed(this, hit.relativeVelocity.magnitude);
        }
    }
}
