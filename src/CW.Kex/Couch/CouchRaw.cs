using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using CW.Bots.Core;

namespace CW.Kex.Couch
{
    /// <summary>
    /// Every keyboard and mouse on the PC told apart, by Windows' raw input, all on the game's own
    /// thread: the keyboards are asked for in the background for the game's own window (the engine
    /// reads only its mice raw and lets keyboard messages pass), and a hook on the game's thread
    /// that only looks reads both from the messages the engine takes. No thread or window of our
    /// own: a second thread with its own raw input window made the engine corrupt its memory
    /// within a few presses of CHANGE (2026-12-05, found by pressing CHANGE and DONE 40 times
    /// with each part left out in turn), and moving the mice away from the engine's window did the
    /// same (2026-12-04). Raw input reaches the window whether or not this copy of the game has
    /// the keyboard, so each copy reads its own player's keyboard and mouse even while another copy
    /// is in front. Devices are known by their Windows device path, which stays the same from one
    /// start to the next, so every copy agrees on whose they are.
    ///
    /// For this copy's own devices it also keeps the keys and buttons held and the mouse travel,
    /// and (when <see cref="Synthesize"/> is on) hands the game the same key and mouse messages
    /// Windows would have sent: <see cref="CouchMessages"/> lets only those through.
    /// </summary>
    internal static class CouchRaw
    {
        internal const int Keys = 512;

        internal sealed class Device
        {
            internal IntPtr Handle;
            internal string Path = string.Empty;
            internal bool IsMouse;
            internal volatile int LastUse;
        }

        /// <summary>A key press, click or button press, for the Players page that hands out devices.</summary>
        internal struct Press
        {
            internal Device Device;
            internal bool Click;
            /// <summary>A key on the arrows side of the keyboard (a player picking it shares that keyboard).</summary>
            internal bool ArrowsSide;
        }

        private static readonly Dictionary<IntPtr, Device> Devices = new Dictionary<IntPtr, Device>();
        private static readonly Queue<Press> Presses = new Queue<Press>();
        private static readonly object Gate = new object();

        // This copy's own player.
        private static readonly Dictionary<string, Half> MyKeyboards = new Dictionary<string, Half>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> MyMice = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly bool[] KeyHeld = new bool[Keys];
        private static readonly int[] KeyPressCount = new int[Keys], KeyReleaseCount = new int[Keys];
        private static readonly byte[] VkState = new byte[256];
        private static readonly bool[] ButtonHeld = new bool[5];
        private static readonly int[] ButtonPressCount = new int[5], ButtonReleaseCount = new int[5];
        private static int _dx, _dy, _wheel;

        /// <summary>The game is told about this copy's keys and clicks as Windows messages (see <see cref="CouchMessages"/>).</summary>
        internal static volatile bool Synthesize;
        /// <summary>The game wants the cursor held (playing): mouse travel turns the view and the cursor stays put.</summary>
        internal static volatile bool Locked;
        internal static volatile int CursorX = 200, CursorY = 200, ClientW = 800, ClientH = 600;
        private static float _pointerSpeed = 1f;

        private static bool _running, _readMice, _keyboards;
        private static IntPtr _hook, _hookBuffer;
        /// <summary>Made once and kept for the life of the game: Windows holds on to it while hooked.</summary>
        private static readonly Win32.HookProc HookProc = OnGameMessage;

        internal static bool Running { get { return _running; } }

        /// <summary>Live self-test only (-kextestdevices with -kexrawoff=kbd|mice|pads): the part of the reading left out.</summary>
        internal static readonly string TestLeftOut = LeftOut();

        private static string LeftOut()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-kextestdevices") < 0) return string.Empty;
            foreach (string a in Environment.GetCommandLineArgs())
                if (a.StartsWith("-kexrawoff=", StringComparison.OrdinalIgnoreCase)) return a.Substring(11).ToLowerInvariant();
            return string.Empty;
        }

