using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// Where the game reads its keys and mouse while split screen runs. The game asks the engine
    /// (Input.GetKey, the mouse axes, the cursor position, Screen.lockCursor) and the engine answers
    /// for every keyboard and mouse on the PC at once, and only in the window in front. While split
    /// screen runs, those questions in the game's own code are answered here instead, from this
    /// copy's player alone: their keyboard and mouse (told apart by <see cref="CouchRaw"/>) or their
    /// gamepad. Everything after the question (the player's own key bindings and sensitivity, the
    /// menus, the soldier) is the game's own. The engine itself is never asked to hold the cursor:
    /// with several players there is no single cursor to hold.
    ///
    /// The redirection is put into the game's methods when split screen starts and taken out when it
    /// ends, so a normal game runs untouched. Methods that read the game's tamper-checked getters are
    /// left alone (see cw-tamper-check): a changed method calling those trips the game's own check.
    /// </summary>
    internal static class CouchInput
    {
        internal const string HarmonyId = "com.cw.kex.couch";

        /// <summary>The game's key and mouse questions are answered here.</summary>
        internal static bool Active { get; private set; }

        private static bool _rawKeys, _rawMouse;
        /// <summary>The engine's own keys count too: player one's copy with player one on a gamepad (another player's copy never).</summary>
        private static bool _engineKeys;
        private static int _pad = -1;
        private static bool _wantLock;
        private static Harmony _harmony;
        private static int _patched;

        // One frame of this copy's player's input.
        private static int _frame = -1;
        private static readonly bool[] Held = new bool[CouchRaw.Keys], Down = new bool[CouchRaw.Keys], Up = new bool[CouchRaw.Keys];
        private static readonly int[] Presses = new int[CouchRaw.Keys], Releases = new int[CouchRaw.Keys], SeenPresses = new int[CouchRaw.Keys], SeenReleases = new int[CouchRaw.Keys];
        private static readonly bool[] Buttons = new bool[5], ButtonDown = new bool[5], ButtonUp = new bool[5];
        private static readonly int[] Clicks = new int[5], Unclicks = new int[5], SeenClicks = new int[5], SeenUnclicks = new int[5];
        private static float _mouseX, _mouseY, _wheel;
        private static CouchPad.State _padNow, _padBefore;
        private static float _padX = -1f, _padY, _padTime;

        /// <summary>One raw step of mouse travel in the engine's "Mouse X" units (its input settings scale pointer travel by 0.1).</summary>
        internal static float MouseScale = 0.1f;

        /// <summary>The game wants the cursor held (a match is being played and no menu is open).</summary>
        internal static bool CursorLocked { get { return Active ? _wantLock : Screen.lockCursor; } }

        /// <summary>This copy's menus are worked with its own player's cursor (their own mouse or gamepad), not the PC's.</summary>
        internal static bool VirtualCursor { get { return Active && (_rawMouse || _pad >= 0); } }

        /// <summary>
        /// Starts answering. <paramref name="rawKeys"/>/<paramref name="rawMouse"/>: this player's keyboard
        /// and mouse are read on their own (else the engine's are used); <paramref name="pad"/>: their
        /// gamepad (0 to 3, -1 none), which also works the menus.
        /// </summary>
        internal static void Begin(bool rawKeys, bool rawMouse, int pad)
        {
            _rawKeys = rawKeys;
            _rawMouse = rawMouse;
            _pad = pad;
            _engineKeys = !Couch.IsSeat;
            _wantLock = Screen.lockCursor;
            _frame = -1;
            CouchRaw.Locked = _wantLock;
            _unpatchDue = false;
            if (!Active && _patched == 0)
            {
                // Never from inside the game's GUI pass (START SPLIT SCREEN is clicked in one): the
                // game's own GUI methods are among those changed, and one changed while it runs left
                // player one's copy without its in-match interface for the rest of the match.
                if (Event.current != null) _patchDue = true;
                else Patch();
            }
            Active = true;
            if (rawMouse || pad >= 0) CouchCursorPos.Install();
            Plugin.Log.LogInfo("split screen: this player's input is " + (rawKeys ? "their own keyboard" : "the engine's keyboard")
                               + (rawMouse ? ", their own mouse" : ", the engine's mouse") + (pad >= 0 ? ", gamepad " + (pad + 1) : string.Empty));
        }

        internal static void End()
        {
            if (!Active) return;
            Active = false;
            bool lockNow = _wantLock;
            CouchCursorPos.Remove();
            _patchDue = false;
            if (Event.current != null) _unpatchDue = true;
            else Unpatch();
            if (!Screen.showCursor) Screen.showCursor = true;
            Screen.lockCursor = lockNow;
            Win32.UnclipCursor(IntPtr.Zero);
        }

        // ------------------------------------------------------------------ every frame

        private static bool _patchDue, _unpatchDue;

        /// <summary>Every frame, outside the GUI pass: the game's methods changed or put back as <see cref="Begin"/> and <see cref="End"/> asked.</summary>
        internal static void Upkeep()
        {
            if (_patchDue)
            {
                _patchDue = false;
                Patch();
            }
            if (_unpatchDue)
            {
                _unpatchDue = false;
                Unpatch();
            }
        }

        /// <summary>On the game's thread each frame: the gamepad's work in the menus, and the real cursor kept out of the way.</summary>
        internal static void Tick(bool inFront, IntPtr window)
        {
            if (!Active) return;
            CouchRaw.ClientW = Math.Max(1, Screen.width);
            CouchRaw.ClientH = Math.Max(1, Screen.height);
            Latch();
            if (_pad >= 0) PadMenus();

            if (!_rawMouse) return;
            // The PC's real cursor is not any player's: while this copy is in front it stays hidden
            // on one spot of this copy's window (every other copy is never in front).
            if (inFront && window != IntPtr.Zero)
            {
                if (Screen.showCursor) Screen.showCursor = false;
                Win32.Rect r;
                if (Win32.GetWindowRect(window, out r))
                {
                    var spot = new Win32.Rect { Left = r.Left + r.Width / 2, Top = r.Top + r.Height / 2 };
                    spot.Right = spot.Left + 1;
                    spot.Bottom = spot.Top + 1;
                    Win32.ClipCursor(ref spot);
                }
            }
        }

        private static void Latch()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            int dx = 0, dy = 0, wheel = 0;
            if (_rawKeys || _rawMouse)
            {
                CouchRaw.Take(Held, Presses, Releases, Buttons, Clicks, Unclicks, out dx, out dy, out wheel);
                for (int k = 0; k < CouchRaw.Keys; k++)
                {
                    Down[k] = Presses[k] != SeenPresses[k];
                    Up[k] = Releases[k] != SeenReleases[k];
                    SeenPresses[k] = Presses[k];
                    SeenReleases[k] = Releases[k];
                }
                for (int b = 0; b < 5; b++)
                {
                    ButtonDown[b] = Clicks[b] != SeenClicks[b];
                    ButtonUp[b] = Unclicks[b] != SeenUnclicks[b];
                    SeenClicks[b] = Clicks[b];
                    SeenUnclicks[b] = Unclicks[b];
                }
            }
            _mouseX = dx * MouseScale;
            _mouseY = -dy * MouseScale;
            _wheel = wheel / 120f * 0.1f;
            _padBefore = _padNow;
            _padNow = _pad >= 0 ? CouchPad.Read(_pad) : default(CouchPad.State);
        }

        /// <summary>
        /// A gamepad in the menus, as on consoles: the left stick moves a cursor, A clicks, B and
        /// START go back (Esc), the right stick scrolls. In a match its soldier is played through
        /// CW Bots' gamepad controls; START opens the game's menu there too.
        /// </summary>
        private static void PadMenus()
        {
            CouchPad.State p = _padNow, b = _padBefore;
            float now = Time.realtimeSinceStartup;
            float dt = Mathf.Clamp(now - _padTime, 0.001f, 0.1f);
            _padTime = now;
            if (!p.Connected) return;
            int w = CouchRaw.ClientW, h = CouchRaw.ClientH;
            if (_padX < 0f) { _padX = w / 2f; _padY = h / 2f; }
            if (!_wantLock)
            {
                float m = Mathf.Sqrt(p.LX * p.LX + p.LY * p.LY);
                if (m > 0f)
                {
                    float speed = (220f + 1100f * m * m) * Mathf.Max(0.6f, h / 1080f);
                    _padX = Mathf.Clamp(_padX + p.LX / m * m * speed * dt, 0f, w - 1);
                    _padY = Mathf.Clamp(_padY - p.LY / m * m * speed * dt, 0f, h - 1);
                    CouchRaw.CursorX = (int)_padX;
                    CouchRaw.CursorY = (int)_padY;
                    CouchMessages.Post(Win32.WmMouseMove, IntPtr.Zero, Win32.Lparam((int)_padX, (int)_padY), null);
                }
                else
                {
                    _padX = CouchRaw.CursorX;
                    _padY = CouchRaw.CursorY;
                }
                if (p.Pressed(CouchPad.A, b)) CouchMessages.Post(Win32.WmLButtonDown, new IntPtr(1), Win32.Lparam(CouchRaw.CursorX, CouchRaw.CursorY), null);
                if (p.Released(CouchPad.A, b)) CouchMessages.Post(Win32.WmLButtonUp, IntPtr.Zero, Win32.Lparam(CouchRaw.CursorX, CouchRaw.CursorY), null);
                if (Mathf.Abs(p.RY) > 0.3f && Time.frameCount % 6 == 0)
                    CouchMessages.PostWheel(p.RY > 0f ? 120 : -120, CouchRaw.CursorX, CouchRaw.CursorY, 0);
            }
            bool back = (!_wantLock && p.Pressed(CouchPad.B, b)) || p.Pressed(CouchPad.Start, b);
            if (back)
            {
                CouchMessages.Post(Win32.WmKeyDown, new IntPtr(0x1B), new IntPtr(1 | (1 << 16)), null);
                CouchMessages.Post(Win32.WmKeyUp, new IntPtr(0x1B), new IntPtr(1 | (1 << 16) | (1 << 30) | (1 << 31)), null);
            }
        }

        // ------------------------------------------------------------------ the answers (called from the game's own methods)

        private static bool PadMenuClick { get { return _pad >= 0 && !_wantLock; } }

        public static bool GetKey(KeyCode key)
        {
            if (!Active) return Input.GetKey(key);
            Latch();
            if (_pad >= 0 && PadKey(key, false)) return true;
            if (!_rawKeys && !_rawMouse) return _engineKeys && Input.GetKey(key);
            int k = (int)key;
            if (k >= (int)KeyCode.Mouse0 && k <= (int)KeyCode.Mouse4) return GetMouseButton(k - (int)KeyCode.Mouse0);
            if (!_rawKeys) return _pad >= 0 ? false : Input.GetKey(key);
            return k > 0 && k < CouchRaw.Keys && Held[k];
        }

        public static bool GetKeyDown(KeyCode key)
        {
            if (!Active) return Input.GetKeyDown(key);
            Latch();
            if (_pad >= 0 && PadKey(key, true)) return true;
            if (!_rawKeys && !_rawMouse) return _engineKeys && Input.GetKeyDown(key);
            int k = (int)key;
            if (k >= (int)KeyCode.Mouse0 && k <= (int)KeyCode.Mouse4) return GetMouseButtonDown(k - (int)KeyCode.Mouse0);
            if (!_rawKeys) return _pad >= 0 ? false : Input.GetKeyDown(key);
            return k > 0 && k < CouchRaw.Keys && Down[k];
        }

        public static bool GetKeyUp(KeyCode key)
        {
            if (!Active) return Input.GetKeyUp(key);
            Latch();
            if (!_rawKeys && !_rawMouse) return _engineKeys && Input.GetKeyUp(key);
            int k = (int)key;
            if (k >= (int)KeyCode.Mouse0 && k <= (int)KeyCode.Mouse4) return GetMouseButtonUp(k - (int)KeyCode.Mouse0);
            if (!_rawKeys) return _pad >= 0 ? false : Input.GetKeyUp(key);
            return k > 0 && k < CouchRaw.Keys && Up[k];
        }

        public static bool GetKeyName(string name) { return Active ? GetKey(KeyOf(name)) : Input.GetKey(name); }
        public static bool GetKeyDownName(string name) { return Active ? GetKeyDown(KeyOf(name)) : Input.GetKeyDown(name); }
        public static bool GetKeyUpName(string name) { return Active ? GetKeyUp(KeyOf(name)) : Input.GetKeyUp(name); }

        public static bool GetMouseButton(int button)
        {
            if (!Active) return Input.GetMouseButton(button);
            Latch();
            if (button == 0 && PadMenuClick && _padNow.Held(CouchPad.A)) return true;
            if (!_rawMouse) return _pad >= 0 ? false : Input.GetMouseButton(button);
            return button >= 0 && button < 5 && Buttons[button];
        }

        public static bool GetMouseButtonDown(int button)
        {
            if (!Active) return Input.GetMouseButtonDown(button);
            Latch();
            if (button == 0 && PadMenuClick && _padNow.Pressed(CouchPad.A, _padBefore)) return true;
            if (!_rawMouse) return _pad >= 0 ? false : Input.GetMouseButtonDown(button);
            return button >= 0 && button < 5 && ButtonDown[button];
        }

        public static bool GetMouseButtonUp(int button)
        {
            if (!Active) return Input.GetMouseButtonUp(button);
            Latch();
            if (button == 0 && PadMenuClick && _padNow.Released(CouchPad.A, _padBefore)) return true;
            if (!_rawMouse) return _pad >= 0 ? false : Input.GetMouseButtonUp(button);
            return button >= 0 && button < 5 && ButtonUp[button];
        }

        public static float GetAxis(string name)
        {
            if (!Active) return Input.GetAxis(name);
            Latch();
            if (!_rawMouse)
            {
                if (_pad >= 0)
                {
                    // A gamepad player's soldier turns through CW Bots; in the menus the right stick scrolls.
                    if (name == "Mouse ScrollWheel" && !_wantLock) return Mathf.Abs(_padNow.RY) > 0.3f ? _padNow.RY * 0.1f : 0f;
                    return 0f;
                }
                return Input.GetAxis(name);
            }
            switch (name)
            {
                case "Mouse X": return _mouseX;
                case "Mouse Y": return _mouseY;
                case "Mouse ScrollWheel": return _wheel;
                default: return 0f;
            }
        }

        public static float GetAxisRaw(string name) { return Active ? GetAxis(name) : Input.GetAxisRaw(name); }

        public static Vector3 MousePosition()
        {
            if (!Active || (!_rawMouse && _pad < 0)) return Input.mousePosition;
            return new Vector3(CouchRaw.CursorX, Screen.height - CouchRaw.CursorY, 0f);
        }

        public static bool LockCursorGet() { return Active ? _wantLock : Screen.lockCursor; }

        public static void LockCursorSet(bool value)
        {
            if (!Active) { Screen.lockCursor = value; return; }
            if (value != _wantLock && value && (_rawMouse || _pad >= 0))
            {
                // Back into play: the cursor is put in the middle, as the engine does it when it holds the cursor.
                CouchRaw.CursorX = Screen.width / 2;
                CouchRaw.CursorY = Screen.height / 2;
            }
            bool freed = _wantLock && !value;
            _wantLock = value;
            CouchRaw.Locked = value;
            // Out of play into a menu: the engine hears where this player's cursor is before it moves.
            if (freed && _rawMouse) CouchMessages.PostMove();
            // A player on the engine's own mouse (the only mouse in play) has it held by the engine, as always.
            if (!_rawMouse && _pad < 0) Screen.lockCursor = value;
            else if (!_rawMouse && Screen.lockCursor) Screen.lockCursor = false;
        }

        /// <summary>A gamepad's buttons as the keys the menus and the scoreboard ask about.</summary>
        private static bool PadKey(KeyCode key, bool down)
        {
            CouchPad.State p = _padNow, b = _padBefore;
            if (!p.Connected) return false;
            switch (key)
            {
                case KeyCode.Escape: return down ? (p.Pressed(CouchPad.Start, b) || (!_wantLock && p.Pressed(CouchPad.B, b))) : p.Held(CouchPad.Start);
                case KeyCode.Tab: return down ? p.Pressed(CouchPad.Back, b) : p.Held(CouchPad.Back);
                case KeyCode.Return: return !_wantLock && (down ? p.Pressed(CouchPad.X, b) : p.Held(CouchPad.X));
                default: return false;
            }
        }

        private static KeyCode KeyOf(string name)
        {
            if (string.IsNullOrEmpty(name)) return KeyCode.None;
            try { return (KeyCode)Enum.Parse(typeof(KeyCode), name.Replace(" ", string.Empty), true); }
            catch (ArgumentException) { return KeyCode.None; }
        }

        // ------------------------------------------------------------------ the virtual cursor

        private static Texture2D _arrow;

        /// <summary>Times this player's own cursor has been drawn (for the live self-test).</summary>
        internal static int CursorDraws;

        /// <summary>This player's own cursor, when the engine's is not theirs (drawn last, over the game's menus).</summary>
        internal static void DrawCursor(bool inGamePass)
        {
            if (inGamePass) _gamePassFrame = Time.frameCount;
            else if (Time.frameCount - _gamePassFrame <= 2) return;
            if (!Active || _wantLock || (!_rawMouse && _pad < 0)) return;
            if (_pad >= 0 && !_rawMouse && !_padNow.Connected) return;
            CursorDraws++;
            if (_arrow == null) _arrow = MakeArrow();
            float s = Mathf.Max(1f, Mathf.Round(Screen.height / 900f * 2f) / 2f);
            Matrix4x4 matrix = GUI.matrix;
            Color color = GUI.color;
            bool enabled = GUI.enabled;
            GUI.matrix = Matrix4x4.identity;
            GUI.color = Color.white;
            GUI.enabled = true;
            // In case a window of the game's left a group open: the cursor is placed on the screen, not in it.
            Vector2 at = GUIUtility.ScreenToGUIPoint(new Vector2(CouchRaw.CursorX, CouchRaw.CursorY));
            GUI.DrawTexture(new Rect(at.x, at.y, _arrow.width * s, _arrow.height * s), _arrow, ScaleMode.StretchToFill, true);
            GUI.matrix = matrix;
            GUI.color = color;
            GUI.enabled = enabled;
        }

        private static int _gamePassFrame = -100;

        /// <summary>Tests: where the game's menus last saw a click (GUI coordinates; -1,-1 none yet).</summary>
        internal static Vector2 LastClickAt = new Vector2(-1f, -1f);

        /// <summary>Tests: where the engine itself has the mouse (GUI coordinates).</summary>
        internal static Vector2 EngineMouse
        {
            get { Vector3 m = Input.mousePosition; return new Vector2(m.x, Screen.height - m.y); }
        }

        /// <summary>Tests: the last look for the arrow in the finished picture ("seen 118/118 at x,y" or why not).</summary>
        internal static string ArrowCheckResult = "not looked";
        internal static int ArrowCheckCount;

        /// <summary>Tests: at the end of the frame, the arrow's pixels are read back where it should be and compared.</summary>
        internal static System.Collections.IEnumerator CheckArrow()
        {
            yield return new WaitForEndOfFrame();
            string result;
            try
            {
                if (_arrow == null) result = "no arrow made";
                else
                {
                    float s = Mathf.Max(1f, Mathf.Round(Screen.height / 900f * 2f) / 2f);
                    int x = CouchRaw.CursorX, y = CouchRaw.CursorY, w = Mathf.CeilToInt(_arrow.width * s), h = Mathf.CeilToInt(_arrow.height * s);
                    if (x < 0 || y < 0 || x + w > Screen.width || y + h > Screen.height) result = "cursor at " + x + "," + y + " too near the edge";
                    else
                    {
                        var picture = new Texture2D(w, h, TextureFormat.RGB24, false);
                        picture.ReadPixels(new Rect(x, Screen.height - y - h, w, h), 0, 0);
                        picture.Apply();
                        int match = 0, all = 0;
                        for (int ay = 0; ay < _arrow.height; ay++)
                            for (int ax = 0; ax < _arrow.width; ax++)
                            {
                                Color want = _arrow.GetPixel(ax, ay);
                                if (want.a < 0.5f) continue;
                                all++;
                                Color got = picture.GetPixel(Mathf.Min(w - 1, (int)((ax + 0.5f) * s)), Mathf.Min(h - 1, (int)((ay + 0.5f) * s)));
                                if (Mathf.Abs(got.r - want.r) < 0.1f && Mathf.Abs(got.g - want.g) < 0.1f && Mathf.Abs(got.b - want.b) < 0.1f) match++;
                            }
                        UnityEngine.Object.Destroy(picture);
                        result = "seen " + match + "/" + all + " at " + x + "," + y;
                    }
                }
            }
            catch (Exception e) { result = "not read: " + e.Message; }
            ArrowCheckResult = result;
            ArrowCheckCount++;
        }

        /// <summary>The usual Windows arrow, white with a black edge, drawn once into a small picture.</summary>
        private static Texture2D MakeArrow()
        {
            string[] rows =
            {
                "X...........",
                "XX..........",
                "XOX.........",
                "XOOX........",
                "XOOOX.......",
                "XOOOOX......",
                "XOOOOOX.....",
                "XOOOOOOX....",
                "XOOOOOOOX...",
                "XOOOOOOOOX..",
                "XOOOOOOOOOX.",
                "XOOOOOOXXXXX",
                "XOOOXOOX....",
                "XOOXXOOX....",
                "XOX..XOOX...",
                "XX...XOOX...",
                "X.....XOOX..",
                "......XOOX..",
                ".......XX...",
            };
            var t = new Texture2D(12, rows.Length, TextureFormat.ARGB32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < rows.Length; y++)
                for (int x = 0; x < 12; x++)
                {
                    char c = rows[y][x];
                    t.SetPixel(x, rows.Length - 1 - y, c == 'X' ? Color.black : c == 'O' ? Color.white : new Color(0f, 0f, 0f, 0f));
                }
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        // ------------------------------------------------------------------ putting the answers into the game's methods

        private static Dictionary<MethodBase, MethodInfo> _map;
        private static List<MethodBase> _targets;

        private static Dictionary<MethodBase, MethodInfo> Map()
        {
            if (_map != null) return _map;
            Type i = typeof(Input), s = typeof(Screen), me = typeof(CouchInput);
            _map = new Dictionary<MethodBase, MethodInfo>();
            Add(i.GetMethod("GetKey", new[] { typeof(KeyCode) }), me.GetMethod("GetKey"));
            Add(i.GetMethod("GetKey", new[] { typeof(string) }), me.GetMethod("GetKeyName"));
            Add(i.GetMethod("GetKeyDown", new[] { typeof(KeyCode) }), me.GetMethod("GetKeyDown"));
            Add(i.GetMethod("GetKeyDown", new[] { typeof(string) }), me.GetMethod("GetKeyDownName"));
            Add(i.GetMethod("GetKeyUp", new[] { typeof(KeyCode) }), me.GetMethod("GetKeyUp"));
            Add(i.GetMethod("GetKeyUp", new[] { typeof(string) }), me.GetMethod("GetKeyUpName"));
            Add(i.GetMethod("GetMouseButton", new[] { typeof(int) }), me.GetMethod("GetMouseButton"));
            Add(i.GetMethod("GetMouseButtonDown", new[] { typeof(int) }), me.GetMethod("GetMouseButtonDown"));
            Add(i.GetMethod("GetMouseButtonUp", new[] { typeof(int) }), me.GetMethod("GetMouseButtonUp"));
            Add(i.GetMethod("GetAxis", new[] { typeof(string) }), me.GetMethod("GetAxis"));
            Add(i.GetMethod("GetAxisRaw", new[] { typeof(string) }), me.GetMethod("GetAxisRaw"));
            Add(i.GetProperty("mousePosition").GetGetMethod(), me.GetMethod("MousePosition"));
            Add(s.GetProperty("lockCursor").GetGetMethod(), me.GetMethod("LockCursorGet"));
            Add(s.GetProperty("lockCursor").GetSetMethod(), me.GetMethod("LockCursorSet"));
            return _map;
        }

        private static void Add(MethodInfo from, MethodInfo to)
        {
            if (from == null || to == null) { Plugin.Log.LogWarning("split screen: an input call to redirect is missing (" + from + " -> " + to + ")"); return; }
            _map[from] = to;
        }

        /// <summary>The getters the game checks its callers on (see cw-tamper-check).</summary>
        private static bool Checked(MethodBase m)
        {
            if (m == null || m.DeclaringType == null) return false;
            string t = m.DeclaringType.Name, n = m.Name;
            if (t == "BaseNetPlayer" || t == "EntityNetPlayer" || t == "ClientNetPlayer" || t == "ServerNetPlayer" || t == "BotNetPlayer" || t == "BaseRpcNetPlayer")
                return n == "get_IsAlive" || n == "get_Nick" || n == "get_Health" || n == "get_IsClientPlayer";
            return t == "PlayerInfo" && n == "get_Health";
        }

        private static readonly object ScanGate = new object();

        /// <summary>
        /// Finds the game methods to redirect on a thread of its own, at the game's start, so that
        /// starting split screen (or a player's copy coming up) does not stop the game while the
        /// game's code is read. The list is kept on disk for the next start of the same game build.
        /// </summary>
        internal static void Prepare()
        {
            var t = new System.Threading.Thread(() =>
            {
                try { Targets(); }
                catch (Exception e) { Plugin.Log.LogWarning("split screen: looking for the game's input calls: " + e.Message); }
            }) { IsBackground = true, Name = "CW Kex split screen scan", Priority = System.Threading.ThreadPriority.BelowNormal };
            t.Start();
        }

        private static string CacheFile { get { return System.IO.Path.Combine(BepInEx.Paths.CachePath, "cw-kex-couch-input.txt"); } }

        private static string CacheKey { get { return typeof(MainGUI).Assembly.ManifestModule.ModuleVersionId + "|" + Plugin.Version; } }

        /// <summary>Every method of the game that asks the engine for keys or the mouse (found once, by reading their code).</summary>
        private static List<MethodBase> Targets()
        {
            lock (ScanGate)
            {
                if (_targets != null) return _targets;
                List<MethodBase> kept = FromCache();
                if (kept != null)
                {
                    _targets = kept;
                    Plugin.Log.LogInfo("split screen: " + kept.Count + " game methods ask for keys or the mouse (kept from an earlier start)");
                    return _targets;
                }
                Scan();
                ToCache();
                return _targets;
            }
        }

        private static List<MethodBase> FromCache()
        {
            try
            {
                if (!System.IO.File.Exists(CacheFile)) return null;
                string[] lines = System.IO.File.ReadAllLines(CacheFile);
                if (lines.Length == 0 || lines[0] != CacheKey) return null;
                Module module = typeof(MainGUI).Assembly.ManifestModule;
                var list = new List<MethodBase>();
                for (int k = 1; k < lines.Length; k++)
                {
                    int token;
                    if (!int.TryParse(lines[k], out token)) return null;
                    MethodBase m = module.ResolveMethod(token);
                    if (m == null) return null;
                    list.Add(m);
                }
                return list;
            }
            catch (Exception) { return null; }
        }

        private static void ToCache()
        {
            try
            {
                var text = new System.Text.StringBuilder(CacheKey).Append('\n');
                foreach (MethodBase m in _targets) text.Append(m.MetadataToken).Append('\n');
                System.IO.Directory.CreateDirectory(BepInEx.Paths.CachePath);
                string side = CacheFile + "." + System.Diagnostics.Process.GetCurrentProcess().Id;
                System.IO.File.WriteAllText(side, text.ToString());
                if (System.IO.File.Exists(CacheFile)) System.IO.File.Delete(CacheFile);
                System.IO.File.Move(side, CacheFile);
            }
            catch (Exception e) { Plugin.Log.LogInfo("split screen: list of input calls not kept: " + e.Message); }
        }

        private static void Scan()
        {
            var watch = Stopwatch.StartNew();
            var map = Map();
            _targets = new List<MethodBase>();
            int skipped = 0;
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            Type[] types;
            try { types = typeof(MainGUI).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { types = e.Types; }
            foreach (Type t in types)
            {
                if (t == null || t.ContainsGenericParameters) continue;
                MethodInfo[] methods;
                try { methods = t.GetMethods(all); }
                catch (Exception) { continue; }
                foreach (MethodInfo m in methods)
                {
                    if (m.IsAbstract || m.ContainsGenericParameters || m.GetMethodBody() == null) continue;
                    bool asks = false, risky = false;
                    try
                    {
                        foreach (KeyValuePair<OpCode, object> ins in PatchProcessor.ReadMethodBody(m))
                        {
                            var callee = ins.Value as MethodBase;
                            if (callee == null) continue;
                            if (map.ContainsKey(callee)) asks = true;
                            else if (Checked(callee)) risky = true;
                        }
                    }
                    catch (Exception) { continue; }
                    if (!asks) continue;
                    if (risky) { skipped++; Plugin.Log.LogInfo("split screen: " + t.Name + "." + m.Name + " reads checked getters; its keys stay the engine's"); continue; }
                    _targets.Add(m);
                }
            }
            Plugin.Log.LogInfo("split screen: " + _targets.Count + " game methods ask for keys or the mouse (" + skipped + " left alone), found in " + watch.ElapsedMilliseconds + " ms");
        }

        private static void Patch()
        {
            var watch = Stopwatch.StartNew();
            _harmony = _harmony ?? new Harmony(HarmonyId);
            var transpiler = new HarmonyMethod(typeof(CouchInput).GetMethod("Redirect", BindingFlags.NonPublic | BindingFlags.Static));
            _patched = 0;
            foreach (MethodBase m in Targets())
            {
                try
                {
                    _harmony.Patch(m, transpiler: transpiler);
                    _patched++;
                }
                catch (Exception e) { Plugin.Log.LogWarning("split screen: " + m.DeclaringType.Name + "." + m.Name + " could not be redirected: " + e.Message); }
            }
            Plugin.Log.LogInfo("split screen: input redirected in " + _patched + " game methods in " + watch.ElapsedMilliseconds + " ms");
        }

        private static void Unpatch()
        {
            if (_harmony == null) return;
            try { _harmony.UnpatchSelf(); }
            catch (Exception e) { Plugin.Log.LogWarning("split screen: taking the input redirection out: " + e.Message); }
            _patched = 0;
        }

        private static IEnumerable<CodeInstruction> Redirect(IEnumerable<CodeInstruction> instructions)
        {
            var map = Map();
            foreach (CodeInstruction ins in instructions)
            {
                MethodInfo to;
                var callee = ins.operand as MethodBase;
                if (callee != null && (ins.opcode == OpCodes.Call || ins.opcode == OpCodes.Callvirt) && map.TryGetValue(callee, out to))
                {
                    ins.opcode = OpCodes.Call;
                    ins.operand = to;
                }
                yield return ins;
            }
        }
    }
}
