using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using CW.Bots.Core;

namespace CW.Kex.Couch
{
    /// <summary>
    /// Every keyboard and mouse on the PC told apart, by Windows' raw input, on a thread of our own
    /// with a window nobody sees. Raw input reaches that window whether or not this copy of the
    /// game has the keyboard, so each copy reads its own player's keyboard and mouse even while
    /// another copy is in front. Devices are known by their Windows device path, which stays the
    /// same from one start to the next, so every copy agrees on whose they are.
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
        }

        private static readonly Dictionary<IntPtr, Device> Devices = new Dictionary<IntPtr, Device>();
        private static readonly Queue<Press> Presses = new Queue<Press>();
        private static readonly object Gate = new object();

        // This copy's own player.
        private static readonly HashSet<string> MyKeyboards = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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

        private static Thread _thread;
        private static volatile uint _threadId;
        private static volatile bool _up;
        private static volatile string _failure;
        private static bool _running, _tookMice;
        private static Win32.RawInputDevice _unityMice;
        private static bool _haveUnityMice;
        private static readonly List<string> Said = new List<string>();

        internal static bool Running { get { return _running; } }
        internal static bool MiceTaken { get { return _tookMice; } }

        /// <summary>Starts reading; <paramref name="takeMice"/>: the mice are read here too (the engine's own mouse travel stops meanwhile).</summary>
        internal static void Start(bool takeMice)
        {
            if (_running) return;
            _failure = null;
            _tookMice = takeMice;
            if (takeMice) SaveUnityMice();
            int speed = 10;
            try { if (Win32.SystemParametersInfoW(0x70 /* SPI_GETMOUSESPEED */, 0, ref speed, 0)) _pointerSpeed = Math.Max(1, Math.Min(20, speed)) / 10f; }
            catch (Exception) { _pointerSpeed = 1f; }
            _up = false;
            _thread = new Thread(Loop) { IsBackground = true, Name = "CW Kex split screen input" };
            _thread.Start();
            _running = true;
            Plugin.Log.LogInfo("split screen: reading every keyboard" + (takeMice ? " and mouse" : string.Empty) + " on its own");
        }

        internal static void Stop()
        {
            if (!_running) return;
            _running = false;
            Synthesize = false;
            try
            {
                if (_up && _threadId != 0) Win32.PostThreadMessageW(_threadId, Win32.WmQuit, IntPtr.Zero, IntPtr.Zero);
                if (_thread != null) _thread.Join(800);
            }
            catch (Exception e) { Plugin.Log.LogWarning("split screen input: stopping: " + e.Message); }
            _thread = null;
            if (_tookMice) RestoreUnityMice();
            _tookMice = false;
            lock (Gate)
            {
                Array.Clear(KeyHeld, 0, Keys);
                Array.Clear(VkState, 0, VkState.Length);
                Array.Clear(ButtonHeld, 0, ButtonHeld.Length);
                _dx = _dy = _wheel = 0;
                Presses.Clear();
            }
        }

        /// <summary>Lines from the input thread, written to the log on the game's thread.</summary>
        internal static void Tell()
        {
            string failure = _failure;
            if (failure != null)
            {
                _failure = null;
                Plugin.Log.LogError(failure);
            }
            if (Said.Count == 0) return;
            string[] lines;
            lock (Said) { lines = Said.ToArray(); Said.Clear(); }
            foreach (string line in lines) Plugin.Log.LogInfo(line);
        }

        private static void Say(string line) { lock (Said) Said.Add(line); }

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
                if (!string.IsNullOrEmpty(keyboard)) MyKeyboards.Add(keyboard);
                if (!string.IsNullOrEmpty(mouse)) MyMice.Add(mouse);
                _restKeyboards = others != null && MyKeyboards.Count == 0;
                _restMice = others != null && MyMice.Count == 0;
                if (others != null)
                    foreach (string o in others)
                        if (!string.IsNullOrEmpty(o)) Others.Add(o);
                Array.Clear(KeyHeld, 0, Keys);
                Array.Clear(VkState, 0, VkState.Length);
                Array.Clear(ButtonHeld, 0, ButtonHeld.Length);
            }
        }

        private static readonly HashSet<string> Others = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool _restKeyboards, _restMice;

        /// <summary>Under the lock: the device plays for this copy's player.</summary>
        private static bool IsMine(Device d)
        {
            if (d.IsMouse) return MyMice.Contains(d.Path) || (_restMice && !Others.Contains(d.Path));
            return MyKeyboards.Contains(d.Path) || (_restKeyboards && !Others.Contains(d.Path));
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

        // ------------------------------------------------------------------ the engine's own mouse reading

        private static void SaveUnityMice()
        {
            _haveUnityMice = false;
            try
            {
                uint count = 0, size = (uint)Marshal.SizeOf(typeof(Win32.RawInputDevice));
                Win32.GetRegisteredRawInputDevices(null, ref count, size);
                if (count == 0 || count > 16) return;
                var all = new Win32.RawInputDevice[count];
                if (Win32.GetRegisteredRawInputDevices(all, ref count, size) == uint.MaxValue) return;
                foreach (var d in all)
                {
                    if (d.usUsagePage != 1 || d.usUsage != 2) continue;
                    _unityMice = d;
                    _haveUnityMice = true;
                    Plugin.Log.LogInfo("split screen: the engine reads mice raw (flags 0x" + d.dwFlags.ToString("x") + "); split screen reads them while it runs");
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("split screen: engine's mouse reading not found: " + e.Message); }
        }

        /// <summary>On the game's thread: the engine gets its mouse reading back.</summary>
        private static void RestoreUnityMice()
        {
            try
            {
                var back = _haveUnityMice
                    ? _unityMice
                    : new Win32.RawInputDevice { usUsagePage = 1, usUsage = 2, dwFlags = 0, hwndTarget = Win32.GameWindow() };
                if (back.hwndTarget == IntPtr.Zero || !Win32.IsWindow(back.hwndTarget)) back.hwndTarget = Win32.GameWindow();
                bool ok = Win32.RegisterRawInputDevices(new[] { back }, 1, (uint)Marshal.SizeOf(typeof(Win32.RawInputDevice)));
                Plugin.Log.LogInfo("split screen: the engine reads the mouse again" + (ok ? string.Empty : " (failed, error " + Marshal.GetLastWin32Error() + ")"));
            }
            catch (Exception e) { Plugin.Log.LogWarning("split screen: giving the mouse back: " + e.Message); }
        }

        // ------------------------------------------------------------------ the thread

        private static void Loop()
        {
            IntPtr window = IntPtr.Zero, buffer = IntPtr.Zero;
            try
            {
                _threadId = Win32.GetCurrentThreadId();
                window = Win32.CreateWindowExW(0, "STATIC", string.Empty, 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, Win32.GetModuleHandleW(null), IntPtr.Zero);
                if (window == IntPtr.Zero) throw new InvalidOperationException("window (error " + Marshal.GetLastWin32Error() + ")");
                var want = new List<Win32.RawInputDevice> { new Win32.RawInputDevice { usUsagePage = 1, usUsage = 6, dwFlags = Win32.RidevInputSink, hwndTarget = window } };
                if (_tookMice) want.Add(new Win32.RawInputDevice { usUsagePage = 1, usUsage = 2, dwFlags = Win32.RidevInputSink, hwndTarget = window });
                if (!Win32.RegisterRawInputDevices(want.ToArray(), (uint)want.Count, (uint)Marshal.SizeOf(typeof(Win32.RawInputDevice))))
                    throw new InvalidOperationException("raw input (error " + Marshal.GetLastWin32Error() + ")");
                buffer = Marshal.AllocHGlobal(256);
                _up = true;
                Win32.Msg msg;
                while (Win32.GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    if (msg.message == Win32.WmInput)
                    {
                        try { Input(msg.lParam, buffer); }
                        catch (Exception e) { _failure = "split screen input: " + e.Message; }
                    }
                    Win32.DispatchMessageW(ref msg);
                }
            }
            catch (Exception e)
            {
                _failure = "split screen: keyboards and mice cannot be read on their own: " + e.Message;
            }
            finally
            {
                _up = false;
                try
                {
                    // The keyboards go back to nobody (the engine never read them raw); the mice go back on the game's thread.
                    var drop = new[] { new Win32.RawInputDevice { usUsagePage = 1, usUsage = 6, dwFlags = Win32.RidevRemove, hwndTarget = IntPtr.Zero } };
                    Win32.RegisterRawInputDevices(drop, 1, (uint)Marshal.SizeOf(typeof(Win32.RawInputDevice)));
                    if (window != IntPtr.Zero) Win32.DestroyWindow(window);
                    if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                }
                catch (Exception) { /* going away */ }
            }
        }

        private static readonly int HeaderSize = 8 + IntPtr.Size * 2;

        private static void Input(IntPtr raw, IntPtr buffer)
        {
            uint size = 256;
            uint got = Win32.GetRawInputData(raw, Win32.RidInput, buffer, ref size, (uint)HeaderSize);
            if (got == uint.MaxValue || got < HeaderSize + 12) return;
            int type = Marshal.ReadInt32(buffer, 0);
            IntPtr handle = Marshal.ReadIntPtr(buffer, 8);
            if (type == Win32.RimTypeKeyboard) Keyboard(handle, buffer);
            else if (type == Win32.RimTypeMouse && got >= HeaderSize + 20) Mouse(handle, buffer);
        }

        private static Device Find(IntPtr handle, bool mouse)
        {
            Device d;
            lock (Gate)
            {
                if (Devices.TryGetValue(handle, out d)) return d;
            }
            d = new Device { Handle = handle, IsMouse = mouse, Path = PathOf(handle) };
            lock (Gate) Devices[handle] = d;
            return d;
        }

        private static void Keyboard(IntPtr handle, IntPtr buffer)
        {
            int d = HeaderSize;
            int make = (ushort)Marshal.ReadInt16(buffer, d), flags = (ushort)Marshal.ReadInt16(buffer, d + 2), vkey = (ushort)Marshal.ReadInt16(buffer, d + 6);
            if (vkey == 0xFF) return; // a fake key some keyboards send around Pause and Print Screen
            Key(Find(handle, false), vkey, make, flags);
        }

        /// <summary>
        /// The self-test's seat: a key of the made-up device <paramref name="path"/>, handled exactly as
        /// one from a real keyboard (only a test run's seat is ever given such a device).
        /// </summary>
        internal static void InjectKey(string path, int vkey, int make, bool up)
        {
            Key(TestDevice(path, false), vkey, make, up ? 1 : 0);
        }

        /// <summary>The self-test's seat: a move or button of the made-up mouse <paramref name="path"/>.</summary>
        internal static void InjectMouse(string path, int dx, int dy, int buttons)
        {
            MouseEvent(TestDevice(path, true), buttons, 0, dx, dy);
        }

        private static Device TestDevice(string path, bool mouse)
        {
            IntPtr handle = new IntPtr(mouse ? -101 : -102);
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
            bool mine;
            lock (Gate)
            {
                mine = IsMine(dev);
                if (!up) Presses.Enqueue(new Press { Device = dev, Click = false });
                if (Presses.Count > 64) Presses.Dequeue();
                if (mine)
                {
                    if (key > 0 && key < Keys)
                    {
                        if (up) { if (KeyHeld[key]) KeyReleaseCount[key]++; KeyHeld[key] = false; }
                        else { if (!KeyHeld[key]) KeyPressCount[key]++; KeyHeld[key] = true; }
                    }
                    SetVk(vkey, make, e0, !up);
                }
            }
            if (!mine || !Synthesize) return;
            // As Windows would send it: repeat count 1, the scan code, the extended flag, previous state and transition for a release.
            int lp = 1 | ((make & 0xFF) << 16) | (e0 ? 1 << 24 : 0) | (up ? (1 << 30) | (1 << 31) : 0);
            uint vkMsg = (uint)vkey;
            bool alt = (VkState[0x12] & 0x80) != 0;
            uint message = up ? (alt || vkey == 0x12 ? Win32.WmSysKeyUp : Win32.WmKeyUp) : (alt || vkey == 0x12 ? Win32.WmSysKeyDown : Win32.WmKeyDown);
            byte[] state;
            lock (Gate) state = (byte[])VkState.Clone();
            CouchMessages.Post(message, new IntPtr((int)vkMsg), new IntPtr(lp), state);
        }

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
            MouseEvent(Find(handle, true), buttons, data, dx, dy);
        }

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
            if (dx != 0 || dy != 0) CouchMessages.Post(Win32.WmMouseMove, new IntPtr(MouseKeys()), Win32.Lparam(x, y), null);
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
            string kind = mouse ? Text.CouchMouse : Text.CouchKeyboard;
            if (path.StartsWith("(", StringComparison.Ordinal)) return kind;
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
            int vid = path.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
            if (vid >= 0 && path.Length >= vid + 17) return kind + " " + path.Substring(vid + 4, 4) + ":" + path.Substring(vid + 13, 4);
            return kind;
        }
    }
}