        /// <summary>Starts reading, on the game's thread; <paramref name="readMice"/>: the mice are told apart too.</summary>
        internal static void Start(bool readMice)
        {
            if (_running) return;
            bool watching = Watch();
            _readMice = watching && readMice && TestLeftOut != "mice";
            _keyboards = watching && TestLeftOut != "kbd" && AskForKeyboards();
            int speed = 10;
            try { if (Win32.SystemParametersInfoW(0x70 /* SPI_GETMOUSESPEED */, 0, ref speed, 0)) _pointerSpeed = Math.Max(1, Math.Min(20, speed)) / 10f; }
            catch (Exception) { _pointerSpeed = 1f; }
            _running = true;
            Plugin.Log.LogInfo("split screen: reading every " + (_keyboards ? "keyboard" : string.Empty) + (_keyboards && _readMice ? " and " : string.Empty)
                + (_readMice ? "mouse" : string.Empty) + (_keyboards || _readMice ? " on its own" : "thing: nothing can be told apart"));
        }

        internal static void Stop()
        {
            if (!_running) return;
            _running = false;
            Synthesize = false;
            if (_keyboards) GiveBackKeyboards();
            _keyboards = false;
            Unwatch();
            _readMice = false;
            lock (Gate)
            {
                Array.Clear(KeyHeld, 0, Keys);
                Array.Clear(VkState, 0, VkState.Length);
                Array.Clear(ButtonHeld, 0, ButtonHeld.Length);
                _dx = _dy = _wheel = 0;
                Presses.Clear();
            }
        }


        // ------------------------------------------------------------------ this copy's devices

        /// <summary>
        /// This copy's player's keyboard and mouse. An empty one, with <paramref name="others"/> given,
        /// means every device of that kind that no other player has (player one's copy: the PC's own
        /// keyboards and mice, less the other players').
        /// </summary>
        internal static void SetMine(string keyboard, string mouse, ICollection<string> others = null)
        {
            lock (Gate)
            {
                MyKeyboards.Clear();
                MyMice.Clear();
                Others.Clear();
                OthersHalf.Clear();
                Half half;
                string board = Id(KeyboardHalf.Device(keyboard, out half));
                if (board.Length > 0) MyKeyboards[board] = half;
                if (!string.IsNullOrEmpty(mouse)) MyMice.Add(Id(mouse));
                _restKeyboards = others != null && MyKeyboards.Count == 0;
                _restMice = others != null && MyMice.Count == 0;
                if (others != null)
                    foreach (string o in others)
                    {
                        if (string.IsNullOrEmpty(o)) continue;
                        string id = Id(KeyboardHalf.Device(o, out half));
                        Others.Add(id);
                        // Shared keyboards: what one other player has of it (two halves taken leave none).
                        Half had;
                        OthersHalf[id] = OthersHalf.TryGetValue(id, out had) && had != half ? Half.Whole : half;
                    }
                _lookX = _lookY = 0;
                Array.Clear(KeyHeld, 0, Keys);
                Array.Clear(VkState, 0, VkState.Length);
                Array.Clear(ButtonHeld, 0, ButtonHeld.Length);
            }
        }

        private static readonly HashSet<string> Others = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, Half> OthersHalf = new Dictionary<string, Half>(StringComparer.OrdinalIgnoreCase);
        private static bool _restKeyboards, _restMice;

        /// <summary>Under the lock: the device plays for this copy's player.</summary>
        private static bool IsMine(Device d)
        {
            if (d.IsMouse) return MyMice.Contains(d.Path) || (_restMice && !Others.Contains(d.Path));
            return HalfOf(d) != Half.None;
        }

        /// <summary>Under the lock: the part of keyboard <paramref name="d"/> this copy's player plays with.</summary>
        private static Half HalfOf(Device d)
        {
            Half h;
            if (MyKeyboards.TryGetValue(d.Path, out h)) return h;
            if (!_restKeyboards) return Half.None;
            return OthersHalf.TryGetValue(d.Path, out h) ? KeyboardHalf.Rest(h) : Half.Whole;
        }

