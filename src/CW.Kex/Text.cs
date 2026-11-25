namespace CW.Kex
{
    /// <summary>Strings for our additions, in the game's two languages.</summary>
    internal static class Text
    {
        /// <summary>True when the game is in Russian.</summary>
        internal static bool Ru
        {
            get
            {
                try { return Language.CurrentLanguage == ELanguage.RU; }
                catch { return false; }
            }
        }

        private static string T(string en, string ru) { return Ru ? ru : en; }

        internal static string CreateGame => T("CREATE GAME", "СОЗДАТЬ ИГРУ");
        internal static string CreateGameTitle => T("CREATE GAME", "СОЗДАНИЕ ИГРЫ");
        internal static string Create => T("CREATE", "СОЗДАТЬ");
        internal static string Server => T("SERVER", "СЕРВЕР");
        internal static string Name => T("Name", "Название");
        internal static string Map => T("Map", "Карта");
        internal static string Mode => T("Mode", "Режим");
        internal static string Path => T("Path", "Путь");
        internal static string Players => T("Players", "Игроков");
        internal static string Realism => T("Realism (hardcore)", "Реализм (хардкор)");
        internal static string Bots => T("BOTS", "БОТЫ");
        internal static string BotCount => T("Bots", "Ботов");
        internal static string Difficulty => T("Difficulty", "Сложность");
        internal static string Mixed => T("Mixed difficulty", "Смешанная сложность");
        internal static string BotChat => T("Chat and radio", "Чат и рация");
        internal static string BotAntics => T("Human moments", "Человеческие выходки");
        internal static string NoBots => T("No bots: wait for friends on your network.", "Без ботов: ждите друзей в вашей сети.");
        internal static string GunGame => T("Gun Game", "Гонка вооружений");
        internal static string GunGameUpper => T("GUN GAME", "ГОНКА ВООРУЖЕНИЙ");
        internal static string Level => T("Level", "Уровень");
        internal static string Kills => T("Kills", "Убийств");
        internal static string TwoKills => T("Two kills per gun", "Два убийства на ствол");
        internal static string TwoKillsDescription => T("Each gun needs two kills; the last gun and a knife kill need one.",
                                                        "На каждый ствол нужно два убийства; на последний ствол и удар ножом - одно.");
        internal static string Weather => T("Weather", "Погода");
        internal static string Accounts => T("Accounts", "Аккаунты");

        internal static readonly string[] WeatherIds = { "clear", "rain", "storm" };
        internal static string[] WeatherNames => Ru ? new[] { "Ясно", "Дождь", "Гроза" } : new[] { "Clear", "Rain", "Storm" };

        /// <summary>Bot account levels, in the order CW.Bots lists them.</summary>
        internal static readonly string[] AccountIds = { "mixed", "low", "mid", "high", "max" };
        internal static string[] AccountNames => Ru
            ? new[] { "Разные", "Новички", "Средние", "Высокие", "Максимум" }
            : new[] { "Mixed", "New accounts", "Mid levels", "High levels", "Maxed out" };
        internal static string Next => T("Next", "Далее");
        internal static string FinalGun => T("Final gun", "Последнее оружие");
        internal static string LevelUp => T("LEVEL UP", "НОВЫЙ УРОВЕНЬ");
        internal static string LevelLost => T("LEVEL LOST", "УРОВЕНЬ ПОТЕРЯН");
        internal static string KnifeSteal => T("Knife kill: a level stolen", "Убийство ножом: уровень украден");
        internal static string DefaultServerName(string nick) => nick + T("'s game", " - игра");
        internal static string WinsGunGame => T("wins the gun game", "побеждает в гонке вооружений");

        internal static readonly string[] DifficultyNames = { "Recruit", "Regular", "Veteran", "Elite" };
        internal static readonly string[] DifficultyNamesRu = { "Новобранец", "Боец", "Ветеран", "Элита" };
        internal static string DifficultyName(int i)
        {
            if (i < 0 || i > 3) i = 1;
            return Ru ? DifficultyNamesRu[i] : DifficultyNames[i];
        }

        internal static string ModeName(int mode)
        {
            switch (mode)
            {
                case 0: return Language.DMHeader;
                case 1: return Language.TEHeader;
                case 2: return Language.TDSHeader;
                case 3: return Language.TCHeader;
                case KexMatch.GunGameMode: return GunGameUpper;
                default: return "?";
            }
        }

        internal static string ModeDescription(int mode)
        {
            switch (mode)
            {
                case 0: return Language.sL.GameModeDescription_DM;
                case 1: return Language.sL.GameModeDescription_TE;
                case 2: return Language.sL.GameModeDescription_TDS;
                case 3: return Language.sL.GameModeDescription_TC;
                case KexMatch.GunGameMode:
                    return T("Gun Game - everybody against everybody. Every kill gives you the next gun on the path. The first to make a kill with all 32 guns wins. A knife kill steals a level.",
                             "Гонка вооружений - каждый сам за себя. Каждое убийство даёт следующее оружие пути. Побеждает тот, кто первым убьёт из всех 32 стволов. Убийство ножом крадёт уровень.");
                default: return string.Empty;
            }
        }

        internal static string RealismDescription => T(
            "Hardcore rules: no radar or kill markers, skills are off, damage is real and long falls break legs.",
            "Хардкор: без радара и меток, умения отключены, урон настоящий, падения ломают ноги.");

        // Settings rows.
        internal static string Movement => T("MOVEMENT", "ПЕРЕДВИЖЕНИЕ");
        internal static string SourceMovement => T("Source-style movement", "Движение в стиле Source");
        internal static string ViewRoll => T("Tilt view when strafing", "Наклон камеры при стрейфе");
        internal static string SecondSpeaker => T("Second speaker", "Второй динамик");
        internal static string MenuSoundsToo => T("Menu sounds too", "И звуки меню");
        internal static string Off => T("Off", "Выкл.");
        internal static string PlaysEvents => T("Streaks and XP", "Серии и опыт");
        internal static string PlaysEventsAndUi => T("Streaks, XP and menus", "Серии, опыт и меню");
        internal static string SpeakerUnplugged => T("(not connected)", "(не подключён)");
    }
}
