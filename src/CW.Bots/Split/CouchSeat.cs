using System;
using UnityEngine;

namespace CW.Bots.Split
{
    /// <summary>
    /// CW Kex's split screen runs a copy of the game for each player. In every copy the one local
    /// player plays with what CW Kex hands over: a gamepad (driven here, as for player one alone) or
    /// a keyboard and mouse (read by the game itself). CW Kex draws its own cursor in the other
    /// players' copies and holds the real one free, so whether play has the cursor held comes from
    /// CW Kex too. Each copy uses its player's own pad settings.
    /// </summary>
    internal static class CouchSeat
    {
        /// <summary>The player this copy plays for: 2 to 4 in a copy CW Kex started, else 1.</summary>
        internal static readonly int Player = ReadSeat();

        /// <summary>The device split screen gives this copy's player (0 keyboard and mouse, 1 to 4 a gamepad); -1 while it does not run.</summary>
        internal static int Device = -1;

        /// <summary>The game holds the cursor for play (as CW Kex keeps it while split screen runs).</summary>
        internal static bool LockedFlag;

        internal static bool Running { get { return Device >= 0; } }

        /// <summary>Play has the cursor held: what the game asked for, in this copy of the game.</summary>
        internal static bool Locked { get { return Running ? LockedFlag : Screen.lockCursor; } }

        private static int ReadSeat()
        {
            foreach (string a in Environment.GetCommandLineArgs())
            {
                int n;
                if (a.StartsWith("-kexseat=", StringComparison.OrdinalIgnoreCase) && int.TryParse(a.Substring(9), out n) && n >= 2 && n <= 4) return n;
            }
            return 1;
        }
    }
}
