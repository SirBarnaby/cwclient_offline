using UnityEngine;

namespace CW.Kex.Fx.Debris
{
    /// <summary>
    /// Rubble simulated by the engine's own PhysX, in the manner of the PhysX showcase games (Mafia
    /// II's crumbling concrete, Batman: Arkham's litter, Borderlands 2's chunks): a blast tears a
    /// heap of the ground it went off on into the air, big lumps and gravel and grit, coloured like
    /// that ground, with a spray of glowing embers that cool as they fall. The rubble stays where it
    /// lands for the rest of the match, piling up as the fight goes on; the next blast throws it
    /// about again, walking through it kicks it aside, and bullets striking near it make it jump.
    /// Bullets also knock chips off what they hit, which stay too. One pool of pieces is made once;
    /// when it is used up, the oldest piece no one is looking at goes first, so the cost has a fixed
    /// ceiling. The game's own shell casings are left to the game.
    /// </summary>
    internal static class DebrisField
    {
        private const float EmberLife = 2.2f, FadeTime = 0.4f, Forever = float.MaxValue;
        private const int Shapes = 6;

        private static Piece[] _pool;
        private static int _next, _layer = -1, _level;
        private static Mesh[] _rocks;
        private static Material[] _palette;
        private static Material _ember;
        private static PhysicMaterial _rough;
        private static Vector3 _lastEye;
        private static bool _haveEye;

        /// <summary>0 off, 1 low, 2 high (the "PhysX effects" setting).</summary>
        private static int Wanted { get { return FxHost.InMatch ? Mathf.Clamp(KexConfig.PhysXEffects.Value, 0, 2) : 0; } }

        /// <summary>Pieces lying in the world now (for the self-test and the log).</summary>
        internal static int Lying { get; private set; }

        internal static void Tick()
        {
            int level = Wanted;
            if (level != _level)
            {
                _level = level;
                if (level == 0) { Sleep(); return; }
                Build(level == 1 ? 220 : 560);
            }
            if (_pool == null || level == 0) return;

            float now = Time.time;
            Vector3 eye = FxHost.View.transform.position;
            // The player's feet, and how they moved since the last frame: walking through rubble kicks it.
            Vector3 feet = eye + Vector3.down * 1.55f;
            Vector3 step = _haveEye ? eye - _lastEye : Vector3.zero;
            _lastEye = eye;
            _haveEye = true;
            step.y = 0f;
            float dt = Mathf.Max(Time.deltaTime, 0.001f);
            Vector3 walk = step.sqrMagnitude > 0.0001f && step.sqrMagnitude < 1f ? step / dt : Vector3.zero;
            int lying = 0;
            for (int i = 0; i < _pool.Length; i++)
            {
                Piece p = _pool[i];
                if (!p.Live) continue;
                Vector3 at = p.Body.position;
                float left = p.DieAt - now;
                // Lost under the map: gone. Embers burn out.
                if (left <= 0f || at.y < feet.y - 200f) { p.Stop(); continue; }
                if (left < FadeTime) p.transform.localScale = p.Size * (left / FadeTime);
                if (p.DieAt >= Forever) lying++;
                if (walk != Vector3.zero)
                {
                    Vector3 d = at - feet;
                    if (d.y > -0.3f && d.y < 0.5f && d.x * d.x + d.z * d.z < 0.42f * 0.42f)
                    {
                        Vector3 kick = walk * 0.9f + Vector3.up * (0.6f + 0.25f * walk.magnitude);
                        p.Body.WakeUp();
                        p.Body.velocity = kick * Random.Range(0.6f, 1.1f);
                        p.Body.angularVelocity = Random.insideUnitSphere * 12f;
                    }
                }
            }
            Lying = lying;
        }

