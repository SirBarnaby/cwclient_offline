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

        /// <summary>Bots wanted on the server, 0-30.</summary>
        public static int Count
        {
            get { return _count ?? (BotDirector.Instance == null ? 0 : BotDirector.Instance.Wanted); }
            set { _count = UnityEngine.Mathf.Clamp(value, 0, 30); }
        }

        /// <summary>0 recruit, 1 regular, 2 veteran, 3 elite.</summary>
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

        /// <summary>Apply the staged Count, Difficulty and Mixed now. Safe to call before a match is hosted.</summary>
        public static void Apply()
        {
            int count = Count, tier = Difficulty;
            bool mixed = Mixed;
            _count = null;
            _difficulty = null;
            _mixed = null;
            var dir = BotDirector.Instance;
            if (dir != null) dir.ApplySettings(count, tier, mixed);
        }
    }
}
