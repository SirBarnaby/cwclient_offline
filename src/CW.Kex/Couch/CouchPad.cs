using System;
using System.Runtime.InteropServices;

namespace CW.Kex.Couch
{
    /// <summary>Xbox-style gamepads through XInput, for the menus (the soldier itself is played through CW Bots' gamepad controls).</summary>
    internal static class CouchPad
    {
        internal const int DUp = 0x1, DDown = 0x2, DLeft = 0x4, DRight = 0x8, Start = 0x10, Back = 0x20,
                           LStick = 0x40, RStick = 0x80, LB = 0x100, RB = 0x200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

        internal struct State
        {
            internal bool Connected;
            internal int Buttons;
            internal float LX, LY, RX, RY, LT, RT;

            internal bool Held(int b) { return (Buttons & b) != 0; }
            internal bool Pressed(int b, State before) { return (Buttons & b) != 0 && (before.Buttons & b) == 0; }
            internal bool Released(int b, State before) { return (Buttons & b) == 0 && (before.Buttons & b) != 0; }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Raw
        {
            public uint packet;
            public ushort buttons;
            public byte lt, rt;
            public short lx, ly, rx, ry;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] private static extern uint Get14(uint index, out Raw s);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] private static extern uint Get910(uint index, out Raw s);
        [DllImport("xinput1_3.dll", EntryPoint = "XInputGetState")] private static extern uint Get13(uint index, out Raw s);

        private static int _library;
        private static readonly int[] RetryAt = new int[4];
        private static readonly bool[] Missing = new bool[4];

        internal static State Read(int index)
        {
            var st = new State();
            if (index < 0 || index > 3 || _library > 2 || CouchRaw.TestLeftOut == "pads") return st;
            int now = Environment.TickCount;
            // An empty slot is slow to ask, so it is asked once a second.
            if (Missing[index] && now - RetryAt[index] < 0) return st;
            Raw r;
            if (!Get(index, out r))
            {
                Missing[index] = true;
                RetryAt[index] = now + 1000;
                return st;
            }
            Missing[index] = false;
            st.Connected = true;
            st.Buttons = r.buttons;
            Stick(r.lx, r.ly, 0.24f, out st.LX, out st.LY);
            Stick(r.rx, r.ry, 0.265f, out st.RX, out st.RY);
            st.LT = r.lt <= 30 ? 0f : (r.lt - 30) / 225f;
            st.RT = r.rt <= 30 ? 0f : (r.rt - 30) / 225f;
            return st;
        }

        private static void Stick(short rx, short ry, float dead, out float x, out float y)
        {
            float fx = Math.Max(-1f, Math.Min(1f, rx / 32767f)), fy = Math.Max(-1f, Math.Min(1f, ry / 32767f));
            float m = (float)Math.Sqrt(fx * fx + fy * fy);
            if (m <= dead) { x = 0f; y = 0f; return; }
            float s = (Math.Min(m, 1f) - dead) / (1f - dead);
            x = fx / m * s;
            y = fy / m * s;
        }

        private static bool Get(int index, out Raw r)
        {
            r = new Raw();
            for (int tries = 0; tries < 3; tries++)
            {
                try
                {
                    switch (_library)
                    {
                        case 0: return Get14((uint)index, out r) == 0;
                        case 1: return Get910((uint)index, out r) == 0;
                        case 2: return Get13((uint)index, out r) == 0;
                        default: return false;
                    }
                }
                catch (DllNotFoundException) { _library++; }
                catch (EntryPointNotFoundException) { _library++; }
            }
            return false;
        }
    }
}
