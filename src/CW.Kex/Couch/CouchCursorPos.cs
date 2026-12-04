using System;
using System.Runtime.InteropServices;

namespace CW.Kex.Couch
{
    /// <summary>
    /// Where the engine thinks the mouse is, while split screen runs. Every frame the engine asks
    /// Windows for the PC's one real cursor (GetCursorPos) and takes that as the mouse for its menus:
    /// hovers, clicks and drags in OnGUI all go by it. In split screen that cursor belongs to nobody
    /// (it is held on one spot of the window in front), so the engine's question is answered with this
    /// copy's own player's cursor instead. The answer is put in the game's own import of
    /// GetCursorPos, so only the engine is affected; Windows and every other program are not.
    /// </summary>
    internal static class CouchCursorPos
    {
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetCursorPosFn(IntPtr point);

        private static GetCursorPosFn _keep;
        private static IntPtr _slot, _original;

        /// <summary>Engine questions answered with this player's cursor (for the log and tests).</summary>
        internal static int Answered;

        internal static bool Installed { get { return _slot != IntPtr.Zero; } }

        internal static void Install()
        {
            if (_slot != IntPtr.Zero) return;
            try
            {
                IntPtr slot = ImportSlot(Win32.GetModuleHandleW(null), "user32.dll", "GetCursorPos");
                if (slot == IntPtr.Zero)
                {
                    Plugin.Log.LogWarning("split screen: the engine's cursor question was not found; menus follow the PC's own cursor");
                    return;
                }
                _keep = Answer;
                IntPtr ours = Marshal.GetFunctionPointerForDelegate(_keep);
                uint old;
                if (!VirtualProtect(slot, new UIntPtr((uint)IntPtr.Size), PageReadWrite, out old))
                {
                    Plugin.Log.LogWarning("split screen: the engine's cursor question cannot be answered (error " + Marshal.GetLastWin32Error() + ")");
                    return;
                }
                _original = Marshal.ReadIntPtr(slot);
                Marshal.WriteIntPtr(slot, ours);
                VirtualProtect(slot, new UIntPtr((uint)IntPtr.Size), old, out old);
                _slot = slot;
                Plugin.Log.LogInfo("split screen: the engine's menus follow this player's own cursor");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("split screen: the engine's cursor question: " + e.Message);
            }
        }

        internal static void Remove()
        {
            if (_slot == IntPtr.Zero) return;
            try
            {
                uint old;
                if (VirtualProtect(_slot, new UIntPtr((uint)IntPtr.Size), PageReadWrite, out old))
                {
                    Marshal.WriteIntPtr(_slot, _original);
                    VirtualProtect(_slot, new UIntPtr((uint)IntPtr.Size), old, out old);
                    _slot = IntPtr.Zero;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("split screen: putting back the engine's cursor question: " + e.Message);
            }
        }

        /// <summary>Called by the engine (on its own thread) in place of Windows' GetCursorPos.</summary>
        private static int Answer(IntPtr point)
        {
            try
            {
                IntPtr window = CouchMessages.Window;
                if (point != IntPtr.Zero && window != IntPtr.Zero && CouchInput.VirtualCursor)
                {
                    var p = new Win32.Point { X = CouchRaw.CursorX, Y = CouchRaw.CursorY };
                    if (Win32.ClientToScreen(window, ref p))
                    {
                        Marshal.WriteInt32(point, 0, p.X);
                        Marshal.WriteInt32(point, 4, p.Y);
                        Answered++;
                        return 1;
                    }
                }
            }
            catch (Exception)
            {
                // Never let anything out into the engine.
            }
            return RealGetCursorPos(point);
        }

        /// <summary>The address in <paramref name="module"/>'s import table that holds <paramref name="dll"/>!<paramref name="name"/>.</summary>
        private static IntPtr ImportSlot(IntPtr module, string dll, string name)
        {
            if (module == IntPtr.Zero) return IntPtr.Zero;
            int pe = Marshal.ReadInt32(module, 0x3C);
            if (Marshal.ReadInt32(module, pe) != 0x00004550) return IntPtr.Zero;
            int optional = pe + 24;
            bool wide = Marshal.ReadInt16(module, optional) == 0x20B;
            int imports = Marshal.ReadInt32(module, optional + (wide ? 120 : 104));
            if (imports == 0) return IntPtr.Zero;
            int thunk = wide ? 8 : 4;
            for (int d = imports; ; d += 20)
            {
                int names = Marshal.ReadInt32(module, d), dllName = Marshal.ReadInt32(module, d + 12), slots = Marshal.ReadInt32(module, d + 16);
                if (dllName == 0 && slots == 0) return IntPtr.Zero;
                if (!string.Equals(Marshal.PtrToStringAnsi(Add(module, dllName)), dll, StringComparison.OrdinalIgnoreCase)) continue;
                int list = names != 0 ? names : slots;
                for (int i = 0; ; i++)
                {
                    long entry = wide ? Marshal.ReadInt64(module, list + i * thunk) : (uint)Marshal.ReadInt32(module, list + i * thunk);
                    if (entry == 0) break;
                    bool byOrdinal = wide ? entry < 0 : (entry & 0x80000000L) != 0;
                    if (byOrdinal) continue;
                    if (Marshal.PtrToStringAnsi(Add(module, (int)(entry & 0x7FFFFFFF) + 2)) == name) return Add(module, slots + i * thunk);
                }
            }
        }

        private static IntPtr Add(IntPtr p, int offset) { return new IntPtr(p.ToInt64() + offset); }

        private const uint PageReadWrite = 0x04;

        [DllImport("user32.dll", EntryPoint = "GetCursorPos")] private static extern int RealGetCursorPos(IntPtr point);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint protect, out uint old);
    }
}
