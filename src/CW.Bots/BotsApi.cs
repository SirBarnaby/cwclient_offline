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
        /// Decides guns, skills, armour and the level on the scoreboard; it has nothing to do with how well they play.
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
