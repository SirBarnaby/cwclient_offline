using UnityEngine;

namespace CW.Kex.Fx.Hdr
{
    /// <summary>
    /// HDR rendering inside the game. The camera draws into a buffer that can hold light brighter
    /// than white; the sun is turned up past it, muzzle flashes and explosions add real light, and
    /// the finished frame is brought back to the screen through a tone curve, with bloom around
    /// whatever was brighter than white and an exposure that follows what you look at, as an eye does.
    ///
    /// This is HDR in how the picture is made. On Direct3D 9 the monitor still gets an ordinary
    /// signal. On Direct3D 11 <see cref="HdrOutput"/> can send the highlights to an HDR display.
    /// </summary>
    internal static class HdrPipeline
    {
        private static HdrCamera _on;
        private static readonly HdrCamera[] Extra = new HdrCamera[3];
        private static Camera _camera;
        private static bool _wasHdr;
        private static bool _saidUnsupported;

        internal static bool Active { get { return _on != null; } }

        /// <summary>Why HDR is not running although it is switched on; null when it runs or is off.</summary>
        internal static string Problem { get; private set; }

        internal static void Tick()
        {
            // HDR on the display needs the HDR picture to draw from, whatever the rendering switch says.
            bool want = (KexConfig.Hdr.Value || HdrOutput.Active) && FxHost.InMatch;
            if (want && !SystemInfo.supportsImageEffects)
            {
                want = false;
                Problem = "this graphics card or game build has no render textures";
                if (!_saidUnsupported) { _saidUnsupported = true; Plugin.Log.LogWarning("HDR is off: " + Problem); }
            }
            else Problem = null;

            Camera view = FxHost.View;
            if (!want || view != _camera)
            {
                Detach();
                if (!want)
                {
                    SceneLights.HdrScale = 1f;
                    return;
                }
            }

            if (_on == null)
            {
                _camera = view;
                _wasHdr = GetHdr(view);
                // Drops on the lens must come after the tone curve: they are taken off and put back behind it.
                var lens = view.GetComponent<Weather.ScreenDrops>();
                if (lens != null) Object.Destroy(lens);
                _on = view.gameObject.AddComponent<HdrCamera>();
                Plugin.Log.LogInfo("HDR on: " + (HdrCamera.FloatBuffers ? "float buffers" : "no float buffers on this card, bloom and tone curve only"));
            }
            SetHdr(view, HdrCamera.FloatBuffers);
            SceneLights.HdrScale = HdrCamera.FloatBuffers ? Mathf.Clamp(KexConfig.HdrSun.Value, 1f, 2.5f) : 1f;

            // Split-screen: the other players' views get the same tone curve, or the brighter sun would burn them out.
            bool shared = false;
            for (int i = 0; i < Extra.Length; i++)
            {
                Camera other = FxHost.ExtraViews[i];
                if (other == null) { Extra[i] = null; continue; }
                shared = true;
                if (Extra[i] == null || Extra[i].gameObject != other.gameObject)
                {
                    var lens = other.GetComponent<Weather.ScreenDrops>();
                    if (lens != null) Object.Destroy(lens);
                    Extra[i] = other.GetComponent<HdrCamera>() ?? other.gameObject.AddComponent<HdrCamera>();
                }
                SetHdr(other, HdrCamera.FloatBuffers);
            }

            MuzzleGlow.Draw(view, shared);
            SunGlow.Draw(view, shared);
        }

        private static void Detach()
        {
            if (_on != null) Object.Destroy(_on);
            _on = null;
            for (int i = 0; i < Extra.Length; i++)
            {
                if (Extra[i] != null)
                {
                    SetHdr(Extra[i].GetComponent<Camera>(), false);
                    Object.Destroy(Extra[i]);
                }
                Extra[i] = null;
            }
            if (_camera != null) SetHdr(_camera, _wasHdr);
            _camera = null;
        }

        internal static void Shutdown()
        {
            Detach();
            SceneLights.HdrScale = 1f;
            MuzzleGlow.Clear();
        }

        private static bool GetHdr(Camera c)
        {
#if TYPECHECK
            return c.allowHDR;
#else
            return c.hdr;
#endif
        }

        private static void SetHdr(Camera c, bool on)
        {
#if TYPECHECK
            if (c.allowHDR != on) c.allowHDR = on;
#else
            if (c.hdr != on) c.hdr = on;
#endif
        }
    }

    /// <summary>The end of the HDR frame: exposure, tone curve and bloom. Sits on the player's camera.</summary>
    internal sealed class HdrCamera : MonoBehaviour
    {
        internal static readonly bool FloatBuffers = SystemInfo.supportsImageEffects && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf);

        private Material _tone, _bright, _add, _copy;
        private Camera _camera;
        private Texture2D _probe;
        private float _exposure = 1.15f, _nextMeter;

        private void OnEnable()
        {
            _tone = FxMaterials.ToneCurve();
            _bright = FxMaterials.BrightPass();
            _add = FxMaterials.AddScaled();
            _copy = FxMaterials.Scale();
            _probe = new Texture2D(1, 1, TextureFormat.ARGB32, false);
            _probe.hideFlags = HideFlags.HideAndDontSave;
            _camera = GetComponent<Camera>();
            var tee = GetComponent<SdrTee>();
            if (tee != null) Destroy(tee); // this component leaves the copy for the HDR frame itself
        }

