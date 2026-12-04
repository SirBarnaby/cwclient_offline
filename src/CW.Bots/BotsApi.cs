namespace CW.Bots
{
    /// <summary>
    /// Public settings surface for other plugins (CW.Kex's server creator calls this by reflection).
    /// Set any of the properties, then call <see cref="Apply"/>: the lobby grows or shrinks to Count
    /// (extra bots say goodbye and leave), and bots who don't fit a new difficulty swap out gradually.
    /// Reading a property before setting it returns the live value.
    /// </summary>
    public static class BotsApi
    {
        private static int? _count;
        private static int? _difficulty;
        private static bool? _mixed;
        private static string _gameLevel;

        /// <summary>Bots wanted on the server, 0-30.</summary>
        public static int Count
        {
            get { return _count ?? (BotDirector.Instance == null ? 0 : BotDirector.Instance.Wanted); }
            set { _count = UnityEngine.Mathf.Clamp(value, 0, 30); }
        }

        /// <summary>0 recruit, 1 regular, 2 veteran, 3 pro.</summary>
        public static int Difficulty
        {
            get { return _difficulty ?? Plugin.Skill.Value; }
            set { _difficulty = UnityEngine.Mathf.Clamp(value, 0, Core.SkillProfile.TierCount - 1); }
        }

        /// <summary>Mixed lobby: all skill levels around the chosen difficulty.</summary>
        public static bool Mixed
        {
            get { return _mixed ?? Plugin.Mixed.Value; }
            set { _mixed = value; }
        }

        /// <summary>
        /// How far along their accounts the bots are: "low", "mid", "high", "max" or "mixed" (each bot its own).
        /// Decides guns, skills and armour; it has nothing to do with how well they play. The level on the
        /// scoreboard is not this one: it shows how well a bot plays (recruit 1-14, regular 15-34, veteran 35-54, elite 55-70).
        /// </summary>
        public static string GameLevel
        {
            get { return _gameLevel ?? Plugin.GameLevel.Value; }
            set { Core.LevelBand band; if (Core.GameLevel.TryParse(value, out band)) _gameLevel = Core.GameLevel.NameOf(band); }
        }

        /// <summary>The choices for <see cref="GameLevel"/>, in menu order.</summary>
        public static string[] GameLevels { get { return new[] { "mixed", "low", "mid", "high", "max" }; } }

        /// <summary>How much of each bot's personality shows, 0 to 1. Applies at once.</summary>
        public static float Personality
        {
            get { return Plugin.Personality.Value; }
            set
            {
                Plugin.Personality.Value = UnityEngine.Mathf.Clamp01(value);
                if (BotDirector.Instance != null) BotDirector.Instance.SetStrength(Plugin.Personality.Value);
            }
        }

        /// <summary>Chance that a full lobby brings a clan stack, 0 to 1.</summary>
        public static float ClanChance
        {
            get { return Plugin.ClanChance.Value; }
            set { Plugin.ClanChance.Value = UnityEngine.Mathf.Clamp01(value); }
        }

        /// <summary>Bots get a little sharper or duller with how the human is doing.</summary>
        public static bool KeepItClose
        {
            get { return Plugin.KeepItClose.Value; }
            set { Plugin.KeepItClose.Value = value; }
        }

        /// <summary>The move playbook as rows of "name|what it is|recruit|regular|veteran|pro" (chance per opportunity), for a settings page.</summary>
        public static string[] Playbook
        {
            get
            {
                var rows = Core.Playbook.Rows;
                var text = new string[rows.Length];
                for (int i = 0; i < rows.Length; i++)
                    text[i] = rows[i].Name + "|" + rows[i].What + "|" + rows[i].Rate[0] + "|" + rows[i].Rate[1] + "|" + rows[i].Rate[2] + "|" + rows[i].Rate[3];
                return text;
            }
        }

        /// <summary>Bots use chat and team radio.</summary>
        public static bool Chat
        {
            get { return Plugin.ChatEnabled.Value; }
            set { Plugin.ChatEnabled.Value = value; }
        }

        /// <summary>Rage, crash-outs, trolling, afk, rage quits.</summary>
        public static bool Antics
        {
            get { return Plugin.Antics.Value; }
            set { Plugin.Antics.Value = value; }
        }

        /// <summary>People playing on this PC, 1 to 4 (split-screen). Applies at once; each extra player takes a gamepad and a body.</summary>
        public static int SplitPlayers
        {
            get { return Plugin.SplitPlayers.Value; }
            set { Plugin.SplitPlayers.Value = UnityEngine.Mathf.Clamp(value, 1, 4); }
        }

        /// <summary>
        /// CW Kex split screen (a copy of the game per player): what this copy's player plays with,
        /// 0 keyboard and mouse, 1 to 4 that gamepad; -1 when split screen is not running.
        /// </summary>
        public static int CouchDevice
        {
            get { return Split.CouchSeat.Device; }
            set { Split.CouchSeat.Device = UnityEngine.Mathf.Clamp(value, -1, 4); }
        }

        /// <summary>CW Kex split screen: the game holds the cursor for play in this copy.</summary>
        public static bool CouchLocked
        {
            get { return Split.CouchSeat.LockedFlag; }
            set { Split.CouchSeat.LockedFlag = value; }
        }

        /// <summary>Two players: one above the other instead of side by side.</summary>
        public static bool SplitStacked
        {
            get { return Plugin.SplitStacked.Value; }
            set { Plugin.SplitStacked.Value = value; }
        }

        /// <summary>Right stick turn speed for split-screen players, 0.3 to 3.</summary>
        public static float SplitStickSpeed
        {
            get { return Plugin.SplitStickSpeed.Value; }
            set { Plugin.SplitStickSpeed.Value = UnityEngine.Mathf.Clamp(value, 0.3f, 3f); }
        }

        /// <summary>Split-screen players' view turns slower on a visible enemy.</summary>
        public static bool SplitAimAssist
        {
            get { return Plugin.SplitAimAssist.Value; }
            set { Plugin.SplitAimAssist.Value = value; }
        }

        /// <summary>Split-screen players look down when the stick goes up.</summary>
        public static bool SplitInvertY
        {
            get { return Plugin.SplitInvertY.Value; }
            set { Plugin.SplitInvertY.Value = value; }
        }

        /// <summary>
        /// One player's control setting, as a number: "Device" (0 keyboard and mouse, 1 to 4 that gamepad,
        /// 5 keys W A S D with Y G H J to look, 6 arrows with the number pad to look, 7 to 9 keyboard and
        /// mouse number 2 to 4, 10 the mouse alone), "LookSpeed" (0.3 to 3), "InvertLook", "AimSlowdown"
        /// (0 or 1), "PadLayout" (0 standard, 1 bumper jumper, 2 left-handed sticks). Players are 1 to 4.
        /// </summary>
        public static float GetPlayer(int player, string name)
        {
            if (player < 1 || player > 4) return 0f;
            int i = player - 1;
            switch (name)
            {
                case "Device": return Split.Controls.Device(player);
                case "LookSpeed": return Plugin.PlayerLook[i].Value;
                case "InvertLook": return Plugin.PlayerInvert[i].Value ? 1f : 0f;
                case "AimSlowdown": return Plugin.PlayerAimSlow[i].Value ? 1f : 0f;
                case "PadLayout": return Plugin.PlayerLayout[i].Value;
                default: return 0f;
            }
        }

        /// <summary>
        /// Sets one player's control setting (see <see cref="GetPlayer"/>). Two players cannot hold the
        /// same device: the player who had it takes the other's old one.
        /// </summary>
        public static void SetPlayer(int player, string name, float value)
        {
            if (player < 1 || player > 4) return;
            int i = player - 1;
            switch (name)
            {
                case "Device":
                    int device = UnityEngine.Mathf.Clamp(UnityEngine.Mathf.RoundToInt(value), 0, Split.Controls.LastDevice);
                    int old = Plugin.PlayerDevice[i].Value;
                    if (device == old) return;
                    // "Keyboard and mouse" and "the mouse alone" are the same mouse: one player has it.
                    bool mouse = Split.Controls.HasTheMouse(device);
                    for (int o = 0; o < 4; o++)
                    {
                        int theirs = Plugin.PlayerDevice[o].Value;
                        if (o != i && (theirs == device || (mouse && Split.Controls.HasTheMouse(theirs)))) Plugin.PlayerDevice[o].Value = old;
                    }
                    Plugin.PlayerDevice[i].Value = device;
                    break;
                case "LookSpeed": Plugin.PlayerLook[i].Value = UnityEngine.Mathf.Clamp(value, 0.3f, 3f); break;
                case "InvertLook": Plugin.PlayerInvert[i].Value = value > 0.5f; break;
                case "AimSlowdown": Plugin.PlayerAimSlow[i].Value = value > 0.5f; break;
                case "PadLayout": Plugin.PlayerLayout[i].Value = UnityEngine.Mathf.Clamp(UnityEngine.Mathf.RoundToInt(value), 0, 2); break;
            }
        }

        /// <summary>The player who has the keyboard and mouse right now; 0 when nobody is set to them.</summary>
        public static int KeyboardPlayer { get { return Split.Controls.KeyboardPlayer; } }

        /// <summary>
        /// The loadout player 2, 3 or 4 spawns with in split-screen: what their own client would send
        /// when choosing ammunition. <paramref name="has"/> false gives the body back the bot's kit.
        /// </summary>
        public static void SetSeatKit(int player, bool has, int secondary, int primary, bool secondaryMod, bool primaryMod,
                                      string secondaryMods, string primaryMods, int weaponKit, int mpExp)
        {
            if (player < 2 || player > 4) return;
            Split.SeatLink.Kits[player - 2] = new Split.SeatKit
            {
                Has = has, Secondary = secondary, Primary = primary, SecondaryMod = secondaryMod, PrimaryMod = primaryMod,
                SecondaryMods = secondaryMods, PrimaryMods = primaryMods, WeaponKit = weaponKit, MpExp = mpExp
            };
        }

        /// <summary>
        /// The keys player 2, 3 or 4 set on the game's CONTROLS tab (the binds object of their own
        /// profile), used while that player has the keyboard and mouse; null goes back to player one's.
        /// </summary>
        public static void SetPlayerBinds(int player, object binds) { Split.GameKeys.SetSource(player, binds); }

        /// <summary>Views on screen right now: 1 without split-screen.</summary>
        public static int SplitViews { get { return Split.SplitScreen.Views; } }

        /// <summary>Which gamepads are connected, as "1001" style text for pads one to four.</summary>
        public static string Gamepads
        {
            get
            {
                var s = new char[4];
                for (int i = 0; i < 4; i++) s[i] = Split.XPad.Read(i).Connected ? '1' : '0';
                return new string(s);
            }
        }

        /// <summary>
        /// Keyboards and mice told apart while some player is set to a keyboard and mouse of their own:
        /// "2;1;1100;1000" is two keyboards and one mouse seen so far, then which keyboards and which
        /// mice were used in the last half second. Empty while they are not being told apart.
        /// </summary>
        public static string InputDevices
        {
            get
            {
                if (!Split.RawDevices.Running) return string.Empty;
                return Split.RawDevices.Keyboards + ";" + Split.RawDevices.MouseCount + ";" + Split.RawDevices.Activity;
            }
        }

        /// <summary>Forgets which keyboard and mouse is which: the next ones used are number 1 again.</summary>
        public static void ForgetInputDevices() { Split.RawDevices.Forget(); }

        /// <summary>The keys of a player on a set of keys (device 5 or 6), as "Up=W;Down=S;..." text.</summary>
        public static string KeySet(int device)
        {
            return device == Split.Controls.KeysRight ? Plugin.KeysRight.Value : Plugin.KeysLeft.Value;
        }

        /// <summary>Apply the staged Count, Difficulty and Mixed now. Safe to call before a match is hosted.</summary>
        public static void Apply()
        {
            int count = Count, tier = Difficulty;
            bool mixed = Mixed;
            _count = null;
            _difficulty = null;
            _mixed = null;
            string level = _gameLevel;
            _gameLevel = null;
            var dir = BotDirector.Instance;
            if (level != null) Plugin.GameLevel.Value = level;
            Core.LevelBand band;
            if (dir != null && level != null && Core.GameLevel.TryParse(level, out band) && band != dir.Band) dir.SetBand(band);
            if (dir != null) dir.ApplySettings(count, tier, mixed);
        }
    }
}
