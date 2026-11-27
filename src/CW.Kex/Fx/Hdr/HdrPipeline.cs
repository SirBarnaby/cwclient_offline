using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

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
                GameBloom.Hold(view);
                Plugin.Log.LogInfo("HDR on: " + (HdrCamera.FloatBuffers ? "float buffers" : "no float buffers on this card, bloom and tone curve only")
                    + (GameBloom.Count > 0 ? "; the game's own bloom held to its stock strength" : string.Empty));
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
                    GameBloom.Hold(other);
                }
                SetHdr(other, HdrCamera.FloatBuffers);
            }

            MuzzleGlow.Draw(view, shared);
            SunGlow.Draw(view, shared);
        }

        private static void Detach()
        {
            GameBloom.Release();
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

    /// <summary>
    /// The game's own bloom and lens flares, kept at their stock strength while HDR is on. On an
    /// HDR camera that effect switches itself to float buffers and takes everything brighter than
    /// its threshold, however bright: a sunlit wall then throws a flare band across the whole view.
    /// Held to ordinary buffers it sees what it saw without HDR. Its last step, laying the glow
    /// over the picture, is written for a picture that ends at white, so that step is handed CW
    /// Kex's own blend shader (same passes), which adds what the glow added on the plain picture and
    /// leaves what is brighter than white alone; the glow of that is <see cref="HdrCamera"/>'s job.
    /// </summary>
    internal static class GameBloom
    {
        private sealed class Was
        {
            internal MonoBehaviour Effect;
            internal FieldInfo Hdr, Blend, Shader;
            internal object HdrWas, BlendWas, ShaderWas;
        }

        private static readonly List<Was> Held = new List<Was>();
        private static Material _own;
        private static bool _tried;

        /// <summary>CW Kex's stand-in for the shader the effect lays its glow over the picture with, or null.</summary>
        private static Shader Own()
        {
            if (!_tried)
            {
                _tried = true;
                _own = FxMaterials.Direct3D11("kex-blend.shader", true);
                if (_own == null) Plugin.Log.LogWarning("HDR: kex-blend.shader is not in use; the game's bloom falls back to a plain add");
            }
            return _own != null ? _own.shader : null;
        }

        internal static void Hold(Camera c)
        {
            // Without float buffers the camera is not an HDR one and the effect is as it always was.
            if (c == null || !HdrCamera.FloatBuffers || Array.IndexOf(Environment.GetCommandLineArgs(), "-kexbloom=game") >= 0) return;
            foreach (MonoBehaviour m in c.GetComponents<MonoBehaviour>())
            {
                if (m == null || m.GetType().Name != "BloomAndLensFlares") continue;
                bool known = false;
                foreach (Was w in Held) known |= w.Effect == m;
                if (known) continue;
                try
                {
                    Type t = m.GetType();
                    FieldInfo hdr = t.GetField("hdr"), blend = t.GetField("screenBlendMode"), shader = t.GetField("screenBlendShader");
                    if (hdr == null || blend == null || !hdr.FieldType.IsEnum || !blend.FieldType.IsEnum) continue;
                    var was = new Was { Effect = m, Hdr = hdr, Blend = blend, HdrWas = hdr.GetValue(m), BlendWas = blend.GetValue(m) };
                    Held.Add(was);
                    if (!_said)
                    {
                        _said = true;
                        Plugin.Log.LogInfo("HDR: the game's bloom is set to " + was.BlendWas + " blending, HDR mode " + was.HdrWas + ", strength " + Number(t, m, "bloomIntensity") + " over " + Number(t, m, "bloomThreshhold")
                            + ", lens flares " + (Equals(Value(t, m, "lensflares"), true) ? Value(t, m, "lensflareMode") + " " + Number(t, m, "lensflareIntensity") + " over " + Number(t, m, "lensflareThreshhold") : "off"));
                    }
                    hdr.SetValue(m, Enum.ToObject(hdr.FieldType, 2)); // HDRBloomMode.Off: the glow is worked out the way it is on the plain picture
                    Shader own = shader != null && shader.FieldType == typeof(Shader) ? Own() : null;
                    if (own != null)
                    {
                        // The effect makes itself a new material when it finds this field changed.
                        was.Shader = shader;
                        was.ShaderWas = shader.GetValue(m);
                        shader.SetValue(m, own);
                    }
                    else blend.SetValue(m, Enum.ToObject(blend.FieldType, 1)); // BloomScreenBlendMode.Add: the game's screen blend would darken what is brighter than white
                }
                catch (Exception e) { Plugin.Log.LogWarning("HDR: the game's bloom could not be held to stock strength: " + e.Message); }
            }
        }

        private static bool _said;

        private static object Value(Type t, object o, string field)
        {
            FieldInfo f = t.GetField(field);
            return f != null ? f.GetValue(o) : null;
        }

        private static string Number(Type t, object o, string field)
        {
            object v = Value(t, o, field);
            return v is float ? ((float)v).ToString("F2") : "?";
        }

        internal static void Release()
        {
            foreach (Was w in Held)
            {
                if (w.Effect == null) continue;
                try
                {
                    w.Hdr.SetValue(w.Effect, w.HdrWas);
                    w.Blend.SetValue(w.Effect, w.BlendWas);
                    if (w.Shader != null) w.Shader.SetValue(w.Effect, w.ShaderWas);
                }
                catch (Exception) { }
            }
            Held.Clear();
        }

        internal static int Count { get { return Held.Count; } }

        /// <summary>For the self-test: whether the held effects draw with CW Kex's blend shader.</summary>
        internal static bool OwnBlend { get { foreach (Was w in Held) if (w.Shader == null) return false; return Held.Count > 0; } }
    }

    /// <summary>The end of the HDR frame: exposure, tone curve and bloom. Sits on the player's camera.</summary>
    internal sealed class HdrCamera : MonoBehaviour
    {
        internal static readonly bool FloatBuffers = SystemInfo.supportsImageEffects && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf);

        private Material _tone, _bright, _add, _copy;
        private Camera _camera;
        private Texture2D _probe;
        private float _exposure = 1f, _nextMeter;

        // Direct3D 11: the exposure stays on the graphics card (kex-cam.shader), as half its value in
        // a one-pixel picture. Reading the frame back to the processor instead makes the card finish
        // everything queued first, which showed as a hitch four times a second.
        private Material _cam;
        private RenderTexture _adapt, _adaptNext;
        private static bool _saidCard;

        private void OnEnable()
        {
            _tone = FxMaterials.ToneCurve();
            _bright = FxMaterials.BrightPass();
            _add = FxMaterials.AddScaled();
            _copy = FxMaterials.Scale();
            _probe = new Texture2D(1, 1, TextureFormat.ARGB32, false);
            _probe.hideFlags = HideFlags.HideAndDontSave;
            _camera = GetComponent<Camera>();
            // The card works the exposure out on both renderers (the file has Direct3D 9 programs too, and a
            // test run showed them working there with the read-back's hitches gone). -kexcam=off on the
            // command line keeps the read-back, to compare.
            bool off = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-kexcam=off") >= 0;
            _cam = off ? null : FxMaterials.Direct3D11("kex-cam.shader", true);
            if (!_saidCard)
            {
                _saidCard = true;
                Plugin.Log.LogInfo(_cam != null ? "HDR: exposure is worked out on the graphics card (no read-back)" : "HDR: kex-cam.shader is not in use, exposure is read back from the frame");
            }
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
            if (_cam != null) Destroy(_cam);
            Drop(ref _adapt);
            Drop(ref _adaptNext);
        }

        /// <summary>
        /// For the self-test: the exposure this camera is at, or null when HDR is off on it. When the
        /// card works it out, it is read back here (through an ordinary one-pixel picture).
        /// </summary>
        internal static string ExposureState(Camera cam)
        {
            HdrCamera h = cam == null ? null : cam.GetComponent<HdrCamera>();
            if (h == null || !h.enabled) return null;
            if (!KexConfig.HdrEyeAdaptation.Value) return "exposure fixed";
            if (h._cam == null || h._adapt == null) return "exposure " + h._exposure.ToString("F2") + " (read back from the frame)";
            RenderTexture before = RenderTexture.active;
            RenderTexture plain = RenderTexture.GetTemporary(1, 1, 0);
            Graphics.Blit(h._adapt, plain);
            RenderTexture.active = plain;
            h._probe.ReadPixels(new Rect(0f, 0f, 1f, 1f), 0, 0, false);
            h._probe.Apply(false);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(plain);
            return "exposure " + (h._probe.GetPixel(0, 0).r * 2f).ToString("F2") + " (worked out on the graphics card)";
        }

        private static void Drop(ref RenderTexture t)
        {
            if (t == null) return;
            if (RenderTexture.active == t) RenderTexture.active = null;
            t.Release();
            Destroy(t);
            t = null;
        }

        /// <summary>The one-pixel exposure pictures, starting at the exposure a fresh eye has (1).</summary>
        private void EnsureAdapt()
        {
            if (_adapt != null && _adapt.IsCreated() && _adaptNext != null && _adaptNext.IsCreated()) return;
            Drop(ref _adapt);
            Drop(ref _adaptNext);
            RenderTextureFormat format = FloatBuffers ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
            RenderTexture before = RenderTexture.active;
            for (int i = 0; i < 2; i++)
            {
                var t = new RenderTexture(1, 1, 0, format) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                t.Create();
                RenderTexture.active = t;
                GL.Clear(false, true, new Color(0.5f, 0.5f, 0.5f, 1f));
                if (i == 0) _adapt = t; else _adaptNext = t;
            }
            RenderTexture.active = before;
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            RenderTextureFormat format = FloatBuffers ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.Default;
            int w = Mathf.Max(16, source.width / 4), h = Mathf.Max(16, source.height / 4);

            // card: the tone curve and the bloom's bright pass are kex-cam.shader's. onCard: the exposure
            // is worked out there as well (eye adaptation on); otherwise it is the fixed one.
            bool card = _cam != null;
            bool onCard = card && KexConfig.HdrEyeAdaptation.Value;
            if (card) EnsureAdapt();
            if (KexConfig.HdrEyeAdaptation.Value && Time.realtimeSinceStartup >= _nextMeter)
            {
                _nextMeter = Time.realtimeSinceStartup + 0.25f;
                Meter(source, onCard);
            }
            float manual = Mathf.Clamp(KexConfig.HdrExposure.Value, 0.5f, 2f);
            if (card)
            {
                _cam.SetTexture("_KexExposure", _adapt);
                _cam.SetVector("_KexA", new Vector4(manual, onCard ? 0f : 0.5f, 0f, 0f));
            }
            float exposure = KexConfig.HdrEyeAdaptation.Value ? _exposure * manual : manual;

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
                if (card && FloatBuffers) Graphics.Blit(source, near, _cam, 2);
                else Graphics.Blit(source, near, _bright);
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

            // The frame through the tone curve (kex-cam.shader pass 1: as it is up to 0.75, brighter bends
            // over into white). Without that file the old curve stands in: x = picture * exposure / 2,
            // shown as 2x - x*x.
            float half = Mathf.Clamp01(exposure * 0.5f);
            _tone.color = new Color(half, half, half, 1f);
            // For an HDR display the finished picture is also kept, so it goes through a buffer of its own.
            bool display = HdrOutput.Active;
            RenderTexture to = display ? RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32) : destination;
            if (card) Graphics.Blit(source, to, _cam, 1);
            else Graphics.Blit(source, to, _tone);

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
                if (FloatBuffers) HdrOutput.HighlightsFrom(_camera, source, half * 2f, onCard ? _adapt : null, manual);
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
        private void Meter(RenderTexture source, bool onCard)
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
            if (onCard)
            {
                // The same step as below, worked out by the card: from the exposure so far into the other
                // one-pixel picture, and the two change places.
                _cam.SetTexture("_KexPrev", _adapt);
                Graphics.Blit(from, _adaptNext, _cam, 0);
                RenderTexture.ReleaseTemporary(from);
                RenderTexture swap = _adapt;
                _adapt = _adaptNext;
                _adaptNext = swap;
                return;
            }
            RenderTexture.active = from;
            _probe.ReadPixels(new Rect(0f, 0f, 1f, 1f), 0, 0, false);
            _probe.Apply(false);
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(from);

            Color p = _probe.GetPixel(0, 0);
            float luminance = Mathf.Max(0.02f, (p.r * 0.3f + p.g * 0.59f + p.b * 0.11f) * 2f);
            float target = Mathf.Clamp(0.42f / luminance, 0.9f, 1.6f);
            float rate = target > _exposure ? 0.12f : 0.4f;
            _exposure = Mathf.Lerp(_exposure, target, rate);
        }
    }
}
