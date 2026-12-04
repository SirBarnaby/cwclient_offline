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

        // The CW Kex settings page.
        internal static string KexSettingsButton => "CW KEX";
        internal static string KexSettingsTitle => T("CW KEX", "CW KEX");
        internal static string Back => T("BACK", "НАЗАД");
        internal static string[] KexGroups => Ru
            ? new[] { "ДВИЖЕНИЕ", "ГОНКА", "ЗВУК", "ПОГОДА", "HDR/PHYSX", "ЭКРАН", "ИГРОКИ" }
            : new[] { "MOVEMENT", "GUN GAME", "SOUND", "WEATHER", "HDR/PHYSX", "DISPLAY", "PLAYERS" };
        internal static string Seconds => T(" s", " с");
        internal static string Minutes => T(" min", " мин");
        internal static string Volume => T("Volume", "Громкость");
        internal static string[] LowMediumHigh => Ru ? new[] { "Низко", "Средне", "Высоко" } : new[] { "Low", "Medium", "High" };
        internal static string[] OffLowHigh => Ru ? new[] { "Выкл.", "Низко", "Высоко" } : new[] { "Off", "Low", "High" };

        internal static string GunHolster => T("Put the old gun away before the next one", "Убирать старый ствол перед новым");
        internal static string SmoothHosting => T("Smooth hosting (less delay with bots)", "Плавный хост (меньше задержки с ботами)");
        internal static string GroundStick => T("Stay on the ground going downhill", "Не отрываться от земли на спуске");
        internal static string SmoothCrouch => T("Crouch and stand smoothly", "Плавно приседать и вставать");
        internal static string CrouchTime => T("Crouch time", "Время приседания");
        internal static string LenientJump => T("Forgiving jumps (Half-Life 2 style)", "Прощающие прыжки (как в Half-Life 2)");
        internal static string WalkingBob => T("Walking bob", "Покачивание при ходьбе");
        internal static string[] WalkingBobStyles => Ru ? new[] { "Игровое", "Человеческое" } : new[] { "Game's own", "Human" };
        internal static string WalkingBobAmount => T("Walking bob strength", "Сила покачивания");
        internal static string JumpBob => T("Jump and landing bob", "Покачивание при прыжке и приземлении");
        internal static string TarkovRecoil => T("Tarkov recoil (0.12)", "Отдача как в Tarkov (0.12)");
        internal static string TarkovRecoilStrength => T("Tarkov recoil strength", "Сила отдачи Tarkov");
        internal static string MovementNote => T("Movement applies to everyone in a match you host. Hold to aim is on the CONTROLS tab, beside hold to walk and crouch.",
            "Передвижение действует на всех в матче, который вы создали. Прицеливание с удержанием включается на вкладке УПРАВЛЕНИЕ.");

        internal static string KnifeSteals => T("A knife kill steals a level", "Убийство ножом крадёт уровень");
        internal static string SuicideDemotes => T("Dying by your own hand costs a level", "Самоубийство отнимает уровень");
        internal static string TimeLimit => T("Time limit", "Лимит времени");
        internal static string GunGameNote => T("These apply to the next gun game you create. The path of guns is picked in Create game.",
                                                "Действует со следующей созданной гонки вооружений. Путь оружия выбирается при создании игры.");

        internal static string SecondSpeakerHeader => T("SECOND SPEAKER", "ВТОРОЙ ДИНАМИК");
        internal static string SteamAudioHeader => "STEAM AUDIO";
        internal static string SteamAudio => T("Steam Audio reverb", "Реверберация Steam Audio");
        internal static string ReverbAmount => T("Reverb", "Реверберация");
        internal static string GunfireRing => T("Gunfire indoors", "Выстрелы в помещении");
        internal static string TraceMap => T("Trace the map for the reverb", "Трассировать карту для реверберации");
        internal static string Muffle => T("Muffle sounds behind walls", "Глушить звуки за стенами");
        internal static string ReverbPerSound => T("Loud sounds ring more than quiet ones", "Громкие звуки звучат в помещении сильнее тихих");
        internal static string FarGunfire => T("Gunfire carries far (dulled by distance)", "Выстрелы слышны далеко (глуше с расстоянием)");
        internal static string LoudMoments => T("Audio HDR", "Аудио HDR");
        internal static string[] SoundPages => Ru ? new[] { "ДИНАМИК", "РЕВЕРБ.", "ВЫСТРЕЛЫ" } : new[] { "SPEAKER", "REVERB", "GUNFIRE" };
        internal static string GunfireHeader => T("GUNFIRE", "ВЫСТРЕЛЫ");
        internal static string GunfireEchoes => T("Echoes off trees, hills and buildings", "Эхо от деревьев, холмов и зданий");
        internal static string EchoLevel => T("Echo level", "Громкость эха");
        internal static string EchoTail => T("Echo tail", "Длина эха");
        internal static string HdrRange => T("Heard at once", "Слышно сразу");
        internal static string AudioHdrHeader => T("AUDIO HDR", "АУДИО HDR");
        internal static string HdrRecovery => T("Hearing comes back in", "Слух возвращается за");
        internal static string AudioHdrNote => T("After a shot or a blast the quiet sounds drop away and fade back in; in a heavy firefight mostly the guns are heard. A louder bang takes longer to come back from.",
                                                 "После выстрела или взрыва тихие звуки пропадают и плавно возвращаются; в плотной перестрелке слышны в основном выстрелы. После более громкого звука слух возвращается дольше.");

        internal static string RainDetail => T("Rain detail", "Детализация дождя");
        internal static string RainOnLens => T("Raindrops on the screen", "Капли на экране");
        internal static string WetSurfaces => T("Wet surfaces", "Мокрые поверхности");
        internal static string PuddleReflections => T("Reflections in puddles", "Отражения в лужах");
        internal static string WeatherVolume => T("Rain and thunder", "Дождь и гром");
        internal static string WeatherNote => T("The weather itself is picked in Create game: clear, rain or storm.", "Сама погода выбирается при создании игры: ясно, дождь или гроза.");

        internal static string Hdr => T("HDR rendering", "HDR-рендеринг");
        internal static string HdrSun => T("Sun brightness", "Яркость солнца");
        internal static string HdrEye => T("Eyes adapt to light and dark", "Глаза привыкают к свету и темноте");
        internal static string HdrExposure => T("Exposure", "Экспозиция");
        internal static string HdrBloom => T("Bloom", "Свечение");
        internal static string HdrMuzzle => T("Gunfire lights the world", "Выстрелы освещают мир");
        internal static string HdrSunGlow => T("Sun glow", "Сияние солнца");

        // Settings > CW Kex > Display.
        internal static string RendererHeader => T("RENDERER", "РЕНДЕРЕР");
        internal static string Renderer => T("Renderer", "Рендерер");
        internal static string[] RendererNames => new[] { "Direct3D 9", "Direct3D 11" };
        internal static string RendererNote(string running, bool changed) => changed
            ? T("Now running: " + running + ". The change applies the next time the game is started with Play Contract Wars.",
                "Сейчас: " + running + ". Изменение вступит в силу при следующем запуске через Play Contract Wars.")
            : T("Now running: " + running + ".", "Сейчас: " + running + ".");
        internal static string HdrDisplayHeader => T("HDR DISPLAY", "HDR-ДИСПЛЕЙ");
        internal static string HdrDisplay => T("HDR output", "Вывод HDR");
        internal static string[] AutoOnOff => Ru ? new[] { "Авто", "Вкл.", "Выкл." } : new[] { "Auto", "On", "Off" };
        internal static string HdrPeak => T("Peak brightness", "Пиковая яркость");
        internal static string HdrPaper => T("Paper white", "Яркость белого");
        internal static string HdrUi => T("Menu and HUD brightness", "Яркость меню и интерфейса");
        internal static string Nits => T(" nits", " нит");
        internal static string HdrPeakAuto(int nits) => T("Display (" + nits + ")", "Дисплей (" + nits + ")");
        internal static string HdrDisplayNote => T("Paper white is how bright plain white is. Highlights rise from there up to the peak. Needs Direct3D 11 and HDR switched on in Windows.",
                                                   "Яркость белого: насколько ярок обычный белый. Блики поднимаются от неё до пика. Нужны Direct3D 11 и включённый HDR в Windows.");
        internal static string HdrOutNeedsDx11 => T("HDR output needs the Direct3D 11 renderer.", "Для вывода HDR нужен рендерер Direct3D 11.");
        internal static string HdrOutNoDll => T("HDR output is not available: CWKexHdr.dll is missing or did not load.", "Вывод HDR недоступен: CWKexHdr.dll не найден или не загрузился.");
        internal static string HdrOutWindowsOff => T("Off: Windows has HDR switched off for this display.", "Выкл.: в Windows HDR для этого дисплея отключён.");
        internal static string HdrOutOn(int peak, bool displayHdr) => displayHdr
            ? T("On: highlights up to " + peak + " nits.", "Вкл.: блики до " + peak + " нит.")
            : T("On, but Windows has HDR off for this display: the picture is the normal one.", "Вкл., но HDR в Windows для дисплея отключён: картинка обычная.");
        internal static string HdrOutFailed(string why) => T("HDR output could not start (" + why + ").", "Вывод HDR не запустился (" + why + ").");
        internal static string PhysX => T("PhysX effects", "Эффекты PhysX");

        /// <summary>The caption on a player tab of the main menu, above its number (like "set" on the weapon-set tabs).</summary>
        internal static string PlayerTab => T("player", "игрок");

        internal static string KeyboardTaken => T("Another player has the keyboard and mouse", "Клавиатура и мышь у другого игрока");
        internal static string ConnectDevice(string device)
        {
            // CW.Bots names the device in English ("gamepad 2"); only the number matters here.
            string number = string.IsNullOrEmpty(device) ? string.Empty : device.Substring(device.Length - 1);
            return T("Connect gamepad " + number, "Подключите геймпад " + number);
        }

        internal static string SplitPlayers => T("Players on this PC", "Игроков на этом ПК");
        internal static string[] SplitPlayerNames => Ru
            ? new[] { "Один", "Игрок 2", "Игрок 3", "Игрок 4" }
            : new[] { "Just me", "Player 2", "Player 3", "Player 4" };
        internal static string SplitStacked => T("Two players: one above the other", "Два игрока: один над другим");
        internal static string SplitStickSpeed => T("Stick turn speed", "Скорость поворота стика");
        internal static string SplitAimAssist => T("Slow the turn on an enemy", "Замедлять поворот на враге");
        internal static string SplitInvertY => T("Invert look up and down", "Инвертировать взгляд по вертикали");
        internal static string SplitSpeakers => T("A SPEAKER FOR EACH PLAYER", "ДИНАМИК ДЛЯ КАЖДОГО ИГРОКА");
        internal static string SameAsPlayerOne => T("With player one", "Как у игрока 1");
        internal static string SplitNeedsBots => T("Split-screen needs the CW.Bots plugin: the extra players take over soldiers in the lobby.",
                                                   "Для разделённого экрана нужен плагин CW.Bots: дополнительные игроки берут бойцов из лобби.");

        internal static string ControlsPlayer => T("Player", "Игрок");
        internal static string PlayerName(int player) { return T("Player ", "Игрок ") + player; }
        internal static string ControlsDevice => T("Plays with", "Играет на");
        /// <summary>In the order of CW.Bots' device numbers, 0 to 10.</summary>
        internal static string[] DeviceNames => Ru
            ? new[] { "Клавиатура и мышь", "Геймпад 1", "Геймпад 2", "Геймпад 3", "Геймпад 4", "WASD + YGHJ", "Стрелки + Num",
                      "Клавиатура и мышь 2", "Клавиатура и мышь 3", "Клавиатура и мышь 4", "Только мышь" }
            : new[] { "Keyboard and mouse", "Gamepad 1", "Gamepad 2", "Gamepad 3", "Gamepad 4", "WASD + YGHJ", "Arrows + numpad",
                      "Keyboard and mouse 2", "Keyboard and mouse 3", "Keyboard and mouse 4", "Mouse alone" };
        internal static string ControlsMouseSpeed => T("Mouse turn speed", "Скорость поворота мыши");
        internal static string ControlsKeySpeed => T("Key turn speed", "Скорость поворота клавишами");

        /// <summary>
        /// The keys of a set on a shared keyboard, from CW.Bots' "Up=W;Down=S;..." text, short enough
        /// for three lines.
        /// </summary>
        internal static string KeySetHelp(string keys, bool numpad)
        {
            var k = new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (string part in (keys ?? string.Empty).Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0) k[part.Substring(0, eq).Trim()] = ShortKey(part.Substring(eq + 1).Trim());
            }
            string text = T("Walk: ", "Ходьба: ") + Key(k, "Up") + " " + Key(k, "Left") + " " + Key(k, "Down") + " " + Key(k, "Right")
                + T(". Look: ", ". Взгляд: ") + Key(k, "LookUp") + " " + Key(k, "LookLeft") + " " + Key(k, "LookDown") + " " + Key(k, "LookRight")
                + T(". Fire ", ". Огонь ") + Key(k, "Fire") + T(", aim ", ", прицел ") + Key(k, "Aim") + T(", jump ", ", прыжок ") + Key(k, "Jump")
                + T(", crouch ", ", присесть ") + Key(k, "Sit") + T(", reload ", ", перезарядка ") + Key(k, "Reload") + T(", knife ", ", нож ") + Key(k, "Knife")
                + T(", grenade ", ", граната ") + Key(k, "Grenade") + T(", swap weapon ", ", смена оружия ") + Key(k, "Swap")
                + T(", use ", ", действие ") + Key(k, "Interaction") + T(", fire mode ", ", режим огня ") + Key(k, "Burst") + ".";
            return numpad ? text + T(" Num Lock on.", " Num Lock включён.") : text;
        }

        private static string Key(System.Collections.Generic.Dictionary<string, string> keys, string name)
        {
            string v;
            return keys.TryGetValue(name, out v) && v.Length > 0 ? v : "-";
        }

        private static string ShortKey(string unityName)
        {
            if (string.Equals(unityName, "None", System.StringComparison.OrdinalIgnoreCase)) return string.Empty;
            switch (unityName)
            {
                case "KeypadEnter": return "NumEnter";
                case "KeypadPlus": return "Num+";
                case "KeypadMinus": return "Num-";
                case "KeypadPeriod": return "Num.";
                case "KeypadMultiply": return "Num*";
                case "KeypadDivide": return "Num/";
                case "LeftShift": return "LShift";
                case "RightShift": return "RShift";
                case "LeftControl": return "LCtrl";
                case "RightControl": return "RCtrl";
                case "LeftAlt": return "LAlt";
                case "RightAlt": return "RAlt";
            }
            if (unityName.StartsWith("Keypad")) return "Num" + unityName.Substring(6);
            if (unityName.StartsWith("Alpha")) return unityName.Substring(5);
            if (unityName.EndsWith("Arrow")) return unityName.Substring(0, unityName.Length - 5);
            return unityName;
        }

        internal static string KeySetNote => T(
            "Each key can be changed in BepInEx\\config\\com.cw.bots.cfg (KeysLeft, KeysRight). Many keyboards miss a key when four or more are held at once.",
            "Каждую клавишу можно изменить в BepInEx\\config\\com.cw.bots.cfg (KeysLeft, KeysRight). Многие клавиатуры пропускают нажатия, когда зажато четыре клавиши и больше.");

        internal static string KeyClash(int player)
        {
            return T("Player " + player + " on Keyboard and mouse walks with W A S D too. Give them Mouse alone, Arrows + numpad or a gamepad.",
                     "Игрок " + player + " на клавиатуре и мыши тоже ходит на W A S D. Дайте ему Только мышь, Стрелки + Num или геймпад.");
        }

        internal static string MouseAloneHelp => T(
            "Move the mouse to look. Left button fires, right button aims, hold the wheel button to walk forward, wheel up reloads, wheel down swaps weapon, the side buttons jump and crouch.",
            "Мышь - взгляд. Левая кнопка - огонь, правая - прицел, зажатое колесо - идти вперёд, колесо вверх - перезарядка, вниз - смена оружия, боковые кнопки - прыжок и присесть.");

        internal static string ThreeOnOne => T(
            "One keyboard and one mouse seat three: WASD + YGHJ, Arrows + numpad, and Mouse alone.",
            "Одна клавиатура и одна мышь - это три места: WASD + YGHJ, Стрелки + Num и Только мышь.");

        internal static string SharedKeyboardHint => T(
            "Without gamepads: two players share a keyboard with WASD + YGHJ and Arrows + numpad (keys to walk, keys to look), a third takes Mouse alone. With more keyboards and mice plugged in, pick Keyboard and mouse 2 to 4.",
            "Без геймпадов: два игрока делят клавиатуру (WASD + YGHJ и Стрелки + Num - ходьба и взгляд на клавишах), третий берёт Только мышь. Если подключено несколько клавиатур и мышей, выберите Клавиатура и мышь 2-4.");

        /// <summary>CW.Bots' "2;1;1100;1000": keyboards and mice told apart so far, and which were used just now.</summary>
        internal static string OwnDevices(string seen)
        {
            string[] parts = (seen ?? string.Empty).Split(';');
            string boards = parts.Length > 0 && parts[0].Length > 0 ? parts[0] : "0", mice = parts.Length > 1 ? parts[1] : "0";
            return T("Keyboards seen: " + boards + ", mice: " + mice, "Клавиатур: " + boards + ", мышей: " + mice) + Lit(parts, 2) + Lit(parts, 3);
        }

        /// <summary>" [2]" while keyboard or mouse 2 is being used, so players can see which one is theirs.</summary>
        private static string Lit(string[] parts, int index)
        {
            if (parts.Length <= index) return string.Empty;
            string s = string.Empty;
            for (int i = 0; i < parts[index].Length; i++)
                if (parts[index][i] == '1') s += (index == 2 ? T(" key", " клав") : T(" mouse", " мышь")) + (i + 1);
            return s.Length == 0 ? string.Empty : " (" + T("now:", "сейчас:") + s + ")";
        }

        internal static string Renumber => T("Renumber", "Заново");

        internal static string OwnDevicesHelp => T(
            "Windows tells the keyboards and mice apart; they are numbered as they are first used: the first keyboard typed on is keyboard 1, the first mouse clicked is mouse 1, then 2, and so on. Plain \"Keyboard and mouse\" is number 1. Renumber starts the count again.",
            "Windows различает клавиатуры и мыши; они нумеруются по первому использованию: первая клавиатура, на которой нажали клавишу, - клавиатура 1, первая мышь, которой щёлкнули, - мышь 1, затем 2 и так далее. Просто \"Клавиатура и мышь\" - номер 1. Заново - начать счёт сначала.");

        internal static string OwnDevicesNote => T(
            "Each player's keys are the ones on the game's CONTROLS tab, set on their own tab of the main menu. Esc, Tab and the chat keys work from every keyboard.",
            "Клавиши каждого игрока задаются на вкладке УПРАВЛЕНИЕ, на его вкладке главного меню. Esc, Tab и клавиши чата работают с любой клавиатуры.");

        internal static string MouseTaken => T("Another player has the mouse", "Мышь у другого игрока");
        internal static string UseOwnDevice(int number, bool mouseOnly)
        {
            return mouseOnly
                ? T("Click mouse " + number, "Щёлкните мышью " + number)
                : T("Press a key on keyboard " + number + " or click mouse " + number, "Нажмите клавишу на клавиатуре " + number + " или щёлкните мышью " + number);
        }
        internal static string ControlsButtons => T("Buttons", "Кнопки");
        internal static string[] PadLayouts => Ru
            ? new[] { "Обычная", "Прыжок на бампере", "Для левши" }
            : new[] { "Standard", "Bumper jumper", "Left-handed" };

        internal static string PadLayoutHelp(int layout)
        {
            switch (layout)
            {
                case 1:
                    return T("LB jumps and A is the knife, so the thumb stays on the stick. The rest as Standard.",
                             "LB - прыжок, A - нож: большой палец остаётся на стике. Остальное как в обычной.");
                case 2:
                    return T("The sticks swap: the right one walks, the left one looks. Buttons as Standard.",
                             "Стики меняются местами: правый ходит, левый смотрит. Кнопки как в обычной.");
                default:
                    return T("Left stick walks, right stick looks. LT aim, RT fire, A jump, B crouch, X reload, Y swap weapon, LB knife, RB grenade, D-pad down use, D-pad up fire mode.",
                             "Левый стик - ходьба, правый - взгляд. LT прицел, RT огонь, A прыжок, B присесть, X перезарядка, Y смена оружия, LB нож, RB граната, крестовина вниз - действие, вверх - режим огня.");
            }
        }

        /// <summary>Who has the keyboard and mouse, and which gamepads are plugged in ("1100" is pads one and two).</summary>
        internal static string ControlsNote(int keyboardPlayer, string pads)
        {
            int count = 0;
            foreach (char c in pads) if (c == '1') count++;
            string who = keyboardPlayer >= 1 && keyboardPlayer <= 4
                ? T("Player " + keyboardPlayer + " has the keyboard and mouse.", "Клавиатура и мышь у игрока " + keyboardPlayer + ".")
                : T("Nobody has the keyboard and mouse.", "Клавиатура и мышь никому не назначены.");
            return who + " " + T("Only one player can have them. Each player's keys are the ones on the game's CONTROLS tab, set while that player's tab is open in the main menu. Gamepads connected: " + count + ".",
                                 "Они могут быть только у одного игрока. Клавиши каждого игрока задаются на вкладке УПРАВЛЕНИЕ, пока в главном меню открыта вкладка этого игрока. Подключено геймпадов: " + count + ".");
        }

        internal static string PlayerSpeaker => T("Speaker of their own", "Свой динамик");

        /// <summary>Who has the keyboard and mouse, and which gamepads are plugged in ("1100" is pads one and two).</summary>
        internal static string PlayersNote(int keyboardPlayer, string pads)
        {
            int count = 0;
            foreach (char c in pads) if (c == '1') count++;
            string who = keyboardPlayer >= 1 && keyboardPlayer <= 4
                ? T("Player " + keyboardPlayer + " has the keyboard and mouse; only one player can.", "Клавиатура и мышь у игрока " + keyboardPlayer + "; они могут быть только у одного.")
                : T("Nobody has the keyboard and mouse.", "Клавиатура и мышь никому не назначены.");
            return who + " " + T("Each player's loadout and keys are set on their own tab of the main menu. Gamepads connected: " + count + ".",
                                 "Снаряжение и клавиши каждого игрока задаются на его вкладке главного меню. Подключено геймпадов: " + count + ".");
        }

        /// <summary>Which gamepads are plugged in ("1100" is pads one and two).</summary>
        internal static string SplitNote(string pads)
        {
            int count = 0;
            foreach (char c in pads) if (c == '1') count++;
            return T("Each player picks their loadout on their own tab of the main menu, and what they play with under PLAYER CONTROLS. Gamepads connected: " + count + ".",
                     "Каждый игрок выбирает снаряжение на своей вкладке главного меню, а устройство - в разделе УПРАВЛЕНИЕ ИГРОКОВ. Подключено геймпадов: " + count + ".");
        }

        // ---------------------------------------------------------------- split screen (1.11)

        internal static string[] CouchCounts => Ru
            ? new[] { "Только я", "Двое", "Трое", "Четверо" }
            : new[] { "Just me", "Two", "Three", "Four" };
        internal static string CouchPlaysWith => T("Plays with", "Играет на");
        internal static string CouchChange => T("CHANGE", "ВЫБРАТЬ");
        internal static string CouchDone => T("DONE", "ГОТОВО");
        internal static string CouchStart => T("START SPLIT SCREEN", "РАЗДЕЛИТЬ ЭКРАН");
        internal static string CouchEnd => T("END SPLIT SCREEN", "ЗАКОНЧИТЬ");
        internal static string CouchMenuButton => T("SPLIT SCREEN", "РАЗДЕЛЁННЫЙ ЭКРАН");
        internal static string CouchJoinButton => T("JOIN PLAYER 1", "К ИГРОКУ 1");
        internal static string CouchKeyboard => T("Keyboard", "Клавиатура");
        internal static string CouchMouse => T("Mouse", "Мышь");
        internal static string CouchGamepad(int n) { return T("Gamepad " + n, "Геймпад " + n); }
        internal static string CouchPcKeys => T("This PC's keyboard and mouse", "Клавиатура и мышь этого ПК");
        internal static string CouchPcRest => T("The keyboards and mice no one else has", "Клавиатуры и мыши, не занятые другими");
        internal static string CouchNothing => T("Nothing yet: press CHANGE", "Пока ничего: нажмите ВЫБРАТЬ");
        internal static string CouchListen(int player)
        {
            return T("Player " + player + ": press a key on your keyboard and click your mouse, or press A on your gamepad.",
                     "Игрок " + player + ": нажмите клавишу на своей клавиатуре и щёлкните своей мышью, или нажмите A на своём геймпаде.");
        }
        internal static string CouchNeedTwo => T("Choose two or more players first.", "Сначала выберите двух игроков или больше.");
        internal static string CouchNoControls(int player)
        {
            return T("Player " + player + " has nothing to play with yet: choose them and press CHANGE.",
                     "Игроку " + player + " пока не на чем играть: выберите его и нажмите ВЫБРАТЬ.");
        }
        internal static string CouchNotInMatch => T("Split screen starts from the main menu. Leave the match first.", "Разделённый экран включается из главного меню. Сначала выйдите из матча.");
        internal static string CouchNoWindow => T("The game's window was not found.", "Окно игры не найдено.");
        internal static string CouchPadsNeedBots => T("Gamepads need the CW.Bots plugin; keyboards and mice work without it.", "Для геймпадов нужен плагин CW.Bots; клавиатуры и мыши работают без него.");

        /// <summary>How far another player's copy of the game has got, from the word it reports.</summary>
        internal static string CouchStage(string stage)
        {
            switch (stage)
            {
                case "starting": return T("starting the game", "запуск игры");
                case "signing": return T("signing in", "вход");
                case "menu": return T("in the main menu", "в главном меню");
                case "joining": return T("joining player one", "подключается к игроку 1");
                case "match": return T("in the match", "в матче");
                case "failed": return T("did not start", "не запустилась");
                default: return string.Empty;
            }
        }

        internal static string CouchNow(string stage, string nick)
        {
            string where = CouchStage(stage);
            if (where.Length == 0) return string.Empty;
            return T("Now: ", "Сейчас: ") + where + (string.IsNullOrEmpty(nick) ? string.Empty : " (" + nick + ")");
        }

        internal static string CouchHelp => T(
            "Every other player gets a copy of the game of their own in their part of the screen, signed in as their own player: their own view, HUD, menus, keys and mouse speed. Host a match with CREATE GAME and they join it by themselves.",
            "Каждый другой игрок получает свою копию игры в своей части экрана под своим профилем: свой вид, HUD, меню, клавиши и чувствительность мыши. Создайте матч кнопкой СОЗДАТЬ ИГРУ, и они подключатся сами.");
        internal static string CouchRunningHelp => T(
            "Split screen is on. Each player's keys and mouse speed are on the game's CONTROLS tab in their own copy. END SPLIT SCREEN closes the other copies.",
            "Разделённый экран включён. Клавиши и чувствительность мыши каждого игрока - на вкладке УПРАВЛЕНИЕ в его копии игры. ЗАКОНЧИТЬ закрывает остальные копии.");
    }
}
