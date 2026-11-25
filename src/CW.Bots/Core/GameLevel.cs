using System;

namespace CW.Bots.Core
{
    /// <summary>The "bot game level" setting: how far along their accounts the bots are.</summary>
    public enum LevelBand
    {
        Low,
        Mid,
        High,
        Max,
        /// <summary>Every bot keeps its own account level (new accounts next to old ones).</summary>
        Mixed
    }

    public enum WeaponTier
    {
        /// <summary>Starter guns as they come.</summary>
        Stock,
        /// <summary>Better guns, an attachment or two.</summary>
        SomeMods,
        /// <summary>Good guns, fully kitted.</summary>
        Tuned,
        /// <summary>The W-task version of the gun, the reward for finishing its weapon task.</summary>
        WTask
    }

    /// <summary>What an account of a given level brings into a match. Independent of how well it plays.</summary>
    public sealed class Outfit
    {
        public int Level;
        /// <summary>How many skills from the skill tree are unlocked.</summary>
        public int SkillCount;
        /// <summary>0 none, 1 SVS, 2 LBT 6094, 3 Defender-2, 4 FORT Redut T5, 5 FORT Rosich with helmet.</summary>
        public int ArmourTier;
        public WeaponTier Weapon;
        /// <summary>0 none, 1 common, 2 rare.</summary>
        public int Camo;
        /// <summary>How many careerist skills are active (only on the oldest accounts).</summary>
        public int CareeristSkills;
        /// <summary>0..3: rank of the sonar and mortar supports.</summary>
        public int SupportTier;
        /// <summary>0..2: grenade skill rank (extra grenades, range).</summary>
        public int GrenadeTier;

        public bool Fort { get { return ArmourTier >= 4; } }
    }

    public static class GameLevel
    {
        public const int MaxLevel = 70;
        private static readonly string[] Names = { "low", "mid", "high", "max", "mixed" };
        private static readonly int[] From = { 1, 15, 35, 55 };
        private static readonly int[] To = { 14, 34, 54, MaxLevel };

        public static string NameOf(LevelBand band) { return Names[(int)band]; }

        public static bool TryParse(string text, out LevelBand band)
        {
            band = LevelBand.Mixed;
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.Trim().ToLowerInvariant();
            for (int i = 0; i < Names.Length; i++)
                if (Names[i] == t || i.ToString() == t) { band = (LevelBand)i; return true; }
            return false;
        }

        /// <summary>
        /// The account level a bot shows up with. Seeded by the identity so the same person has the
        /// same level every match in a band; in <see cref="LevelBand.Mixed"/> it is their own level.
        /// </summary>
        public static int LevelFor(LevelBand band, ulong seed, int ownLevel)
        {
            if (band == LevelBand.Mixed) return (int)MathX.Clamp(ownLevel, 1, MaxLevel);
            int b = (int)band;
            var rng = new Rng(seed ^ 0x51ED270B1F9A3D47UL);
            return rng.Range(From[b], To[b] + 1);
        }

        public static LevelBand BandOf(int level)
        {
            for (int i = 0; i < To.Length; i++) if (level <= To[i]) return (LevelBand)i;
            return LevelBand.Max;
        }

        /// <summary>What an account of this level owns. Seeded, so an identity keeps its kit.</summary>
        public static Outfit OutfitFor(int level, ulong seed)
        {
            int lv = (int)MathX.Clamp(level, 1, MaxLevel);
            var rng = new Rng(seed ^ 0x2545F4914F6CDD1DUL ^ (ulong)lv);
            var o = new Outfit { Level = lv };

            o.SkillCount = (int)MathX.Clamp((float)Math.Round(lv * 1.55f + rng.Gauss(0f, 3f)), lv < 5 ? 0 : 2, 112);

            // Armour: the line unlocks with level; some accounts lag one step behind, never ahead.
            int armour = lv < 5 ? 0 : lv < 15 ? 1 : lv < 30 ? 2 : lv < 45 ? 3 : lv < 60 ? 4 : 5;
            if (armour > 0 && armour < 4 && rng.Chance(0.25f)) armour--;
            if (lv >= 55 && armour < 4) armour = 4;
            o.ArmourTier = armour;

            if (lv < 15) o.Weapon = WeaponTier.Stock;
            else if (lv < 35) o.Weapon = rng.Chance(0.25f) ? WeaponTier.Stock : WeaponTier.SomeMods;
            else if (lv < 55) o.Weapon = rng.Chance(0.3f) ? WeaponTier.SomeMods : WeaponTier.Tuned;
            else o.Weapon = rng.Chance(0.6f) ? WeaponTier.WTask : WeaponTier.Tuned;

            float camoChance = MathX.Lerp(0f, 0.85f, (lv - 10) / 50f);
            if (rng.Chance(camoChance)) o.Camo = lv >= 50 && rng.Chance(0.35f) ? 2 : 1;

            if (lv >= 55) o.CareeristSkills = rng.Range(1, 5);
            o.SupportTier = lv < 20 ? 0 : lv < 35 ? 1 : lv < 50 ? 2 : 3;
            o.GrenadeTier = lv < 12 ? 0 : lv < 40 ? 1 : 2;
            return o;
        }
    }
}
