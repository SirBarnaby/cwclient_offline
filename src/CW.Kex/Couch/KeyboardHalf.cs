using System;

namespace CW.Kex.Couch
{
    /// <summary>Which part of a keyboard a player plays with.</summary>
    internal enum Half
    {
        /// <summary>Not this player's keyboard.</summary>
        None,
        /// <summary>All of it.</summary>
        Whole,
        /// <summary>Everything but the arrows side: the game's own keys (WASD) as set on its CONTROLS tab.</summary>
        Wasd,
        /// <summary>The arrows side: the arrow keys, the keys around them and the number pad, standing for the game's keys.</summary>
        Arrows,
    }

    /// <summary>
    /// Two players on one keyboard: one plays on the game's own keys (WASD), the other on the arrows
    /// side, whose keys stand for the same actions (arrows move, Enter jumps, right Ctrl crouches, and
    /// so on). Works in KeyCode numbers only (no engine types), so it is tested on its own.
    /// </summary>
    internal static class KeyboardHalf
    {
        private const string ArrowsTag = "|arrows", WasdTag = "|wasd";

        /// <summary>"device" (whole), "device|wasd", "device|arrows".</summary>
        internal static string Spec(string id, Half half)
        {
            if (string.IsNullOrEmpty(id)) return string.Empty;
            return id + (half == Half.Arrows ? ArrowsTag : half == Half.Wasd ? WasdTag : string.Empty);
        }

        /// <summary>The device of a saved keyboard and the part of it that is meant.</summary>
        internal static string Device(string spec, out Half half)
        {
            half = Half.None;
            if (string.IsNullOrEmpty(spec)) return string.Empty;
            if (spec.EndsWith(ArrowsTag, StringComparison.OrdinalIgnoreCase)) { half = Half.Arrows; return spec.Substring(0, spec.Length - ArrowsTag.Length); }
            if (spec.EndsWith(WasdTag, StringComparison.OrdinalIgnoreCase)) { half = Half.Wasd; return spec.Substring(0, spec.Length - WasdTag.Length); }
            half = Half.Whole;
            return spec;
        }

        internal static string Device(string spec) { Half h; return Device(spec, out h); }

        /// <summary>The part of the keyboard a player plays with when another player has <paramref name="other"/> of it.</summary>
        internal static Half Rest(Half other)
        {
            switch (other)
            {
                case Half.Arrows: return Half.Wasd;
                case Half.Wasd: return Half.Arrows;
                case Half.Whole: return Half.None;
                default: return Half.Whole;
            }
        }

        /// <summary>The key (a KeyCode number) is on the arrows side, which goes to the arrows player when a keyboard is shared.</summary>
        internal static bool OnArrowsSide(int key)
        {
            switch (key)
            {
                case K.Backspace: case K.Return: case K.Quote: case K.Period: case K.Slash: case K.Semicolon:
                case K.LeftBracket: case K.Backslash: case K.RightBracket: case K.Delete:
                case K.Numlock: case K.RightShift: case K.RightControl: case K.RightAlt:
                    return true;
                default:
                    return (key >= K.Keypad0 && key <= K.KeypadEquals) || (key >= K.UpArrow && key <= K.PageDown);
            }
        }

        /// <summary>The player has <paramref name="half"/> of the keyboard: the key plays for them.</summary>
        internal static bool Plays(Half half, int key)
        {
            switch (half)
            {
                case Half.Whole: return true;
                case Half.Wasd: return !OnArrowsSide(key);
                case Half.Arrows: return OnArrowsSide(key);
                default: return false;
            }
        }

        /// <summary>
        /// What an arrows-side key does, as the name of the game's own key setting (UserBinds) it stands
        /// for, or "escape" for the game's menu; null for a key with no job (Num Lock) or one that looks around.
        /// </summary>
        internal static string Action(int key)
        {
            switch (key)
            {
                case K.UpArrow: return "up";
                case K.DownArrow: return "down";
                case K.LeftArrow: return "left";
                case K.RightArrow: return "right";
                case K.RightControl: return "sit";
                case K.RightShift: return "walk";
                case K.Return: case K.KeypadEnter: return "jump";
                case K.RightAlt: case K.Keypad0: return "fire";
                case K.KeypadPeriod: return "aim";
                case K.Slash: case K.Delete: case K.Keypad5: return "reload";
                case K.Period: case K.End: return "interaction";
                case K.Semicolon: case K.PageDown: case K.KeypadPlus: return "grenade";
                case K.Quote: case K.KeypadMinus: return "knife";
                case K.LeftBracket: case K.Keypad1: return "pistol";
                case K.RightBracket: case K.Keypad3: return "weapon";
                case K.Backslash: case K.Keypad7: return "support";
                case K.Keypad9: return "mortar";
                case K.Home: case K.KeypadMultiply: return "burst";
                case K.Insert: case K.KeypadDivide: return "statistics";
                case K.PageUp: return "toggle";
                case K.Backspace: return "escape";
                default: return null;
            }
        }

        /// <summary>The number pad's 8, 2, 4 and 6 look around for an arrows player (for one without a mouse of their own).</summary>
        internal static bool Look(int key, out int x, out int y)
        {
            x = y = 0;
            switch (key)
            {
                case K.Keypad8: y = -1; return true;
                case K.Keypad2: y = 1; return true;
                case K.Keypad4: x = -1; return true;
                case K.Keypad6: x = 1; return true;
                default: return false;
            }
        }

        /// <summary>The Windows key a game key is told to the game's window as (0: none, such as a mouse button).</summary>
        internal static int VirtualKey(int key)
        {
            if (key >= K.A && key <= K.A + 25) return 0x41 + (key - K.A);
            if (key >= K.Alpha0 && key <= K.Alpha0 + 9) return key;
            if (key >= K.F1 && key <= K.F1 + 11) return 0x70 + (key - K.F1);
            switch (key)
            {
                case K.Backspace: return 0x08;
                case K.Tab: return 0x09;
                case K.Return: return 0x0D;
                case K.Escape: return 0x1B;
                case K.Space: return 0x20;
                case K.LeftShift: return 0x10;
                case K.LeftControl: return 0x11;
                case K.LeftAlt: return 0x12;
                default: return 0;
            }
        }

        /// <summary>The engine's KeyCode numbers used here (CW.Bots.Core.RawKeyMap has the rest).</summary>
        internal static class K
        {
            internal const int Backspace = 8, Tab = 9, Return = 13, Escape = 27, Space = 32, Quote = 39, Period = 46, Slash = 47, Alpha0 = 48,
                Semicolon = 59, LeftBracket = 91, Backslash = 92, RightBracket = 93, A = 97, Delete = 127,
                Keypad0 = 256, Keypad1 = 257, Keypad2 = 258, Keypad3 = 259, Keypad4 = 260, Keypad5 = 261, Keypad6 = 262, Keypad7 = 263,
                Keypad8 = 264, Keypad9 = 265, KeypadPeriod = 266, KeypadDivide = 267, KeypadMultiply = 268, KeypadMinus = 269, KeypadPlus = 270,
                KeypadEnter = 271, KeypadEquals = 272, UpArrow = 273, DownArrow = 274, RightArrow = 275, LeftArrow = 276, Insert = 277,
                Home = 278, End = 279, PageUp = 280, PageDown = 281, F1 = 282, Numlock = 300, RightShift = 303, LeftShift = 304,
                RightControl = 305, LeftControl = 306, RightAlt = 307, LeftAlt = 308, Mouse0 = 323, Mouse4 = 327;
        }
    }
}
