using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// Rain on the gun in the player's hands. Under an open sky, drops land on the weapon and the
    /// arms: each throws a tiny splash and leaves a bead of water that clings for a moment and runs
    /// off. The drops ride the bones they landed on, so they stay put as the gun sways, reloads or
    /// kicks. Under a roof nothing new lands and the gun dries.
    /// </summary>
    internal sealed class GunRain
    {
        private const int Max = 40;
        private const float PerSecond = 26f;

        private struct Drop
        {
            internal Transform On;
            internal Vector3 Local;
            internal float Born, Size;
        }

        private readonly Drop[] _drops = new Drop[Max];
        private readonly Vector3[] _splashVertices = new Vector3[Max * 4], _beadVertices = new Vector3[Max * 4];
        private readonly Color32[] _splashColors = new Color32[Max * 4], _beadColors = new Color32[Max * 4];
        private readonly Mesh _splashMesh = QuadMesh.Make(Max), _beadMesh = QuadMesh.Make(Max);
        private readonly Material _splashMaterial = FxMaterials.OnTop(Procedural.Ring), _beadMaterial = FxMaterials.OnTop(Procedural.Dot);
        private readonly List<Transform> _anchors = new List<Transform>();
        private readonly List<float> _reach = new List<float>();
        private Transform _arms;
        private int _children = -1, _layer, _next;
        private float _owed, _nextScan;
        private bool _drawn;

        private const float SplashLife = 0.16f, BeadLife = 1.6f;

        /// <summary>
        /// Every frame it rains. <paramref name="arms"/> is the root of the first-person arms and gun
        /// (null when there is none, as when dead or in third person); <paramref name="rate"/> is 0..1.
        /// </summary>
        internal void Draw(Transform arms, Camera cam, float rate, float flash, float dt)
        {
            float now = Time.time;
            if (arms != _arms || (arms != null && now >= _nextScan)) Scan(arms, now);
            if (arms == null || _anchors.Count == 0)
            {
                Wipe();
                return;
            }

            _owed += PerSecond * rate * dt;
            while (_owed >= 1f)
            {
                _owed -= 1f;
                Land(now);
            }

            Vector3 right = cam.transform.right, up = cam.transform.up, hidden = cam.transform.position - up * 900f;
            byte light = (byte)Mathf.Lerp(205f, 255f, flash);
            bool any = false;
            for (int i = 0; i < Max; i++)
            {
                Drop d = _drops[i];
                float age = now - d.Born;
                if (d.On == null || age >= BeadLife)
                {
                    QuadMesh.Hide(_splashVertices, i, hidden);
                    QuadMesh.Hide(_beadVertices, i, hidden);
                    continue;
                }
                any = true;
                // The bead slides down the gun as it thins out.
                float t = age / BeadLife;
                Vector3 at = d.On.TransformPoint(d.Local) + Vector3.down * (0.012f * t * t);
                float bead = d.Size * (0.5f - 0.2f * t);
                QuadMesh.Set(_beadVertices, _beadColors, i, at, right, up, bead, bead * (1f + 0.8f * t),
                    new Color32(light, light, 255, (byte)(150f * (1f - t) * (1f - t))));

                if (age < SplashLife)
                {
                    float s = age / SplashLife;
                    float r = d.Size * (0.8f + 2.2f * s);
                    QuadMesh.Set(_splashVertices, _splashColors, i, at, right, up, r, r,
                        new Color32(light, light, 255, (byte)(210f * (1f - s))));
                }
                else
                {
                    QuadMesh.Hide(_splashVertices, i, hidden);
                }
            }
            if (!any && !_drawn) return;
            _drawn = any;

            var bounds = new Bounds(cam.transform.position, new Vector3(20f, 20f, 20f));
            _beadMesh.vertices = _beadVertices;
            _beadMesh.colors32 = _beadColors;
            _beadMesh.bounds = bounds;
            _splashMesh.vertices = _splashVertices;
            _splashMesh.colors32 = _splashColors;
            _splashMesh.bounds = bounds;
            // In the arms' own layer and for every camera: whichever camera draws the gun draws its
            // drops too, with the same field of view.
            Graphics.DrawMesh(_beadMesh, Matrix4x4.identity, _beadMaterial, _layer);
            Graphics.DrawMesh(_splashMesh, Matrix4x4.identity, _splashMaterial, _layer);
        }

        private void Land(float now)
        {
            int pick = Random.Range(0, _anchors.Count);
            Transform on = _anchors[pick];
            if (on == null) return;
            float reach = _reach[pick];
            _drops[_next] = new Drop
            {
                On = on,
                Local = on.InverseTransformPoint(on.position + Random.insideUnitSphere * reach + Vector3.up * reach * 0.5f),
                Born = now,
                Size = Random.Range(0.004f, 0.009f)
            };
            _next = (_next + 1) % Max;
        }

        /// <summary>
        /// Finds what a drop can land on: the bones of the arms and the gun, and the gun's rigid
        /// parts. Looked at again once a second, since a new gun is a new set of parts.
        /// </summary>
        private void Scan(Transform arms, float now)
        {
            _nextScan = now + 1f;
            if (arms != _arms)
            {
                _arms = arms;
                _children = -1;
                for (int i = 0; i < Max; i++) _drops[i].On = null;
            }
            if (arms == null)
            {
                _anchors.Clear();
                _reach.Clear();
                return;
            }
            Renderer[] parts = arms.GetComponentsInChildren<Renderer>();
            if (parts.Length == _children) return;
            _children = parts.Length;
            _anchors.Clear();
            _reach.Clear();
            for (int i = 0; i < parts.Length; i++)
            {
                Renderer part = parts[i];
                if (!part.enabled) continue;
                _layer = part.gameObject.layer;
                var skin = part as SkinnedMeshRenderer;
                if (skin != null)
                {
                    Transform[] bones = skin.bones;
                    for (int b = 0; b < bones.Length; b++)
                        if (bones[b] != null) Add(bones[b], 0.018f);
                }
                else if (part is MeshRenderer)
                {
                    // A rigid part (a sight, a magazine): drops land within its size.
                    Vector3 size = part.bounds.extents;
                    Add(part.transform, Mathf.Clamp(Mathf.Max(size.x, Mathf.Max(size.y, size.z)) * 0.6f, 0.01f, 0.12f));
                }
            }
        }

        private void Add(Transform anchor, float reach)
        {
            _anchors.Add(anchor);
            _reach.Add(reach);
        }

        private void Wipe()
        {
            if (!_drawn) return;
            _drawn = false;
            for (int i = 0; i < Max; i++) _drops[i].On = null;
        }

        internal void Destroy()
        {
            Object.Destroy(_splashMesh);
            Object.Destroy(_beadMesh);
            Object.Destroy(_splashMaterial);
            Object.Destroy(_beadMaterial);
        }
    }
}