        /// <summary>One frame's worth of this copy's keys and mouse, taken on the game's thread.</summary>
        internal static void Take(bool[] held, int[] presses, int[] releases, bool[] buttons, int[] clicks, int[] unclicks, out int dx, out int dy, out int wheel)
        {
            lock (Gate)
            {
                Array.Copy(KeyHeld, held, Keys);
                Array.Copy(KeyPressCount, presses, Keys);
                Array.Copy(KeyReleaseCount, releases, Keys);
                Array.Copy(ButtonHeld, buttons, 5);
                Array.Copy(ButtonPressCount, clicks, 5);
                Array.Copy(ButtonReleaseCount, unclicks, 5);
                int now = Environment.TickCount;
                if (_lookX != 0 || _lookY != 0)
                {
                    int ms = Math.Max(0, Math.Min(100, now - _lookAt));
                    _dx += _lookX * LookSpeed * ms / 1000;
                    _dy += _lookY * LookSpeed * ms / 1000;
                }
                _lookAt = now;
                dx = _dx; dy = _dy; wheel = _wheel;
                _dx = _dy = _wheel = 0;
            }
        }

        /// <summary>Key presses and clicks since the last call, from every device (for handing devices out).</summary>
        internal static List<Press> TakePresses()
        {
            var list = new List<Press>();
            lock (Gate)
            {
                while (Presses.Count > 0) list.Add(Presses.Dequeue());
            }
            return list;
        }

        internal static void ClearPresses() { lock (Gate) Presses.Clear(); }

        /// <summary>The devices seen so far.</summary>
        internal static List<Device> Seen()
        {
            lock (Gate) return new List<Device>(Devices.Values);
        }

        // ------------------------------------------------------------------ the engine's own raw messages

        /// <summary>Keyboards' raw input for the game's own window, in the background too.</summary>
        private static bool AskForKeyboards()
        {
            IntPtr window = Diagnostics.HiddenWindow.GameWindow();
            if (window == IntPtr.Zero)
            {
                Plugin.Log.LogWarning("split screen: keyboards cannot be told apart (the game's window was not found)");
                return false;
            }
            return Keyboards(Win32.RidevInputSink, window, "cannot be told apart");
        }

        /// <summary>Keyboards' raw input given back to nobody (the engine never asks for keyboards itself).</summary>
        private static void GiveBackKeyboards() { Keyboards(Win32.RidevRemove, IntPtr.Zero, "not given back"); }

        private static bool Keyboards(uint flags, IntPtr window, string failed)
        {
            var want = new[] { new Win32.RawInputDevice { usUsagePage = 1, usUsage = 6, dwFlags = flags, hwndTarget = window } };
            try
            {
                if (Win32.RegisterRawInputDevices(want, 1, (uint)Marshal.SizeOf(typeof(Win32.RawInputDevice)))) return true;
                Plugin.Log.LogWarning("split screen: keyboards " + failed + " (error " + Marshal.GetLastWin32Error() + ")");
            }
            catch (Exception e) { Plugin.Log.LogWarning("split screen: keyboards " + failed + ": " + e.Message); }
            return false;
        }

        /// <summary>On the game's thread: a hook that sees the raw input messages as the engine takes them.</summary>
        private static bool Watch()
        {
            if (_hook != IntPtr.Zero) return true;
            try
            {
                if (_hookBuffer == IntPtr.Zero) _hookBuffer = Marshal.AllocHGlobal(BufferSize);
                _hook = Win32.SetWindowsHookExW(Win32.WhGetMessage, HookProc, IntPtr.Zero, Win32.GetCurrentThreadId());
                if (_hook != IntPtr.Zero) return true;
                Plugin.Log.LogWarning("split screen: keyboards and mice cannot be told apart (error " + Marshal.GetLastWin32Error() + ")");
            }
            catch (Exception e) { Plugin.Log.LogWarning("split screen: keyboards and mice cannot be told apart: " + e.Message); }
            return false;
        }

