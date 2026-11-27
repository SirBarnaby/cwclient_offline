namespace CW.Bots.Core
{
    /// <summary>
    /// A key as Windows' raw input reports it (virtual key, scan code, the "extended" flag), as the
    /// number the game engine gives that key (its KeyCode). No engine types, so it is tested.
    /// </summary>
    public static class RawKeyMap
    {
        public const int None = 0, Backspace = 8, Tab = 9, Return = 13, Pause = 19, Escape = 27, Space = 32, Quote = 39, Comma = 44, Minus = 45,
            Period = 46, Slash = 47, Alpha0 = 48, Semicolon = 59, EqualsKey = 61, LeftBracket = 91, Backslash = 92, RightBracket = 93,
            BackQuote = 96, A = 97, Delete = 127, Keypad0 = 256, KeypadPeriod = 266, KeypadDivide = 267, KeypadMultiply = 268,
            KeypadMinus = 269, KeypadPlus = 270, KeypadEnter = 271, UpArrow = 273, DownArrow = 274, RightArrow = 275, LeftArrow = 276,
            Insert = 277, Home = 278, End = 279, PageUp = 280, PageDown = 281, F1 = 282, Numlock = 300, CapsLock = 301, ScrollLock = 302,
            RightShift = 303, LeftShift = 304, RightControl = 305, LeftControl = 306, RightAlt = 307, LeftAlt = 308;

        /// <summary>
        /// <paramref name="e0"/> is raw input's "extended key" flag: it tells the arrow block from the
        /// number pad, the right Ctrl and Alt from the left, and the number pad's Enter from the main one.
        /// The number pad's keys are the number pad's whether Num Lock is on or off.
        /// </summary>
        public static int ToKeyCode(int vkey, int make, bool e0)
        {
            if (vkey >= 0x41 && vkey <= 0x5A) return A + (vkey - 0x41);
            if (vkey >= 0x30 && vkey <= 0x39) return Alpha0 + (vkey - 0x30);
            if (vkey >= 0x60 && vkey <= 0x69) return Keypad0 + (vkey - 0x60);
            if (vkey >= 0x70 && vkey <= 0x7B) return F1 + (vkey - 0x70);
            switch (vkey)
            {
                case 0x08: return Backspace;
                case 0x09: return Tab;
                case 0x0D: return e0 ? KeypadEnter : Return;
                case 0x13: return Pause;
                case 0x14: return CapsLock;
                case 0x1B: return Escape;
                case 0x20: return Space;
                // Shift comes without the extended flag for both sides; the scan code tells them apart.
                case 0x10: return make == 0x36 ? RightShift : LeftShift;
                case 0xA0: return LeftShift;
                case 0xA1: return RightShift;
                case 0x11: return e0 ? RightControl : LeftControl;
                case 0xA2: return LeftControl;
                case 0xA3: return RightControl;
                case 0x12: return e0 ? RightAlt : LeftAlt;
                case 0xA4: return LeftAlt;
                case 0xA5: return RightAlt;
                // With Num Lock off the number pad sends these without the extended flag.
                case 0x21: return e0 ? PageUp : Keypad0 + 9;
                case 0x22: return e0 ? PageDown : Keypad0 + 3;
                case 0x23: return e0 ? End : Keypad0 + 1;
                case 0x24: return e0 ? Home : Keypad0 + 7;
                case 0x25: return e0 ? LeftArrow : Keypad0 + 4;
                case 0x26: return e0 ? UpArrow : Keypad0 + 8;
                case 0x27: return e0 ? RightArrow : Keypad0 + 6;
                case 0x28: return e0 ? DownArrow : Keypad0 + 2;
                case 0x0C: return Keypad0 + 5;
                case 0x2D: return e0 ? Insert : Keypad0;
                case 0x2E: return e0 ? Delete : KeypadPeriod;
                case 0x6A: return KeypadMultiply;
                case 0x6B: return KeypadPlus;
                case 0x6D: return KeypadMinus;
                case 0x6E: return KeypadPeriod;
                case 0x6F: return KeypadDivide;
                case 0x90: return Numlock;
                case 0x91: return ScrollLock;
                case 0xBA: return Semicolon;
                case 0xBB: return EqualsKey;
                case 0xBC: return Comma;
                case 0xBD: return Minus;
                case 0xBE: return Period;
                case 0xBF: return Slash;
                case 0xC0: return BackQuote;
                case 0xDB: return LeftBracket;
                case 0xDC: return Backslash;
                case 0xDD: return RightBracket;
                case 0xDE: return Quote;
                default: return None;
            }
        }
    }
}
