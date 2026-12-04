using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// Water running down walls. Walls that face the open sky catch the rain, and once they are wet
    /// thin rills of water run down them, catching the light of the sky as they go and leaving a
    /// darker wet line behind, until they reach the ground. The walls are found the way the eye finds
    /// them, with a couple of rays a frame into the view: a wall counts where nothing overhangs the
    /// air in front of it, so a wall under an eave or indoors stays dry.
    /// </summary>
    internal sealed class WallWater
    {
        private const int MaxWalls = 40, MaxRills = 280;
        private const float Reach = 18f;

        private struct Wall
        {
            internal Vector3 At, Normal, Along;
            internal float Top, Floor, Owed;
            internal bool Live;
            internal string What;
        }

        private struct Rill
        {
            internal Vector3 At, Normal, Along;
            internal float Speed, Length, Width, Floor, Age, Phase, Bright, Ending;
            internal bool Live;
        }

        private readonly Wall[] _walls = new Wall[MaxWalls];
        private readonly Rill[] _rills = new Rill[MaxRills];
        private int _nextWall, _nextRill;

        private readonly Vector3[] _sheenVertices = new Vector3[MaxRills * 4], _wetVertices = new Vector3[MaxRills * 4];
        private readonly Color32[] _sheenColors = new Color32[MaxRills * 4], _wetColors = new Color32[MaxRills * 4];
        private readonly Mesh _sheenMesh = QuadMesh.Make(MaxRills), _wetMesh = QuadMesh.Make(MaxRills);
        private readonly Material _sheenMaterial = FxMaterials.WorldAdd(Procedural.Streak), _wetMaterial = FxMaterials.WorldBlend(Procedural.WetTrail);
        private bool _shown;
        private Material _probeMaterial;

        /// <summary>For the self-test: 0 as normal; 1 draws the rills red and five times as wide; 2 the same on top of everything.</summary>
        internal static int Probe;

        /// <summary>For the self-test: walls with water on them, rills running now, and where the nearest is on screen.</summary>
        internal string Report(Camera cam)
        {
            int walls = 0, rills = 0, nearest = -1;
            float best = float.MaxValue;
            Vector3 eye = cam.transform.position;
            for (int i = 0; i < MaxWalls; i++) if (_walls[i].Live) walls++;
            for (int i = 0; i < MaxRills; i++)
            {
                if (!_rills[i].Live) continue;
                rills++;
                float d = (_rills[i].At - eye).sqrMagnitude;
                if (d < best) { best = d; nearest = i; }
            }
            string near = string.Empty;
            if (nearest >= 0)
            {
                Vector3 seen = cam.WorldToViewportPoint(_rills[nearest].At);
                RaycastHit hit;
                Vector3 at = _rills[nearest].At, n = _rills[nearest].Normal;
                string gap = FxHost.MapRay(at + n * 0.3f, -n, 0.6f, out hit) ? ((at - hit.point).magnitude * 1000f).ToString("F0") + " mm off the wall" : "no wall behind it";
                near = "; nearest " + Mathf.Sqrt(best).ToString("F1") + " m, " + (seen.z > 0f ? "on screen at " + seen.x.ToString("F2") + "," + seen.y.ToString("F2") : "behind the view") + ", " + gap;
            }
            var names = new System.Collections.Generic.List<string>();
            for (int i = 0; i < MaxWalls && names.Count < 8; i++)
                if (_walls[i].Live && !names.Contains(_walls[i].What)) names.Add(_walls[i].What);
            return walls + " wet walls, " + rills + " rills running" + near + "; walls on " + string.Join(", ", names.ToArray()) + "; left dry (not drawn) " + string.Join(", ", _unseen.ToArray());
        }

        /// <summary>
        /// One frame. <paramref name="rain"/> 0..1 how hard it rains, <paramref name="wet"/> 0..1 how
        /// soaked the map is (walls run once they are wet, and a little while after the rain stops).
        /// </summary>
        internal void Draw(Camera cam, float rain, float wet, float flash, float dt)
        {
            Vector3 eye = cam.transform.position;
            float flow = Mathf.Clamp01(wet * 1.5f - 0.25f) * Mathf.Lerp(0.25f, 1f, rain);
            if (flow > 0.01f)
            {
                Look(cam, eye);
                Look(cam, eye);
                Pour(eye, cam.transform.forward, flow, dt);
            }
            Run(cam, eye, flash, dt);
        }

        /// <summary>One ray into the view: a wall under the open sky there is kept.</summary>
        private void Look(Camera cam, Vector3 eye)
        {
            Transform t = cam.transform;
            Vector3 dir = Quaternion.AngleAxis(Random.Range(-38f, 38f), Vector3.up) * Quaternion.AngleAxis(Random.Range(-24f, 16f), t.right) * t.forward;
            RaycastHit hit;
            if (!FxHost.MapRay(eye, dir, Reach, out hit)) return;
            Vector3 n = hit.normal;
            if (Mathf.Abs(n.y) > 0.3f) return;
            n.y = 0f;
            n.Normalize();
            if (Thin(hit.collider, n)) return;
            // Map edges and blockers are invisible walls: only a wall that is drawn gets wet.
            if (!Drawn(hit.collider, hit.point)) { Unseen(hit.collider.name); return; }
            Vector3 along = Vector3.Cross(Vector3.up, n);
            // A solid face, not a fence or the bars of a gate: the wall is there a little to each side too.
            if (!OnWall(hit.point + along * 0.35f, n) || !OnWall(hit.point - along * 0.35f, n)) return;
            // The air in front of the wall must be open to the sky.
            RaycastHit above, ground;
            if (FxHost.MapRay(hit.point + n * 0.3f, Vector3.up, 40f, out above)) return;
            // Where does the wall meet the ground?
            float floor = FxHost.MapRay(hit.point + n * 0.08f, Vector3.down, 6f, out ground) ? ground.point.y : hit.point.y - 2f;
            // Not two walls in the same place.
            for (int i = 0; i < MaxWalls; i++)
                if (_walls[i].Live && (_walls[i].At - hit.point).sqrMagnitude < 0.8f * 0.8f) return;
            // How high the face goes above the hit (water starts below its top, not in the air over it).
            float top = hit.point.y;
            while (top < hit.point.y + 1.4f && top < floor + 3.2f && OnWall(new Vector3(hit.point.x, top + 0.2f, hit.point.z), n)) top += 0.2f;
            _walls[_nextWall] = new Wall
            {
                At = hit.point,
                Normal = n,
                Along = along,
                Top = top,
                What = hit.collider.name,
                Floor = floor,
                Live = true
            };
            _nextWall = (_nextWall + 1) % MaxWalls;
        }

        /// <summary>Each wet wall near the player and in view starts rills, as fast as it is wet.</summary>
        private void Pour(Vector3 eye, Vector3 forward, float flow, float dt)
        {
            for (int i = 0; i < MaxWalls; i++)
            {
                Wall w = _walls[i];
                if (!w.Live) continue;
                Vector3 to = w.At - eye;
                float dist = to.magnitude;
                if (dist > Reach + 6f)
                {
                    _walls[i].Live = false;
                    continue;
                }
                if (dist > 3f && Vector3.Dot(to / dist, forward) < 0.15f) continue;
                w.Owed = Mathf.Min(w.Owed + flow * 3.2f * dt, 3f);
                while (w.Owed >= 1f)
                {
                    w.Owed -= 1f;
                    float startY = Random.Range(Mathf.Max(w.Floor + 0.3f, Mathf.Min(w.At.y - 0.4f, w.Top - 0.1f)), w.Top);
                    Vector3 start = new Vector3(w.At.x, startY, w.At.z) + w.Along * Random.Range(-0.5f, 0.5f);
                    // Onto the face itself; where the wall is not there (a gap, a window) no water starts.
                    RaycastHit face;
                    if (Face(start, w.Normal, out face)) Start(face.point, w.Normal, w.Along, w.Floor);
                }
                _walls[i] = w;
            }
        }

        private void Start(Vector3 at, Vector3 normal, Vector3 along, float floor)
        {
            _rills[_nextRill] = new Rill
            {
                At = at + normal * 0.006f,
                Normal = normal,
                Along = along,
                Speed = Random.Range(0.25f, 0.6f),
                Length = Random.Range(0.12f, 0.4f),
                Width = Random.Range(0.006f, 0.016f),
                Floor = floor + 0.02f,
                Phase = Random.value * 6.2832f,
                Bright = Random.Range(0.55f, 1f),
                Live = true
            };
            _nextRill = (_nextRill + 1) % MaxRills;
        }

        private void Run(Camera cam, Vector3 eye, float flash, float dt)
        {
            Vector3 hidden = eye + Vector3.down * 500f;
            float sky = Mathf.Clamp01(RenderSettings.fogColor.grayscale * 1.2f + 0.35f + flash * 0.8f);
            bool any = false;
            for (int i = 0; i < MaxRills; i++)
            {
                Rill r = _rills[i];
                if (!r.Live)
                {
                    QuadMesh.Hide(_sheenVertices, i, hidden);
                    QuadMesh.Hide(_wetVertices, i, hidden);
                    continue;
                }
                r.Age += dt;
                // Water speeds up as more joins it, and wanders a little from side to side.
                r.Speed = Mathf.Min(r.Speed + 0.35f * dt, 1.6f);
                r.At += Vector3.down * (r.Speed * dt) + r.Along * (Mathf.Sin(r.Age * 5f + r.Phase) * 0.012f * dt);
                // Now and then: is the wall still behind it? Over a gap or past the wall's foot the water drops away.
                if (r.Ending <= 0f && ((Time.frameCount + i) & 7) == 0 && !OnWall(r.At, r.Normal)) r.Ending = 0.15f;
                if (r.Ending > 0f) r.Ending -= dt;
                if (r.At.y - r.Length * 0.2f <= r.Floor || r.Age > 6f || r.Ending < 0f)
                {
                    r.Live = false;
                    _rills[i] = r;
                    QuadMesh.Hide(_sheenVertices, i, hidden);
                    QuadMesh.Hide(_wetVertices, i, hidden);
                    continue;
                }
                _rills[i] = r;
                Vector3 toEye = eye - r.At;
                float dist = toEye.magnitude;
                // Only the side of the wall that faces the eye shows its water.
                if (dist > Reach + 6f || Vector3.Dot(toEye, r.Normal) <= 0f)
                {
                    QuadMesh.Hide(_sheenVertices, i, hidden);
                    QuadMesh.Hide(_wetVertices, i, hidden);
                    continue;
                }
                any = true;
                float fade = Mathf.Clamp01(r.Age / 0.3f) * Mathf.Clamp01((Reach + 6f - dist) / 6f) * (r.Ending > 0f ? r.Ending / 0.15f : 1f);
                float grow = Mathf.Min(r.Length, 0.05f + r.Age * r.Speed);
                // Far rills are drawn a touch wider so they do not fall between pixels.
                float width = (r.Width + dist * 0.0007f) * (Probe > 0 ? 5f : 1f);
                // The running water: a bright thread with its head at the bottom.
                Vector3 mid = r.At + Vector3.up * (grow * 0.5f);
                byte k = (byte)(255f * sky);
                var sheen = Probe > 0 ? new Color32(255, 0, 0, 255) : new Color32(k, k, (byte)Mathf.Min(255, k + 10), (byte)(150f * r.Bright * fade));
                QuadMesh.Set(_sheenVertices, _sheenColors, i, mid, r.Along, Vector3.up, width, grow * 0.5f, sheen);
                // Behind it the wall stays dark with water, longer than the thread itself.
                float trail = Mathf.Min(r.Age * r.Speed, r.Length * 2.5f);
                Vector3 wetMid = r.At + Vector3.up * (trail * 0.5f) - r.Normal * 0.002f;
                QuadMesh.Set(_wetVertices, _wetColors, i, wetMid, r.Along, Vector3.up, width * 2.2f, trail * 0.5f,
                    new Color32(28, 30, 34, (byte)(95f * fade)));
            }
            if (!any && !_shown) return;
            _shown = any;
            var bounds = new Bounds(eye, new Vector3(120f, 120f, 120f));
            QuadMesh.Upload(_wetMesh, _wetVertices, _wetColors, bounds);
            QuadMesh.Upload(_sheenMesh, _sheenVertices, _sheenColors, bounds);
            Graphics.DrawMesh(_wetMesh, Matrix4x4.identity, _wetMaterial, 0, cam);
            if (Probe == 2 && _probeMaterial == null) _probeMaterial = FxMaterials.OnTop(Procedural.Streak);
            Graphics.DrawMesh(_sheenMesh, Matrix4x4.identity, Probe == 2 ? _probeMaterial : _sheenMaterial, 0, cam);
        }

        /// <summary>A fence, a gate or a screen of bars: its collider is a thin box, though it looks open.</summary>
        private static bool Thin(Collider collider, Vector3 normal)
        {
            string name = collider.name.ToLowerInvariant();
            if (name.Contains("gate") || name.Contains("fence") || name.Contains("grid") || name.Contains("rail")) return true;
            if (!(collider is BoxCollider)) return false;
            Vector3 e = collider.bounds.extents;
            return 2f * (Mathf.Abs(e.x * normal.x) + Mathf.Abs(e.z * normal.z)) < 0.2f;
        }

        /// <summary>The collider belongs to something drawn there: its own renderer, or its parent's.</summary>
        private static bool Drawn(Collider collider, Vector3 point)
        {
            Transform t = collider.transform;
            for (int up = 0; up < 2 && t != null; up++, t = t.parent)
            {
                Renderer r = t.GetComponent<Renderer>();
                if (r == null || !r.enabled) continue;
                // Cut out of a texture (a mesh fence, a grille): mostly holes.
                Material m = r.sharedMaterial;
                if (m != null && m.shader != null && m.shader.name.IndexOf("Cutout", System.StringComparison.OrdinalIgnoreCase) >= 0) return false;
                Bounds b = r.bounds;
                b.Expand(0.4f);
                if (b.Contains(point)) return true;
            }
            return false;
        }

        private readonly System.Collections.Generic.List<string> _unseen = new System.Collections.Generic.List<string>();

        private void Unseen(string name)
        {
            if (_unseen.Count < 8 && !_unseen.Contains(name)) _unseen.Add(name);
        }

        /// <summary>The wall's face behind <paramref name="at"/>, facing <paramref name="normal"/>.</summary>
        private static bool Face(Vector3 at, Vector3 normal, out RaycastHit face)
        {
            return FxHost.MapRay(at + normal * 0.25f, -normal, 0.5f, out face) && Vector3.Dot(face.normal, normal) > 0.8f;
        }

        private static bool OnWall(Vector3 at, Vector3 normal)
        {
            RaycastHit face;
            return Face(at, normal, out face);
        }

        internal void Destroy()
        {
            Object.Destroy(_sheenMesh);
            Object.Destroy(_wetMesh);
            Object.Destroy(_sheenMaterial);
            Object.Destroy(_wetMaterial);
            if (_probeMaterial != null) Object.Destroy(_probeMaterial);
        }
    }
}