        private static void Unwatch()
        {
            if (_hook != IntPtr.Zero) Win32.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
            // The buffer stays: a message the hook is still in would otherwise read freed memory.
        }

        /// <summary>Runs on the game's thread for every message it fetches; only looks, never changes one.</summary>
        private static IntPtr OnGameMessage(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (code >= 0 && (wParam.ToInt32() & Win32.PmRemove) != 0 && lParam != IntPtr.Zero && _hookBuffer != IntPtr.Zero
                    && Marshal.ReadInt32(lParam, IntPtr.Size) == (int)Win32.WmInput)
                    Input(Marshal.ReadIntPtr(lParam, IntPtr.Size * 3), _hookBuffer);
            }
            catch (Exception)
            {
                // Never let anything out into the game's message loop.
            }
            return Win32.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        private const int BufferSize = 256;
        private static readonly int HeaderSize = 8 + IntPtr.Size * 2;

        /// <summary>One raw input message the engine is taking.</summary>
        private static void Input(IntPtr raw, IntPtr buffer)
        {
            // Ask the size first: Windows never writes more than it says, and never more than the buffer.
            uint size = 0;
            if (Win32.GetRawInputData(raw, Win32.RidInput, IntPtr.Zero, ref size, (uint)HeaderSize) != 0 || size == 0 || size > BufferSize) return;
            uint got = Win32.GetRawInputData(raw, Win32.RidInput, buffer, ref size, (uint)HeaderSize);
            if (got == uint.MaxValue || got < HeaderSize + 12) return;
            int type = Marshal.ReadInt32(buffer, 0);
            IntPtr handle = Marshal.ReadIntPtr(buffer, 8);
            if (type == Win32.RimTypeKeyboard) { if (_keyboards) Keyboard(handle, buffer); }
            else if (type == Win32.RimTypeMouse && _readMice && got >= HeaderSize + 24) Mouse(handle, buffer);
        }

        private static Device Find(IntPtr handle, bool mouse)
        {
            Device d;
            lock (Gate)
            {
                if (Devices.TryGetValue(handle, out d)) return d;
            }
            d = new Device { Handle = handle, IsMouse = mouse, Path = Id(PathOf(handle)) };
            lock (Gate) Devices[handle] = d;
            return d;
        }

        private static void Keyboard(IntPtr handle, IntPtr buffer)
        {
            int d = HeaderSize;
            int make = (ushort)Marshal.ReadInt16(buffer, d), flags = (ushort)Marshal.ReadInt16(buffer, d + 2), vkey = (ushort)Marshal.ReadInt16(buffer, d + 6);
            if (vkey == 0xFF) return; // a fake key some keyboards send around Pause and Print Screen
            Device dev = handle == IntPtr.Zero ? Tagged(Marshal.ReadInt32(buffer, d + 12), false) : null;
            Key(dev ?? Find(handle, false), vkey, make, flags);
        }

        /// <summary>
        /// The self-test's seat: a key of the made-up device <paramref name="path"/>, handled exactly as
        /// one from a real keyboard (only a test run's seat is ever given such a device).
        /// </summary>
        internal static void InjectKey(string path, int vkey, int make, bool up, bool extended = false)
        {
            Key(TestDevice(path, false), vkey, make, (up ? 1 : 0) | (extended ? 2 : 0));
        }

        /// <summary>The self-test's seat: a move or button of the made-up mouse <paramref name="path"/>.</summary>
        internal static void InjectMouse(string path, int dx, int dy, int buttons, int wheel = 0)
        {
            MouseEvent(TestDevice(path, true), buttons, wheel, dx, dy);
        }

