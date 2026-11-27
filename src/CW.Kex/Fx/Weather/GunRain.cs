using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// Rain on the gun in the player's hands. Under an open sky, drops land on the weapon and the
    /// arms: on the real surface, read from the meshes, and only where it faces the sky. Each one
    /// bursts into a few specks of spray and leaves a small bead of water that sits there, and on a
    /// slope gathers itself and runs down. The beads ride the bones they landed on, so they stay
    /// put as the gun sways, reloads or kicks, and they are hidden by whatever is in front of them.
    /// Under a roof nothing new lands and the gun dries.
    /// </summary>
    internal sealed class GunRain
    {
        private const int MaxBeads = 128, MaxSpecks = 96;
        private const float PerSecond = 55f;
        private const int Budget = 900, PerMesh = 220;
        private const float SpeckLife = 0.16f, BurstLife = 0.07f;

        /// <summary>A place a drop can land: a point on a part's surface, kept in the space of what it moves with.</summary>
        private struct Spot
        {
            internal Transform On;
            internal Renderer Part;
            internal Vector3 Local, Normal;
        }

        private struct Bead
        {
            internal Transform On;
            internal Vector3 Local, Normal;
            internal float Born, Life, Hold, Size;
        }

        private struct Speck
        {
            internal Vector3 At, Velocity;
            internal float Born;
        }

        /// <summary>Points spread evenly over one mesh, read once: mesh data is slow to fetch.</summary>
        private sealed class Samples
        {
            internal int[] Bone;
            internal Vector3[] Local, Normal;
            internal float Area;
        }

        private readonly Bead[] _beads = new Bead[MaxBeads];
        private readonly Speck[] _specks = new Speck[MaxSpecks];
        private readonly Vector3[] _beadVertices = new Vector3[MaxBeads * 4], _burstVertices = new Vector3[MaxBeads * 4], _speckVertices = new Vector3[MaxSpecks * 4];
        private readonly Color32[] _beadColors = new Color32[MaxBeads * 4], _burstColors = new Color32[MaxBeads * 4], _speckColors = new Color32[MaxSpecks * 4];
        private readonly Mesh _beadMesh = QuadMesh.Make(MaxBeads), _burstMesh = QuadMesh.Make(MaxBeads), _speckMesh = QuadMesh.Make(MaxSpecks);
        private readonly Material _beadMaterial = FxMaterials.WorldBlend(Procedural.Bead), _burstMaterial = FxMaterials.WorldBlend(Procedural.Dot),
            _speckMaterial = FxMaterials.WorldBlend(Procedural.Streak);
        private readonly List<Spot> _spots = new List<Spot>();
        private readonly Dictionary<int, Samples> _meshes = new Dictionary<int, Samples>();
        private Transform _arms;
        private int _signature, _layer, _nextBead, _nextSpeck;
        private float _owed, _nextScan;
        private bool _drawn, _told;

        /// <summary>How many places on the gun and arms a drop can land on right now (0: nothing readable).</summary>
        internal int LandingPoints { get { return _spots.Count; } }

        /// <summary>How many beads of water sit on the gun right now.</summary>
        internal int Beads
        {
            get
            {
                int n = 0;
                float now = Time.time;
                for (int i = 0; i < MaxBeads; i++)
                    if (_beads[i].On != null && now - _beads[i].Born < _beads[i].Life) n++;
                return n;
            }
        }

        /// <summary>
        /// Every frame it rains. <paramref name="arms"/> is the root of the first-person arms and gun
        /// (null when there is none, as when dead or in third person); <paramref name="rate"/> is 0..1.
        /// </summary>
        internal void Draw(Transform arms, Camera cam, float rate, float flash, float dt)
        {
            float now = Time.time;
            if (arms != _arms || (arms != null && now >= _nextScan)) Scan(arms, now);
            if (arms == null || _spots.Count == 0)
            {
                Wipe();
                return;
            }

            Transform view = cam.transform;
            Vector3 eye = view.position, right = view.right, up = view.up, forward = view.forward;
            _owed = Mathf.Min(_owed + PerSecond * rate * dt, 6f);
            while (_owed >= 1f)
            {
                _owed -= 1f;
                Land(cam, eye, now);
            }

            Vector3 hidden = eye - up * 900f;
            // Water shows the light around it: dull under a storm sky, white in a lightning flash.
            float lit = Mathf.Clamp(RenderSettings.ambientLight.grayscale * 1.6f + 0.5f, 0.55f, 1f);
            byte light = (byte)Mathf.Lerp(225f * lit, 255f, flash);
            bool any = false;
            for (int i = 0; i < MaxBeads; i++)
            {
                Bead b = _beads[i];
                float age = now - b.Born;
                if (b.On == null || age >= b.Life)
                {
                    QuadMesh.Hide(_beadVertices, i, hidden);
                    QuadMesh.Hide(_burstVertices, i, hidden);
                    continue;
                }
                any = true;
                Matrix4x4 m = b.On.localToWorldMatrix;
                Vector3 at = m.MultiplyPoint3x4(b.Local);
                Vector3 n = m.MultiplyVector(b.Normal).normalized;

                // Downhill along the surface. A bead on a slope holds for a moment, then lets go.
                Vector3 slope = Vector3.down + n * n.y;
                float steep = slope.magnitude, ran = age - b.Hold, run = 0f, speed = 0f;
                if (ran > 0f && steep > 0.25f)
                {
                    speed = 0.3f * steep * ran;
                    run = 0.5f * speed * ran;
                    at += slope * (Mathf.Min(run, 0.03f) / steep);
                }

                Vector3 toEye = eye - at;
                float dist = toEye.magnitude;
                if (dist < 0.02f)
                {
                    QuadMesh.Hide(_beadVertices, i, hidden);
                    QuadMesh.Hide(_burstVertices, i, hidden);
                    continue;
                }
                // Lifted off the surface toward the eye, so the round bead is not cut in half by the part it sits on.
                at += toEye * (0.011f / dist) + n * 0.0008f;

                float fade = Mathf.Clamp01((b.Life - age) / 0.45f) * (1f - Mathf.Clamp01((run - 0.014f) / 0.012f));
                float grow = Mathf.Clamp01(0.45f + age / 0.06f);
                float stretch = 1f + Mathf.Clamp01(speed / 0.06f) * 0.9f;
                Vector3 beadUp = up, beadRight = right;
                if (stretch > 1.05f)
                {
                    // A running bead is a teardrop: long along its way as the eye sees it, tail behind.
                    Vector3 seen = slope - forward * Vector3.Dot(slope, forward);
                    if (seen.sqrMagnitude > 0.0004f)
                    {
                        beadUp = -seen.normalized;
                        beadRight = Vector3.Cross(beadUp, forward);
                    }
                }
                float size = b.Size * grow;
                QuadMesh.Set(_beadVertices, _beadColors, i, at, beadRight, beadUp, size / Mathf.Sqrt(stretch), size * stretch,
                    new Color32(light, light, (byte)Mathf.Min(255, light + 12), (byte)(235f * fade)));

                if (age < BurstLife)
                {
                    // The hit itself: a small white burst, gone in a blink.
                    float s = age / BurstLife;
                    float r = b.Size * (1.3f + 1.5f * s);
                    QuadMesh.Set(_burstVertices, _burstColors, i, at, right, up, r, r, new Color32(light, light, light, (byte)(150f * (1f - s))));
                }
                else
                {
                    QuadMesh.Hide(_burstVertices, i, hidden);
                }
            }

            for (int i = 0; i < MaxSpecks; i++)
            {
                int v = i * 4;
                Speck s = _specks[i];
                float age = now - s.Born;
                if (s.Born <= 0f || age >= SpeckLife)
                {
                    QuadMesh.Hide(_speckVertices, i, hidden);
                    continue;
                }
                any = true;
                s.Velocity += Vector3.down * (7f * dt);
                s.At += s.Velocity * dt;
                _specks[i] = s;
                Vector3 side = Vector3.Cross(s.Velocity, eye - s.At);
                float sideLen = side.magnitude;
                if (sideLen < 0.00001f)
                {
                    QuadMesh.Hide(_speckVertices, i, hidden);
                    continue;
                }
                side *= 0.0011f / sideLen;
                Vector3 tail = s.At - s.Velocity * 0.02f;
                _speckVertices[v] = tail - side;
                _speckVertices[v + 1] = tail + side;
                _speckVertices[v + 2] = s.At + side;
                _speckVertices[v + 3] = s.At - side;
                _speckColors[v] = _speckColors[v + 1] = _speckColors[v + 2] = _speckColors[v + 3] =
                    new Color32(light, light, light, (byte)(200f * (1f - age / SpeckLife)));
            }
            if (!any && !_drawn) return;
            _drawn = any;

            var bounds = new Bounds(eye, new Vector3(20f, 20f, 20f));
            _beadMesh.vertices = _beadVertices;
            _beadMesh.colors32 = _beadColors;
            _beadMesh.bounds = bounds;
            _burstMesh.vertices = _burstVertices;
            _burstMesh.colors32 = _burstColors;
            _burstMesh.bounds = bounds;
            _speckMesh.vertices = _speckVertices;
            _speckMesh.colors32 = _speckColors;
            _speckMesh.bounds = bounds;
            // In the arms' own layer and for every camera: whichever camera draws the gun draws its
            // drops too, with the same field of view and behind whatever part of the gun covers them.
            Graphics.DrawMesh(_beadMesh, Matrix4x4.identity, _beadMaterial, _layer);
            Graphics.DrawMesh(_burstMesh, Matrix4x4.identity, _burstMaterial, _layer);
            Graphics.DrawMesh(_speckMesh, Matrix4x4.identity, _speckMaterial, _layer);
        }

        /// <summary>One drop arrives: on a spot that faces the sky and the eye, so it is a drop the player can see.</summary>
        private void Land(Camera cam, Vector3 eye, float now)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                Spot s = _spots[Random.Range(0, _spots.Count)];
                if (s.On == null || s.Part == null || !s.Part.enabled || !s.Part.gameObject.activeInHierarchy) continue;
                Matrix4x4 m = s.On.localToWorldMatrix;
                Vector3 n = m.MultiplyVector(s.Normal);
                float length = n.magnitude;
                if (length < 0.000001f) continue;
                n /= length;
                if (n.y < 0.2f) continue;
                Vector3 at = m.MultiplyPoint3x4(s.Local);
                if (Vector3.Dot(n, eye - at) <= 0f) continue;
                Vector3 seen = cam.WorldToViewportPoint(at);
                if (seen.z <= 0f || seen.x < -0.05f || seen.x > 1.05f || seen.y < -0.05f || seen.y > 1.05f) continue;

                _beads[_nextBead] = new Bead
                {
                    On = s.On,
                    Local = s.Local,
                    Normal = s.Normal,
                    Born = now,
                    Life = Random.Range(1.5f, 3.1f),
                    Hold = Random.Range(0.25f, 1.1f),
                    Size = Random.value < 0.2f ? Random.Range(0.003f, 0.0042f) : Random.Range(0.0015f, 0.003f)
                };
                _nextBead = (_nextBead + 1) % MaxBeads;

                // Spray: two or three specks thrown up and outwards off the surface.
                int specks = Random.Range(2, 4);
                for (int k = 0; k < specks; k++)
                {
                    Vector3 off = Random.onUnitSphere;
                    off -= n * Vector3.Dot(off, n);
                    _specks[_nextSpeck] = new Speck { At = at + n * 0.002f, Velocity = n * Random.Range(0.25f, 0.6f) + off * Random.Range(0.15f, 0.45f), Born = now };
                    _nextSpeck = (_nextSpeck + 1) % MaxSpecks;
                }
                return;
            }
        }

        /// <summary>
        /// Finds what a drop can land on: points on the surface of the arms, the gun and what is fitted
        /// to it. Looked at again once a second, since a new gun or a new sight is a new set of parts.
        /// </summary>
        private void Scan(Transform arms, float now)
        {
            _nextScan = now + 1f;
            if (arms != _arms)
            {
                _arms = arms;
                _signature = 0;
                for (int i = 0; i < MaxBeads; i++) _beads[i].On = null;
            }
            if (arms == null)
            {
                _spots.Clear();
                return;
            }
            Renderer[] parts = arms.GetComponentsInChildren<Renderer>();
            int signature = 17;
            for (int i = 0; i < parts.Length; i++)
                if (Solid(parts[i])) signature = unchecked(signature * 31 + parts[i].GetInstanceID());
            if (signature == _signature) return;
            _signature = signature;
            if (_meshes.Count > 96) _meshes.Clear();

            var found = new List<Samples>();
            var from = new List<Renderer>();
            float total = 0f;
            int unreadable = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                Renderer part = parts[i];
                if (!Solid(part)) continue;
                _layer = part.gameObject.layer;
                var skin = part as SkinnedMeshRenderer;
                Mesh mesh;
                if (skin != null) mesh = skin.sharedMesh;
                else
                {
                    var filter = part.GetComponent<MeshFilter>();
                    mesh = filter != null ? filter.sharedMesh : null;
                }
                if (mesh == null) continue;
                Samples samples;
                if (!_meshes.TryGetValue(mesh.GetInstanceID(), out samples))
                {
                    samples = Read(mesh, skin != null);
                    _meshes[mesh.GetInstanceID()] = samples;
                }
                if (samples == null)
                {
                    unreadable++;
                    continue;
                }
                found.Add(samples);
                from.Add(part);
                total += Area(samples, part, skin != null);
            }

            _spots.Clear();
            for (int i = 0; i < found.Count; i++)
            {
                Samples samples = found[i];
                Renderer part = from[i];
                var skin = part as SkinnedMeshRenderer;
                Transform[] bones = skin != null ? skin.bones : null;
                // Each part gets landing points by its share of the whole surface: a rifle's body many, a screw none to speak of.
                int take = Mathf.Clamp(Mathf.RoundToInt(Budget * Area(samples, part, skin != null) / Mathf.Max(total, 0.000001f)), 4, samples.Local.Length);
                for (int k = 0; k < take; k++)
                {
                    Transform on = bones == null ? part.transform : (samples.Bone[k] < bones.Length ? bones[samples.Bone[k]] : null);
                    if (on == null) continue;
                    _spots.Add(new Spot { On = on, Part = part, Local = samples.Local[k], Normal = samples.Normal[k] });
                }
            }
            if (!_told || unreadable > 0)
            {
                _told = true;
                Plugin.Log.LogInfo("rain on the gun: " + _spots.Count + " landing points on " + found.Count + " part(s)" + (unreadable > 0 ? ", " + unreadable + " part(s) could not be read" : ""));
            }
        }

        /// <summary>A part of the gun or the arms that has a surface: not a muzzle flash, a lens or a particle.</summary>
        private static bool Solid(Renderer part)
        {
            if (part == null || !part.enabled || !(part is SkinnedMeshRenderer || part is MeshRenderer)) return false;
            Material m = part.sharedMaterial;
            return m != null && m.renderQueue < 2500;
        }

        private static float Area(Samples samples, Renderer part, bool skinned)
        {
            if (skinned) return samples.Area;
            Vector3 s = part.transform.lossyScale;
            return samples.Area * (Mathf.Abs(s.x * s.y) + Mathf.Abs(s.y * s.z) + Mathf.Abs(s.x * s.z)) / 3f;
        }

        /// <summary>
        /// Spreads points evenly over a mesh's surface (big triangles get more, small ones fewer). For
        /// a skinned mesh each point is kept in the space of the bone that moves it. Null when the
        /// game keeps the mesh's data out of reach.
        /// </summary>
        private static Samples Read(Mesh mesh, bool skinned)
        {
            Vector3[] vertices;
            int[] triangles;
            Vector3[] normals;
            BoneWeight[] weights = null;
            Matrix4x4[] bind = null;
            try
            {
                vertices = mesh.vertices;
                triangles = mesh.triangles;
                normals = mesh.normals;
                if (skinned)
                {
                    weights = mesh.boneWeights;
                    bind = mesh.bindposes;
                }
            }
            catch (System.Exception)
            {
                return null;
            }
            if (vertices == null || vertices.Length == 0 || triangles == null || triangles.Length < 3) return null;
            if (skinned && (weights == null || weights.Length != vertices.Length || bind == null || bind.Length == 0)) return null;
            bool hasNormals = normals != null && normals.Length == vertices.Length;

            int count = triangles.Length / 3;
            var upTo = new float[count];
            float total = 0f;
            for (int t = 0; t < count; t++)
            {
                Vector3 a, b, c;
                int bone;
                Corner(vertices, triangles, weights, bind, t, out a, out b, out c, out bone);
                total += Vector3.Cross(b - a, c - a).magnitude * 0.5f;
                upTo[t] = total;
            }
            if (total <= 0f) return null;

            var samples = new Samples { Bone = new int[PerMesh], Local = new Vector3[PerMesh], Normal = new Vector3[PerMesh], Area = total };
            for (int k = 0; k < PerMesh; k++)
            {
                int t = System.Array.BinarySearch(upTo, Random.value * total);
                if (t < 0) t = ~t;
                if (t >= count) t = count - 1;
                Vector3 a, b, c;
                int bone;
                Corner(vertices, triangles, weights, bind, t, out a, out b, out c, out bone);
                float r1 = Mathf.Sqrt(Random.value), r2 = Random.value;
                samples.Local[k] = a * (1f - r1) + b * (r1 * (1f - r2)) + c * (r1 * r2);
                Vector3 n;
                if (hasNormals)
                {
                    n = normals[triangles[t * 3]] + normals[triangles[t * 3 + 1]] + normals[triangles[t * 3 + 2]];
                    if (skinned) n = bind[bone].MultiplyVector(n);
                }
                else
                {
                    n = Vector3.Cross(b - a, c - a);
                }
                samples.Normal[k] = n.normalized;
                samples.Bone[k] = bone;
            }
            return samples;
        }

        /// <summary>A triangle's corners: as stored for a rigid mesh, in the first corner's main bone's space for a skinned one.</summary>
        private static void Corner(Vector3[] vertices, int[] triangles, BoneWeight[] weights, Matrix4x4[] bind, int t,
            out Vector3 a, out Vector3 b, out Vector3 c, out int bone)
        {
            int i = triangles[t * 3];
            a = vertices[i];
            b = vertices[triangles[t * 3 + 1]];
            c = vertices[triangles[t * 3 + 2]];
            bone = 0;
            if (weights == null) return;
            bone = Mathf.Clamp(weights[i].boneIndex0, 0, bind.Length - 1);
            Matrix4x4 m = bind[bone];
            a = m.MultiplyPoint3x4(a);
            b = m.MultiplyPoint3x4(b);
            c = m.MultiplyPoint3x4(c);
        }

        private void Wipe()
        {
            if (!_drawn) return;
            _drawn = false;
            for (int i = 0; i < MaxBeads; i++) _beads[i].On = null;
            for (int i = 0; i < MaxSpecks; i++) _specks[i].Born = 0f;
        }

        internal void Destroy()
        {
            Object.Destroy(_beadMesh);
            Object.Destroy(_burstMesh);
            Object.Destroy(_speckMesh);
            Object.Destroy(_beadMaterial);
            Object.Destroy(_burstMaterial);
            Object.Destroy(_speckMaterial);
        }
    }
}
