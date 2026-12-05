using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace CW.Kex.Couch
{
    /// <summary>
    /// The game window's key and mouse messages while split screen runs. Windows sends the keys of
    /// every keyboard to the window in front and moves one cursor for every mouse, so the messages
    /// Windows sends are held back here, and each copy of the game is handed the messages of its own
    /// player's keyboard and mouse instead (posted by <see cref="CouchRaw"/> and the gamepad cursor).
    /// The engine then draws hovers, clicks, typing and scrolling in its menus as it always does.
    /// A copy that is not in front is also kept believing it has the keyboard, or it would not
    /// listen to any of it.
    ///
    /// Runs as a hook on the game's own thread that sees every message as the engine takes it.
    /// </summary>
    internal static class CouchMessages
    {
        private struct Posted
        {
            internal uint Message;
            internal IntPtr WParam, LParam;
            internal byte[] Keys;
            internal bool Move;
            internal int At;
        }

        /// <summary>Ours on their way, oldest first.</summary>
        private static readonly List<Posted> Ours = new List<Posted>();
        /// <summary>A coalesced cursor move is waiting in the game's queue (since <see cref="_moveAt"/>).</summary>
        private static int _movePending, _moveAt;
        private static readonly object Gate = new object();
        private static IntPtr _hook, _window;
        /// <summary>Made once and kept for the life of the game: Windows holds on to it while hooked.</summary>
        private static readonly Win32.HookProc Proc = OnMessage;
        private static volatile bool _block, _keepFocus;
        private static int _held, _passed;

        internal static bool Hooked { get { return _hook != IntPtr.Zero; } }

        /// <summary>The game window whose messages are handed out (zero when not started).</summary>
        internal static IntPtr Window { get { return _window; } }

        /// <summary>Messages Windows sent and were held back, and ours let through, since the start (for the log).</summary>
        internal static string Counts { get { return _held + " held back, " + _passed + " of ours"; } }

        /// <summary>
        /// <paramref name="block"/>: only our own key and mouse messages reach the game.
        /// <paramref name="keepFocus"/>: the game is told it has the keyboard and never that it lost it.
        /// </summary>
        internal static void Start(IntPtr window, bool block, bool keepFocus)
        {
            _window = window;
            _block = block;
            _keepFocus = keepFocus;
            if (_hook == IntPtr.Zero)
            {
                _hook = Win32.SetWindowsHookExW(Win32.WhGetMessage, Proc, IntPtr.Zero, Win32.GetCurrentThreadId());
                if (_hook == IntPtr.Zero)
                {
                    Plugin.Log.LogError("split screen: the game's messages cannot be watched (error " + Marshal.GetLastWin32Error() + ")");
                    return;
                }
            }
            if (keepFocus) GiveFocus();
        }

        internal static void Stop()
        {
            _block = false;
            _keepFocus = false;
            if (_hook != IntPtr.Zero) Win32.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
            _window = IntPtr.Zero;
            lock (Gate) Ours.Clear();
            _movePending = 0;
        }

        /// <summary>Tells the engine its window is the active one with the keyboard (it never hears otherwise).</summary>
        internal static void GiveFocus()
        {
            if (_window == IntPtr.Zero) return;
            Win32.PostMessageW(_window, Win32.WmActivateApp, new IntPtr(1), IntPtr.Zero);
            Win32.PostMessageW(_window, Win32.WmActivate, new IntPtr(1), IntPtr.Zero);
            Win32.PostMessageW(_window, Win32.WmSetFocus, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>Hands the game a key or mouse message of its own player (any thread).</summary>
        internal static void Post(uint message, IntPtr wParam, IntPtr lParam, byte[] keys)
        {
            Post(message, wParam, lParam, keys, false);
        }

        private static bool Post(uint message, IntPtr wParam, IntPtr lParam, byte[] keys, bool move)
        {
            IntPtr w = _window;
            if (w == IntPtr.Zero || _hook == IntPtr.Zero) return false;
            var posted = new Posted { Message = message, WParam = wParam, LParam = lParam, Keys = keys, Move = move, At = Environment.TickCount };
            lock (Gate)
            {
                Ours.Add(posted);
                if (Ours.Count > 512) Ours.RemoveAt(0);
            }
            if (Win32.PostMessageW(w, message, wParam, lParam)) return true;
            // The queue is full: forget it again.
            lock (Gate)
            {
                int last = Ours.Count - 1;
                if (last >= 0 && Ours[last].At == posted.At && Ours[last].Message == message && Ours[last].LParam == lParam) Ours.RemoveAt(last);
            }
            return false;
        }

        /// <summary>
        /// The player's cursor moved: one move message waits in the game's queue at a time, and it
        /// carries where the cursor is when the game takes it (a mouse that reports a thousand times a
        /// second would otherwise fill the game's queue with moves it can only take one frame at a time).
        /// </summary>
        internal static void PostMove()
        {
            int now = Environment.TickCount;
            // A move that has waited a quarter of a second went missing: never let that freeze the cursor.
            if (Interlocked.CompareExchange(ref _movePending, 1, 0) != 0 && unchecked(now - _moveAt) < 250) return;
            _movePending = 1;
            _moveAt = now;
            if (!Post(Win32.WmMouseMove, new IntPtr(CouchRaw.MouseKeys()), Win32.Lparam(CouchRaw.CursorX, CouchRaw.CursorY), null, true)) _movePending = 0;
        }

        /// <summary>The wheel's message carries the cursor in screen coordinates, not the window's.</summary>
        internal static void PostWheel(int delta, int x, int y, int keys)
        {
            var p = new Win32.Point { X = x, Y = y };
            if (_window != IntPtr.Zero) Win32.ClientToScreen(_window, ref p);
            Post(Win32.WmMouseWheel, new IntPtr((delta << 16) | (keys & 0xFFFF)), Win32.Lparam(p.X, p.Y), null);
        }

        private static bool IsInput(uint m)
        {
            return (m >= Win32.WmKeyDown && m <= Win32.WmUniChar && m != Win32.WmSysKeyDown && m != Win32.WmSysKeyUp && m != Win32.WmSysChar)
                   || (m >= Win32.WmMouseMove && m <= Win32.WmMouseHWheel);
        }

        private static IntPtr OnMessage(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (code >= 0 && lParam != IntPtr.Zero) Look(lParam, (wParam.ToInt32() & Win32.PmRemove) != 0);
            }
            catch (Exception)
            {
                // Never let anything out into the game's message loop.
            }
            return Win32.CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        }

        private static readonly int MessageAt = IntPtr.Size, WParamAt = IntPtr.Size * 2, LParamAt = IntPtr.Size * 3;

        private static void Look(IntPtr msg, bool remove)
        {
            uint m = (uint)Marshal.ReadInt32(msg, MessageAt);
            if (_keepFocus)
            {
                bool losing = m == Win32.WmKillFocus
                              || (m == Win32.WmActivate && (Marshal.ReadIntPtr(msg, WParamAt).ToInt32() & 0xFFFF) == 0)
                              || (m == Win32.WmActivateApp && Marshal.ReadIntPtr(msg, WParamAt) == IntPtr.Zero)
                              || (m == Win32.WmNcActivate && Marshal.ReadIntPtr(msg, WParamAt) == IntPtr.Zero);
                if (losing)
                {
                    Marshal.WriteInt32(msg, MessageAt, (int)Win32.WmNull);
                    return;
                }
            }
            if (!IsInput(m)) return;
            // Characters come from the engine's own key-to-character step, and the keys held back
            // reach that step as nothing, so every character left is one of our own keys'.
            if (m == Win32.WmChar || m == Win32.WmDeadChar || m == Win32.WmUniChar) return;
            IntPtr w = Marshal.ReadIntPtr(msg, WParamAt), l = Marshal.ReadIntPtr(msg, LParamAt);
            Posted found = default(Posted);
            bool ours = false;
            lock (Gate)
            {
                // Ours come in the order posted, but the engine may take one kind of message before
                // another, so any of the waiting ones can be next. One that never came is let go.
                int now = Environment.TickCount;
                for (int i = 0; i < Ours.Count; i++)
                {
                    Posted p = Ours[i];
                    if (p.Message == m && p.WParam == w && p.LParam == l)
                    {
                        found = p;
                        ours = true;
                        if (remove) Ours.RemoveAt(i);
                        break;
                    }
                }
                while (Ours.Count > 0 && unchecked(now - Ours[0].At) > 2000) Ours.RemoveAt(0);
            }
            if (ours)
            {
                if (remove)
                {
                    _passed++;
                    if (found.Move)
                    {
                        // The cursor as it is now, not as it was when the move was posted.
                        Marshal.WriteIntPtr(msg, WParamAt, new IntPtr(CouchRaw.MouseKeys()));
                        Marshal.WriteIntPtr(msg, LParamAt, Win32.Lparam(CouchRaw.CursorX, CouchRaw.CursorY));
                        _movePending = 0;
                    }
                    // Shift, Ctrl, Alt and Caps Lock as they are on this player's keyboard, for the
                    // engine's own key-to-character step and its reading of the modifier keys.
                    if (found.Keys != null) Win32.SetKeyboardState(found.Keys);
                }
                return;
            }
            if (!_block) return;
            if (remove) _held++;
            Marshal.WriteInt32(msg, MessageAt, (int)Win32.WmNull);
        }
    }
}