        private static Device TestDevice(string path, bool mouse)
        {
            IntPtr handle = new IntPtr(-(100 + (path.GetHashCode() & 0xFFFF) * 2 + (mouse ? 1 : 0)));
            Device d;
            lock (Gate)
            {
                if (!Devices.TryGetValue(handle, out d)) Devices[handle] = d = new Device { Handle = handle, IsMouse = mouse, Path = path };
            }
            return d;
        }

        private static void Key(Device dev, int vkey, int make, int flags)
        {
            bool up = (flags & 1) != 0, e0 = (flags & 2) != 0;
            dev.LastUse = Environment.TickCount;
            int key = RawKeyMap.ToKeyCode(vkey, make, e0);
            bool mine, arrowsSide = KeyboardHalf.OnArrowsSide(key);
            lock (Gate)
            {
                Half half = HalfOf(dev);
                mine = KeyboardHalf.Plays(half, key);
                if (!up) Presses.Enqueue(new Press { Device = dev, Click = false, ArrowsSide = arrowsSide });
                if (Presses.Count > 64) Presses.Dequeue();
                if (mine && half == Half.Arrows)
                {
                    // The arrows side stands for the game's own keys.
                    int lx, ly;
                    if (KeyboardHalf.Look(key, out lx, out ly)) { Looking(lx, ly, !up); return; }
                    key = ActionKey(KeyboardHalf.Action(key));
                    if (key <= 0) return;
                    if (key >= KeyboardHalf.K.Mouse0 && key <= KeyboardHalf.K.Mouse4) { Button(key - KeyboardHalf.K.Mouse0, !up); return; }
                    vkey = KeyboardHalf.VirtualKey(key);
                    make = vkey == 0x10 ? 0x2A : vkey == 0 ? 0 : (int)Win32.MapVirtualKeyW((uint)vkey, 0);
                    e0 = false;
                }
                if (mine)
                {
                    if (key > 0 && key < Keys)
                    {
                        if (up) { if (KeyHeld[key]) KeyReleaseCount[key]++; KeyHeld[key] = false; }
                        else { if (!KeyHeld[key]) KeyPressCount[key]++; KeyHeld[key] = true; }
                    }
                    if (vkey > 0) SetVk(vkey, make, e0, !up);
                }
            }
            if (!mine || !Synthesize || vkey <= 0) return;
            // As Windows would send it: repeat count 1, the scan code, the extended flag, previous state and transition for a release.
            int lp = 1 | ((make & 0xFF) << 16) | (e0 ? 1 << 24 : 0) | (up ? (1 << 30) | (1 << 31) : 0);
            uint vkMsg = (uint)vkey;
            bool alt = (VkState[0x12] & 0x80) != 0;
            uint message = up ? (alt || vkey == 0x12 ? Win32.WmSysKeyUp : Win32.WmKeyUp) : (alt || vkey == 0x12 ? Win32.WmSysKeyDown : Win32.WmKeyDown);
            byte[] state;
            lock (Gate) state = (byte[])VkState.Clone();
            CouchMessages.Post(message, new IntPtr((int)vkMsg), new IntPtr(lp), state);
        }

        /// <summary>The game key an arrows-side action stands for in this copy (its own CONTROLS settings); 0: none.</summary>
        private static int ActionKey(string action)
        {
            if (action == null) return 0;
            if (action == "escape") return KeyboardHalf.K.Escape;
            try
            {
                UserBinds b = Main.Binds;
                if (b == null) return 0;
                switch (action)
                {
                    case "up": return (int)b.up;
                    case "down": return (int)b.down;
                    case "left": return (int)b.left;
                    case "right": return (int)b.right;
                    case "sit": return (int)b.sit;
                    case "walk": return (int)b.walk;
                    case "jump": return (int)b.jump;
                    case "fire": return (int)b.fire;
                    case "aim": return (int)b.aim;
                    case "reload": return (int)b.reload;
                    case "interaction": return (int)b.interaction;
                    case "grenade": return (int)b.grenade;
                    case "knife": return (int)b.knife;
                    case "pistol": return (int)b.pistol;
                    case "weapon": return (int)b.weapon;
                    case "support": return (int)b.support;
                    case "mortar": return (int)b.mortar;
                    case "burst": return (int)b.burst;
                    case "statistics": return (int)b.statistics;
                    case "toggle": return (int)b.toggle;
                    default: return 0;
                }
            }
            catch (Exception) { return 0; }
        }

