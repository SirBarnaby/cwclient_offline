using System;

namespace CW.Bots.Core
{
    /// <summary>What the bots know about one gun, from the game's own weapon data.</summary>
    public sealed class WeaponFacts
    {
        /// <summary>The game's weapon index (the order of its weapon list).</summary>
        public int Index;
        public string Type;
        public string ShortName;
        /// <summary>Armoury block 0..6: how far into the game the gun unlocks.</summary>
        public int Block;
        public bool Premium;
        public int Damage;
        /// <summary>How well it goes through cover (5 for a sawn-off, 80 for the heaviest rifle).</summary>
        public int Pierce;
        public int Mag;
    }

    /// <summary>
    /// The 101 guns of Contract Wars 1.6797, in the game's own order. Used to give low-level accounts
    /// early guns and old accounts late ones, and to know which guns shoot through thin cover.
    /// </summary>
    public static class WeaponBook
    {
        /// <summary>From this pierce value up, shooting through a thin wall is worth trying.</summary>
        public const int WallbangPierce = 30;
        public const int MaxBlock = 6;

        public static readonly WeaponFacts[] All =
        {
            W(0, "pm", "PM", 0, false, 30, 10, 8),
            W(1, "aps", "APS", 0, false, 30, 10, 20),
            W(2, "glock", "Glock 18", 1, true, 20, 15, 30),
            W(3, "kedr", "Kedr", 0, false, 21, 20, 20),
            W(4, "mp5k", "H&K MP5k", 0, false, 31, 20, 30),
            W(5, "kac_pdw", "КАС PDW", 0, false, 40, 35, 30),
            W(6, "IJ52", "IZH-43", 0, false, 200, 5, 2),
            W(7, "usp_match", "USP", 1, false, 49, 30, 12),
            W(8, "p226", "P226R", 1, false, 38, 35, 12),
            W(9, "SR3M", "SR3M", 1, true, 40, 35, 30),
            W(10, "Bizon2", "Bizon2", 1, false, 39, 20, 64),
            W(11, "SCARL", "SCAR-L", 1, false, 34, 25, 30),
            W(12, "rpk74", "RPK-74", 1, false, 36, 20, 45),
            W(13, "tkpd1", "TKPD", 0, true, 170, 60, 10),
            W(14, "RJ", "RJ", 0, true, 150, 10, 5),
            W(15, "mp5sd6", "MP5SD6", 0, true, 25, 20, 30),
            W(16, "wilson", "Operator", 2, false, 45, 38, 10),
            W(17, "pernach", "Pernach", 2, true, 35, 25, 27),
            W(18, "veresk", "Veresk", 2, false, 34, 30, 30),
            W(19, "hk416c", "HK416c", 2, false, 33, 30, 30),
            W(20, "tkpds", "TKPDS", 1, true, 160, 60, 10),
            W(21, "sv98", "sv98", 0, false, 120, 65, 10),
            W(22, "m14cqb", " m14cqb", 1, true, 61, 42, 20),
            W(23, "m14s", "EBR S", 2, true, 82, 52, 20),
            W(24, "val", "VAL", 2, true, 40, 35, 20),
            W(25, "benelli", "M3 mod.2", 1, false, 200, 10, 5),
            W(26, "mr133", "MP-133", 2, false, 220, 10, 7),
            W(27, "akms", "akms", 0, true, 48, 42, 30),
            W(28, "beretta", "Beretta", 3, false, 38, 30, 15),
            W(29, "python", "Python", 3, false, 70, 45, 6),
            W(30, "scorpion", "Skorpion", 3, false, 27, 25, 30),
            W(31, "saiga", "Saiga", 3, false, 150, 10, 8),
            W(32, "gsh18", "gsh18", 3, true, 55, 55, 18),
            W(33, "rfb", "rfb", 3, false, 62, 40, 20),
            W(34, "vltor", "m4", 3, false, 36, 30, 30),
            W(35, "ksg", "ksg", 3, true, 280, 25, 14),
            W(36, "pdr", "PDR", 2, false, 34, 30, 30),
            W(37, "dtsrs", "DTSRS", 3, true, 79, 35, 20),
            W(38, "akms_gold", "akmsgold", 1, true, 47, 42, 30),
            W(39, "ak105", "ak-105", 4, false, 41, 30, 30),
            W(40, "dtsrs2", "DTSRSCQB", 2, true, 75, 35, 20),
            W(41, "vss", "Vintorez", 4, false, 61, 35, 10),
            W(42, "usp", "USP Match", 2, true, 44, 30, 12),
            W(43, "pmm", "PMM-12", 0, true, 55, 25, 12),
            W(44, "PKP", "RPKT", 4, false, 44, 30, 75),
            W(45, "aek", "aek", 4, true, 38, 35, 30),
            W(46, "berettaPre", "Beretta", 4, true, 37, 30, 15),
            W(47, "M40A6", "M40A6", 2, false, 110, 55, 10),
            W(48, "mp5spec", "MP5SDS", 6, true, 25, 20, 30),
            W(49, "p90", "P90", 4, false, 27, 20, 50),
            W(50, "DE", "DE", 0, true, 110, 25, 7),
            W(51, "sphinx", "Sphinx", 4, false, 42, 35, 12),
            W(52, "p90_prem", "P90 DEVGRU", 5, true, 31, 20, 50),
            W(53, "g36c", "G36C", 3, true, 37, 30, 30),
            W(54, "_9a91", "9A-91", 4, false, 45, 30, 20),
            W(55, "ak12", "AK12", 4, true, 43, 30, 50),
            W(56, "iar", "IAR", 1, true, 34, 25, 100),
            W(57, "mp7", "MP7", 3, false, 29, 35, 40),
            W(58, "sks", "SKS", 5, true, 73, 40, 30),
            W(59, "kriss", "Vector SMG", 3, false, 34, 20, 30),
            W(60, "mosina", "Mosin", 0, true, 140, 55, 5),
            W(61, "pph", "PPSH-41", 0, true, 26, 25, 71),
            W(62, "tt", "TT", 6, true, 63, 55, 8),
            W(63, "svu", "SVU-AS", 5, false, 70, 40, 10),
            W(64, "t5000", "ORSIS", 5, true, 160, 70, 10),
            W(65, "spas", "SPAS-12", 5, false, 245, 15, 8),
            W(66, "noveske", "Noveske", 5, true, 36, 30, 30),
            W(67, "glock17", "G17 DEVGRU", 0, false, 36, 30, 17),
            W(68, "val_mod3", "AS VAL MOD.3", 6, true, 40, 35, 30),
            W(69, "sw", "S&W Stealth Hunter", 5, true, 88, 45, 6),
            W(70, "scarh", "FN SCAR-H", 5, false, 47, 30, 20),
            W(71, "auga3", "AUG A3", 2, false, 36, 30, 30),
            W(72, "rpd", "RPD", 5, false, 43, 30, 100),
            W(73, "vihlop", "Vikhlop", 6, true, 200, 80, 5),
            W(74, "saigaFull", "Saiga FA", 6, true, 110, 10, 20),
            W(75, "ak74", "AK-74", 3, true, 44, 35, 30),
            W(76, "acr", "ACR-C", 4, true, 35, 30, 40),
            W(77, "hk417", "HK 417D", 2, true, 60, 35, 20),
            W(78, "fnp45t", "FNP-45T", 5, false, 45, 35, 15),
            W(79, "x95", "X95-R", 5, false, 35, 30, 30),
            W(80, "pecheneg", "Pecheneg", 6, true, 77, 55, 100),
            W(81, "vityaz", "Vityaz", 6, true, 38, 30, 30),
            W(82, "grach", "Grach", 4, false, 48, 45, 18),
            W(83, "svd", "SVD-S", 3, false, 88, 40, 10),
            W(84, "ump", "UMP45", 4, true, 44, 35, 25),
            W(85, "mdr", "DT MDR", 4, true, 55, 40, 20),
            W(86, "an94", "Abakan", 5, false, 37, 30, 30),
            W(87, "awm", "AWM-F", 4, false, 170, 55, 5),
            W(88, "c1911", "1911", 5, false, 50, 30, 7),
            W(89, "uzi", "UZI PRO", 6, true, 23, 15, 25),
            W(90, "sa58", "SA58", 5, true, 48, 40, 30),
            W(91, "ij43c", "Sawed-off", 2, false, 250, 10, 2),
            W(92, "thor", "Thor", 1, true, 400, 15, 1),
            W(93, "mpx", "MPX", 5, true, 33, 35, 30),
            W(94, "fseven", "5-7", 4, false, 36, 45, 30),
            W(95, "hk243", "HK243", 2, true, 31, 30, 100),
            W(96, "qbu", "QBU-88", 1, false, 60, 55, 10),
            W(97, "mdrc", "MDR-C", 2, true, 36, 30, 30),
            W(98, "aksu", "AKS74U", 0, false, 38, 30, 30),
            W(99, "isr", "ISR", 4, false, 108, 45, 10),
            W(100, "fabarm", "Fabarm", 3, true, 150, 10, 9)
        };

        private static WeaponFacts W(int index, string type, string shortName, int block, bool premium, int damage, int pierce, int mag)
        {
            return new WeaponFacts { Index = index, Type = type, ShortName = shortName, Block = block, Premium = premium, Damage = damage, Pierce = pierce, Mag = mag };
        }

        public static WeaponFacts At(int index) { return index >= 0 && index < All.Length ? All[index] : null; }

        /// <summary>Looks a gun up by the name the game shows for it (short name or type).</summary>
        public static WeaponFacts Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < All.Length; i++)
                if (string.Equals(All[i].ShortName, name, StringComparison.OrdinalIgnoreCase) || string.Equals(All[i].Type, name, StringComparison.OrdinalIgnoreCase)) return All[i];
            return null;
        }

        /// <summary>The highest armoury block an account of this level has reached.</summary>
        public static int BlockFor(int level)
        {
            if (level < 8) return 0;
            if (level < 15) return 1;
            if (level < 25) return 2;
            if (level < 35) return 3;
            if (level < 45) return 4;
            if (level < 55) return 5;
            return MaxBlock;
        }
    }
}
