using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace CW.Kex.SelfTest
{
    /// <summary>
    /// The live self-test's hands and eyes on the PC's real desktop: keys and mouse sent through
    /// Windows exactly as a keyboard or mouse would send them (each made-up player's marked so
    /// split screen can tell them apart, <see cref="Couch.CouchRaw.TestDevices"/>), and a watch for
    /// a person using the PC meanwhile (the test then stops at once and gives the PC back). Pictures
    /// come from each copy's own finished frame: a picture of the desktop shows the game's windows black.
    /// </summary>
    internal static class LiveInput
    {
        // ------------------------------------------------------------------ sending input

        private const uint InputMouse = 0, InputKeyboard = 1;
        internal const uint Move = 0x1, LeftDown = 0x2, LeftUp = 0x4, RightDown = 0x8, RightUp = 0x10, Wheel = 0x800;
        private const uint KeyUp = 0x2;

        /// <summary>The extra information that marks input as made-up player <paramref name="player"/>'s (player one's too: it then counts as one more of the PC's own devices).</summary>
        private static IntPtr Tag(int player) { return new IntPtr(Couch.CouchRaw.TestTag | player); }

        /// <summary>
        /// -kexheadless: the test runs on a desktop of its own while the PC is in use. Nothing goes
        /// through Windows: each made-up player's keys and mouse go straight into every copy's own
        /// reading of keyboards and mice (the copy then decides whose they are, as with real devices),
        /// player one's copy at once and the others through kex-selftest\input.txt.
        /// </summary>
        internal static readonly bool Headless = Array.IndexOf(Environment.GetCommandLineArgs(), "-kexheadless") >= 0;

        /// <summary>The file the other players' copies take headless input from.</summary>
        internal static string InputFile { get { return System.IO.Path.Combine(System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "kex-selftest"), "input.txt"); } }

        private static void Broadcast(string line)
        {
            Sent++;
            try { System.IO.File.AppendAllText(InputFile, line + "\n"); }
            catch (System.IO.IOException) { Refused = "input file busy"; }
            Couch.SeatTest.Play(line);
        }

        /// <summary>A Windows mouse event's buttons and wheel as raw input reports them.</summary>
        internal static int RawButtons(uint flags)
        {
            int b = 0;
            if ((flags & LeftDown) != 0) b |= 0x1;
            if ((flags & LeftUp) != 0) b |= 0x2;
            if ((flags & RightDown) != 0) b |= 0x4;
            if ((flags & RightUp) != 0) b |= 0x8;
            if ((flags & Wheel) != 0) b |= 0x400;
            return b;
        }

        /// <summary>Mouse travel, buttons or wheel of player <paramref name="player"/>'s mouse.</summary>
        internal static bool Mouse(int player, int dx, int dy, uint flags, int wheel = 0)
        {
            if (Headless) { Broadcast("m " + player + " " + dx + " " + dy + " " + RawButtons(flags) + " " + wheel); return true; }
            if (!Allowed()) return false;
            int size = IntPtr.Size == 4 ? 28 : 40, u = IntPtr.Size == 4 ? 4 : 8;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                for (int i = 0; i < size; i += 4) Marshal.WriteInt32(buf, i, 0);
                Marshal.WriteInt32(buf, 0, (int)InputMouse);
                Marshal.WriteInt32(buf, u, dx);
                Marshal.WriteInt32(buf, u + 4, dy);
                Marshal.WriteInt32(buf, u + 8, wheel);
                Marshal.WriteInt32(buf, u + 12, (int)flags);
                Marshal.WriteIntPtr(buf, u + 20, Tag(player));
                Sent++;
                return SendInput(1, buf, size) == 1;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>A key of player <paramref name="player"/>'s keyboard, down or up.</summary>
        internal static bool Key(int player, int vk, bool up)
        {
            if (Headless)
            {
                bool ext = (vk >= 0x21 && vk <= 0x2E) || vk == 0xA3 || vk == 0xA5;
                int make = (int)MapVirtualKeyW((uint)vk, 0);
                if (vk == 0xA1) make = 0x36;
                Broadcast("k " + player + " " + vk + " " + make + " " + (up ? 1 : 0) + " " + (ext ? 1 : 0));
                return true;
            }
            if (!Allowed()) return false;
            int size = IntPtr.Size == 4 ? 28 : 40, u = IntPtr.Size == 4 ? 4 : 8;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                for (int i = 0; i < size; i += 4) Marshal.WriteInt32(buf, i, 0);
                Marshal.WriteInt32(buf, 0, (int)InputKeyboard);
                Marshal.WriteInt16(buf, u, (short)vk);
                Marshal.WriteInt16(buf, u + 2, (short)MapVirtualKeyW((uint)vk, 0));
                // The arrow block, Insert to Page Down and the right Ctrl and Alt are "extended" keys.
                bool extended = (vk >= 0x21 && vk <= 0x2E) || vk == 0xA3 || vk == 0xA5;
                Marshal.WriteInt32(buf, u + 4, (int)((up ? KeyUp : 0) | (extended ? 1u : 0u)));
                Marshal.WriteIntPtr(buf, u + 12, Tag(player));
                Sent++;
                return SendInput(1, buf, size) == 1;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        /// <summary>Input sent so far.</summary>
        internal static int Sent;

        /// <summary>Why the last input was not sent (empty when it was).</summary>
        internal static string Refused = string.Empty;

        /// <summary>
        /// Input goes out only while a window of the game is in front (never into another program)
        /// and nobody has touched the PC since the test began.
        /// </summary>
        private static bool Allowed()
        {
            if (PersonActive) { Refused = "a person used the PC"; return false; }
            if (!GameInFront()) { Refused = "the game is not the window in front"; return false; }
            Refused = string.Empty;
            return true;
        }

        internal static bool GameInFront()
        {
            IntPtr f = GetForegroundWindow();
            if (f == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(f, out pid);
            if (pid == (uint)Process.GetCurrentProcess().Id) return true;
            return Couch.Host.Running && Couch.Host.IsCopyWindow(f);
        }

        /// <summary>Brings the game's window to the front (a program started in the background may not take it by itself).</summary>
        internal static bool BringToFront(IntPtr window)
        {
            if (window == IntPtr.Zero) return false;
            if (GetForegroundWindow() == window) return true;
            IntPtr f = GetForegroundWindow();
            uint pid;
            uint other = f != IntPtr.Zero ? GetWindowThreadProcessId(f, out pid) : 0, mine = GetCurrentThreadId();
            bool attached = other != 0 && other != mine && AttachThreadInput(mine, other, true);
            try
            {
                BringWindowToTop(window);
                SetForegroundWindow(window);
            }
            finally { if (attached) AttachThreadInput(mine, other, false); }
            return GetForegroundWindow() == window;
        }

        /// <summary>Puts the PC's real cursor on a point of the desktop (no input message of its own).</summary>
        internal static void CursorTo(int x, int y) { SetCursorPos(x, y); }

        internal static bool ClientToDesktop(IntPtr window, float x, float y, out int dx, out int dy)
        {
            var p = new Point { X = (int)Math.Round(x), Y = (int)Math.Round(y) };
            bool ok = ClientToScreen(window, ref p);
            dx = p.X;
            dy = p.Y;
            return ok;
        }

        // ------------------------------------------------------------------ a person at the PC

        private static Thread _watch;
        private static volatile uint _watchThread;
        private static HookProc _keys, _mice;
        private static volatile int _realAt, _real;
        private static int _since;

        /// <summary>A real key, click or mouse move (not one of the test's) since <see cref="WatchPerson"/>.</summary>
        internal static bool PersonActive { get { return _real > 0; } }

        internal static string PersonSaw = string.Empty;

        /// <summary>Starts watching for a person's own keys and mouse (all programs, only noted).</summary>
        internal static void WatchPerson()
        {
            if (_watch != null) return;
            _real = 0;
            _since = Environment.TickCount;
            _watch = new Thread(WatchLoop) { IsBackground = true, Name = "CW Kex live test: person watch" };
            _watch.Start();
        }

        internal static void StopWatching()
        {
            if (_watch == null) return;
            if (_watchThread != 0) PostThreadMessageW(_watchThread, 0x12, IntPtr.Zero, IntPtr.Zero);
            _watch.Join(500);
            _watch = null;
        }

        /// <summary>Milliseconds since the PC last had input of any kind (from Windows; includes the test's own).</summary>
        internal static int IdleMs()
        {
            var info = new LastInput { Size = 8 };
            if (!GetLastInputInfo(ref info)) return 0;
            return unchecked(Environment.TickCount - (int)info.Time);
        }

        private static void WatchLoop()
        {
            IntPtr hk = IntPtr.Zero, hm = IntPtr.Zero;
            try
            {
                _watchThread = GetCurrentThreadId();
                _keys = OnKey;
                _mice = OnMouse;
                IntPtr module = GetModuleHandleW(null);
                hk = SetWindowsHookExW(13, _keys, module, 0);
                hm = SetWindowsHookExW(14, _mice, module, 0);
                Msg msg;
                while (GetMessageW(out msg, IntPtr.Zero, 0, 0) > 0) { }
            }
            catch (Exception) { /* the test goes on without the watch; it says so */ }
            finally
            {
                if (hk != IntPtr.Zero) UnhookWindowsHookEx(hk);
                if (hm != IntPtr.Zero) UnhookWindowsHookEx(hm);
                _watchThread = 0;
            }
        }

        private static IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && (Marshal.ReadInt32(lParam, 8) & 0x10) == 0) Real("key " + Marshal.ReadInt32(lParam, 0));
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        private static IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
        {
            if (code >= 0 && (Marshal.ReadInt32(lParam, 12) & 0x1) == 0) Real("mouse message 0x" + wParam.ToInt32().ToString("x"));
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        private static void Real(string what)
        {
            _realAt = Environment.TickCount;
            if (_real++ == 0) PersonSaw = what + " " + (unchecked(_realAt - _since) / 1000) + " s into the test";
        }

        /// <summary>"on mains power" or "on battery, N%" (a laptop on battery runs slower: frame rates then say little).</summary>
        internal static string Power()
        {
            var b = new byte[12];
            if (!GetSystemPowerStatus(b)) return "power unknown";
            return b[0] == 1 ? "on mains power" : b[0] == 0 ? "on battery, " + b[2] + "%" : "power unknown";
        }

        [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus([Out] byte[] status);

        // ------------------------------------------------------------------ Windows

        private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Time; }
        [StructLayout(LayoutKind.Sequential)]
        private struct Msg
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam, lParam;
            public uint time;
            public int x, y;
        }

        [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, IntPtr inputs, int size);
        [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint type);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr w);
        [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr w);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr w, out uint pid);
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr w, ref Point p);
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput info);
        [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookExW(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern int GetMessageW(out Msg msg, IntPtr w, uint min, uint max);
        [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint msg, IntPtr w, IntPtr l);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string name);
    }
}