        /// <summary>A bullet struck the world: chips fly off the surface, and rubble lying close by jumps.</summary>
        internal static void Impact(Vector3 point, Vector3 normal)
        {
            if (_level == 0 || _pool == null || TooFar(point, 45f)) return;
            Shove(point, 0.12f, 0.8f, 0.6f);
            Material look = Look(point, normal);
            int count = _level == 1 ? Random.Range(2, 4) : Random.Range(4, 8);
            for (int i = 0; i < count; i++)
            {
                Vector3 dir = (normal * Random.Range(1.2f, 3.6f) + Random.insideUnitSphere * 1.6f);
                float size = Random.Range(0.012f, 0.04f);
                Throw(point + normal * 0.04f, dir, Lump(size), look, Forever, false);
            }
            // Dark metal throws sparks.
            if (look == _palette[1])
                for (int i = 0; i < (_level == 1 ? 2 : 4); i++)
                    Throw(point + normal * 0.03f, normal * Random.Range(2f, 5f) + Random.insideUnitSphere * 2.5f, Vector3.one * 0.006f, _ember, Time.time + Random.Range(0.25f, 0.6f), true);
        }

        /// <summary>A grenade or shell: a heap of the ground torn up, embers, and a shove for everything lying around.</summary>
        internal static void Explosion(Vector3 point, float radius)
        {
            if (_level == 0 || _pool == null || TooFar(point, 90f)) return;
            radius = Mathf.Clamp(radius, 3f, 12f);
            Vector3 ground = point, normal = Vector3.up;
            RaycastHit hit;
            if (Physics.Raycast(point + Vector3.up * 0.5f, Vector3.down, out hit, 3f, FxHost.SolidMask)) { ground = hit.point; normal = hit.normal; }
            Material look = Look(ground, normal);
            bool high = _level == 2;

            // What was already lying here goes up first.
            Shove(point, radius, high ? 7f : 5f, 1.2f);

            // Big lumps: slow, heavy, they cast shadows. Then stones, then gravel and grit, fastest.
            Burst(ground, normal, look, high ? 9 : 4, 0.09f, 0.2f, 2.5f, 6.5f, true);
            Burst(ground, normal, look, high ? 46 : 18, 0.035f, 0.085f, 3.5f, 10f, high);
            Burst(ground, normal, look, high ? 70 : 26, 0.012f, 0.032f, 5f, 15f, false);

            // Embers: bright, fast, cooling to nothing as they fall.
            int embers = high ? 26 : 10;
            for (int i = 0; i < embers; i++)
            {
                Vector3 dir = Random.onUnitSphere;
                if (dir.y < 0f) dir.y = -dir.y;
                Throw(point + dir * 0.3f, dir * Random.Range(5f, 16f), Vector3.one * Random.Range(0.008f, 0.016f), _ember, Time.time + Random.Range(EmberLife * 0.5f, EmberLife), true);
            }
        }

