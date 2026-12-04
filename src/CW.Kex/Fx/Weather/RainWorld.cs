using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// The map getting wet. Water finds its way: every roof, container top and ledge drips and
    /// pours off its edges once it is wet, the drops falling to whatever is below and splashing
    /// there (silently: the storm's own sound carries the rain); flat open ground gathers puddles that grow as the rain goes on and ripple
    /// under it, with the sky in them at a low angle; feet splash, harder in a puddle; and in a
    /// storm a spray hangs low over open ground. It is all read from the map itself through the
    /// roof map (the highest surface under the sky, square by square), so it lands where the map
    /// really has edges and dips, and nothing of it reaches under a roof.
    /// </summary>
    internal sealed class RainWorld
    {
        private const float Cell = RoofMap.Cell;
        // Edges and puddles are looked for this far around the player (in squares of the roof map).
        private const int Reach = 9;
        private const int MaxDrips = 640, MaxPuddles = 64, MaxRipples = 420, MaxWisps = 32;
        private const float Gravity = 9.81f;

        private struct Edge
        {
            internal Vector3 From, To;
            internal float Low, Flow, Owed;
            internal float UpperTop;
        }

        private struct Drip
        {
            internal Vector3 At;
            internal float Fall, Floor;
            internal bool Live;
        }

        private struct Puddle
        {
            internal Vector3 At;
            internal float Size, Turn, Owed;
            internal float Top;
        }

        private struct Ripple
        {
            internal Vector3 At;
            internal float Age, Life, Size;
        }

        private struct Wisp
        {
            internal Vector3 At;
            internal float Size, Phase;
        }

        private readonly RoofMap _roof;
        private readonly System.Action<Vector3> _splash;

        // Edges and puddles by the square they belong to; null marks a square looked at that has none.
        private readonly Dictionary<long, Edge?> _edges = new Dictionary<long, Edge?>();
        private readonly Dictionary<long, Puddle?> _puddles = new Dictionary<long, Puddle?>();
        private readonly List<long> _edgeKeys = new List<long>(), _puddleKeys = new List<long>(), _drop = new List<long>();

        private readonly Drip[] _drips = new Drip[MaxDrips];
        private readonly Ripple[] _ripples = new Ripple[MaxRipples];
        private readonly Wisp[] _wisps = new Wisp[MaxWisps];
        private int _nextDrip, _nextRipple;

        private readonly Layer _drip = new Layer(MaxDrips, Procedural.Streak), _puddle = new Layer(MaxPuddles, Procedural.Puddle),
            _ripple = new Layer(MaxRipples, Procedural.Ripple), _wisp = new Layer(MaxWisps, Procedural.Haze);

        /// <summary>One kind of quad drawn in the world (falling drips, puddles, rings, mist): its corners, colours, mesh and material.</summary>
        private sealed class Layer
        {
            internal readonly Vector3[] Vertices;
            internal readonly Color32[] Colors;
            private readonly Mesh _mesh;
            private readonly Material _material;
            private Material _probe;
            private bool _shown;

            /// <summary>For the self-test: 0 the layer's own material, 1 the same drawn as is, 2 drawn on top of everything.</summary>
            internal int Probe;

            internal Layer(int quads, Texture texture)
            {
                Vertices = new Vector3[quads * 4];
                Colors = new Color32[quads * 4];
                _mesh = QuadMesh.Make(quads);
                _material = FxMaterials.WorldBlend(texture);
            }

            /// <summary>Draws this frame's quads; with <paramref name="any"/> false, once more to clear the last ones away, then nothing.</summary>
            internal void Flush(Camera cam, Vector3 eye, bool any)
            {
                if (any || _shown)
                {
                    QuadMesh.Upload(_mesh, Vertices, Colors, new Bounds(eye, new Vector3(120f, 120f, 120f)));
                    if (Probe == 2 && _probe == null) _probe = FxMaterials.OnTop(_material.mainTexture);
                    Graphics.DrawMesh(_mesh, Matrix4x4.identity, Probe == 2 ? _probe : _material, 0, cam);
                }
                _shown = any;
            }

            internal void Destroy()
            {
                Object.Destroy(_mesh);
                Object.Destroy(_material);
                if (_probe != null) Object.Destroy(_probe);
            }
        }

        private int _scanCursor;
        private float _nextForget;

        /// <summary>The puddles as mirrors (null until <see cref="Mirrored"/> is first asked for).</summary>
        private PuddleWater _water;

        /// <summary>
        /// For the self-test: 0 as normal; 1 draws every puddle solid red where it is, behind what
        /// covers it; 2 the same on top of everything (shows whether a puddle is drawn, and where).
        /// </summary>
        internal static int Probe;

        /// <summary>Puddles show the world mirrored in them (set by the weather from the setting).</summary>
        internal bool Mirrored;

        /// <summary>This frame: the height the mirror is drawn at, and whether any puddle wants it.</summary>
        internal float MirrorHeight { get; private set; }

        /// <summary>The mirrored puddles' shader runs here (for the self-test).</summary>
        internal bool WaterDrawable { get { return _water != null && _water.Drawable; } }

        internal bool WantsMirror { get { return Mirrored && _water != null && _water.Count > 0 && _haveMirror; } }

        private bool _haveMirror;
        private float _rain;

        internal RainWorld(RoofMap roof, System.Action<Vector3> splash)
        {
            _roof = roof;
            _splash = splash;
        }

        internal int Edges { get { int n = 0; foreach (var e in _edges.Values) if (e.HasValue) n++; return n; } }

        internal int Puddles { get { int n = 0; foreach (var p in _puddles.Values) if (p.HasValue) n++; return n; } }

        /// <summary>
        /// One frame. <paramref name="rain"/> 0..1 how hard it rains, <paramref name="wet"/> 0..1 how
        /// soaked the map is (edges pour and puddles fill as it rises), <paramref name="storm"/> 0..1.
        /// </summary>
        internal void Draw(Camera cam, float rain, float wet, float storm, Vector3 wind, float flash, float dt)
        {
            Vector3 eye = cam.transform.position;
            Look(eye, wet);
            Forget(eye);

            float sky = Mathf.Clamp(RenderSettings.ambientLight.grayscale * 1.4f + 0.45f, 0.5f, 1f);
            byte grey = (byte)Mathf.Lerp(200f * sky, 255f, flash);

            _rain = rain;
            Pour(cam, eye, rain, wet, dt, grey);
            Pools(cam, eye, rain, wet, dt, grey, flash);
            // Heavy rain throws up a spray that greys out the distance; a storm more of it.
            Spray(cam, eye, rain * Mathf.Lerp(0.55f, 1f, storm), wind, dt);
        }

        // ------------------------------------------------------------------ finding edges and pools

        private static long Key(int cx, int cz) { return ((long)cx << 32) ^ (uint)cz; }

        /// <summary>A few squares a frame: does it have an edge water runs off, or a dip where water stands?</summary>
        private void Look(Vector3 eye, float wet)
        {
            int side = Reach * 2 + 1;
            int cx0 = Mathf.FloorToInt(eye.x / Cell) - Reach, cz0 = Mathf.FloorToInt(eye.z / Cell) - Reach;
            int budget = 10;
            for (int n = 0; n < 60 && budget > 0; n++)
            {
                _scanCursor = (_scanCursor + 7) % (side * side);
                int cx = cx0 + _scanCursor % side, cz = cz0 + _scanCursor / side;
                long key = Key(cx, cz);
                float top;
                if (!Top(cx, cz, out top)) continue;

                Edge? known;
                if (!_edges.TryGetValue(key, out known) || (known.HasValue && Mathf.Abs(known.Value.UpperTop - top) > 0.2f))
                {
                    _edges[key] = FindEdge(cx, cz, top);
                    budget--;
                }
                Puddle? pool;
                if (wet > 0.15f && (!_puddles.TryGetValue(key, out pool) || (pool.HasValue && Mathf.Abs(pool.Value.Top - top) > 0.2f)))
                {
                    _puddles[key] = FindPuddle(cx, cz, top);
                    budget--;
                }
            }
        }

        private bool Top(int cx, int cz, out float top)
        {
            return _roof.TopAt((cx + 0.5f) * Cell, (cz + 0.5f) * Cell, out top);
        }

        private static readonly int[] StepX = { 1, -1, 0, 0 }, StepZ = { 0, 0, 1, -1 };

        /// <summary>
        /// The biggest drop from this square to a neighbour, found exactly with a few rays down along
        /// the line between them: the edge itself, as long as the square is wide.
        /// </summary>
        private Edge? FindEdge(int cx, int cz, float top)
        {
            int best = -1;
            float bestDrop = 0.7f, lowTop = 0f;
            for (int d = 0; d < 4; d++)
            {
                float other;
                if (!Top(cx + StepX[d], cz + StepZ[d], out other)) continue;
                float drop = top - other;
                if (drop > bestDrop && drop < 14f) { bestDrop = drop; best = d; lowTop = other; }
            }
            if (best < 0) return null;

            var from = new Vector3((cx + 0.5f) * Cell, top, (cz + 0.5f) * Cell);
            var dir = new Vector3(StepX[best], 0f, StepZ[best]);
            // Halve the gap three times: where does the high surface end?
            float inside = 0f, outside = Cell;
            for (int i = 0; i < 4; i++)
            {
                float mid = (inside + outside) * 0.5f;
                RaycastHit hit;
                Vector3 probe = from + dir * mid;
                bool high = FxHost.MapRay(probe + Vector3.up * 0.6f, Vector3.down, 1.2f, out hit) && hit.point.y > top - 0.35f;
                if (high) inside = mid; else outside = mid;
            }
            Vector3 lip = from + dir * (inside + 0.04f);
            Vector3 along = new Vector3(-dir.z, 0f, dir.x) * (Cell * 0.5f);
            // Is the ground under the lip really open (not a wall face we are inside of)?
            RaycastHit under;
            float low = FxHost.MapRay(lip + dir * 0.06f + Vector3.down * 0.1f, Vector3.down, bestDrop + 1f, out under) ? under.point.y : lowTop;
            if (top - low < 0.5f) return null;
            // Mostly a steady dribble; here and there a corner or a dent carries a real stream.
            float hash = Hash(cx, cz);
            return new Edge
            {
                From = lip - along, To = lip + along,
                Low = low, UpperTop = top,
                Flow = hash < 0.12f ? Mathf.Lerp(3f, 5f, hash / 0.12f) : Mathf.Lerp(0.5f, 1.4f, hash)
            };
        }

        /// <summary>A flat, open square with no drop beside it (walls are fine) that sits no higher than its level neighbours holds a puddle; so do some others, at random but always the same ones.</summary>
        private Puddle? FindPuddle(int cx, int cz, float top)
        {
            float sum = 0f;
            int count = 0;
            for (int d = 0; d < 4; d++)
            {
                float other;
                if (!Top(cx + StepX[d], cz + StepZ[d], out other)) return null;
                // A drop beside it would drain it; a wall or a step up beside it only holds the water in.
                if (other < top - 0.12f) return null;
                if (other - top > 0.12f) continue;
                sum += other;
                count++;
            }
            float hash = Hash(cx * 3 + 11, cz * 5 - 7);
            bool dip = count == 0 || top <= sum / count + 0.005f;
            // In a downpour most flat open ground stands in water: nearly every dip, and half of the rest.
            if (!(dip && hash < 0.9f) && hash > 0.5f) return null;

            Vector3 centre = new Vector3((cx + 0.5f) * Cell + (Hash(cx, cz * 7) - 0.5f) * 0.3f, top, (cz + 0.5f) * Cell + (Hash(cx * 13, cz) - 0.5f) * 0.3f);
            RaycastHit hit;
            if (!FxHost.MapRay(centre + Vector3.up * 0.5f, Vector3.down, 1f, out hit) || hit.normal.y < 0.95f) return null;
            float y = hit.point.y, lowest = y;
            // The four sides must be nearly flat at about the same height, or the pool would hang off
            // an edge. Bumpy ground is fine: the water lies level and the bumps stand out of it.
            for (int d = 0; d < 4; d++)
            {
                Vector3 p = centre + new Vector3(StepX[d], 0f, StepZ[d]) * 0.6f;
                if (!FxHost.MapRay(p + Vector3.up * 0.5f, Vector3.down, 1f, out hit) || Mathf.Abs(hit.point.y - y) > 0.1f || hit.normal.y < 0.9f) return null;
                lowest = Mathf.Min(lowest, hit.point.y);
            }
            // Water fills the low ground first: the level sits a little over the lowest of the five points.
            float level = Mathf.Min(y, lowest + 0.03f) + 0.012f;
            return new Puddle
            {
                At = new Vector3(centre.x, level, centre.z),
                Size = Mathf.Lerp(0.75f, 1.15f, Hash(cx * 17, cz * 29)),
                Turn = Hash(cx * 5, cz * 3) * 6.2832f,
                Top = top
            };
        }

        private static float Hash(int x, int z)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + z * 668265263);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / (float)0x1000000;
            }
        }

        /// <summary>Squares left far behind are forgotten.</summary>
        private void Forget(Vector3 eye)
        {
            if (Time.time < _nextForget) return;
            _nextForget = Time.time + 1f;
            int cx = Mathf.FloorToInt(eye.x / Cell), cz = Mathf.FloorToInt(eye.z / Cell);
            Trim(_edges, cx, cz);
            Trim(_puddles, cx, cz);
        }

        private void Trim<T>(Dictionary<long, T> map, int cx, int cz)
        {
            _drop.Clear();
            foreach (long k in map.Keys)
            {
                int x = (int)(k >> 32), z = (int)(uint)(k & 0xFFFFFFFF);
                if (Mathf.Abs(x - cx) > Reach + 3 || Mathf.Abs(z - cz) > Reach + 3) _drop.Add(k);
            }
            for (int i = 0; i < _drop.Count; i++) map.Remove(_drop[i]);
        }

        // ------------------------------------------------------------------ water off edges

        private void Pour(Camera cam, Vector3 eye, float rain, float wet, float dt, byte grey)
        {
            Vector3 forward = cam.transform.forward;
            // Edges start to drip once the tops are wet, and keep dripping a while after the rain stops.
            float flow = Mathf.Clamp01(wet * 1.6f - 0.2f) * Mathf.Lerp(0.35f, 1f, rain);
            if (flow > 0.01f)
            {
                _edgeKeys.Clear();
                _edgeKeys.AddRange(_edges.Keys);
                for (int i = 0; i < _edgeKeys.Count; i++)
                {
                    Edge? maybe = _edges[_edgeKeys[i]];
                    if (!maybe.HasValue) continue;
                    Edge e = maybe.Value;
                    Vector3 mid = (e.From + e.To) * 0.5f;
                    Vector3 to = mid - eye;
                    float far = to.magnitude;
                    // Only where it can be seen or heard: close, or in front.
                    if (far > 22f || (far > 4f && Vector3.Dot(to / far, forward) < 0.1f)) continue;
                    e.Owed = Mathf.Min(e.Owed + e.Flow * flow * 7f * dt, 4f);
                    while (e.Owed >= 1f)
                    {
                        e.Owed -= 1f;
                        // A stream comes off one spot of the edge; a dribble anywhere along it.
                        float t = e.Flow > 2.5f ? 0.5f + Random.Range(-0.05f, 0.05f) : Random.value;
                        Release(Vector3.Lerp(e.From, e.To, t), e.Low);
                    }
                    _edges[_edgeKeys[i]] = e;
                }
            }

            Vector3 hidden = eye + Vector3.down * 500f;
            bool any = false;
            for (int i = 0; i < MaxDrips; i++)
            {
                Drip d = _drips[i];
                if (!d.Live) { QuadMesh.Hide(_drip.Vertices, i, hidden); continue; }
                d.Fall += Gravity * dt;
                d.At.y -= d.Fall * dt;
                if (d.At.y <= d.Floor)
                {
                    d.Live = false;
                    _drips[i] = d;
                    var at = new Vector3(d.At.x, d.Floor, d.At.z);
                    if ((at - eye).sqrMagnitude < 18f * 18f && Random.value < 0.6f) _splash(at);
                    QuadMesh.Hide(_drip.Vertices, i, hidden);
                    continue;
                }
                _drips[i] = d;
                any = true;
                // A streak along the fall, as long as a thirtieth of a second of it.
                Vector3 toEye = eye - d.At;
                float dist = toEye.magnitude;
                float length = Mathf.Clamp(d.Fall * 0.035f, 0.02f, 0.5f);
                Vector3 side = Vector3.Cross(Vector3.up, toEye);
                float sl = side.magnitude;
                if (sl < 0.0001f) { QuadMesh.Hide(_drip.Vertices, i, hidden); continue; }
                side *= (0.0065f + dist * 0.001f) / sl;
                int v = i * 4;
                Vector3 head = d.At, tail = d.At + Vector3.up * length;
                _drip.Vertices[v] = tail - side;
                _drip.Vertices[v + 1] = tail + side;
                _drip.Vertices[v + 2] = head + side;
                _drip.Vertices[v + 3] = head - side;
                byte a = (byte)(Mathf.Clamp01((dist - 0.3f) / 1f) * Mathf.Clamp01((24f - dist) / 6f) * 185f);
                _drip.Colors[v] = _drip.Colors[v + 1] = _drip.Colors[v + 2] = _drip.Colors[v + 3] = new Color32(grey, grey, (byte)Mathf.Min(255, grey + 12), a);
            }
            _drip.Flush(cam, eye, any);
        }

        private void Release(Vector3 at, float floor)
        {
            int i = _nextDrip;
            _nextDrip = (_nextDrip + 1) % MaxDrips;
            _drips[i] = new Drip { At = at + new Vector3(Random.Range(-0.01f, 0.01f), 0f, Random.Range(-0.01f, 0.01f)), Fall = Random.Range(0f, 0.4f), Floor = floor, Live = true };
        }

        // ------------------------------------------------------------------ puddles

        private void Pools(Camera cam, Vector3 eye, float rain, float wet, float dt, byte grey, float flash)
        {
            Vector3 hidden = eye + Vector3.down * 500f;
            // Puddles fill as the ground soaks, and drain slowly after.
            float fill = Mathf.Clamp01((wet - 0.15f) / 0.55f);
            Color sky = RenderSettings.fogColor;
            float skyLight = Mathf.Clamp01(sky.grayscale * 1.3f + 0.2f + flash * 0.6f);
            int q = 0;
            _puddleKeys.Clear();
            if (fill > 0.01f) _puddleKeys.AddRange(_puddles.Keys);
            bool mirror = Mirrored && Probe == 0;
            _puddle.Probe = Probe;
            if (mirror)
            {
                if (_water == null) _water = new PuddleWater(MaxPuddles);
                _water.Begin();
                _haveMirror = ChooseMirror(cam, eye);
            }
            for (int k = 0; k < _puddleKeys.Count && q < MaxPuddles; k++)
            {
                Puddle? maybe = _puddles[_puddleKeys[k]];
                if (!maybe.HasValue) continue;
                Puddle p = maybe.Value;
                Vector3 to = p.At - eye;
                float dist = to.magnitude;
                if (dist > Reach * Cell + 2f) continue;
                float size = p.Size * Mathf.Lerp(0.35f, 1f, fill) * Cell * 0.5f;
                var right = new Vector3(Mathf.Cos(p.Turn), 0f, Mathf.Sin(p.Turn));
                var across = new Vector3(-right.z, 0f, right.x);
                float far = Mathf.Clamp01((Reach * Cell + 2f - dist) / 4f);
                if (mirror)
                {
                    // The world mirrored in it: brighter under a lit sky, white in a flash.
                    bool level = _haveMirror && Mathf.Abs(p.At.y - MirrorHeight) < 0.35f;
                    _water.Add(p.At, right, across, size, size * 0.8f, eye, fill * far, Mathf.Lerp(0.85f, 1.15f, skyLight), level);
                }
                else
                {
                    // Water shows the sky at a low angle and the dark ground under it from above.
                    float grazing = dist > 0.01f ? 1f - Mathf.Abs(to.y / dist) : 0f;
                    float sheen = grazing * grazing * grazing;
                    float r = Mathf.Lerp(0.09f, sky.r * skyLight, sheen), g = Mathf.Lerp(0.1f, sky.g * skyLight, sheen), b = Mathf.Lerp(0.13f, sky.b * skyLight, sheen);
                    byte a = (byte)(Mathf.Lerp(150f, 205f, sheen) * fill * far);
                    var colour = Probe > 0 ? new Color32(255, 0, 0, 255) : new Color32((byte)(255f * r), (byte)(255f * g), (byte)(255f * b), a);
                    QuadMesh.Set(_puddle.Vertices, _puddle.Colors, q, p.At, right, across, size, size * 0.8f, colour);
                }
                q++;

                // Rings where drops hit the water: what makes a puddle read as water. Close by, some drops throw a crown too.
                if (rain > 0.05f && dist < 16f)
                {
                    p.Owed = Mathf.Min(p.Owed + rain * 14f * size * dt, 4f);
                    while (p.Owed >= 1f)
                    {
                        p.Owed -= 1f;
                        Vector2 off = Random.insideUnitCircle * size * 0.8f;
                        Vector3 at = p.At + new Vector3(off.x, 0.002f, off.y);
                        Ring(at, Random.Range(0.07f, 0.16f));
                        if (dist < 10f && Random.value < 0.3f) _splash(at);
                    }
                    _puddles[_puddleKeys[k]] = p;
                }
            }
            if (mirror)
            {
                _water.Draw(cam, eye);
                q = 0;
            }
            for (int i = q; i < MaxPuddles; i++) QuadMesh.Hide(_puddle.Vertices, i, hidden);
            _puddle.Flush(cam, eye, q > 0);

            bool any = false;
            for (int i = 0; i < MaxRipples; i++)
            {
                Ripple w = _ripples[i];
                if (w.Life <= 0f) { QuadMesh.Hide(_ripple.Vertices, i, hidden); continue; }
                w.Age += dt;
                if (w.Age >= w.Life) { w.Life = 0f; _ripples[i] = w; QuadMesh.Hide(_ripple.Vertices, i, hidden); continue; }
                _ripples[i] = w;
                any = true;
                float t = w.Age / w.Life;
                float s = w.Size * (0.15f + 0.85f * Mathf.Sqrt(t));
                QuadMesh.Set(_ripple.Vertices, _ripple.Colors, i, w.At, Vector3.right, Vector3.forward, s, s,
                    new Color32(grey, grey, grey, (byte)(135f * (1f - t) * (1f - t))));
            }
            _ripple.Flush(cam, eye, any);
        }

        /// <summary>
        /// The height to mirror the world at this frame: that of the puddle that fills most of the
        /// view (the biggest for its distance, in front of the eye). False when none is in view.
        /// </summary>
        private bool ChooseMirror(Camera cam, Vector3 eye)
        {
            Vector3 forward = cam.transform.forward;
            float best = 0f;
            for (int k = 0; k < _puddleKeys.Count; k++)
            {
                Puddle? maybe = _puddles[_puddleKeys[k]];
                if (!maybe.HasValue) continue;
                Vector3 to = maybe.Value.At - eye;
                float dist = to.magnitude;
                if (dist < 0.01f || dist > Reach * Cell + 2f) continue;
                float facing = Vector3.Dot(to / dist, forward);
                if (facing < 0.2f) continue;
                float score = maybe.Value.Size * facing / Mathf.Max(dist, 1.5f);
                if (score <= best) continue;
                best = score;
                MirrorHeight = maybe.Value.At.y;
            }
            return best > 0f;
        }

        /// <summary>For the self-test: the four puddles nearest the eye, how far, where on screen, and the water's height over the ground under its middle.</summary>
        internal string Nearest(Camera cam)
        {
            Vector3 eye = cam.transform.position;
            var near = new List<Puddle>();
            foreach (var maybe in _puddles.Values)
                if (maybe.HasValue) near.Add(maybe.Value);
            near.Sort((a, b) => (a.At - eye).sqrMagnitude.CompareTo((b.At - eye).sqrMagnitude));
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < near.Count && i < 4; i++)
            {
                Puddle p = near[i];
                Vector3 seen = cam.WorldToViewportPoint(p.At);
                RaycastHit hit;
                string over = FxHost.MapRay(p.At + Vector3.up * 0.5f, Vector3.down, 1.5f, out hit) ? (p.At.y - hit.point.y).ToString("+0.000;-0.000") + " m over the ground" : "no ground under it";
                if (text.Length > 0) text.Append("; ");
                text.Append((p.At - eye).magnitude.ToString("F1")).Append(" m, ")
                    .Append(seen.z > 0f ? "on screen at " + seen.x.ToString("F2") + "," + seen.y.ToString("F2") : "behind the view")
                    .Append(", size ").Append((p.Size * Cell).ToString("F2")).Append(" m, ").Append(over);
            }
            return near.Count + " puddles: " + (text.Length > 0 ? text.ToString() : "none");
        }

        /// <summary>
        /// Right before the view is drawn: the puddles take their part of the mirrored picture
        /// (<paramref name="mirror"/>'s latest, drawn this frame or the one before).
        /// </summary>
        internal void ShowMirror(PuddleMirror mirror)
        {
            if (_water == null) return;
            _water.Project(mirror.Picture, mirror.DrawnFor, _rain, Time.time);
        }

        private void Ring(Vector3 at, float size)
        {
            int i = _nextRipple;
            _nextRipple = (_nextRipple + 1) % MaxRipples;
            _ripples[i] = new Ripple { At = at, Age = 0f, Life = Random.Range(0.45f, 0.8f), Size = size };
        }

        /// <summary>
        /// A foot came down at <paramref name="feet"/>. On open wet ground it splashes; in a puddle it
        /// throws rings and a bigger splash. False when the place is under a roof or dry.
        /// </summary>
        internal bool Step(Vector3 feet, Vector3 eye, float wet)
        {
            if (wet < 0.2f) return false;
            RaycastHit hit;
            if (!FxHost.MapRay(feet + Vector3.up * 0.4f, Vector3.down, 2.4f, out hit)) return false;
            float top;
            if (!_roof.TopAt(hit.point.x, hit.point.z, out top) || top > hit.point.y + 0.35f) return false;
            Vector3 at = hit.point;
            bool inPool = false;
            int cx = Mathf.FloorToInt(at.x / Cell), cz = Mathf.FloorToInt(at.z / Cell);
            Puddle? p;
            if (_puddles.TryGetValue(Key(cx, cz), out p) && p.HasValue && (p.Value.At - at).sqrMagnitude < (p.Value.Size * Cell * 0.5f) * (p.Value.Size * Cell * 0.5f)) inPool = true;
            int splashes = inPool ? 4 : (wet > 0.6f ? 2 : 1);
            for (int i = 0; i < splashes; i++)
            {
                Vector2 off = Random.insideUnitCircle * 0.12f;
                _splash(at + new Vector3(off.x, 0.01f, off.y));
            }
            if (inPool)
            {
                Ring(at + Vector3.up * 0.014f, 0.32f);
                Ring(at + Vector3.up * 0.014f, 0.2f);
            }
            return true;
        }

        // ------------------------------------------------------------------ spray over open ground

        private void Spray(Camera cam, Vector3 eye, float strength, Vector3 wind, float dt)
        {
            Vector3 hidden = eye + Vector3.down * 500f;
            bool any = false;
            Vector3 right = cam.transform.right, up = Vector3.up;
            for (int i = 0; i < MaxWisps; i++)
            {
                Wisp w = _wisps[i];
                if (strength < 0.05f) { QuadMesh.Hide(_wisp.Vertices, i, hidden); continue; }
                Vector3 flat = w.At - eye;
                flat.y = 0f;
                if (w.Size <= 0f || flat.sqrMagnitude > 26f * 26f)
                {
                    // A new puff somewhere around, on open ground.
                    Vector2 r = Random.insideUnitCircle * 22f;
                    float top;
                    float x = eye.x + r.x, z = eye.z + r.y;
                    if (!_roof.TopAt(x, z, out top) || top > eye.y + 1.5f || top < eye.y - 6f) { w.Size = 0f; _wisps[i] = w; QuadMesh.Hide(_wisp.Vertices, i, hidden); continue; }
                    w.At = new Vector3(x, top + Random.Range(0.25f, 0.8f), z);
                    w.Size = Random.Range(2f, 4.2f);
                    w.Phase = Random.value * 6.2832f;
                }
                w.At += wind * (0.35f * dt);
                w.Phase += dt * 0.4f;
                _wisps[i] = w;
                float dist = (w.At - eye).magnitude;
                float a = strength * 34f * Mathf.Clamp01((dist - 2f) / 4f) * Mathf.Clamp01((26f - dist) / 6f) * (0.6f + 0.4f * Mathf.Sin(w.Phase));
                if (a < 1f) { QuadMesh.Hide(_wisp.Vertices, i, hidden); continue; }
                any = true;
                QuadMesh.Set(_wisp.Vertices, _wisp.Colors, i, w.At, right, up, w.Size, w.Size * 0.35f, new Color32(190, 196, 206, (byte)a));
            }
            _wisp.Flush(cam, eye, any);
        }

        internal void Destroy()
        {
            _drip.Destroy();
            _puddle.Destroy();
            _ripple.Destroy();
            _wisp.Destroy();
            if (_water != null) _water.Destroy();
            _water = null;
        }
    }
}
