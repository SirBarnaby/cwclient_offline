using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

namespace CW.Bots.Split
{
    /// <summary>Where a player's keys and mouse travel come from.</summary>
    internal abstract class KeySource
    {
        /// <summary>Every keyboard and mouse on the PC as one, the way the game itself reads them.</summary>
        internal static readonly KeySource Unity = new UnityKeys();

        internal abstract bool Connected { get; }
        internal abstract bool Held(KeyCode key);
        internal abstract bool Down(KeyCode key);
        /// <summary>Mouse travel this frame, in the units of the game's own mouse axes (right and up are positive).</summary>
        internal abstract float MouseX { get; }
        internal abstract float MouseY { get; }
        internal abstract float Wheel { get; }

        private sealed class UnityKeys : KeySource
        {
            internal override bool Connected { get { return true; } }
            internal override bool Held(KeyCode key) { return key != KeyCode.None && Input.GetKey(key); }
            internal override bool Down(KeyCode key) { return key != KeyCode.None && Input.GetKeyDown(key); }
            internal override float MouseX { get { return Input.GetAxis("Mouse X"); } }
            internal override float MouseY { get { return Input.GetAxis("Mouse Y"); } }
            internal override float Wheel { get { return Input.GetAxis("Mouse ScrollWheel"); } }
        }
    }

    /// <summary>
    /// Several keyboards and mice on one PC, told apart. Windows and the game hand all keyboards
    /// over as one and all mice as one; Windows' raw input says which device each key and each bit
    /// of mouse travel came from. Keyboards are read by a small window of our own on its own
    /// thread. The game already takes raw input for mice (and only one window in a program can), so
    /// mice are read by looking at the game's own raw mouse messages as it fetches them.
    ///
    /// Devices are numbered in the order they are first used after the game starts: the keyboard
    /// that is typed on first is keyboard 1, the mouse that is clicked first is mouse 1 (clicked,
    /// not moved: a brushed touchpad should not take a number). Runs only while some player is set
    /// to a numbered keyboard and mouse.
    /// </summary>
    internal static class RawDevices
    {
        internal const int Max = 4;
        private const int Keys = 512;

        private sealed class Board
        {
            internal IntPtr Handle;
            internal readonly bool[] Held = new bool[Keys];
            internal readonly int[] Presses = new int[Keys], Seen = new int[Keys];
            internal readonly bool[] Down = new bool[Keys];
            internal volatile int LastUse;
        }

        private sealed class Mouse
        {
            internal IntPtr Handle;
            internal int Dx, Dy, Wheel;             // gathered since the last frame
            internal float X, Y, W;                 // this frame's, in the game's axis units
            internal readonly bool[] Held = new bool[7], Down = new bool[7];
            internal readonly int[] Presses = new int[7], Seen = new int[7];
            internal int LastUse;
        }

        private static readonly Board[] Boards = new Board[Max];
        private static readonly Mouse[] Mice = new Mouse[Max];
        private static readonly OneSet[] Sources = new OneSet[Max];
        private static volatile int _boards;
        private static int _mice;
        private static readonly object BoardGate = new object();

        private static bool _running, _broken;
        private static int _frame = -1;
        private static float _stopAt = -1f;
        private static Thread _thread;
        private static volatile uint _threadId;
        private static volatile bool _threadUp;
        private static IntPtr _hook = IntPtr.Zero, _buffer = IntPtr.Zero;
        private static HookProc _hookProc;
        // Lines for the log from the keyboard thread and the message hook, written out on the game's thread.
        private static readonly List<string> Said = new List<string>();
        private static volatile string _failure;
        private static int _allDx;
        private static float _scale = 0.1f;
        private static bool _scaled;

        /// <summary>Keyboards and mice told apart so far this session.</summary>
        internal static int Keyboards { get { return _boards; } }
        internal static int MouseCount { get { return _mice; } }
        internal static bool Running { get { return _running; } }

