using System;
using System.Runtime.InteropServices;
using System.Text;

namespace CW.Kex.Couch
{
    /// <summary>The Windows calls split screen needs. The game is a 32-bit program, so the 32-bit forms are used.</summary>
    internal static class Win32
    {
        internal const int GwlStyle = -16, GwlExStyle = -20, GwlHwndParent = -8;
        internal const uint WsPopup = 0x80000000, WsVisible = 0x10000000, WsClipSiblings = 0x04000000, WsClipChildren = 0x02000000;
        internal const uint WsCaption = 0x00C00000, WsThickFrame = 0x00040000, WsSysMenu = 0x00080000, WsMinimizeBox = 0x00020000, WsMaximizeBox = 0x00010000;
        internal const uint WsExNoActivate = 0x08000000, WsExAppWindow = 0x00040000, WsExToolWindow = 0x00000080;
        internal const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoZOrder = 0x4, SwpNoActivate = 0x10, SwpFrameChanged = 0x20, SwpShowWindow = 0x40, SwpNoOwnerZOrder = 0x200, SwpAsyncWindowPos = 0x4000;
        internal static readonly IntPtr HwndTopMost = new IntPtr(-1), HwndNoTopMost = new IntPtr(-2), HwndTop = IntPtr.Zero;
        internal const int SwHide = 0, SwShowNoActivate = 4;

        internal const uint WmNull = 0, WmSetFocus = 0x7, WmKillFocus = 0x8, WmActivate = 0x6, WmActivateApp = 0x1C, WmNcActivate = 0x86, WmMouseActivate = 0x21;
        internal const uint WmKeyDown = 0x100, WmKeyUp = 0x101, WmChar = 0x102, WmDeadChar = 0x103, WmSysKeyDown = 0x104, WmSysKeyUp = 0x105, WmSysChar = 0x106, WmUniChar = 0x109;
        internal const uint WmMouseMove = 0x200, WmLButtonDown = 0x201, WmLButtonUp = 0x202, WmLButtonDblClk = 0x203, WmRButtonDown = 0x204, WmRButtonUp = 0x205,
                            WmMButtonDown = 0x207, WmMButtonUp = 0x208, WmMouseWheel = 0x20A, WmXButtonDown = 0x20B, WmXButtonUp = 0x20C, WmMouseHWheel = 0x20E, WmMouseLeave = 0x2A3;
        internal const uint WmInput = 0xFF, WmQuit = 0x12;
        internal const int WhGetMessage = 3, PmRemove = 1;