        /// <summary>Under the lock: a mouse button pressed or let go from a key.</summary>
        private static void Button(int b, bool down)
        {
            if (b < 0 || b >= ButtonHeld.Length) return;
            if (down) { if (!ButtonHeld[b]) ButtonPressCount[b]++; ButtonHeld[b] = true; }
            else { if (ButtonHeld[b]) ButtonReleaseCount[b]++; ButtonHeld[b] = false; }
        }

        // The number pad looking around: which way is held, and since when the view was last turned.
        private static int _lookX, _lookY, _lookLeft, _lookRight, _lookUp, _lookDown, _lookAt;

        /// <summary>Under the lock.</summary>
        private static void Looking(int x, int y, bool down)
        {
            int v = down ? 1 : 0;
            if (x < 0) _lookLeft = v; else if (x > 0) _lookRight = v;
            if (y < 0) _lookUp = v; else if (y > 0) _lookDown = v;
            _lookX = _lookRight - _lookLeft;
            _lookY = _lookDown - _lookUp;
        }

        /// <summary>Mouse travel a second the number pad turns the view by (about a half turn a second at the game's usual speed).</summary>
        private const int LookSpeed = 900;

        /// <summary>The key state the game's thread is given with each key, so Shift and the rest type as on that keyboard.</summary>
        private static void SetVk(int vkey, int make, bool e0, bool down)
        {
            byte v = down ? (byte)0x80 : (byte)0;
            if (vkey < 0 || vkey > 255) return;
            // Caps Lock and the other locks keep their toggled bit.
            if (down && (vkey == 0x14 || vkey == 0x90 || vkey == 0x91)) VkState[vkey] = (byte)(0x80 | ((VkState[vkey] & 1) ^ 1));
            else if (vkey == 0x14 || vkey == 0x90 || vkey == 0x91) VkState[vkey] = (byte)(VkState[vkey] & 1);
            else VkState[vkey] = v;
            int side = -1, both = -1;
            switch (vkey)
            {
                case 0x10: side = make == 0x36 ? 0xA1 : 0xA0; both = 0x10; break;
                case 0x11: side = e0 ? 0xA3 : 0xA2; both = 0x11; break;
                case 0x12: side = e0 ? 0xA5 : 0xA4; both = 0x12; break;
            }
            if (side >= 0)
            {
                VkState[side] = v;
                int other = side ^ 1;
                VkState[both] = (byte)(((VkState[side] | VkState[other]) & 0x80));
            }
        }

        private static void Mouse(IntPtr handle, IntPtr buffer)
        {
            int d = HeaderSize;
            int flags = (ushort)Marshal.ReadInt16(buffer, d);
            int buttons = (ushort)Marshal.ReadInt16(buffer, d + 4);
            int data = Marshal.ReadInt16(buffer, d + 6);
            bool relative = (flags & 1) == 0;
            int dx = relative ? Marshal.ReadInt32(buffer, d + 12) : 0, dy = relative ? Marshal.ReadInt32(buffer, d + 16) : 0;
            Interlocked.Increment(ref _miceSeen);
            Device dev = handle == IntPtr.Zero ? Tagged(Marshal.ReadInt32(buffer, d + 20), true) : null;
            MouseEvent(dev ?? Find(handle, true), buttons, data, dx, dy);
        }

        private static int _miceSeen;

        /// <summary>Raw mouse messages the engine has had since the start (for the log: none means the mice are not read).</summary>
        internal static int MiceSeen { get { return _miceSeen; } }

