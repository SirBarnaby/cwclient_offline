using System;
using System.Collections.Generic;

namespace CW.Kex.GunGame
{
    /// <summary>One way through the 32 guns.</summary>
    internal sealed class GunPath
    {
        internal readonly string Id;
        private readonly string _nameEn, _nameRu, _descEn, _descRu;
        private readonly int[] _weapons;

        internal GunPath(string id, string nameEn, string nameRu, string descEn, string descRu, int[] weapons)
        {
            Id = id;
            _nameEn = nameEn;
            _nameRu = nameRu;
            _descEn = descEn;
            _descRu = descRu;
            _weapons = weapons;
        }

        internal bool IsRandom => _weapons == null;
        internal string Name => Text.Ru ? _nameRu : _nameEn;
        internal string Description => Text.Ru ? _descRu : _descEn;
        public override string ToString() { return Name; }

        /// <summary>The guns for one match, in order (a fresh shuffle for the random path).</summary>
        internal int[] Roll(Random rng)
        {
            if (_weapons != null) return (int[])_weapons.Clone();
            var pool = new List<int>(GunPaths.AllGuns);
            for (int i = pool.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                int t = pool[i]; pool[i] = pool[j]; pool[j] = t;
            }
            return pool.GetRange(0, GunPaths.Levels).ToArray();
        }
    }

    /// <summary>The gun game paths. Numbers are the game's Weapons indices; every gun is in the local cache.</summary>
    internal static class GunPaths
    {
        internal const int Levels = 32;

        /// <summary>The path a new install starts on.</summary>
        internal const string DefaultId = "easy_to_hard";

        internal static readonly GunPath[] All =
        {
            // Order from tools/gun_ease.py: time for an average player to get one kill, easiest first.
            new GunPath(DefaultId, "Easy to Hard", "От простого к сложному",
                "Every gun is harder to get a kill with than the one before: machine guns and assault rifles, then SMGs, marksman rifles and pistols. Bolt-action rifles are last.",
                "Каждый ствол сложнее предыдущего: пулемёты и автоматы, затем ПП, марксманские винтовки и пистолеты. В конце - болтовые винтовки.",
                new[] { 80, 75, 76, 34, 70, 66, 68, 18, 90, 4, 49, 71, 53, 86, 63, 11, 5, 43, 61, 78, 2, 3, 42, 67, 1, 69, 50, 60, 13, 14, 99, 21 }),
            new GunPath("arms_race", "Arms Race", "Гонка вооружений",
                "SMGs, then assault rifles, shotguns, sniper rifles and machine guns. The pistols come last: finish with the Desert Eagle.",
                "Пистолеты-пулемёты, затем автоматы, дробовики, снайперки и пулемёты. Пистолеты в конце: финиш с Desert Eagle.",
                new[] { 57, 49, 84, 59, 4, 10, 75, 34, 19, 45, 70, 71, 86, 53, 76, 55, 65, 31, 35, 25, 87, 83, 47, 41, 80, 12, 94, 2, 8, 29, 88, 50 }),
            new GunPath("pistols_first", "Classic", "Классика",
                "The original gun game order: pistols, shotguns, SMGs, rifles and snipers, with a machine gun to finish.",
                "Классический порядок: пистолеты, дробовики, ПП, автоматы и снайперки, финиш с пулемётом.",
                new[] { 0, 2, 7, 8, 94, 88, 29, 50, 91, 26, 25, 31, 4, 10, 84, 49, 59, 57, 98, 27, 75, 34, 11, 19, 71, 70, 86, 21, 83, 87, 72, 44 }),
            new GunPath("marksman", "Marksman", "Стрелок",
                "Every shot counts: heavy pistols, quiet rifles, battle rifles and a long run of sniper rifles. The Mosin is the last gun.",
                "Каждый выстрел на счету: мощные пистолеты, бесшумные автоматы, винтовки и снайперки. Последней будет Мосинка.",
                new[] { 42, 29, 69, 50, 24, 9, 54, 68, 85, 79, 58, 22, 23, 96, 77, 90, 33, 70, 13, 40, 41, 63, 83, 99, 47, 21, 37, 20, 64, 87, 73, 60 }),
            new GunPath("close_quarters", "Close Quarters", "Ближний бой",
                "Doors and corners: SMGs, shotguns and pistols only. The sawed-off is the last gun.",
                "Двери и углы: только ПП, дробовики и пистолеты. Последним будет обрез.",
                new[] { 61, 3, 30, 15, 18, 36, 93, 81, 48, 52, 59, 57, 74, 100, 65, 35, 31, 26, 25, 6, 89, 67, 32, 82, 51, 78, 28, 62, 43, 17, 14, 91 }),
            new GunPath("russian", "Russian Arsenal", "Русский арсенал",
                "Makarov to Mosin with only Russian guns: pistols, Kalashnikovs, Saigas, PKP machine guns and Dragunovs.",
                "От Макарова до Мосинки, только русское оружие: пистолеты, Калашниковы, Сайги, Печенег и Драгунов.",
                new[] { 0, 1, 17, 32, 82, 43, 62, 3, 10, 18, 81, 61, 31, 26, 6, 98, 27, 75, 39, 55, 45, 86, 24, 9, 54, 58, 12, 44, 80, 41, 83, 60 }),
            new GunPath("nato", "NATO Arsenal", "Арсенал НАТО",
                "Western guns only: Glocks and SIGs, MP7 and P90, M4, SCAR and HK rifles, finishing with the AWM.",
                "Только западное оружие: Glock и SIG, MP7 и P90, M4, SCAR и HK, финиш с AWM.",
                new[] { 2, 7, 8, 28, 88, 78, 94, 4, 57, 49, 84, 59, 93, 25, 35, 65, 34, 19, 11, 70, 53, 71, 76, 66, 77, 79, 90, 56, 95, 47, 99, 87 }),
            new GunPath("reverse", "Reverse", "Наоборот",
                "Arms Race backwards: start with the Desert Eagle and the snipers, end on a lowly SMG.",
                "Гонка вооружений задом наперёд: начало с Desert Eagle и снайперок, финиш со слабым ПП.",
                new[] { 50, 88, 29, 8, 2, 94, 12, 80, 41, 47, 83, 87, 25, 35, 31, 65, 55, 76, 53, 86, 71, 70, 45, 19, 34, 75, 10, 4, 59, 84, 49, 57 }),
            new GunPath("random", "Random", "Случайный",
                "32 different guns drawn at random for every match. Nobody knows the last gun until they get there.",
                "32 разных ствола, случайно для каждого матча. Последний ствол никто не знает заранее.",
                null),
        };

        /// <summary>Every gun the random path may draw: all 101 except the joke Thor pistol.</summary>
        internal static readonly int[] AllGuns = BuildAll();

        private static int[] BuildAll()
        {
            var list = new List<int>();
            for (int i = 0; i <= 100; i++)
                if (i != 92) list.Add(i);
            return list.ToArray();
        }

        internal static GunPath Find(string id)
        {
            foreach (var p in All)
                if (p.Id == id) return p;
            return All[0];
        }

        internal static int IndexOf(string id)
        {
            for (int i = 0; i < All.Length; i++)
                if (All[i].Id == id) return i;
            return 0;
        }
    }
}
