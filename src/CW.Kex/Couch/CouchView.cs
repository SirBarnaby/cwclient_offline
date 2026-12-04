using System.Collections.Generic;
using CW.Kex.Fx;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// A split-screen part is often taller than it is wide (two players side by side on a 16:9
    /// screen get 8:9 each). The game keeps its height of view whatever the shape, so such a part
    /// would see a thin slice of the world with the gun filling half of it. While split screen runs
    /// a part narrower than 4:3 sees as much to the sides as a 4:3 screen does, the player's arms
    /// and gun included; the game's own zoom (aiming) still scales from there. Scope pictures keep
    /// their own lens.
    /// </summary>
    internal static class CouchView
    {
        private const float NarrowestAspect = 4f / 3f;
        private const float MostHeight = 100f;
        private static Camera _view;
        private static readonly List<Camera> Widened = new List<Camera>();
        private static readonly List<Camera> Seen = new List<Camera>();

        /// <summary>After the game's animations set this frame's field of view.</summary>
        internal static void LateTick()
        {
            Camera view = Couch.Running ? FxHost.View : null;
            if (view != _view) Release();
            if (view == null || !view.enabled) return;
            float aspect = view.pixelHeight > 0 ? (float)view.pixelWidth / view.pixelHeight : 0f;
            if (aspect <= 0f || aspect >= NarrowestAspect)
            {
                Release();
                return;
            }
            _view = view;
            float widen = NarrowestAspect / aspect;
            Seen.Clear();
            foreach (Camera cam in view.GetComponentsInChildren<Camera>())
            {
                if (cam == null || !cam.enabled || cam.targetTexture != null || cam.name == "optic_camera") continue;
                float half = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * widen;
                float height = Mathf.Min(2f * Mathf.Atan(half) * Mathf.Rad2Deg, MostHeight);
                cam.projectionMatrix = Matrix4x4.Perspective(height, cam.aspect, cam.nearClipPlane, cam.farClipPlane);
                Seen.Add(cam);
                if (!Widened.Contains(cam)) Widened.Add(cam);
            }
            // A camera switched off or gone since last frame goes back to the game's own lens.
            for (int i = Widened.Count - 1; i >= 0; i--)
            {
                if (Seen.Contains(Widened[i])) continue;
                if (Widened[i] != null) Widened[i].ResetProjectionMatrix();
                Widened.RemoveAt(i);
            }
        }

        /// <summary>The height of view <paramref name="cam"/> really draws with, split screen's widening included.</summary>
        internal static float HeightOf(Camera cam)
        {
            if (cam == null) return 60f;
            if (!Widened.Contains(cam)) return cam.fieldOfView;
            // m11 = 1 / tan(height / 2)
            float m11 = cam.projectionMatrix.m11;
            return m11 > 0f ? 2f * Mathf.Atan(1f / m11) * Mathf.Rad2Deg : cam.fieldOfView;
        }

        /// <summary>Every camera goes back to the game's own lens.</summary>
        internal static void Release()
        {
            foreach (Camera cam in Widened)
                if (cam != null) cam.ResetProjectionMatrix();
            Widened.Clear();
            _view = null;
        }
    }
}