        /// <summary>
        /// The live self-test's made-up devices (<c>-kextestdevices</c> only): input it sends through
        /// Windows with <see cref="TestTag"/> and a player number in its extra information is that
        /// player's "(test keyboard N)" or "(test mouse N)". Any other input with no device behind it
        /// (sent by a program) stays the PC's own, as without the switch.
        /// </summary>
        internal static readonly bool TestDevices = Array.IndexOf(Environment.GetCommandLineArgs(), "-kextestdevices") >= 0;

        internal const int TestTag = 0x4B580000;

        private static Device Tagged(int extra, bool mouse)
        {
            if (!TestDevices || (extra & unchecked((int)0xFFFFFF00)) != TestTag) return null;
            int player = extra & 0xFF;
            if (player < 1 || player > 4) return null;
            return TestDevice(TestPath(player, mouse), mouse);
        }

        /// <summary>The made-up device of player <paramref name="player"/> in a live self-test.</summary>
        internal static string TestPath(int player, bool mouse) { return mouse ? "(test mouse " + player + ")" : "(test keyboard " + player + ")"; }

        private static void MouseEvent(Device dev, int buttons, int data, int dx, int dy)
        {
            if (dx != 0 || dy != 0 || buttons != 0) dev.LastUse = Environment.TickCount;
            bool mine;
            int x, y;
            lock (Gate)
            {
                if ((buttons & (0x1 | 0x4 | 0x10 | 0x40 | 0x100)) != 0)
                {
                    Presses.Enqueue(new Press { Device = dev, Click = true });
                    if (Presses.Count > 64) Presses.Dequeue();
                }
                mine = IsMine(dev);
                if (!mine) return;
                _dx += dx;
                _dy += dy;
                if ((buttons & 0x400) != 0) _wheel += data;
                for (int b = 0; b < 5; b++)
                {
                    if ((buttons & (1 << (b * 2))) != 0) { if (!ButtonHeld[b]) ButtonPressCount[b]++; ButtonHeld[b] = true; }
                    if ((buttons & (2 << (b * 2))) != 0) { if (ButtonHeld[b]) ButtonReleaseCount[b]++; ButtonHeld[b] = false; }
                }
                if (!Locked && (dx != 0 || dy != 0))
                {
                    CursorX = Math.Max(0, Math.Min(ClientW - 1, CursorX + (int)Math.Round(dx * _pointerSpeed)));
                    CursorY = Math.Max(0, Math.Min(ClientH - 1, CursorY + (int)Math.Round(dy * _pointerSpeed)));
                }
                x = CursorX;
                y = CursorY;
            }
            if (!Synthesize) return;
            // One move waits in the game's queue at a time and carries the cursor as it is when the
            // game takes it: a fast mouse sends a thousand steps a second, the game needs one a frame.
            // While the cursor is held (playing) it does not move, and the game is told nothing.
            if (!Locked && (dx != 0 || dy != 0)) CouchMessages.PostMove();
            for (int b = 0; b < 5; b++)
            {
                if ((buttons & (1 << (b * 2))) != 0) PostButton(b, true, x, y);
                if ((buttons & (2 << (b * 2))) != 0) PostButton(b, false, x, y);
            }
            if ((buttons & 0x400) != 0) CouchMessages.PostWheel(data, x, y, MouseKeys());
        }

        internal static int MouseKeys()
        {
            int k = 0;
            if (ButtonHeld[0]) k |= 0x1;
            if (ButtonHeld[1]) k |= 0x2;
            if (ButtonHeld[2]) k |= 0x10;
            if (ButtonHeld[3]) k |= 0x20;
            if (ButtonHeld[4]) k |= 0x40;
            if ((VkState[0x10] & 0x80) != 0) k |= 0x4;
            if ((VkState[0x11] & 0x80) != 0) k |= 0x8;
            return k;
        }