        private static void Burst(Vector3 ground, Vector3 normal, Material look, int count, float small, float big, float slow, float fast, bool shadows)
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 flat = Random.insideUnitSphere;
                flat -= normal * Vector3.Dot(flat, normal);
                // Mostly up and out in a cone, the way a crater throws its ejecta.
                Vector3 dir = (flat.normalized * Random.Range(0.35f, 1f) + normal * Random.Range(0.9f, 1.8f)).normalized;
                float size = Random.Range(small, big);
                Piece p = Throw(ground + normal * 0.1f + flat * 0.5f, dir * Random.Range(slow, fast), Lump(size), look, Forever, false);
                if (p != null) p.Shadows(shadows);
            }
        }

        /// <summary>Wakes and throws the pieces lying within <paramref name="radius"/> of <paramref name="at"/>.</summary>
        private static void Shove(Vector3 at, float radius, float force, float lift)
        {
            float r2 = radius * radius;
            for (int i = 0; i < _pool.Length; i++)
            {
                Piece p = _pool[i];
                if (!p.Live || (p.Body.position - at).sqrMagnitude > r2) continue;
                p.Body.WakeUp();
                p.Body.AddExplosionForce(force * p.Body.mass, at, radius, lift, ForceMode.Impulse);
            }
        }

        private static Vector3 Lump(float size)
        {
            return new Vector3(size * Random.Range(0.8f, 1.25f), size * Random.Range(0.5f, 0.95f), size * Random.Range(0.75f, 1.35f));
        }

        internal static void Shutdown()
        {
            if (_pool != null)
                for (int i = 0; i < _pool.Length; i++)
                    if (_pool[i] != null) Object.Destroy(_pool[i].gameObject);
            _pool = null;
            _level = 0;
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
        }

        private static Piece Throw(Vector3 from, Vector3 velocity, Vector3 size, Material look, float dieAt, bool ember)
        {
            Piece p = Free();
            p.Begin(from, velocity, size, ember ? _rocks[0] : _rocks[Random.Range(0, _rocks.Length)], look, dieAt, ember);
            return p;
        }

        /// <summary>
        /// The next piece to use: a free one if there is one, else the oldest that is out of sight
        /// (looked for among the next few), else simply the oldest.
        /// </summary>
        private static Piece Free()
        {
            int n = _pool.Length;
            for (int k = 0; k < n; k++)
            {
                Piece p = _pool[(_next + k) % n];
                if (p.Live) continue;
                _next = (_next + k + 1) % n;
                return p;
            }
            for (int k = 0; k < 24; k++)
            {
                Piece p = _pool[(_next + k) % n];
                if (p.Seen) continue;
                _next = (_next + k + 1) % n;
                return p;
            }
            Piece oldest = _pool[_next];
            _next = (_next + 1) % n;
            return oldest;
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
            if (_rocks == null)
            {
                _rocks = new Mesh[Shapes];
                for (int i = 0; i < Shapes; i++) _rocks[i] = Rock(1000 + i * 7919);
                _palette = new[]
                {
                    FxMaterials.Lit(new Color(0.62f, 0.61f, 0.58f)),  // concrete
                    FxMaterials.Lit(new Color(0.34f, 0.34f, 0.35f)),  // asphalt, dark metal
                    FxMaterials.Lit(new Color(0.42f, 0.32f, 0.22f)),  // earth, wood
                    FxMaterials.Lit(new Color(0.68f, 0.58f, 0.42f)),  // sand, plaster
                    FxMaterials.Lit(new Color(0.5f, 0.28f, 0.2f)),    // brick, rust
                    FxMaterials.Lit(new Color(0.85f, 0.85f, 0.83f)),  // white wall, snow
                };
                _ember = FxMaterials.Glow(new Color(1f, 0.62f, 0.22f));
                _rough = new PhysicMaterial("kex rubble");
                _rough.bounciness = 0.18f;
                _rough.dynamicFriction = 0.75f;
                _rough.staticFriction = 0.9f;
                PickLayer();
            }
            if (_pool != null && _pool.Length == size) return;
            Shutdown();
            _level = Wanted;
            _pool = new Piece[size];
            for (int i = 0; i < size; i++) _pool[i] = Piece.Make(_layer, _rocks[0], _palette[0], _rough);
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

        /// <summary>
        /// A broken lump: an octahedron cut once more into 32 faces, each corner pushed in or out at
        /// random, every face flat so it catches the light like a fresh fracture.
        /// </summary>
        private static Mesh Rock(int seed)
        {
            var rnd = new System.Random(seed);
            var corners = new System.Collections.Generic.List<Vector3>
            {
                Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back
            };
            int[] faces = { 0, 2, 4, 4, 2, 1, 1, 2, 5, 5, 2, 0, 4, 3, 0, 1, 3, 4, 5, 3, 1, 0, 3, 5 };
            var tris = new System.Collections.Generic.List<int>();
            var mid = new System.Collections.Generic.Dictionary<long, int>();
            System.Func<int, int, int> half = (x, y) =>
            {
                long key = x < y ? ((long)x << 32) | (uint)y : ((long)y << 32) | (uint)x;
                int at;
                if (mid.TryGetValue(key, out at)) return at;
                corners.Add((corners[x] + corners[y]).normalized);
                at = corners.Count - 1;
                mid[key] = at;
                return at;
            };
            for (int f = 0; f < faces.Length; f += 3)
            {
                int a = faces[f], b = faces[f + 1], c = faces[f + 2];
                int ab = half(a, b), bc = half(b, c), ca = half(c, a);
                tris.AddRange(new[] { a, ab, ca, ab, b, bc, ca, bc, c, ab, bc, ca });
            }
            for (int i = 0; i < corners.Count; i++)
                corners[i] *= 0.38f + 0.17f * (float)rnd.NextDouble();
            var v = new Vector3[tris.Count];
            var n = new Vector3[tris.Count];
            var t = new int[tris.Count];
            for (int i = 0; i < tris.Count; i += 3)
            {
                Vector3 p0 = corners[tris[i]], p1 = corners[tris[i + 1]], p2 = corners[tris[i + 2]];
                Vector3 normal = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                if (Vector3.Dot(normal, p0 + p1 + p2) < 0f) { Vector3 swap = p1; p1 = p2; p2 = swap; normal = -normal; }
                v[i] = p0; v[i + 1] = p1; v[i + 2] = p2;
                n[i] = n[i + 1] = n[i + 2] = normal;
                t[i] = i; t[i + 1] = i + 1; t[i + 2] = i + 2;
            }
            var mesh = new Mesh();
            mesh.hideFlags = HideFlags.HideAndDontSave;
            mesh.vertices = v;
            mesh.normals = n;
            mesh.uv = new Vector2[v.Length];
            mesh.triangles = t;
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>One pooled piece: a lump of rubble (or an ember) with a rigid body.</summary>
    internal sealed class Piece : MonoBehaviour
    {
        internal Rigidbody Body;
        internal bool Live;
        internal float DieAt;
        internal Vector3 Size;

        private MeshFilter _filter;
        private MeshRenderer _renderer;
        private BoxCollider _box;

        /// <summary>True while some camera draws it (a piece out of sight is reused first).</summary>
        internal bool Seen => _renderer != null && _renderer.isVisible;

        internal static Piece Make(int layer, Mesh mesh, Material look, PhysicMaterial rough)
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
            p._box = go.AddComponent<BoxCollider>();
            p._box.sharedMaterial = rough;
            p.Body = go.AddComponent<Rigidbody>();
            p.Body.mass = 0.05f;
            p.Body.drag = 0.05f;
            p.Body.angularDrag = 0.6f;
#if !TYPECHECK
            p.Body.sleepVelocity = 0.12f;
            p.Body.sleepAngularVelocity = 0.2f;
#endif
            go.SetActive(false);
            return p;
        }

        internal void Shadows(bool on)
        {
#if !TYPECHECK
            _renderer.castShadows = on;
#endif
        }

        internal void Begin(Vector3 from, Vector3 velocity, Vector3 size, Mesh mesh, Material look, float dieAt, bool ember)
        {
            Size = size;
            DieAt = dieAt;
            Live = true;
            transform.position = from;
            transform.rotation = Random.rotation;
            transform.localScale = size;
            _filter.sharedMesh = mesh;
            _renderer.sharedMaterial = look;
            Shadows(false);
            Bounds b = mesh.bounds;
            _box.center = b.center;
            _box.size = b.size * 0.9f;
            // Embers do not collide with the world: they fly, fall and burn out.
            _box.enabled = !ember;
            gameObject.SetActive(true);
            // Rock about 2.4 t per cubic metre, so a big lump shoves a pebble and not the other way round.
            Body.mass = ember ? 0.002f : Mathf.Clamp(2400f * size.x * size.y * size.z * 0.5f, 0.004f, 6f);
            Body.drag = ember ? 0.9f : 0.05f;
            Body.velocity = velocity;
            Body.angularVelocity = Random.insideUnitSphere * (ember ? 4f : 16f);
        }

        internal void Stop()
        {
            Live = false;
            gameObject.SetActive(false);
        }
    }
}
