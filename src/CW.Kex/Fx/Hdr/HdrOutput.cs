using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace CW.Kex.Fx.Hdr
{
    /// <summary>
    /// HDR on the display itself (Direct3D 11 only): the finished frame goes out as a 16-bit
    /// picture in which white paper sits at "paper white" nits and highlights run up to the
    /// display's peak, the way HDR works in current games.
    ///
    /// The engine can only present 8 bits, so the frame is put together here instead. The HDR frame
    /// is the game's finished picture, exactly as it is, plus the light that picture had to clip:
    ///   scene      - the last camera to draw each part of the screen leaves a copy of its finished
    ///                (SDR) picture, with every effect of the game on it.
    ///   highlights - the match cameras, which render in HDR, leave how far each pixel went past
    ///                white (see <see cref="HdrCamera"/>). Where a later camera draws in front (the
    ///                gun and hands), that part is taken out again.
    ///   GUI        - everything drawn in OnGUI (the whole menu and HUD) is caught in a layer of its
    ///                own, then put back on the engine's picture so that stays complete.
    ///   frame      - scene plus highlights under the GUI, in linear light with 1 = 80 nits, handed
    ///                to CWKexHdr.dll, which shows it through a 16-bit swap chain in a child window
    ///                over the game window.
    /// The engine's own 8-bit picture is still drawn underneath; screenshots and recorders see that.
    /// </summary>
    internal static class HdrOutput
    {
        private const string Dll = "CWKexHdr";

        /// <summary>The HDR frame is being built and shown.</summary>
        internal static bool Active { get; private set; }

        /// <summary>One line for the settings page: what HDR output is doing, or why it is not.</summary>
        internal static string Status { get; private set; }

        /// <summary>Windows has HDR switched on for the display the game is on.</summary>
        internal static bool DisplayIsHdr { get; private set; }

        /// <summary>The display's own peak in nits (0: unknown).</summary>
        internal static int DisplayPeak { get; private set; }

        /// <summary>Windows' "SDR content brightness" in nits (0: unknown).</summary>
        internal static int WindowsSdrWhite { get; private set; }

        /// <summary>Tests: 1 shows the HDR frame on the engine's picture with paper white as white, 2 also marks what is brighter.</summary>
        internal static int Preview;

        /// <summary>Tests: paper white, peak and GUI nits to use whatever the display is (null: the real ones).</summary>
        internal static int[] TestNits;

        private static bool _native, _nativeTried, _viaUnity, _failed, _displayKnown;
        private static IntPtr _window;
        private static RenderTexture _scene, _light, _gui, _frame, _tiny;
        private static Texture2D _probe;
        private static Material _mat, _copy;
        private static GameObject _host;
        private static int _w, _h, _guiFrame = -1, _lightFrame = -1, _eventId, _framesSent;
        private static bool _direct, _wasFullScreen, _borderless;
        private static float _nextDisplay, _nextCameras, _retryAt;
        private static readonly int[] StatusBuf = new int[16];
        private static readonly int[] DisplayBuf = new int[8];

        internal static float PaperNits { get; private set; }
        internal static float PeakNits { get; private set; }
        internal static float UiNits { get; private set; }

        /// <summary>Peak over paper white, gamma encoded: the top of the tone curve.</summary>
        internal static float CurveTop { get { return Mathf.Pow(Mathf.Max(1f, PeakNits / PaperNits), 1f / 2.2f); } }

        // ---------------------------------------------------------------- start-up

        /// <summary>Puts CWKexHdr.dll where the engine loads it from. Called once when the plug-in starts.</summary>
        internal static void Init()
        {
            Status = Text.HdrOutNeedsDx11;
            if (!Dx11.ShaderPack.OnDirect3D11) return;
            Status = null;
            try
            {
                string shipped = Path.Combine(Path.Combine(Path.GetDirectoryName(typeof(HdrOutput).Assembly.Location), "CWKex"), Dll + ".dll");
                if (!File.Exists(shipped))
                {
                    _nativeTried = true;
                    Status = Text.HdrOutNoDll;
                    Plugin.Log.LogWarning("HDR output: " + shipped + " is missing");
                    return;
                }
                // From <game>_Data\Plugins the engine itself loads the DLL and calls it on its render thread.
                string folder = Path.Combine(Application.dataPath, "Plugins");
                string placed = Path.Combine(folder, Dll + ".dll");
                try
                {
                    if (!File.Exists(placed) || new FileInfo(placed).Length != new FileInfo(shipped).Length
                        || File.GetLastWriteTimeUtc(placed) != File.GetLastWriteTimeUtc(shipped))
                    {
                        Directory.CreateDirectory(folder);
                        File.Copy(shipped, placed, true);
                        File.SetLastWriteTimeUtc(placed, File.GetLastWriteTimeUtc(shipped));
                    }
                    _viaUnity = true;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogInfo("HDR output: could not place " + placed + " (" + e.Message + "); the frame is presented from the main thread instead");
                    if (File.Exists(placed)) _viaUnity = true; // an older copy is there and in use
                    else LoadLibraryW(shipped);
                }
            }
            catch (Exception e)
            {
                _nativeTried = true;
                Status = Text.HdrOutNoDll;
                Plugin.Log.LogWarning("HDR output: " + e.Message);
            }
        }

        private static bool Native()
        {
            if (_nativeTried) return _native;
            _nativeTried = true;
            try
            {
                _eventId = KexHdr_EventId();
                _native = true;
            }
            catch (Exception e)
            {
                Status = Text.HdrOutNoDll;
                Plugin.Log.LogWarning("HDR output: CWKexHdr.dll did not load: " + e.Message);
            }
            return _native;
        }

        // ---------------------------------------------------------------- every frame

        internal static void Tick()
        {
            if (!Dx11.ShaderPack.OnDirect3D11 || _failed) return;
            int mode = Mathf.Clamp(KexConfig.HdrDisplay.Value, 0, 2); // 0 auto, 1 on, 2 off
            if (mode == 2 && !Active) { Status = null; return; }
            if (!Native()) return;
            if (_window == IntPtr.Zero) _window = Diagnostics.HiddenWindow.GameWindow();
            if (_window == IntPtr.Zero) return;

            // What the display can do. Asking takes a few milliseconds, so not during a match.
            float now = Time.realtimeSinceStartup;
            if (now >= _nextDisplay && (!FxHost.InMatch || !_displayKnown))
            {
                _nextDisplay = now + (Settings.KexSettingsPage.Open ? 1.5f : 6f);
                AskDisplay();
            }

            bool want = mode == 1 || mode == 0 && DisplayIsHdr;
            if (want && now < _retryAt) want = Active;
            if (want && !Active) Start();
            else if (!want && Active) Stop(null);
            if (!Active)
            {
                if (mode == 0 && _displayKnown && !DisplayIsHdr) Status = Text.HdrOutWindowsOff;
                return;
            }

            Levels();
            if (Screen.width != _w || Screen.height != _h) Resize();
            if (now >= _nextCameras)
            {
                _nextCameras = now + 1f;
                TeeCameras();
            }
            Status = Text.HdrOutOn(Mathf.RoundToInt(PeakNits), DisplayIsHdr);
        }

        private static void AskDisplay()
        {
            try
            {
                bool found = KexHdr_Display(_window, DisplayBuf, DisplayBuf.Length) != 0;
                bool hdr = found && DisplayBuf[0] != 0;
                if (!_displayKnown || hdr != DisplayIsHdr)
                    Plugin.Log.LogInfo("HDR output: display " + (found ? (hdr ? "has HDR on" : "has HDR off") + ", peak " + DisplayBuf[1] + " nits, "
                        + DisplayBuf[4] + " bits, Windows SDR brightness " + DisplayBuf[5] + " nits" : "not found"));
                _displayKnown = true;
                DisplayIsHdr = hdr;
                DisplayPeak = found ? DisplayBuf[1] : 0;
                WindowsSdrWhite = found ? DisplayBuf[5] : 0;
            }
            catch (Exception e)
            {
                _displayKnown = true;
                Plugin.Log.LogWarning("HDR output: the display could not be asked: " + e.Message);
            }
        }

        /// <summary>Paper white, peak and GUI brightness for this frame.</summary>
        private static void Levels()
        {
            if (TestNits != null)
            {
                PaperNits = TestNits[0];
                PeakNits = TestNits[1];
                UiNits = TestNits[2];
                return;
            }
            if (!DisplayIsHdr)
            {
                // Forced on with an SDR display: the 16-bit path carries the SDR picture, white at SDR white.
                PaperNits = PeakNits = UiNits = 80f;
                return;
            }
            PaperNits = Mathf.Clamp(KexConfig.HdrPaperWhite.Value, 80, 500);
            int peak = KexConfig.HdrPeak.Value >= 400 ? KexConfig.HdrPeak.Value : DisplayPeak > 0 ? DisplayPeak : 1000;
            PeakNits = Mathf.Clamp(peak, PaperNits, 10000f);
            UiNits = Mathf.Clamp(KexConfig.HdrUi.Value, 80, 500);
        }

        // ---------------------------------------------------------------- on and off

        private static void Start()
        {
            try
            {
                if (Screen.fullScreen)
                {
                    // Exclusive full screen belongs to the engine's 8-bit swap chain. Go to a window the size of the desktop first.
                    _wasFullScreen = true;
                    Resolution desk = Screen.currentResolution;
                    Screen.SetResolution(desk.width, desk.height, false);
                    _retryAt = Time.realtimeSinceStartup + 0.6f;
                    Plugin.Log.LogInfo("HDR output: leaving exclusive full screen for a borderless window, " + desk.width + "x" + desk.height);
                    return;
                }
                if (_wasFullScreen && !_borderless) _borderless = KexHdr_Borderless(_window, 1) != 0;

                if (_mat == null)
                {
                    string file = Path.Combine(Path.Combine(Path.Combine(Path.GetDirectoryName(typeof(HdrOutput).Assembly.Location), "CWKex"), "d3d11"), "kex-hdr.shader");
#pragma warning disable 618
                    _mat = new Material(File.ReadAllText(file));
#pragma warning restore 618
                    _mat.hideFlags = HideFlags.HideAndDontSave;
                    if (_mat.shader == null || !_mat.shader.isSupported) throw new InvalidOperationException("the engine does not accept kex-hdr.shader");
                    _copy = FxMaterials.Scale();
                    _copy.color = Color.white;
                }
                MakeTargets();
                IntPtr tex = _frame.GetNativeTexturePtr();
                if (tex == IntPtr.Zero)
                {
                    _retryAt = Time.realtimeSinceStartup + 0.25f;
                    return;
                }
                int r = KexHdr_Start(_window, tex, _w, _h);
                if (r != 1)
                {
                    KexHdr_Status(StatusBuf, StatusBuf.Length);
                    Stop("step " + (-r) + ", result 0x" + StatusBuf[4].ToString("X8"));
                    _failed = true;
                    return;
                }
                if (_host == null)
                {
                    _host = new GameObject("CW Kex HDR output");
                    UnityEngine.Object.DontDestroyOnLoad(_host);
                    _host.AddComponent<HdrGuiFirst>();
                    _host.AddComponent<HdrGuiLast>();
                }
                _host.SetActive(true);
                _direct = !_viaUnity;
                _framesSent = 0;
                _nextCameras = 0f;
                Active = true;
                Levels();
                Plugin.Log.LogInfo("HDR output on: " + _w + "x" + _h + ", 16-bit swap chain over the game window, "
                    + (_viaUnity ? "presented on the render thread" : "presented from the main thread"));
            }
            catch (Exception e)
            {
                Stop(e.Message);
                _failed = true;
            }
        }

        private static void Stop(string problem)
        {
            Active = false;
            try { if (_native) KexHdr_Stop(); } catch (Exception) { /* nothing to take down */ }
            if (_host != null) _host.SetActive(false);
            Release(ref _scene);
            Release(ref _light);
            Release(ref _gui);
            Release(ref _frame);
            Release(ref _tiny);
            if (_borderless)
            {
                try { KexHdr_Borderless(_window, 0); } catch (Exception) { /* window gone */ }
                _borderless = false;
            }
            if (_wasFullScreen && problem == null)
            {
                _wasFullScreen = false;
                Resolution desk = Screen.currentResolution;
                Screen.SetResolution(desk.width, desk.height, true);
            }
            if (problem != null)
            {
                Status = Text.HdrOutFailed(problem);
                Plugin.Log.LogWarning("HDR output is off: " + problem);
            }
            else
            {
                Status = null;
                Plugin.Log.LogInfo("HDR output off");
            }
        }

        internal static void Shutdown()
        {
            if (Active) Stop(null);
        }

        private static void MakeTargets()
        {
            Release(ref _scene);
            Release(ref _light);
            Release(ref _gui);
            Release(ref _frame);
            _w = Screen.width;
            _h = Screen.height;
            _scene = Target(RenderTextureFormat.ARGB32);
            _light = Target(RenderTextureFormat.ARGBHalf);
            _gui = Target(RenderTextureFormat.ARGB32);
            _frame = Target(RenderTextureFormat.ARGBHalf);
            if (_tiny == null)
            {
                _tiny = new RenderTexture(1, 1, 0, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                _tiny.Create();
            }
            if (_probe == null) _probe = new Texture2D(1, 1, TextureFormat.ARGB32, false) { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = _scene;
            GL.Clear(false, true, Color.black);
            RenderTexture.active = _light;
            GL.Clear(false, true, Color.black);
            RenderTexture.active = before;
        }

        private static RenderTexture Target(RenderTextureFormat format)
        {
            var t = new RenderTexture(_w, _h, 0, format) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            t.Create();
            return t;
        }

        private static void Release(ref RenderTexture t)
        {
            if (t == null) return;
            if (RenderTexture.active == t) RenderTexture.active = null;
            t.Release();
            UnityEngine.Object.Destroy(t);
            t = null;
        }

        private static void Resize()
        {
            KexHdr_SetFrame(IntPtr.Zero, 0, 0);
            Release(ref _scene);
            Release(ref _light);
            Release(ref _gui);
            Release(ref _frame);
            MakeTargets();
            IntPtr tex = _frame.GetNativeTexturePtr();
            KexHdr_SetFrame(tex, _w, _h);
            Plugin.Log.LogInfo("HDR output: now " + _w + "x" + _h);
        }

        // ---------------------------------------------------------------- scene and highlights

        private static readonly System.Collections.Generic.Dictionary<Type, bool> IsEffect = new System.Collections.Generic.Dictionary<Type, bool>();

        private static bool HasEffects(Camera c)
        {
            foreach (MonoBehaviour m in c.GetComponents<MonoBehaviour>())
            {
                if (m == null || !m.enabled || m is SdrTee) continue;
                Type t = m.GetType();
                bool effect;
                if (!IsEffect.TryGetValue(t, out effect))
                    IsEffect[t] = effect = t.GetMethod("OnRenderImage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic) != null;
                if (effect) return true;
            }
            return false;
        }

        /// <summary>
        /// Every camera that draws to the screen gets a small last step that leaves a copy of its
        /// picture (cameras with HDR rendering do that themselves). A camera that draws on top of
        /// another one without clearing (the gun camera) also gets the step that takes the
        /// highlights out from behind what it draws.
        /// </summary>
        private static void TeeCameras()
        {
            Camera[] all = Camera.allCameras;
            for (int i = 0; i < all.Length; i++)
            {
                Camera c = all[i];
                if (c == null || c.targetTexture != null) continue;
                bool overlay = c.clearFlags != CameraClearFlags.Skybox && c.clearFlags != CameraClearFlags.SolidColor;
                if (overlay && c.GetComponent<HdrOverlayMask>() == null) c.gameObject.AddComponent<HdrOverlayMask>();
                if (c.GetComponent<HdrCamera>() != null || c.GetComponent<SdrTee>() != null) continue;
                // An overlay camera only keeps what is under it when it already runs image effects; one more is safe there.
                if (overlay && !HasEffects(c)) continue;
                c.gameObject.AddComponent<SdrTee>();
            }
        }

        private static void Quad(RenderTexture into, Camera view, Texture source, Material material, int pass)
        {
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = into;
            GL.PushMatrix();
            GL.LoadOrtho();
            GL.Viewport(view.pixelRect);
            if (source != null) material.mainTexture = source;
            material.SetPass(pass);
            GL.Begin(GL.QUADS);
            GL.TexCoord2(0f, 0f); GL.Vertex3(0f, 0f, 0f);
            GL.TexCoord2(1f, 0f); GL.Vertex3(1f, 0f, 0f);
            GL.TexCoord2(1f, 1f); GL.Vertex3(1f, 1f, 0f);
            GL.TexCoord2(0f, 1f); GL.Vertex3(0f, 1f, 0f);
            GL.End();
            GL.PopMatrix();
            RenderTexture.active = before;
        }

        /// <summary>A camera's finished picture into the part of the scene layer it covers on screen.</summary>
        internal static void SceneFrom(Camera view, Texture source)
        {
            if (Active && _scene != null) Quad(_scene, view, source, _copy, 0);
        }

        /// <summary>What an HDR camera's picture holds above white, into the highlight layer.</summary>
        /// <remarks>
        /// With <paramref name="exposureOnCard"/> the exposure is read from that one-pixel picture (half the
        /// exposure, times <paramref name="factor"/>) instead of <paramref name="exposure"/>.
        /// </remarks>
        internal static void HighlightsFrom(Camera view, Texture source, float exposure, Texture exposureOnCard, float factor)
        {
            if (!Active || _light == null) return;
            _mat.SetVector("_KexA", new Vector4(exposure, 0.75f, CurveTop, 0f));
            _mat.SetVector("_KexB", new Vector4(exposureOnCard != null ? 1f : 0f, factor, 0f, 0f));
            if (exposureOnCard != null) _mat.SetTexture("_KexExposure", exposureOnCard);
            Quad(_light, view, source, _mat, 0);
            _lightFrame = Time.frameCount;
        }

        private static bool _saidMask;

        /// <summary>Takes the highlights out wherever <paramref name="overlay"/> has just drawn something (its depth buffer tells).</summary>
        internal static void MaskHighlights(Camera overlay)
        {
            if (!Active || _light == null || _lightFrame != Time.frameCount) return;
            RenderTexture drawn = RenderTexture.active;
            bool usable = drawn != null && drawn.width == _w && drawn.height == _h && drawn.depth > 0;
            if (!_saidMask)
            {
                _saidMask = true;
                Plugin.Log.LogInfo("HDR output: " + overlay.name + " draws over the scene into " + (drawn == null ? "the screen" : drawn.width + "x" + drawn.height + " depth " + drawn.depth)
                    + (usable ? "; highlights behind what it draws are taken out" : "; its depth cannot be used, highlights may show through what it draws"));
            }
            if (!usable) return;
            Graphics.SetRenderTarget(_light.colorBuffer, drawn.depthBuffer);
            GL.PushMatrix();
            GL.LoadOrtho();
            GL.Viewport(overlay.pixelRect);
            _mat.SetPass(4);
            GL.Begin(GL.QUADS);
            GL.TexCoord2(0f, 0f); GL.Vertex3(0f, 0f, 0f);
            GL.TexCoord2(1f, 0f); GL.Vertex3(1f, 0f, 0f);
            GL.TexCoord2(1f, 1f); GL.Vertex3(1f, 1f, 0f);
            GL.TexCoord2(0f, 1f); GL.Vertex3(0f, 1f, 0f);
            GL.End();
            GL.PopMatrix();
            RenderTexture.active = drawn;
        }

        // ---------------------------------------------------------------- GUI layer and the frame

        /// <summary>First thing in the GUI's draw pass: from here on the GUI goes into its own layer.</summary>
        internal static void BeginGui()
        {
            if (!Active || _gui == null) return;
            _guiFrame = Time.frameCount;
            RenderTexture.active = _gui;
            GL.Clear(false, true, new Color(0f, 0f, 0f, 0f));
        }

        /// <summary>Last thing in the GUI's draw pass: the layer goes back onto the engine's picture, and the HDR frame is composed and sent.</summary>
        internal static void EndGui()
        {
            if (!Active || _gui == null) return;
            if (RenderTexture.active == _gui) RenderTexture.active = null;
            bool haveGui = _guiFrame == Time.frameCount;
            if (!haveGui)
            {
                RenderTexture.active = _gui;
                GL.Clear(false, true, new Color(0f, 0f, 0f, 0f));
                RenderTexture.active = null;
            }
            else Graphics.Blit(_gui, (RenderTexture)null, _mat, 2);

            float paper = PaperNits / 80f;
            _mat.SetTexture("_KexGui", _gui);
            _mat.SetTexture("_KexLight", _light);
            _mat.SetVector("_KexA", new Vector4(paper, Mathf.Pow(UiNits / PaperNits, 1f / 2.2f), PeakNits / 80f, 0f));
            Graphics.Blit(_scene, _frame, _mat, 1);
            // The highlights are this frame's only: a camera that stops drawing must not leave its glow behind.
            RenderTexture.active = _light;
            GL.Clear(false, true, Color.black);
            if (Preview != 0)
            {
                _mat.SetVector("_KexA", new Vector4(paper, 0f, 0f, Preview == 2 ? 1f : 0f));
                Graphics.Blit(_frame, (RenderTexture)null, _mat, 3);
            }
            RenderTexture.active = null;

            if (!_direct)
            {
                GL.IssuePluginEvent(_eventId);
                // The engine only calls a DLL it loaded itself. If nothing arrives, present from here.
                if (++_framesSent == 40)
                {
                    KexHdr_Status(StatusBuf, StatusBuf.Length);
                    if (StatusBuf[2] == 0)
                    {
                        _direct = true;
                        Plugin.Log.LogInfo("HDR output: the engine does not call the DLL on its render thread; presenting from the main thread");
                    }
                }
            }
            if (_direct)
            {
                // Reading a pixel back makes the render thread finish everything queued; until the next
                // command it then sits idle, and the device context is free for one copy and a present.
                RenderTexture.active = _tiny;
                _probe.ReadPixels(new Rect(0f, 0f, 1f, 1f), 0, 0, false);
                RenderTexture.active = null;
                KexHdr_Present();
            }
        }

        /// <summary>Counters from the DLL, for logs and the self-test.</summary>
        internal static string Describe()
        {
            if (!_native) return "CWKexHdr.dll not loaded" + (Status != null ? " (" + Status + ")" : string.Empty);
            KexHdr_Status(StatusBuf, StatusBuf.Length);
            return (Active ? "on" : "off") + ", " + StatusBuf[8] + "x" + StatusBuf[9] + ", " + StatusBuf[1] + " frames presented ("
                + StatusBuf[2] + " render-thread calls" + (StatusBuf[6] != 0 ? " on another thread than the game's" : string.Empty) + ", " + StatusBuf[3] + " from the main thread), "
                + StatusBuf[12] + " frames skipped for a size or format mismatch, scRGB " + (StatusBuf[10] != 0 ? "accepted" : "not confirmed")
                + ", engine told the DLL about its device " + StatusBuf[7] + " times (type " + StatusBuf[11] + ")"
                + (StatusBuf[5] != 0 ? ", FAILED at step " + StatusBuf[5] + " with 0x" + StatusBuf[4].ToString("X8") : string.Empty)
                + "; display: " + (_displayKnown ? (DisplayIsHdr ? "HDR on" : "HDR off") + ", peak " + DisplayPeak + " nits, Windows SDR brightness " + WindowsSdrWhite + " nits" : "not asked")
                + "; levels: paper white " + PaperNits + ", peak " + PeakNits + ", GUI " + UiNits + " nits";
        }

        /// <summary>Frames the DLL has presented so far.</summary>
        internal static int Presented()
        {
            if (!_native) return 0;
            KexHdr_Status(StatusBuf, StatusBuf.Length);
            return StatusBuf[1];
        }

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int KexHdr_EventId();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int KexHdr_Start(IntPtr window, IntPtr texture, int width, int height);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void KexHdr_SetFrame(IntPtr texture, int width, int height);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int KexHdr_Present();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void KexHdr_Stop();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int KexHdr_Borderless(IntPtr window, int on);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int KexHdr_Status([Out] int[] values, int count);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int KexHdr_Display(IntPtr window, [Out] int[] values, int count);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryW(string path);
    }

    /// <summary>Called before every other script's OnGUI in the draw pass (the highest GUI depth).</summary>
    internal sealed class HdrGuiFirst : MonoBehaviour
    {
        private void OnGUI()
        {
            GUI.depth = 30000;
            if (Event.current.type == EventType.Repaint) HdrOutput.BeginGui();
        }
    }

    /// <summary>Called after every other script's OnGUI in the draw pass (the lowest GUI depth).</summary>
    internal sealed class HdrGuiLast : MonoBehaviour
    {
        private void OnGUI()
        {
            GUI.depth = -30000;
            if (Event.current.type == EventType.Repaint) HdrOutput.EndGui();
        }
    }

    /// <summary>The last image step of a screen camera: passes the picture on unchanged and leaves a copy for the HDR frame.</summary>
    internal sealed class SdrTee : MonoBehaviour
    {
        private Camera _camera;

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            Graphics.Blit(source, destination);
            if (!HdrOutput.Active)
            {
                Destroy(this);
                return;
            }
            if (_camera == null) _camera = GetComponent<Camera>();
            HdrOutput.SceneFrom(_camera, source);
        }
    }

    /// <summary>On a camera that draws on top of the scene (the gun camera): what it draws hides the highlights behind it.</summary>
    internal sealed class HdrOverlayMask : MonoBehaviour
    {
        private Camera _camera;

        private void OnPostRender()
        {
            if (!HdrOutput.Active)
            {
                Destroy(this);
                return;
            }
            if (_camera == null) _camera = GetComponent<Camera>();
            HdrOutput.MaskHighlights(_camera);
        }
    }
}
