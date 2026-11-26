using System;
using System.Runtime.InteropServices;
using CW.Bots.Core;

namespace CW.Bots.Split
{
    /// <summary>One read of a gamepad: sticks and triggers with their dead zones out, and the buttons.</summary>
    internal struct Pad
    {
        internal const int DUp = 0x1, DDown = 0x2, DLeft = 0x4, DRight = 0x8, Start = 0x10, Back = 0x20,
                           LStick = 0x40, RStick = 0x80, LB = 0x100, RB = 0x200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

        internal bool Connected;
        internal float LX, LY, RX, RY, LT, RT;
        internal int Buttons;

        internal bool Held(int button) { return (Buttons & button) != 0; }

        /// <summary>Down now and not on the read before.</summary>
        internal bool Pressed(int button, Pad before) { return (Buttons & button) != 0 && (before.Buttons & button) == 0; }
    }

    /// <summary>
    /// Xbox-style gamepads through Windows' XInput. Whichever XInput library this Windows has is
    /// used (1.4 on Windows 8 and later, 9.1.0 everywhere, 1.3 with the DirectX runtime).
    /// </summary>
    internal static class XPad
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct State
        {
            public uint packet;
            public ushort buttons;
            public byte leftTrigger, rightTrigger;
            public short lx, ly, rx, ry;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")] private static extern uint Get14(uint index, out State state);
        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")] private static extern uint Get910(uint index, out State state);
        [DllImport("xinput1_3.dll", EntryPoint = "XInputGetState")] private static extern uint Get13(uint index, out State state);

        private const int None = 3;
        private static int _library;
        // A pad that is not plugged in is asked again once a second, not every frame: asking an empty slot is slow.
        private static readonly int[] RetryAt = new int[4];
        private static readonly bool[] Missing = new bool[4];

        /// <summary>False when no XInput library could be loaded at all.</summary>
        internal static bool Available { get { return _library != None; } }

        internal static Pad Read(int index)
        {
            var pad = new Pad();
            if (index < 0 || index > 3 || _library == None) return pad;
            int now = Environment.TickCount;
            if (Missing[index] && now - RetryAt[index] < 0) return pad;
            State s;
            if (!Get(index, out s))
            {
                Missing[index] = true;
                RetryAt[index] = now + 1000;
                return pad;
            }
            Missing[index] = false;
            pad.Connected = true;
            PadMath.Stick(s.lx, s.ly, PadMath.LeftDead, out pad.LX, out pad.LY);
            PadMath.Stick(s.rx, s.ry, PadMath.RightDead, out pad.RX, out pad.RY);
            pad.LT = PadMath.Trigger(s.leftTrigger);
            pad.RT = PadMath.Trigger(s.rightTrigger);
            pad.Buttons = s.buttons;
            return pad;
        }

        private static bool Get(int index, out State s)
        {
            s = new State();
            // The first library that loads is kept; a missing one is skipped for good.
            for (int tries = 0; tries < 3; tries++)
            {
                try
                {
                    switch (_library)
                    {
                        case 0: return Get14((uint)index, out s) == 0;
                        case 1: return Get910((uint)index, out s) == 0;
                        case 2: return Get13((uint)index, out s) == 0;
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
