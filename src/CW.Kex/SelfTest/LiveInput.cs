using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace CW.Kex.SelfTest
{
    /// <summary>
    /// The live self-test's hands and eyes on the PC's real desktop: keys and mouse sent through
    /// Windows exactly as a keyboard or mouse would send them (each made-up player's marked so
    /// split screen can tell them apart, <see cref="Couch.CouchRaw.TestDevices"/>), pictures of the
    /// whole screen as a person sees it, and a watch for a person using the PC meanwhile (the test
    /// then stops at once and gives the PC back).
    /// </summary>
    internal static class LiveInput
    {
        // ------------------------------------------------------------------ sending input

        private const uint InputMouse = 0, InputKeyboard = 1;
        internal const uint Move = 0x1, LeftDown = 0x2, LeftUp = 0x4, RightDown = 0x8, RightUp = 0x10, Wheel = 0x800;
        private const uint KeyUp = 0x2;

        /// <summary>The extra information that marks input as made-up player <paramref name="player"/>'s (player one's too: it then counts as one more of the PC's own devices).</summary>
        private static IntPtr Tag(int player) { return new IntPtr(Couch.CouchRaw.TestTag | player); }

        /// <summary>Mouse travel, buttons or wheel of player <paramref name="player"/>'s mouse.</summary>
        internal static bool Mouse(int player, int dx, int dy, uint flags, int wheel = 0)
        {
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
            if (!Allowed()) return false;
            int size = IntPtr.Size == 4 ? 28 : 40, u = IntPtr.Size == 4 ? 4 : 8;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                for (int i = 0; i < size; i += 4) Marshal.WriteInt32(buf, i, 0);
                Marshal.WriteInt32(buf, 0, (int)InputKeyboard);
                Marshal.WriteInt16(buf, u, (short)vk);
                Marshal.WriteInt16(buf, u + 2, (short)MapVirtualKeyW((uint)vk, 0));
                Marshal.WriteInt32(buf, u + 4, (int)(up ? KeyUp : 0));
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

        // ------------------------------------------------------------------ pictures of the desktop

        /// <summary>
        /// Saves the screen area <paramref name="area"/> as a .bmp of width <paramref name="width"/>
        /// (what a person sees: every window, the game's own cursors; not the Windows cursor).
        /// </summary>
        internal static string Desktop(string file, Couch.Win32.Rect area, int width, Action<string> say = null)
        {
            if (say == null) say = delegate { };
            IntPtr screen = GetDC(IntPtr.Zero), dc = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                int w = Math.Max(16, Math.Min(width, area.Width)), h = Math.Max(16, (int)((long)area.Height * w / Math.Max(1, area.Width)));
                say("desktop picture: screen dc " + screen + ", " + w + "x" + h + " from " + area.Left + "," + area.Top + " " + area.Width + "x" + area.Height);
                dc = CreateCompatibleDC(screen);
                bmp = CreateCompatibleBitmap(screen, w, h);
                old = SelectObject(dc, bmp);
                SetStretchBltMode(dc, 4 /* HALFTONE */);
                SetBrushOrgEx(dc, 0, 0, IntPtr.Zero);
                say("desktop picture: dc " + dc + ", bitmap " + bmp + "; copying");
                if (!StretchBlt(dc, 0, 0, w, h, screen, area.Left, area.Top, area.Width, area.Height, 0x00CC0020 | 0x40000000 /* SRCCOPY | CAPTUREBLT */))
                    return "copy failed (error " + Marshal.GetLastWin32Error() + ")";
                int stride = (w * 3 + 3) & ~3;
                var pixels = new byte[stride * h];
                var header = new byte[40];
                BitConverter.GetBytes(40).CopyTo(header, 0);
                BitConverter.GetBytes(w).CopyTo(header, 4);
                BitConverter.GetBytes(h).CopyTo(header, 8);
                BitConverter.GetBytes((short)1).CopyTo(header, 12);
                BitConverter.GetBytes((short)24).CopyTo(header, 14);
                SelectObject(dc, old);
                old = IntPtr.Zero;
                say("desktop picture: copied; reading " + pixels.Length + " bytes");
                if (GetDIBits(dc, bmp, 0, (uint)h, pixels, header, 0) == 0) return "read failed";
                say("desktop picture: read; writing");
                using (var f = new FileStream(file, FileMode.Create, FileAccess.Write))
                {
                    var bw = new BinaryWriter(f);
                    bw.Write((byte)'B'); bw.Write((byte)'M');
                    bw.Write(14 + 40 + pixels.Length);
                    bw.Write(0);
                    bw.Write(14 + 40);
                    bw.Write(header);
                    bw.Write(pixels);
                    bw.Flush();
                }
                return null;
            }
            catch (Exception e) { return e.GetType().Name + ": " + e.Message; }
            finally
            {
                if (old != IntPtr.Zero) SelectObject(dc, old);
                if (bmp != IntPtr.Zero) DeleteObject(bmp);
                if (dc != IntPtr.Zero) DeleteDC(dc);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        private static Thread _film;
        private static volatile bool _filming;

        /// <summary>Films the area at about three pictures a second into <paramref name="folder"/> (film-NNNN.bmp) until <see cref="StopFilm"/>.</summary>
        internal static void Film(string folder, Couch.Win32.Rect area, int width)
        {
            if (_film != null) return;
            Directory.CreateDirectory(folder);
            _filming = true;
            int n = Directory.GetFiles(folder, "film-*.bmp").Length;
            _film = new Thread(() =>
            {
                var clock = Stopwatch.StartNew();
                long next = 0;
                while (_filming)
                {
                    if (clock.ElapsedMilliseconds < next) { Thread.Sleep(10); continue; }
                    next = clock.ElapsedMilliseconds + 330;
                    Desktop(Path.Combine(folder, "film-" + (n++).ToString("D4") + ".bmp"), area, width);
                }
            }) { IsBackground = true, Name = "CW Kex live test: film", Priority = ThreadPriority.BelowNormal };
            _film.Start();
        }

        internal static void StopFilm()
        {
            _filming = false;
            if (_film != null) _film.Join(2000);
            _film = null;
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
        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr w);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr w, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
        [DllImport("gdi32.dll", SetLastError = true)] private static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
        [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, [Out] byte[] bits, byte[] info, uint usage);
    }
}