        internal static void PostButton(int b, bool down, int x, int y)
        {
            uint m;
            IntPtr w = new IntPtr(MouseKeys());
            switch (b)
            {
                case 0: m = down ? Win32.WmLButtonDown : Win32.WmLButtonUp; break;
                case 1: m = down ? Win32.WmRButtonDown : Win32.WmRButtonUp; break;
                case 2: m = down ? Win32.WmMButtonDown : Win32.WmMButtonUp; break;
                default:
                    m = down ? Win32.WmXButtonDown : Win32.WmXButtonUp;
                    w = new IntPtr(MouseKeys() | ((b == 3 ? 1 : 2) << 16));
                    break;
            }
            CouchMessages.Post(m, w, Win32.Lparam(x, y), null);
        }

        private static string PathOf(IntPtr device)
        {
            if (device == IntPtr.Zero) return "(none)";
            IntPtr text = IntPtr.Zero;
            try
            {
                uint chars = 0;
                Win32.GetRawInputDeviceInfoW(device, Win32.RidiDeviceName, IntPtr.Zero, ref chars);
                if (chars == 0 || chars > 2048) return "(unnamed " + device.ToInt64().ToString("x") + ")";
                text = Marshal.AllocHGlobal((int)(chars + 1) * 2);
                uint got = Win32.GetRawInputDeviceInfoW(device, Win32.RidiDeviceName, text, ref chars);
                if (got == uint.MaxValue || got == 0) return "(unnamed " + device.ToInt64().ToString("x") + ")";
                return Marshal.PtrToStringUni(text) ?? string.Empty;
            }
            catch (Exception) { return "(unnamed " + device.ToInt64().ToString("x") + ")"; }
            finally { if (text != IntPtr.Zero) Marshal.FreeHGlobal(text); }
        }

        /// <summary>A name for a device path: what the device calls itself, else its maker and model numbers.</summary>
        internal static string NameOf(string path, bool mouse)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            string id = Id(path), name;
            lock (Names)
            {
                if (Names.TryGetValue(id, out name)) return name;
            }
            name = LookUpName(id, mouse);
            lock (Names) Names[id] = name;
            return name;
        }

        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// A device path without its "\\?\" start: the part that names the device. Settings keep this
        /// form (BepInEx drops one backslash of a saved "\\" each time it reads the file, so a full
        /// path came back as "\?\..." and named no device); every path is compared in this form.
        /// </summary>
        internal static string Id(string path)
        {
            if (string.IsNullOrEmpty(path)) return string.Empty;
            int i = 0;
            while (i < path.Length && (path[i] == '\\' || path[i] == '?')) i++;
            return i == 0 ? path : path.Substring(i);
        }

        private static string LookUpName(string id, bool mouse)
        {
            string kind = mouse ? Text.CouchMouse : Text.CouchKeyboard;
            if (id.StartsWith("(", StringComparison.Ordinal))
                return id.StartsWith("(test", StringComparison.Ordinal) ? id.Trim('(', ')') : kind;
            string path = "\\\\?\\" + id;
            try
            {
                IntPtr h = Win32.CreateFileW(path, 0, 3, IntPtr.Zero, 3 /* OPEN_EXISTING */, 0, IntPtr.Zero);
                if (h != IntPtr.Zero && h != new IntPtr(-1))
                {
                    try
                    {
                        var buf = new byte[256];
                        if (Win32.HidD_GetProductString(h, buf, buf.Length))
                        {
                            string name = System.Text.Encoding.Unicode.GetString(buf).TrimEnd('\0').Trim();
                            int nul = name.IndexOf('\0');
                            if (nul >= 0) name = name.Substring(0, nul);
                            if (name.Length > 1) return name.Length > 28 ? name.Substring(0, 28) : name;
                        }
                    }
                    finally { Win32.CloseHandle(h); }
                }
            }
            catch (Exception) { /* hid.dll missing or the device gone: the numbers below */ }
            int vid = id.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
            if (vid >= 0 && id.Length >= vid + 17) return kind + " " + id.Substring(vid + 4, 4) + ":" + id.Substring(vid + 13, 4);
            return kind;
        }
    }
}
