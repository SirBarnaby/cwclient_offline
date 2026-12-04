using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// The world upside down in the water. Just before the view is drawn, a second camera mirrored
    /// at the height of the puddles around the player draws the map into a small picture; the
    /// puddles show that picture where they lie on screen, so they hold the sky, the walls, the
    /// trees and the people standing at their edge, upside down. The mirrored camera sees only what
    /// is above the water (its near plane is tilted onto the water's surface), and it draws without
    /// shadows, without lamps lit per pixel and without the gun in your hands, at a half or a third
    /// of the screen's size, so it costs a fraction of the view itself.
    /// </summary>
    internal sealed class PuddleMirror
    {
        /// <summary>The water's surface is put this far below the puddles, so their own edges never cut the picture.</summary>
        private const float ClipBelow = 0.04f;
        private const float FarthestSeen = 80f;
        private readonly float[] _noLayerCulling = new float[32];

        private GameObject _host;
        private Camera _cam;
        private RenderTexture _picture;
        private int _handsLayer = -2;
        private readonly System.Diagnostics.Stopwatch _clock = new System.Diagnostics.Stopwatch();

        /// <summary>The mirrored picture; null until the first one is drawn.</summary>
        internal Texture Picture { get { return _picture; } }

        /// <summary>The view's projection times its world-to-camera matrix when the picture was drawn: where on the picture a point of the water finds its reflection.</summary>
        internal Matrix4x4 DrawnFor { get; private set; }

        /// <summary>How many pictures have been drawn, and how long the last one took (for the self-test).</summary>
        internal int Drawn { get; private set; }

        internal float LastMs { get; private set; }

        internal string Size { get { return _picture == null ? "none" : _picture.width + "x" + _picture.height; } }

        /// <summary>
        /// Draws the world mirrored at <paramref name="height"/> as <paramref name="view"/> would see it
        /// in water there, at a <paramref name="divisor"/>th of its size. <paramref name="alsoDraw"/>
        /// queues anything drawn for one camera only (the storm's clouds) for the mirrored one.
        /// False when it could not be drawn.
        /// </summary>
        internal bool Draw(Camera view, float height, int divisor, System.Action<Camera> alsoDraw)
        {
            if (view == null || !SystemInfo.supportsRenderTextures) return false;
            int w = Mathf.Max(64, (int)view.pixelWidth / divisor), h = Mathf.Max(36, (int)view.pixelHeight / divisor);
            if (!Make(w, h)) return false;

            _clock.Reset();
            _clock.Start();
            _cam.CopyFrom(view);
            _cam.enabled = false;
            _cam.targetTexture = _picture;
            _cam.rect = new Rect(0f, 0f, 1f, 1f);
            _cam.farClipPlane = Mathf.Min(view.farClipPlane, FarthestSeen);
            _cam.useOcclusionCulling = false;
            // Distances per layer are measured from the tilted near plane, which lies on the water, so
            // they cut away the map's meshes: the mirror relies on its far plane instead.
            _cam.layerCullDistances = _noLayerCulling;
            _cam.depthTextureMode = DepthTextureMode.None;
            _cam.hdr = false;
            if (_handsLayer == -2) _handsLayer = LayerMask.NameToLayer("hands_render");
            if (_handsLayer >= 0) _cam.cullingMask &= ~(1 << _handsLayer);
            // The view may clear only its depth (another camera drew the sky first): the mirror has to draw its own sky.
            _cam.clearFlags = RenderSettings.skybox != null ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
            _cam.backgroundColor = RenderSettings.fogColor;

            // Mirror the view in the plane of the water, and cut away everything under it.
            Matrix4x4 mirror = Matrix4x4.identity;
            mirror.m11 = -1f;
            mirror.m13 = 2f * height;
            Matrix4x4 toCamera = view.worldToCameraMatrix * mirror;
            _cam.worldToCameraMatrix = toCamera;
            // The view's own lens, but seeing no farther than the mirror needs.
            Matrix4x4 projection = Matrix4x4.Perspective(Couch.CouchView.HeightOf(view), view.aspect, view.nearClipPlane, _cam.farClipPlane);
            Oblique(ref projection, CameraPlane(toCamera, new Vector3(0f, height - ClipBelow, 0f), Vector3.up));
            _cam.projectionMatrix = projection;
            Vector3 eye = view.transform.position;
            Vector3 angles = view.transform.eulerAngles;
            _cam.transform.position = mirror.MultiplyPoint(eye);
            _cam.transform.eulerAngles = new Vector3(-angles.x, angles.y, angles.z);
            if (alsoDraw != null) alsoDraw(_cam);

            float shadows = QualitySettings.shadowDistance, lod = QualitySettings.lodBias;
            int lamps = QualitySettings.pixelLightCount;
            QualitySettings.shadowDistance = 0f;
            QualitySettings.pixelLightCount = 0;
            QualitySettings.lodBias = lod * 0.5f;
            GL.SetRevertBackfacing(true);
            try
            {
                _cam.Render();
            }
            finally
            {
                GL.SetRevertBackfacing(false);
                QualitySettings.shadowDistance = shadows;
                QualitySettings.pixelLightCount = lamps;
                QualitySettings.lodBias = lod;
                _cam.ResetWorldToCameraMatrix();
                _cam.ResetProjectionMatrix();
            }
            _clock.Stop();
            DrawnFor = view.projectionMatrix * view.worldToCameraMatrix;
            LastMs = (float)_clock.Elapsed.TotalMilliseconds;
            Drawn++;
            return true;
        }

        private bool Make(int w, int h)
        {
            if (_host == null)
            {
                _host = new GameObject("CW Kex puddle mirror");
                _host.hideFlags = HideFlags.HideAndDontSave;
                _cam = _host.AddComponent<Camera>();
                _cam.enabled = false;
            }
            if (_picture != null && _picture.width == w && _picture.height == h && _picture.IsCreated()) return true;
            Free();
            _picture = new RenderTexture(w, h, 16, RenderTextureFormat.Default);
            _picture.hideFlags = HideFlags.HideAndDontSave;
            _picture.wrapMode = TextureWrapMode.Clamp;
            _picture.filterMode = FilterMode.Bilinear;
            _picture.name = "CW Kex puddle mirror";
            if (_picture.Create()) return true;
            Free();
            return false;
        }

        /// <summary>A plane given by a point and its normal, in the space of a camera (for the tilted near plane).</summary>
        private static Vector4 CameraPlane(Matrix4x4 toCamera, Vector3 point, Vector3 normal)
        {
            Vector3 p = toCamera.MultiplyPoint(point);
            Vector3 n = toCamera.MultiplyVector(normal).normalized;
            return new Vector4(n.x, n.y, n.z, -Vector3.Dot(p, n));
        }

        /// <summary>
        /// Tilts a projection's near plane onto <paramref name="plane"/> (in camera space), keeping
        /// the far plane as near to where it was as it can: Lengyel's oblique frustum.
        /// </summary>
        private static void Oblique(ref Matrix4x4 projection, Vector4 plane)
        {
            Vector4 corner = projection.inverse * new Vector4(Mathf.Sign(plane.x), Mathf.Sign(plane.y), 1f, 1f);
            float dot = Vector4.Dot(plane, corner);
            if (Mathf.Abs(dot) < 1e-6f) return;
            Vector4 c = plane * (2f / dot);
            projection[2] = c.x - projection[3];
            projection[6] = c.y - projection[7];
            projection[10] = c.z - projection[11];
            projection[14] = c.w - projection[15];
        }

        private void Free()
        {
            if (_picture == null) return;
            if (_cam != null) _cam.targetTexture = null;
            _picture.Release();
            Object.Destroy(_picture);
            _picture = null;
        }

        internal void Destroy()
        {
            Free();
            if (_host != null) Object.Destroy(_host);
            _host = null;
            _cam = null;
        }
    }

    /// <summary>Sits on the view's camera: the mirror is drawn after the view has moved for the frame and before it is drawn.</summary>
    internal sealed class PuddleMirrorHook : MonoBehaviour
    {
        private Camera _cam;
        private bool _failed;

        private void OnPreCull()
        {
            if (_failed) return;
            if (_cam == null) _cam = GetComponent<Camera>();
            try
            {
                WeatherDirector.BeforeView(_cam);
            }
            catch (System.Exception e)
            {
                // Once: a fault here would otherwise repeat every frame. The puddles stay dark without it.
                _failed = true;
                Plugin.Log.LogWarning("puddle mirror stopped: " + e);
            }
        }
    }
}