        private void OnDisable()
        {
            Destroy(_tone);
            Destroy(_bright);
            Destroy(_add);
            Destroy(_copy);
            Destroy(_probe);
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            RenderTextureFormat format = FloatBuffers ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.Default;
            int w = Mathf.Max(16, source.width / 4), h = Mathf.Max(16, source.height / 4);

            if (KexConfig.HdrEyeAdaptation.Value && Time.realtimeSinceStartup >= _nextMeter)
            {
                _nextMeter = Time.realtimeSinceStartup + 0.25f;
                Meter(source);
            }
            float manual = Mathf.Clamp(KexConfig.HdrExposure.Value, 0.5f, 2f);
            float exposure = KexConfig.HdrEyeAdaptation.Value ? _exposure * manual : 1.15f * manual;

            float bloom = Mathf.Clamp(KexConfig.HdrBloom.Value, 0f, 2f);
            RenderTexture near = null, far = null;
            if (bloom > 0.01f)
            {
                // What is brighter than the threshold, at a quarter of the size, then spread out twice:
                // a tight glow around the light and a wide soft one.
                near = RenderTexture.GetTemporary(w, h, 0, format);
                RenderTexture spare = RenderTexture.GetTemporary(w, h, 0, format);
                float threshold = FloatBuffers ? 1f / Mathf.Max(0.5f, exposure) : 0.78f;
                _bright.color = new Color(threshold, threshold, threshold, 0f);
                Graphics.Blit(source, near, _bright);
                Blur(near, spare, 1.2f);
                Blur(spare, near, 2.4f);

                far = RenderTexture.GetTemporary(w / 2, h / 2, 0, format);
                RenderTexture spareFar = RenderTexture.GetTemporary(w / 2, h / 2, 0, format);
                Graphics.Blit(near, far);
                Blur(far, spareFar, 1.5f);
                Blur(spareFar, far, 3f);
                RenderTexture.ReleaseTemporary(spare);
                RenderTexture.ReleaseTemporary(spareFar);
            }

            // The frame through the tone curve: x = picture * exposure / 2, shown as 2x - x*x.
            float half = Mathf.Clamp01(exposure * 0.5f);
            _tone.color = new Color(half, half, half, 1f);
            // For an HDR display the finished picture is also kept, so it goes through a buffer of its own.
            bool display = HdrOutput.Active;
            RenderTexture to = display ? RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32) : destination;
            Graphics.Blit(source, to, _tone);

            if (near != null)
            {
                float a = 0.55f * bloom, b = 0.45f * bloom;
                _add.color = new Color(a, a, a, 0f);
                Graphics.Blit(near, to, _add);
                _add.color = new Color(b, b * 0.96f, b * 0.9f, 0f);
                Graphics.Blit(far, to, _add);
                RenderTexture.ReleaseTemporary(near);
                RenderTexture.ReleaseTemporary(far);
            }
            if (display)
            {
                Graphics.Blit(to, destination);
                HdrOutput.SceneFrom(_camera, to);
                if (FloatBuffers) HdrOutput.HighlightsFrom(_camera, source, half * 2f);
                RenderTexture.ReleaseTemporary(to);
            }
        }

        /// <summary>Four taps on the diagonals, a quarter each: a small soft blur that widens with <paramref name="radius"/>.</summary>
        private void Blur(RenderTexture from, RenderTexture to, float radius)
        {
            float dx = radius / from.width, dy = radius / from.height;
            RenderTexture.active = to;
            GL.Clear(false, true, Color.black);
            _add.mainTexture = from;
            _add.color = new Color(0.25f, 0.25f, 0.25f, 0.25f);
            GL.PushMatrix();
            GL.LoadOrtho();
            _add.SetPass(0);
            GL.Begin(GL.QUADS);
            Tap(dx, dy);
            Tap(-dx, dy);
            Tap(dx, -dy);
            Tap(-dx, -dy);
            GL.End();
            GL.PopMatrix();
        }

        private static void Tap(float ox, float oy)
        {
            GL.TexCoord2(ox, oy); GL.Vertex3(0f, 0f, 0f);
            GL.TexCoord2(1f + ox, oy); GL.Vertex3(1f, 0f, 0f);
            GL.TexCoord2(1f + ox, 1f + oy); GL.Vertex3(1f, 1f, 0f);
            GL.TexCoord2(ox, 1f + oy); GL.Vertex3(0f, 1f, 0f);
        }

        /// <summary>
        /// Reads how bright the frame is on average and moves the exposure toward what makes that a
        /// middle grey. Getting used to the dark is slow, to the light quick.
        /// </summary>
        private void Meter(RenderTexture source)
        {
            // Half brightness on the way down, so light up to twice white still counts.
            _copy.color = new Color(0.5f, 0.5f, 0.5f, 1f);
            RenderTexture from = RenderTexture.GetTemporary(64, 64, 0);
            Graphics.Blit(source, from, _copy);
            // Halved step by step: each step is the mean of four, so the last pixel is the mean of the
            // whole frame. (One big jump would read only the middle of the screen, and a dark hill
            // there would burn out a bright sky around it.)
            for (int size = 32; size >= 1; size /= 2)
            {
                RenderTexture to = RenderTexture.GetTemporary(size, size, 0);
                Graphics.Blit(from, to);
                RenderTexture.ReleaseTemporary(from);
                from = to;
            }
            RenderTexture.active = from;
            _probe.ReadPixels(new Rect(0f, 0f, 1f, 1f), 0, 0, false);
            _probe.Apply(false);
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(from);

            Color p = _probe.GetPixel(0, 0);
            float luminance = Mathf.Max(0.02f, (p.r * 0.3f + p.g * 0.59f + p.b * 0.11f) * 2f);
            float target = Mathf.Clamp(0.34f / luminance, 0.8f, 1.6f);
            float rate = target > _exposure ? 0.12f : 0.4f;
            _exposure = Mathf.Lerp(_exposure, target, rate);
        }
    }
}
