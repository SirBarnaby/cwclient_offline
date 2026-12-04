using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// Rain on the gun in the player's hands. Under an open sky, drops land on the weapon: on the real
    /// surface, read from the meshes, and only where it faces the sky. Each drop is drawn lying flat
    /// on the part it landed on, as a small lens of water that shows the sky in it, so it is
    /// foreshortened with the surface and turns with it; on a slope it gathers itself, runs down and
    /// leaves a wet line behind. Drops ride the bones they landed on, so they stay put as the gun
    /// sways, reloads or kicks, and the parts in front of them hide them. A muzzle flash, a lamp or a
    /// flashlight lights them up. Under a roof nothing new lands and the gun dries.
    /// </summary>
    internal sealed class GunRain
    {
        private const int MaxBeads = 400;
        /// <summary>The drop hanging from the muzzle has the last place in the drops and glints.</summary>
        private const int Hanging = MaxBeads;
        private const float PerSecond = 65f;
        private const int Budget = 900, PerMesh = 220;
        private const float RingLife = 0.09f;
        // How far a drop runs before it is gone: short, so it never leaves a narrow part; water
        // coming down a side from the top runs a little further.
        private const float MaxRun = 0.014f, RunnerRun = 0.03f;
        // Drops sit this far off the surface (in metres), enough for the depth test and no more.
        private const float Lift = 0.0005f;
        /// <summary>The least half-width of a bead on screen, in pixels.</summary>
        private const float MinPixels = 2.6f;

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
            internal float Born, Life, Hold, Size, Run, Pull;
        }

        /// <summary>Points spread evenly over one mesh, read once: mesh data is slow to fetch.</summary>
        private sealed class Samples
        {
            internal int[] Bone;
            internal Vector3[] Local, Normal;
            internal float Area;
        }

        private readonly Bead[] _beads = new Bead[MaxBeads];
        private readonly Vector3[] _dropVertices = new Vector3[(MaxBeads + 1) * 4], _glintVertices = new Vector3[(MaxBeads + 1) * 4],
            _trailVertices = new Vector3[MaxBeads * 4], _ringVertices = new Vector3[MaxBeads * 4];
        private readonly Color32[] _dropColors = new Color32[(MaxBeads + 1) * 4], _glintColors = new Color32[(MaxBeads + 1) * 4],
            _trailColors = new Color32[MaxBeads * 4], _ringColors = new Color32[MaxBeads * 4];
        private readonly Mesh _dropMesh = QuadMesh.Make(MaxBeads + 1), _glintMesh = QuadMesh.Make(MaxBeads + 1), _trailMesh = QuadMesh.Make(MaxBeads), _ringMesh = QuadMesh.Make(MaxBeads);
        /// <summary>The sky's highlight on each drop, added as light: what makes a bead read as water from across the room.</summary>
        private readonly Material _glintMaterial = FxMaterials.WorldAdd(Procedural.Dot);

        // The drop that gathers under the front of the gun, hangs, lets go and falls, again and again.
        private Spot _muzzle;
        private bool _haveMuzzle, _muzzleDirty = true;
        private float _hangBorn = -1f, _hangGrow;
        private readonly Material _dropMaterial = FxMaterials.WorldBlend(Procedural.Droplet), _trailMaterial = FxMaterials.WorldBlend(Procedural.WetTrail),
            _ringMaterial = FxMaterials.WorldBlend(Procedural.Ring);
        private readonly List<Spot> _spots = new List<Spot>();
        private readonly Dictionary<int, Samples> _meshes = new Dictionary<int, Samples>();
        private Transform _arms;
        private int _signature, _layer, _nextBead;
        private float _owed, _nextScan;
        private bool _drawn, _told, _shown;
        private GameObject _holder;
        /// <summary>The drops' own part of <see cref="_holder"/> (the self-test's probe swaps its material).</summary>
        private MeshRenderer _dropRenderer;

        /// <summary>Test runs list every part of the arms and gun and what was made of it.</summary>
        internal static bool Explain;

        /// <summary>
        /// For the self-test: 0 as normal; 1 draws every drop six times as big and red, behind what
        /// covers it; 2 the same on top of everything (shows whether a drop is drawn at all, and where).
        /// </summary>
        internal static int Probe;
        private Material _probeMaterial;
        private int _probeShown;
        private Vector3 _firstDrawn;
        private bool _haveFirst;
        private static int _handsLayer = -2;
        private bool _handsOnly;

        /// <summary>How many places on the gun and arms a drop can land on right now (0: nothing readable).</summary>
        internal int LandingPoints { get { return _spots.Count; } }

        /// <summary>How many drops of water sit on the gun right now.</summary>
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
        /// Every frame it rains, late in the frame, once the gun's animation has moved its parts.
        /// <paramref name="arms"/> is the root of the first-person arms and gun (null when there is
        /// none, as when dead or in third person); <paramref name="rate"/> is 0..1.
        ///
        /// Everything is worked out and drawn in the space of the arms, by objects that hang under
        /// them: the game turns the view and sways the arms at the very end of the frame.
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
            Hold(arms);

            Transform view = cam.transform;
            Matrix4x4 toArms = arms.worldToLocalMatrix, toWorld = arms.localToWorldMatrix;
            // The game draws the gun squashed toward the eye (its own field of view for the gun):
            // drops must be squashed the same way or they sit behind the surface they lie on.
            float aspect;
            Matrix4x4 squash = Squash(view, out aspect);
            Matrix4x4 drawn = toArms * squash * toWorld;
            if (aspect < 0.05f)
            {
                // A scope's picture fills the view; the gun is pushed out of it.
                Wipe();
                return;
            }
            // One metre of the world in the arms' own units (1 unless the game ever scales them).
            float unit = 1f / Mathf.Max(0.0001f, Mathf.Abs(arms.lossyScale.x));
            Vector3 worldEye = view.position;
            Vector3 eye = toArms.MultiplyPoint3x4(worldEye);
            Vector3 up = toArms.MultiplyVector(view.up).normalized, down = toArms.MultiplyVector(Vector3.down).normalized;
            _owed = Mathf.Min(_owed + PerSecond * rate * dt, 6f);
            while (_owed >= 1f)
            {
                _owed -= 1f;
                Land(cam, worldEye, now, squash);
            }

            Vector3 hidden = eye - up * (900f * unit);
            // Water shows the light around it: dull under a storm sky, white in a lightning flash.
            // (Water is brighter than the dull metal under it even under a storm sky: never dimmer than about 0.7.)
            float sky = Mathf.Clamp(RenderSettings.ambientLight.grayscale * 1.6f + 0.6f, 0.75f, 1f);
            float baseLight = Mathf.Lerp(235f * sky, 255f, flash) / 255f;
            // Pixels a unit away span, for the smallest a bead may be drawn.
            float pixelsPerUnit = cam.pixelHeight / (2f * Mathf.Tan(Couch.CouchView.HeightOf(cam) * 0.5f * Mathf.Deg2Rad));
            bool any = false;
            _haveFirst = false;
            ProbeMaterial();
            for (int i = 0; i < MaxBeads; i++)
            {
                Bead b = _beads[i];
                float age = now - b.Born;
                if (b.On == null || age >= b.Life)
                {
                    HideAll(i, hidden);
                    continue;
                }
                any = true;
                Matrix4x4 m = toArms * b.On.localToWorldMatrix;
                Vector3 landed = m.MultiplyPoint3x4(b.Local);
                Vector3 n = m.MultiplyVector(b.Normal).normalized;

                // The surface's own directions: uphill (toward the sky) and across.
                Vector3 uphill = -down - n * Vector3.Dot(n, -down);
                float steep = uphill.magnitude;
                if (steep > 0.0001f) uphill /= steep;
                else uphill = Vector3.Cross(n, Vector3.Cross(up, n)).normalized;
                Vector3 across = Vector3.Cross(n, uphill);

                // A drop on a slope holds for a moment, then lets go and runs downhill.
                float ran = age - b.Hold, run = 0f, speed = 0f;
                if (ran > 0f && steep > 0.25f)
                {
                    speed = b.Pull * steep * ran;
                    run = Mathf.Min(0.5f * speed * ran, b.Run);
                }
                Vector3 lift = n * (Lift * unit);
                Vector3 at = landed - uphill * (run * unit) + lift;
                if ((eye - at).sqrMagnitude < 0.0004f * unit * unit)
                {
                    HideAll(i, hidden);
                    continue;
                }

                float fade = Mathf.Clamp01((b.Life - age) / 0.45f) * (1f - Mathf.Clamp01((run - b.Run * 0.7f) / (b.Run * 0.3f)));
                float grow = Mathf.Clamp01(0.5f + age / 0.05f);
                // A running drop is long along its way, its round head below and a thin tail above.
                float stretch = 1f + Mathf.Clamp01(speed / 0.05f) * 0.8f;
                float size = b.Size * grow * unit;

                // Light on the water: the sky, a flash, a lamp, a flashlight.
                float r = baseLight, g = baseLight, bl = Mathf.Min(1f, baseLight * 1.04f);
                if (RainLights.Count > 0)
                {
                    Vector3 world = toWorld.MultiplyPoint3x4(at);
                    float lr, lg, lb;
                    float k = RainLights.At(world, (worldEye - world).normalized, out lr, out lg, out lb);
                    if (k > 0.01f)
                    {
                        r = Mathf.Min(1f, r + lr * 0.8f);
                        g = Mathf.Min(1f, g + lg * 0.8f);
                        bl = Mathf.Min(1f, bl + lb * 0.8f);
                        fade = Mathf.Min(1f, fade * (1f + Mathf.Clamp01(k) * 0.6f));
                    }
                }
                var colour = new Color32((byte)(255f * r), (byte)(255f * g), (byte)(255f * bl), (byte)(240f * fade));
                if (Probe > 0)
                {
                    colour = new Color32(255, 30, 30, 255);
                    size *= 6f;
                }
                // A bead is a little dome: from any side its outline is round, a touch flatter seen
                // edge on. Drawn flat on the surface, the beads on the top of a gun (where the rain
                // lands) were seen almost edge on from behind it and shrank to slivers nobody saw.
                Vector3 toEye = (eye - at).normalized;
                float facing = Mathf.Abs(Vector3.Dot(n, toEye));
                Vector3 beadUp = uphill - toEye * Vector3.Dot(uphill, toEye);
                if (beadUp.sqrMagnitude < 0.09f) beadUp = up - toEye * Vector3.Dot(up, toEye);
                beadUp.Normalize();
                Vector3 beadAcross = Vector3.Cross(toEye, beadUp);
                Vector3 centre = Front(drawn.MultiplyPoint3x4(at + n * (size * 0.35f)), eye, unit);
                // Never smaller than a few pixels: at 720p a far bead would otherwise be one grey dot.
                size = Mathf.Max(size, MinPixels * (centre - eye).magnitude / pixelsPerUnit);
                if (!_haveFirst) { _firstDrawn = toWorld.MultiplyPoint3x4(centre); _haveFirst = true; }
                Vector3 dAcross = drawn.MultiplyVector(across), dUphill = drawn.MultiplyVector(uphill);
                QuadMesh.Set(_dropVertices, _dropColors, i, centre, drawn.MultiplyVector(beadAcross), drawn.MultiplyVector(beadUp),
                    size / Mathf.Sqrt(stretch), size * stretch * Mathf.Lerp(0.72f, 1f, facing), colour);
                Glint(i, at + n * (size * 0.35f), beadUp, beadAcross, size, drawn, eye, unit, fade * Mathf.Lerp(0.6f, 1f, facing), sky, flash, pixelsPerUnit);

                if (run > 0.0005f)
                {
                    // The wet line from where it landed to where it is now, thinner than the drop.
                    Vector3 from = landed + lift * 0.5f, to = at + uphill * (size * 0.4f);
                    Vector3 mid = (from + to) * 0.5f;
                    float half = (from - to).magnitude * 0.5f;
                    QuadMesh.Set(_trailVertices, _trailColors, i, Front(drawn.MultiplyPoint3x4(mid), eye, unit), dAcross, -dUphill, size * 0.45f, half,
                        new Color32(colour.r, colour.g, colour.b, (byte)(150f * fade)));
                }
                else
                {
                    QuadMesh.Hide(_trailVertices, i, hidden);
                }

                if (age < RingLife)
                {
                    // The hit itself: a ring that spreads on the surface and is gone in a blink.
                    float s = age / RingLife;
                    float ring = b.Size * (1.2f + 1.8f * s) * unit;
                    QuadMesh.Set(_ringVertices, _ringColors, i, Front(drawn.MultiplyPoint3x4(landed + lift), eye, unit), dAcross, dUphill, ring, ring,
                        new Color32(colour.r, colour.g, colour.b, (byte)(110f * (1f - s))));
                }
                else
                {
                    QuadMesh.Hide(_ringVertices, i, hidden);
                }
            }
            if (Hang(toArms, drawn, eye, down, toArms.MultiplyVector(view.forward).normalized, unit, now, rate, baseLight, sky, flash, pixelsPerUnit, hidden)) any = true;
            if (!any && !_drawn)
            {
                Show(false);
                return;
            }
            _drawn = any;

            var bounds = new Bounds(eye, Vector3.one * (20f * unit));
            QuadMesh.Upload(_dropMesh, _dropVertices, _dropColors, bounds);
            QuadMesh.Upload(_glintMesh, _glintVertices, _glintColors, bounds);
            QuadMesh.Upload(_trailMesh, _trailVertices, _trailColors, bounds);
            QuadMesh.Upload(_ringMesh, _ringVertices, _ringColors, bounds);
            Show(any);
        }

        /// <summary>
        /// A drawn point pulled a few millimetres toward the eye, along its own line of sight (so it
        /// stays where it is on screen). The gun's squash is worked out a moment before the game's
        /// last turn of the view and sway of the arms, so a drop computed to lie on the surface ended
        /// up a millimetre or two inside it, hidden: the self-test's probe drew most of them behind
        /// the gun. Parts more than this in front of a drop still cover it.
        /// </summary>
        private static Vector3 Front(Vector3 p, Vector3 eye, float unit)
        {
            Vector3 toEye = eye - p;
            float d = toEye.magnitude;
            if (d < 0.0001f) return p;
            float pull = Mathf.Min(0.003f * unit + 0.012f * d, d * 0.25f);
            return p + toEye * (pull / d);
        }

        /// <summary>Puts the on-top material on the drops while <see cref="Probe"/> is 2, and back after.</summary>
        private void ProbeMaterial()
        {
            if (_holder == null || _probeShown == Probe) return;
            _probeShown = Probe;
            if (Probe == 2 && _probeMaterial == null) _probeMaterial = FxMaterials.OnTop(Procedural.Droplet);
            if (_dropRenderer != null) _dropRenderer.sharedMaterial = Probe == 2 ? _probeMaterial : _dropMaterial;
        }

        /// <summary>For the self-test: where the drops are drawn and who draws them.</summary>
        internal string Describe(Camera view)
        {
            if (_holder == null) return "no drops object";
            Renderer r = _dropRenderer;
            string cams = string.Empty;
            foreach (Camera c in Camera.allCameras)
                if (c.enabled && (c.cullingMask & (1 << _layer)) != 0) cams += (cams.Length > 0 ? ", " : string.Empty) + c.name + " (depth " + c.depth.ToString("F0") + ", near " + c.nearClipPlane.ToString("F3") + ")";
            string where = "none";
            if (_haveFirst && view != null)
            {
                Vector3 p = view.WorldToScreenPoint(_firstDrawn);
                where = p.x.ToString("F0") + "," + p.y.ToString("F0") + " at " + p.z.ToString("F3") + " m";
            }
            return "layer " + _layer + " (" + LayerMask.LayerToName(_layer) + "), drawn by: " + (cams.Length > 0 ? cams : "no camera")
                   + "; renderer " + (r == null ? "missing" : (r.enabled ? "on" : "off") + (r.isVisible ? ", seen" : ", not seen")) + "; first drop on screen at " + where
                   + "; gun squash " + StartData.WeaponShaders.Replace._lastWeaponAspect.ToString("F3");
        }

        /// <summary>
        /// The game's weapon squash in world space: points are pulled toward the eye along the line
        /// of sight by the gun's aspect (StartData.WeaponShaders.Replace.ModifyVec, as a matrix).
        /// </summary>
        internal static Matrix4x4 Squash(Transform view, out float aspect)
        {
            aspect = StartData.WeaponShaders.Replace._lastWeaponAspect;
            // -1 until the game first sets it: nothing squashed yet.
            if (Mathf.Approximately(aspect, -1f)) aspect = 1f;
            // The gun's shaders squash in the space of the camera drawing it.
            Transform eye = view != null ? view : StartData.WeaponShaders.Replace._camera;
            if (aspect <= 0f || eye == null) return Matrix4x4.identity;
            return eye.localToWorldMatrix * Matrix4x4.Scale(new Vector3(1f, 1f, aspect)) * eye.worldToLocalMatrix;
        }

        /// <summary>
        /// The drop under the front of the gun: water running to the muzzle gathers there into a drop
        /// that grows and stretches for a few seconds, lets go and falls, and the next one starts.
        /// True when one is drawn.
        /// </summary>
        private bool Hang(Matrix4x4 toArms, Matrix4x4 drawn, Vector3 eye, Vector3 down, Vector3 ahead, float unit, float now, float rate,
            float light, float sky, float flash, float pixelsPerUnit, Vector3 hidden)
        {
            if (_muzzleDirty) FindMuzzle(toArms, ahead, down, unit);
            if (_haveMuzzle && _hangBorn < 0f && rate > 0.05f)
            {
                _hangBorn = now;
                _hangGrow = Random.Range(2.2f, 4f);
            }
            float t = now - _hangBorn;
            const float FallTime = 0.35f;
            if (!_haveMuzzle || _hangBorn < 0f || _muzzle.On == null || t > _hangGrow + FallTime)
            {
                // The last one has fallen: another gathers only while it rains on the gun.
                if (_hangBorn >= 0f && t > _hangGrow + FallTime) _hangBorn = -1f;
                QuadMesh.Hide(_dropVertices, Hanging, hidden);
                QuadMesh.Hide(_glintVertices, Hanging, hidden);
                return false;
            }
            float size, stretch, fall = 0f, alpha = 1f;
            if (t < _hangGrow)
            {
                float k = t / _hangGrow;
                size = Mathf.Lerp(0.0012f, 0.0042f, k * (2f - k));
                stretch = 1f + 0.65f * k * k;
            }
            else
            {
                float f = t - _hangGrow;
                size = 0.0042f;
                stretch = Mathf.Lerp(1.65f, 1.25f, f / FallTime);
                fall = 4.9f * f * f;
                alpha = Mathf.Clamp01((FallTime - f) / 0.12f);
            }
            Matrix4x4 m = toArms * _muzzle.On.localToWorldMatrix;
            Vector3 tip = m.MultiplyPoint3x4(_muzzle.Local);
            float s = size * unit;
            Vector3 centre = tip + down * (s * stretch * 0.85f + fall * unit);
            Vector3 toEye = eye - centre;
            if (toEye.sqrMagnitude < 0.0004f * unit * unit) return false;
            toEye.Normalize();
            Vector3 hangUp = -down - toEye * Vector3.Dot(-down, toEye);
            if (hangUp.sqrMagnitude < 0.01f) return false;
            hangUp.Normalize();
            Vector3 across = Vector3.Cross(toEye, hangUp);
            Vector3 at = Front(drawn.MultiplyPoint3x4(centre), eye, unit);
            s = Mathf.Max(s, MinPixels * (at - eye).magnitude / pixelsPerUnit);
            byte l = (byte)(255f * light);
            QuadMesh.Set(_dropVertices, _dropColors, Hanging, at, drawn.MultiplyVector(across), drawn.MultiplyVector(hangUp), s, s * stretch,
                new Color32(l, l, (byte)Mathf.Min(255f, l * 1.04f), (byte)(240f * alpha)));
            Glint(Hanging, centre, hangUp, across, s, drawn, eye, unit, alpha, sky, flash, pixelsPerUnit);
            return true;
        }

        /// <summary>
        /// Where water drips off the gun: the lowest point of its front end (the muzzle, a
        /// suppressor, whatever sticks out furthest), as the gun is held now.
        /// </summary>
        private void FindMuzzle(Matrix4x4 toArms, Vector3 ahead, Vector3 down, float unit)
        {
            _muzzleDirty = false;
            _haveMuzzle = false;
            float front = float.MinValue;
            for (int i = 0; i < _spots.Count; i++)
            {
                Spot s = _spots[i];
                if (s.On == null || s.Part == null || !s.Part.enabled) continue;
                front = Mathf.Max(front, Vector3.Dot((toArms * s.On.localToWorldMatrix).MultiplyPoint3x4(s.Local), ahead));
            }
            float lowest = float.MaxValue;
            for (int i = 0; i < _spots.Count; i++)
            {
                Spot s = _spots[i];
                if (s.On == null || s.Part == null || !s.Part.enabled) continue;
                Vector3 p = (toArms * s.On.localToWorldMatrix).MultiplyPoint3x4(s.Local);
                if (Vector3.Dot(p, ahead) < front - 0.02f * unit) continue;
                float height = -Vector3.Dot(p, down);
                if (height >= lowest) continue;
                lowest = height;
                _muzzle = s;
                _haveMuzzle = true;
            }
        }

        /// <summary>
        /// The sky's highlight on drop <paramref name="i"/>: a small bright spot on the side of the dome
        /// that faces up, added as light. Brighter under a lit sky, white in a flash.
        /// </summary>
        private void Glint(int i, Vector3 top, Vector3 beadUp, Vector3 beadAcross, float size, Matrix4x4 drawn, Vector3 eye, float unit, float strength, float sky, float flash, float pixelsPerUnit)
        {
            if (Probe > 0 || strength <= 0.01f)
            {
                QuadMesh.Hide(_glintVertices, i, eye - beadUp * (900f * unit));
                return;
            }
            Vector3 centre = Front(drawn.MultiplyPoint3x4(top + beadUp * (size * 0.36f) - beadAcross * (size * 0.26f)), eye, unit);
            float half = Mathf.Max(size * 0.2f, 1f * (centre - eye).magnitude / pixelsPerUnit);
            byte a = (byte)(255f * Mathf.Clamp01(strength * Mathf.Lerp(0.35f, 0.6f, sky) + flash * 0.4f));
            QuadMesh.Set(_glintVertices, _glintColors, i, centre, drawn.MultiplyVector(beadAcross), drawn.MultiplyVector(beadUp), half, half, new Color32(255, 255, 255, a));
        }

        private void HideAll(int i, Vector3 hidden)
        {
            QuadMesh.Hide(_glintVertices, i, hidden);
            QuadMesh.Hide(_dropVertices, i, hidden);
            QuadMesh.Hide(_trailVertices, i, hidden);
            QuadMesh.Hide(_ringVertices, i, hidden);
        }

        /// <summary>Not raining on the gun this frame: nothing of it is drawn.</summary>
        internal void Rest()
        {
            Wipe();
        }

        /// <summary>
        /// The drawn objects, hanging under the arms in the arms' own layer: whichever camera draws
        /// the gun draws its drops too, where the gun is at that moment, with the same field of view
        /// and behind whatever part of the gun covers them. Trails first, then rings, then drops.
        /// </summary>
        private void Hold(Transform arms)
        {
            if (_holder != null && _holder.transform.parent == arms)
            {
                if (_holder.layer != _layer) Layer();
                return;
            }
            if (_holder != null) Object.Destroy(_holder);
            _holder = new GameObject("KexGunRain");
            Part(_trailMesh, _trailMaterial);
            Part(_ringMesh, _ringMaterial);
            _dropRenderer = Part(_dropMesh, _dropMaterial);
            Part(_glintMesh, _glintMaterial);
            _probeShown = 0;
            Transform t = _holder.transform;
            t.parent = arms;
            t.localPosition = Vector3.zero;
            t.localRotation = Quaternion.identity;
            t.localScale = Vector3.one;
            Layer();
            _shown = true;
            Show(false);
        }

        private MeshRenderer Part(Mesh mesh, Material material)
        {
            var o = new GameObject("drops");
            o.transform.parent = _holder.transform;
            o.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = o.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.castShadows = false;
            r.receiveShadows = false;
            return r;
        }

        private void Layer()
        {
            _holder.layer = _layer;
            foreach (Transform child in _holder.transform) child.gameObject.layer = _layer;
        }

        private void Show(bool on)
        {
            if (_holder == null || _shown == on) return;
            _shown = on;
            foreach (Transform child in _holder.transform) child.renderer.enabled = on;
        }

        /// <summary>One drop arrives: on a spot that faces the sky and the eye, so it is a drop the player can see.</summary>
        private void Land(Camera cam, Vector3 eye, float now, Matrix4x4 squash)
        {
            // About one in four is water coming down a side of the gun from the top, not a new drop.
            bool runner = Random.value < 0.25f;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                Spot s = _spots[Random.Range(0, _spots.Count)];
                if (s.On == null || s.Part == null || !s.Part.enabled || !s.Part.gameObject.activeInHierarchy) continue;
                Matrix4x4 m = s.On.localToWorldMatrix;
                Vector3 n = m.MultiplyVector(s.Normal);
                float length = n.magnitude;
                if (length < 0.000001f) continue;
                n /= length;
                // Rain lands on what faces the sky; water that gathered on top comes down the sides.
                if (runner ? (n.y < -0.15f || n.y > 0.55f) : n.y < 0.2f) continue;
                Vector3 at = m.MultiplyPoint3x4(s.Local);
                if (Vector3.Dot(n, eye - at) <= 0f) continue;
                Vector3 seen = cam.WorldToViewportPoint(squash.MultiplyPoint3x4(at));
                if (seen.z <= 0f || seen.x < -0.05f || seen.x > 1.05f || seen.y < -0.05f || seen.y > 1.05f) continue;

                _beads[_nextBead] = runner ? Runner(s, now) : Sitter(s, n, now);
                _nextBead = (_nextBead + 1) % MaxBeads;
                return;
            }
        }

        /// <summary>
        /// A drop landing from the sky. On the flat top of the gun it stays, and a wet gun gathers a
        /// crowd of them, small and big; on a slope it holds a moment and runs.
        /// </summary>
        private static Bead Sitter(Spot s, Vector3 n, float now)
        {
            float pick = Random.value;
            float size;
            if (pick < 0.08f) size = Random.Range(0.0038f, 0.0052f);
            else if (pick < 0.3f) size = Random.Range(0.0025f, 0.0037f);
            else size = Random.Range(0.0011f, 0.0024f);
            bool flat = n.y > 0.8f;
            float life = flat ? Random.Range(5f, 12f) : Random.Range(1.8f, 3.6f);
            return new Bead
            {
                On = s.On, Local = s.Local, Normal = s.Normal, Born = now, Size = size,
                Life = life,
                Hold = flat ? life : Random.Range(0.3f, 1.2f),
                Run = MaxRun, Pull = 0.3f
            };
        }

        /// <summary>Water coming down a side of the gun: a bigger drop that lets go at once and runs, leaving a wet line.</summary>
        private static Bead Runner(Spot s, float now)
        {
            return new Bead
            {
                On = s.On, Local = s.Local, Normal = s.Normal, Born = now,
                Size = Random.Range(0.0026f, 0.0042f),
                Life = Random.Range(2.5f, 4.5f),
                Hold = Random.Range(0.05f, 0.4f),
                Run = RunnerRun, Pull = Random.Range(0.08f, 0.14f)
            };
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
            // The game puts every part of the gun it shows on its "hands" layer; anything else under
            // the arms (a part kept for other players' eyes, a helper) is not drawn in this view.
            if (_handsLayer == -2) _handsLayer = LayerMask.NameToLayer("hands_render");
            _handsOnly = false;
            for (int i = 0; i < parts.Length && !_handsOnly; i++)
                _handsOnly = _handsLayer >= 0 && parts[i] != null && parts[i].gameObject.layer == _handsLayer && Solid(parts[i]);
            int signature = 17;
            for (int i = 0; i < parts.Length; i++)
                if (Lands(parts[i])) signature = unchecked(signature * 31 + parts[i].GetInstanceID());
            if (signature == _signature) return;
            _signature = signature;
            _muzzleDirty = true;
            _hangBorn = -1f;
            if (Explain) Tell(arms);
            if (_meshes.Count > 96) _meshes.Clear();

            var found = new List<Samples>();
            var from = new List<Renderer>();
            float total = 0f;
            int unreadable = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                Renderer part = parts[i];
                if (!Lands(part)) continue;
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
                total += Weight(samples, part, skin != null);
            }

            _spots.Clear();
            for (int i = 0; i < found.Count; i++)
            {
                Samples samples = found[i];
                Renderer part = from[i];
                var skin = part as SkinnedMeshRenderer;
                Transform[] bones = skin != null ? skin.bones : null;
                // Each part gets landing points by its share of the whole surface: a rifle's body many, a screw none to speak of.
                int take = Mathf.Clamp(Mathf.RoundToInt(Budget * Weight(samples, part, skin != null) / Mathf.Max(total, 0.000001f)), 4, samples.Local.Length);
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

        /// <summary>A part rain can land on: solid, and on the layer the gun is drawn in.</summary>
        private bool Lands(Renderer part)
        {
            return Solid(part) && (!_handsOnly || part.gameObject.layer == _handsLayer);
        }

        /// <summary>Every part under the arms, for a test run's log: what it is and whether drops land on it.</summary>
        private void Tell(Transform arms)
        {
            Renderer[] all = arms.GetComponentsInChildren<Renderer>(true);
            Plugin.Log.LogInfo("rain on the gun: " + all.Length + " part(s) under " + arms.name + (_handsOnly ? ", hands layer " + _handsLayer : ", no hands layer"));
            for (int i = 0; i < all.Length && i < 60; i++)
            {
                Renderer r = all[i];
                if (r == null) continue;
                var skin = r as SkinnedMeshRenderer;
                Mesh mesh = skin != null ? skin.sharedMesh : (r.GetComponent<MeshFilter>() != null ? r.GetComponent<MeshFilter>().sharedMesh : null);
                Material m = r.sharedMaterial;
                Transform t = r.transform;
                string path = t.name;
                for (int up = 0; up < 3 && t.parent != null && t.parent != arms; up++) { t = t.parent; path = t.name + "/" + path; }
                Bounds b = r.bounds;
                Plugin.Log.LogInfo("  " + (Lands(r) ? "LANDS " : "skip  ") + path + " [" + r.GetType().Name + "] on=" + r.enabled + " active=" + r.gameObject.activeInHierarchy
                    + " seen=" + r.isVisible + " layer=" + r.gameObject.layer + " mats=" + r.sharedMaterials.Length
                    + " shader=" + (m != null && m.shader != null ? m.shader.name + " q" + m.renderQueue : "none")
                    + " mesh=" + (mesh != null ? mesh.name + " v" + mesh.vertexCount + " sub" + mesh.subMeshCount : "none")
                    + " size=" + b.size.x.ToString("0.00") + "x" + b.size.y.ToString("0.00") + "x" + b.size.z.ToString("0.00")
                    + " scale=" + r.transform.lossyScale.x.ToString("0.###"));
            }
        }

        /// <summary>A part of the gun or the arms that has a surface: not a muzzle flash, a lens or a particle.</summary>
        private static bool Solid(Renderer part)
        {
            if (part == null || !part.enabled || !(part is SkinnedMeshRenderer || part is MeshRenderer)) return false;
            Material m = part.sharedMaterial;
            return m != null && m.renderQueue < 2500;
        }

        /// <summary>
        /// A part's share of the rain: its area, three times over for the gun itself (rigid parts)
        /// against the arms and gloves (skinned), where water soaks in and shows little.
        /// </summary>
        private static float Weight(Samples samples, Renderer part, bool skinned)
        {
            return Area(samples, part, skinned) * (skinned ? 1f : 3f);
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
                // On a skinned part, only where one bone alone moves the surface: where bones blend,
                // a point held by one of them drifts off the bent surface and the drop would float.
                if (weights == null || Rigid(weights, triangles, t)) total += Vector3.Cross(b - a, c - a).magnitude * 0.5f;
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

        private static bool Rigid(BoneWeight[] weights, int[] triangles, int t)
        {
            BoneWeight w0 = weights[triangles[t * 3]], w1 = weights[triangles[t * 3 + 1]], w2 = weights[triangles[t * 3 + 2]];
            return w0.weight0 >= 0.95f && w1.weight0 >= 0.95f && w2.weight0 >= 0.95f
                   && w0.boneIndex0 == w1.boneIndex0 && w0.boneIndex0 == w2.boneIndex0;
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
            Show(false);
            if (!_drawn) return;
            _drawn = false;
            for (int i = 0; i < MaxBeads; i++) _beads[i].On = null;
        }

        internal void Destroy()
        {
            if (_holder != null) Object.Destroy(_holder);
            Object.Destroy(_dropMesh);
            Object.Destroy(_glintMesh);
            Object.Destroy(_glintMaterial);
            Object.Destroy(_trailMesh);
            Object.Destroy(_ringMesh);
            Object.Destroy(_dropMaterial);
            Object.Destroy(_trailMaterial);
            Object.Destroy(_ringMaterial);
            if (_probeMaterial != null) Object.Destroy(_probeMaterial);
        }
    }
}