        /// <summary>Keyboard and mouse number <paramref name="number"/> (1 to 4) as one player's controls.</summary>
        internal static KeySource Source(int number)
        {
            int i = Mathf.Clamp(number, 1, Max) - 1;
            return Sources[i] ?? (Sources[i] = new OneSet(i));
        }

        /// <summary>"1100;1000": which keyboards, then which mice, were used in the last half second.</summary>
        internal static string Activity
        {
            get
            {
                int now = Environment.TickCount;
                var s = new char[Max * 2 + 1];
                for (int i = 0; i < Max; i++)
                {
                    Board b = Boards[i];
                    Mouse m = Mice[i];
                    s[i] = b != null && now - b.LastUse < 500 ? '1' : '0';
                    s[Max + 1 + i] = m != null && now - m.LastUse < 500 ? '1' : '0';
                }
                s[Max] = ';';
                return new string(s);
            }
        }

        /// <summary>Every frame. <paramref name="wanted"/>: some player is set to a numbered keyboard and mouse.</summary>
        internal static void Tick(bool wanted)
        {
            Tell();
            if (_broken)
            {
                if (_running) Stop();
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (wanted)
            {
                _stopAt = -1f;
                if (!_running) Start();
            }
            else if (_running)
            {
                // Not at once: a setting passing through another value on its way would lose the numbers.
                if (_stopAt < 0f) _stopAt = now + 20f;
                else if (now >= _stopAt) Stop();
            }
            if (_running) Latch();
        }

        /// <summary>Forgets which keyboard and mouse is which; the next ones used are number 1 again.</summary>
        internal static void Forget()
        {
            lock (BoardGate)
            {
                for (int i = 0; i < Max; i++) Boards[i] = null;
                _boards = 0;
            }
            for (int i = 0; i < Max; i++) Mice[i] = null;
            _mice = 0;
            if (_running) Say("keyboards and mice: numbers forgotten; the next ones used are number 1");
        }

        internal static void Shutdown()
        {
            if (_running) Stop();
        }

        internal static void Failed(Exception e)
        {
            if (_broken) return;
            _broken = true;
            Plugin.Log.LogError("keyboards and mice of their own switched off after an error: " + e);
            if (_running) Stop();
        }

        private static void Say(string line)
        {
            lock (Said) Said.Add(line);
        }

        private static void Tell()
        {
            string failure = _failure;
            if (failure != null)
            {
                _failure = null;
                _broken = true;
                Plugin.Log.LogError(failure);
            }
            if (Said.Count == 0) return;
            string[] lines;
            lock (Said)
            {
                lines = Said.ToArray();
                Said.Clear();
            }
            foreach (string line in lines) Plugin.Log.LogInfo(line);
        }

        private static void Start()
        {
            try
            {
                _buffer = Marshal.AllocHGlobal(BufferSize);
                _hookProc = OnMessage;
                _hook = SetWindowsHookExW(WhGetMessage, _hookProc, IntPtr.Zero, GetCurrentThreadId());
                if (_hook == IntPtr.Zero) throw new InvalidOperationException("the game's messages cannot be watched (error " + Marshal.GetLastWin32Error() + ")");
                _threadUp = false;
                _thread = new Thread(KeyboardLoop) { IsBackground = true, Name = "CW Bots keyboards" };
                _thread.Start();
                _running = true;
                Plugin.Log.LogInfo("keyboards and mice: telling them apart (the first keyboard typed on is keyboard 1, the first mouse clicked is mouse 1)");
            }
            catch (Exception e)
            {
                _broken = true;
                Plugin.Log.LogError("keyboards and mice cannot be told apart on this PC: " + e.Message);
                Stop();
            }
        }

        private static void Stop()
        {
            _running = false;
            _stopAt = -1f;
            try
            {
                if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
                if (_thread != null)
                {
                    if (_threadUp && _threadId != 0) PostThreadMessageW(_threadId, WmQuit, IntPtr.Zero, IntPtr.Zero);
                    _thread.Join(500);
                    _thread = null;
                }
                if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
                _buffer = IntPtr.Zero;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("keyboards and mice: stopping: " + e.Message);
            }
            Forget();
        }

        /// <summary>Once a frame: this frame's key presses and mouse travel are fixed for everyone who asks.</summary>
        private static void Latch()
        {
            if (!_running || _frame == Time.frameCount) return;
            _frame = Time.frameCount;

            // The game's own mouse axis against all raw travel this frame gives the size of one raw step.
            int all = _allDx;
            _allDx = 0;
            if (Screen.lockCursor && (all >= 8 || all <= -8))
            {
                float axis = Input.GetAxis("Mouse X");
                float per = axis / all;
                if (per > 0.002f && per < 5f)
                {
                    _scale = _scaled ? Mathf.Lerp(_scale, per, 0.2f) : per;
                    _scaled = true;
                }
            }

            for (int i = 0; i < Max; i++)
            {
                Board b = Boards[i];
                if (b != null)
                {
                    for (int k = 0; k < Keys; k++)
                    {
                        int p = b.Presses[k];
                        b.Down[k] = p != b.Seen[k];
                        b.Seen[k] = p;
                    }
                }
                Mouse m = Mice[i];
                if (m == null) continue;
                m.X = m.Dx * _scale;
                m.Y = -m.Dy * _scale;
                m.W = m.Wheel / 120f * 0.1f;
                m.Dx = m.Dy = m.Wheel = 0;
                for (int k = 0; k < 7; k++)
                {
                    m.Down[k] = m.Presses[k] != m.Seen[k];
                    m.Seen[k] = m.Presses[k];
                }
            }
        }

        private sealed class OneSet : KeySource
        {
            private readonly int _i;

            internal OneSet(int index) { _i = index; }

            internal override bool Connected { get { return Boards[_i] != null || Mice[_i] != null; } }

            internal override bool Held(KeyCode key)
            {
                Latch();
                int k = (int)key;
                if (k >= (int)KeyCode.Mouse0 && k <= (int)KeyCode.Mouse6)
                {
                    Mouse m = Mice[_i];
                    return m != null && m.Held[k - (int)KeyCode.Mouse0];
                }
                Board b = Boards[_i];
                return b != null && k > 0 && k < Keys && b.Held[k];
            }

            internal override bool Down(KeyCode key)
            {
                Latch();
                int k = (int)key;
                if (k >= (int)KeyCode.Mouse0 && k <= (int)KeyCode.Mouse6)
                {
                    Mouse m = Mice[_i];
                    return m != null && m.Down[k - (int)KeyCode.Mouse0];
                }
                Board b = Boards[_i];
                return b != null && k > 0 && k < Keys && b.Down[k];
            }

            internal override float MouseX { get { Latch(); Mouse m = Mice[_i]; return m == null ? 0f : m.X; } }
            internal override float MouseY { get { Latch(); Mouse m = Mice[_i]; return m == null ? 0f : m.Y; } }
            internal override float Wheel { get { Latch(); Mouse m = Mice[_i]; return m == null ? 0f : m.W; } }
        }

        // ------------------------------------------------------------------ mice: the game's own raw messages

        /// <summary>Runs on the game's thread for every message it fetches; only looks, never changes one.</summary>
        private static IntPtr OnMessage(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (code >= 0 && (wParam.ToInt32() & PmRemove) != 0 && lParam != IntPtr.Zero && _buffer != IntPtr.Zero
                    && Marshal.ReadInt32(lParam, IntPtr.Size) == WmInput)
                    MouseInput(Marshal.ReadIntPtr(lParam, IntPtr.Size * 3));
            }
            catch (Exception)
            {
                // Never let anything out into the game's message loop.
            }
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        private static void MouseInput(IntPtr rawInput)
        {
            uint size = BufferSize;
            uint got = GetRawInputData(rawInput, RidInput, _buffer, ref size, (uint)HeaderSize);
            if (got == uint.MaxValue || got < HeaderSize + 20 || Marshal.ReadInt32(_buffer, 0) != RimTypeMouse) return;
            IntPtr device = Marshal.ReadIntPtr(_buffer, 8);
            int d = HeaderSize;
            int flags = (ushort)Marshal.ReadInt16(_buffer, d);
            int buttons = (ushort)Marshal.ReadInt16(_buffer, d + 4);
            int data = Marshal.ReadInt16(_buffer, d + 6);
            // Absolute devices (a tablet, a remote desktop) report a place, not travel: not a player's mouse.
            bool relative = (flags & 1) == 0;
            int dx = relative ? Marshal.ReadInt32(_buffer, d + 12) : 0, dy = relative ? Marshal.ReadInt32(_buffer, d + 16) : 0;
            _allDx += dx;

            Mouse m = null;
            for (int i = 0; i < Max; i++)
                if (Mice[i] != null && Mice[i].Handle == device) { m = Mice[i]; break; }
            if (m == null)
            {
                // A mouse takes its number with its first click.
                if ((buttons & ButtonDowns) == 0 || _mice >= Max) return;
                m = new Mouse { Handle = device };
                Mice[_mice] = m;
                _mice++;
                Say("keyboards and mice: mouse " + _mice + " is " + Name(device));
            }
            m.Dx += dx;
            m.Dy += dy;
            if ((buttons & 0x400) != 0) m.Wheel += data;
            for (int b = 0; b < 5; b++)
            {
                if ((buttons & (1 << (b * 2))) != 0) { m.Held[b] = true; m.Presses[b]++; }
                if ((buttons & (2 << (b * 2))) != 0) m.Held[b] = false;
            }
            if (dx != 0 || dy != 0 || buttons != 0) m.LastUse = Environment.TickCount;
        }

        // ------------------------------------------------------------------ keyboards: a window of our own

        private static void KeyboardLoop()
        {
            IntPtr window = IntPtr.Zero, buffer = IntPtr.Zero;
            try
            {
                _threadId = GetCurrentThreadId();
                // A window nobody sees (a child of "message only"), of Windows' own plainest kind: raw
                // input needs a window to be sent to, and its messages are read in the loop below.
                window = CreateWindowExW(0, "STATIC", string.Empty, 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
                if (window == IntPtr.Zero) throw new InvalidOperationException("window (error " + Marshal.GetLastWin32Error() + ")");
                var want = new[] { new RawInputDevice { usUsagePage = 1, usUsage = 6, dwFlags = RidevInputSink, hwndTarget = window } };
                if (!RegisterRawInputDevices(want, 1, (uint)Marshal.SizeOf(typeof(RawInputDevice))))
                    throw new InvalidOperationException("raw keyboard input (error " + Marshal.GetLastWin32Error() + ")");
                buffer = Marshal.AllocHGlobal(BufferSize);
                _threadUp = true;

                Msg msg;
                while (GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0)
                {
                    if (msg.message == WmInput) KeyInput(msg.lParam, buffer);
                    DispatchMessageW(ref msg);
                }
            }
            catch (Exception e)
            {
                _failure = "keyboards cannot be told apart on this PC: " + e.Message;
            }
            finally
            {
                _threadUp = false;
                try
                {
                    if (window != IntPtr.Zero)
                    {
                        var drop = new[] { new RawInputDevice { usUsagePage = 1, usUsage = 6, dwFlags = RidevRemove, hwndTarget = IntPtr.Zero } };
                        RegisterRawInputDevices(drop, 1, (uint)Marshal.SizeOf(typeof(RawInputDevice)));
                        DestroyWindow(window);
                    }
                    if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
                }
                catch (Exception) { /* the process is going away or the window is already gone */ }
            }
        }

        private static void KeyInput(IntPtr rawInput, IntPtr buffer)
        {
            uint size = BufferSize;
            uint got = GetRawInputData(rawInput, RidInput, buffer, ref size, (uint)HeaderSize);
            if (got == uint.MaxValue || got < HeaderSize + 12 || Marshal.ReadInt32(buffer, 0) != RimTypeKeyboard) return;
            IntPtr device = Marshal.ReadIntPtr(buffer, 8);
            int d = HeaderSize;
            int make = (ushort)Marshal.ReadInt16(buffer, d), flags = (ushort)Marshal.ReadInt16(buffer, d + 2), vkey = (ushort)Marshal.ReadInt16(buffer, d + 6);
            bool up = (flags & 1) != 0;
            int key = Core.RawKeyMap.ToKeyCode(vkey, make, (flags & 2) != 0);
            if (key <= 0 || key >= Keys) return;

            Board b = null;
            for (int i = 0; i < Max; i++)
            {
                Board one = Boards[i];
                if (one != null && one.Handle == device) { b = one; break; }
            }
            if (b == null)
            {
                // A keyboard takes its number with its first key press.
                if (up) return;
                lock (BoardGate)
                {
                    if (_boards >= Max) return;
                    b = new Board { Handle = device };
                    Boards[_boards] = b;
                    _boards = _boards + 1;
                }
                Say("keyboards and mice: keyboard " + _boards + " is " + Name(device));
            }
            if (up) b.Held[key] = false;
            else
            {
                if (!b.Held[key]) b.Presses[key]++;
                b.Held[key] = true;
            }
            b.LastUse = Environment.TickCount;
        }

        /// <summary>A short name for the log: the maker and model numbers out of Windows' device path.</summary>
        private static string Name(IntPtr device)
        {
            if (device == IntPtr.Zero) return "one Windows does not name (a touchpad or an on-screen one)";
            IntPtr text = IntPtr.Zero;
            try
            {
                uint chars = 0;
                GetRawInputDeviceInfoW(device, RidiDeviceName, IntPtr.Zero, ref chars);
                if (chars == 0 || chars > 2048) return "a device with no name";
                text = Marshal.AllocHGlobal((int)(chars + 1) * 2);
                uint got = GetRawInputDeviceInfoW(device, RidiDeviceName, text, ref chars);
                if (got == uint.MaxValue || got == 0) return "a device with no name";
                string path = Marshal.PtrToStringUni(text) ?? string.Empty;
                int vid = path.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
                if (vid >= 0 && path.Length >= vid + 17) return path.Substring(vid, 17).Replace('&', ' ');
                return path.Length > 40 ? path.Substring(0, 40) : path;
            }
            catch (Exception) { return "a device with no name"; }
            finally { if (text != IntPtr.Zero) Marshal.FreeHGlobal(text); }
        }

        // ------------------------------------------------------------------ Windows

        private const int WhGetMessage = 3, PmRemove = 1, WmInput = 0x00FF, RimTypeMouse = 0, RimTypeKeyboard = 1, BufferSize = 256;
        private const uint WmQuit = 0x0012, RidInput = 0x10000003, RidiDeviceName = 0x20000007, RidevInputSink = 0x100, RidevRemove = 0x1;
        // Button 1 to 5 going down, in a raw mouse report's button flags.
        private const int ButtonDowns = 0x1 | 0x4 | 0x10 | 0x40 | 0x100;
        private static readonly int HeaderSize = 8 + IntPtr.Size * 2;

        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RawInputDevice
        {
            public ushort usUsagePage, usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Msg
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam, lParam;
            public uint time;
            public int x, y;
        }

        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookExW(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);
        [DllImport("user32.dll")] private static extern uint GetRawInputDeviceInfoW(IntPtr device, uint command, IntPtr data, ref uint size);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices([In] RawInputDevice[] devices, uint count, uint size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr module, IntPtr param);
        [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern int GetMessageW(out Msg msg, IntPtr window, uint min, uint max);
        [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref Msg msg);
        [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);
    }
}