        internal const uint RidInput = 0x10000003, RidiDeviceName = 0x20000007, RidevInputSink = 0x100, RidevRemove = 0x1;
        internal const int RimTypeMouse = 0, RimTypeKeyboard = 1;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect { public int Left, Top, Right, Bottom; public int Width { get { return Right - Left; } } public int Height { get { return Bottom - Top; } } }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Point { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MonitorInfo { public int cbSize; public Rect rcMonitor, rcWork; public uint dwFlags; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Msg { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct RawInputDevice { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }

        internal delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
        internal delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] internal static extern uint GetWindowLong(IntPtr wnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)] internal static extern uint SetWindowLong(IntPtr wnd, int index, uint value);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)] internal static extern IntPtr SetWindowLongPtr(IntPtr wnd, int index, IntPtr value);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] internal static extern IntPtr GetWindowLongPtr(IntPtr wnd, int index);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool SetWindowPos(IntPtr wnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr wnd, out Rect r);
        [DllImport("user32.dll")] internal static extern bool GetClientRect(IntPtr wnd, out Rect r);
        [DllImport("user32.dll")] internal static extern bool ClientToScreen(IntPtr wnd, ref Point p);
        [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr wnd);
        [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr wnd);
        [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr wnd);
        [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr wnd, int cmd);
        [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr wnd);
        [DllImport("user32.dll")] internal static extern IntPtr MonitorFromWindow(IntPtr wnd, uint flags);
        [DllImport("user32.dll")] internal static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] internal static extern bool ClipCursor(ref Rect r);
        [DllImport("user32.dll", EntryPoint = "ClipCursor")] internal static extern bool UnclipCursor(IntPtr none);
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Point p);
        [DllImport("user32.dll")] internal static extern bool PostMessageW(IntPtr wnd, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] internal static extern bool PostThreadMessageW(uint thread, uint msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", SetLastError = true)] internal static extern IntPtr SetWindowsHookExW(int id, HookProc proc, IntPtr module, uint thread);
        [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] internal static extern uint GetRawInputData(IntPtr rawInput, uint command, IntPtr data, ref uint size, uint headerSize);
        [DllImport("user32.dll")] internal static extern uint GetRawInputDeviceInfoW(IntPtr device, uint command, IntPtr data, ref uint size);
        [DllImport("user32.dll", SetLastError = true)] internal static extern bool RegisterRawInputDevices([In] RawInputDevice[] devices, uint count, uint size);
        [DllImport("user32.dll")] internal static extern uint GetRegisteredRawInputDevices([Out] RawInputDevice[] devices, ref uint count, uint size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr CreateWindowExW(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr module, IntPtr param);
        [DllImport("user32.dll")] internal static extern bool DestroyWindow(IntPtr window);
        [DllImport("user32.dll")] internal static extern int GetMessageW(out Msg msg, IntPtr window, uint min, uint max);
        [DllImport("user32.dll")] internal static extern IntPtr DispatchMessageW(ref Msg msg);
        [DllImport("user32.dll")] internal static extern bool SetKeyboardState(byte[] state);
        [DllImport("user32.dll")] internal static extern uint MapVirtualKeyW(uint code, uint mapType);
        [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr wnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetClassNameW(IntPtr wnd, StringBuilder name, int max);
        [DllImport("user32.dll")] internal static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] internal static extern bool SystemParametersInfoW(uint action, uint param, ref int value, uint winIni);
        [DllImport("kernel32.dll")] internal static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll")] internal static extern IntPtr GetConsoleWindow();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] internal static extern IntPtr GetModuleHandleW(string name);

        // A HID device's own name ("USB Keyboard"), for the Players page.
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll")] internal static extern bool CloseHandle(IntPtr handle);
        [DllImport("hid.dll")] internal static extern bool HidD_GetProductString(IntPtr device, byte[] buffer, int length);
        [DllImport("hid.dll")] internal static extern bool HidD_GetManufacturerString(IntPtr device, byte[] buffer, int length);

        internal static IntPtr Lparam(int x, int y) { return new IntPtr((y << 16) | (x & 0xFFFF)); }

        /// <summary>The rectangle of the monitor a window is mostly on (the primary one when it is nowhere).</summary>
        internal static Rect MonitorOf(IntPtr wnd)
        {
            var info = new MonitorInfo { cbSize = Marshal.SizeOf(typeof(MonitorInfo)) };
            IntPtr mon = MonitorFromWindow(wnd, 1 /* MONITOR_DEFAULTTOPRIMARY */);
            if (mon != IntPtr.Zero && GetMonitorInfoW(mon, ref info)) return info.rcMonitor;
            return new Rect { Left = 0, Top = 0, Right = GetSystemMetrics(0), Bottom = GetSystemMetrics(1) };
        }

        /// <summary>The game's own window: Unity's window class in this process (not the log console).</summary>
        internal static IntPtr GameWindow()
        {
            uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            IntPtr found = IntPtr.Zero;
            var name = new StringBuilder(64);
            EnumWindowsProc visit = (h, _) =>
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (pid != me) return true;
                name.Length = 0;
                GetClassNameW(h, name, name.Capacity);
                string cls = name.ToString();
                if (cls.IndexOf("Unity", StringComparison.OrdinalIgnoreCase) < 0) return true;
                found = h;
                return false;
            };
            EnumWindows(visit, IntPtr.Zero);
            GC.KeepAlive(visit);
            return found;
        }
    }
}
