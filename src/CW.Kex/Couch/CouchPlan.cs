namespace CW.Kex.Couch
{
    /// <summary>Who plays with what, as set on the Players page (BepInEx\config\com.cw.kex.cfg, [Split screen]).</summary>
    internal static class CouchPlan
    {
        /// <summary>Player N's keyboard, as <see cref="CouchRaw.Id"/> (settings saved by 1.11.0 may still hold the whole path).</summary>
        internal static string Keyboard(int player) { return Valid(player) ? CouchRaw.Id(KexConfig.CouchKeyboard[player - 1].Value) : string.Empty; }
        internal static string Mouse(int player) { return Valid(player) ? CouchRaw.Id(KexConfig.CouchMouse[player - 1].Value) : string.Empty; }
        internal static int Pad(int player) { return Valid(player) ? KexConfig.CouchPad[player - 1].Value : -1; }

        private static bool Valid(int player) { return player >= 1 && player <= 4; }

        internal static bool HasOwnKeyboard(int player) { return Keyboard(player).Length > 0 || Mouse(player).Length > 0; }

        /// <summary>Player <paramref name="player"/> has something to play with (player one always has the PC's keyboard and mouse).</summary>
        internal static bool HasControls(int player) { return player == 1 || Pad(player) >= 0 || HasOwnKeyboard(player); }

        /// <summary>A player other than player one plays on a keyboard or mouse of their own.</summary>
        internal static bool OthersOnKeyboards(int players)
        {
            for (int p = 2; p <= players; p++)
                if (Pad(p) < 0 && HasOwnKeyboard(p)) return true;
            return false;
        }

        /// <summary>The keyboards and mice players two to <paramref name="players"/> play with: player one's copy leaves them alone.</summary>
        internal static System.Collections.Generic.List<string> OthersDevices(int players)
        {
            var list = new System.Collections.Generic.List<string>();
            for (int p = 2; p <= players; p++)
            {
                if (Pad(p) >= 0) continue;
                if (Keyboard(p).Length > 0) list.Add(Keyboard(p));
                if (Mouse(p).Length > 0) list.Add(Mouse(p));
            }
            return list;
        }

        /// <summary>The device number CW Bots plays the soldier with: 1 to 4 a gamepad, 0 the keyboard and mouse.</summary>
        internal static int BotsDevice(int player) { int pad = Pad(player); return pad >= 0 ? pad + 1 : 0; }

        /// <summary>
        /// At start: devices saved as whole paths by 1.11.0 are saved again in the form that reads
        /// back unchanged (see <see cref="CouchRaw.Id"/>).
        /// </summary>
        internal static void TidySaved()
        {
            for (int p = 1; p <= 4; p++)
            {
                BepInEx.Configuration.ConfigEntry<string> k = KexConfig.CouchKeyboard[p - 1], m = KexConfig.CouchMouse[p - 1];
                if (k.Value != CouchRaw.Id(k.Value)) k.Value = CouchRaw.Id(k.Value);
                if (m.Value != CouchRaw.Id(m.Value)) m.Value = CouchRaw.Id(m.Value);
            }
        }

        internal static void Clear(int player)
        {
            if (!Valid(player)) return;
            KexConfig.CouchKeyboard[player - 1].Value = string.Empty;
            KexConfig.CouchMouse[player - 1].Value = string.Empty;
            KexConfig.CouchPad[player - 1].Value = -1;
        }

        /// <summary>Takes a device away from whoever else had it, so one device never plays for two.</summary>
        internal static void Release(string path, bool mouse, int pad, int keep)
        {
            for (int p = 1; p <= 4; p++)
            {
                if (p == keep) continue;
                if (pad >= 0 && Pad(p) == pad) KexConfig.CouchPad[p - 1].Value = -1;
                if (!string.IsNullOrEmpty(path))
                {
                    path = CouchRaw.Id(path);
                    if (!mouse && string.Equals(Keyboard(p), path, System.StringComparison.OrdinalIgnoreCase)) KexConfig.CouchKeyboard[p - 1].Value = string.Empty;
                    if (mouse && string.Equals(Mouse(p), path, System.StringComparison.OrdinalIgnoreCase)) KexConfig.CouchMouse[p - 1].Value = string.Empty;
                }
            }
        }

        /// <summary>"gamepad 2", "Logitech USB Keyboard and G502 mouse", "the PC's keyboard and mouse".</summary>
        internal static string Describe(int player)
        {
            int pad = Pad(player);
            if (pad >= 0) return Text.CouchGamepad(pad + 1);
            if (player > 1 && SelfTest.SelfTest.CouchTest) return "the self-test's own keys";
            string k = Keyboard(player), m = Mouse(player);
            if (k.Length == 0 && m.Length == 0) return player == 1 ? Text.CouchPcKeys : Text.CouchNothing;
            string kn = k.Length > 0 ? CouchRaw.NameOf(k, false) : string.Empty, mn = m.Length > 0 ? CouchRaw.NameOf(m, true) : string.Empty;
            if (kn.Length > 0 && mn.Length > 0) return kn + " + " + mn;
            return kn.Length > 0 ? kn : mn;
        }
    }
}
