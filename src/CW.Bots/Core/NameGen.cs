using System.Text;

namespace CW.Bots.Core
{
    /// <summary>Gamer tags of the kind a Contract Wars lobby was full of: EU and RU players, old accounts, new ones.</summary>
    public static class NameGen
    {
        private static readonly string[] Words =
        {
            "Ghost", "Viper", "Kodiak", "Frost", "Shadow", "Wolf", "Raven", "Tank", "Pixel", "Falcon",
            "Hunter", "Reaper", "Storm", "Blaze", "Nomad", "Spectre", "Havoc", "Cobra", "Titan", "Ranger",
            "Bandit", "Rogue", "Phantom", "Medved", "Volk", "Sokol", "Grom", "Vortex", "Echo", "Mamba",
            "Bison", "Lynx", "Jackal", "Orca", "Panther", "Rhino", "Scorpion", "Hornet", "Badger", "Moose",
            "Kraken", "Yeti", "Comet", "Rocket", "Cyborg", "Mantis", "Saber", "Bullet", "Recon", "Delta"
        };

        private static readonly string[] Soft =
        {
            "Potato", "Toaster", "Kebab", "Borsch", "Pelmen", "Waffle", "Noodle", "Pickle", "Muffin", "Taco",
            "Banana", "Cookie", "Duck", "Hamster", "Bacon", "Pancake", "Burrito", "Dumpling", "Sausage", "Turnip"
        };

        private static readonly string[] Given =
        {
            "dima", "sanya", "kolyan", "artyom", "vanya", "zhenya", "lexa", "misha", "pasha", "max",
            "tomas", "marek", "jonas", "kristjan", "andres", "lukas", "mateo", "olli", "nico", "sven",
            "rasmus", "pavel", "igor", "denis", "oleg", "tim", "alex", "robin", "kevin", "erik"
        };

        private static readonly string[] Surname =
        {
            "kowalski", "petrov", "smirnov", "tamm", "saar", "novak", "ivanov", "berg", "lind", "kask",
            "volkov", "sorokin", "mets", "horvat", "meyer", "nowak", "popov", "kuzmin", "rebane", "koppel"
        };

        private static readonly string[] Short =
        {
            "kxne", "zyro", "vexo", "nyx", "qwerty", "zxc", "fl1p", "rekz", "juno", "kaze", "lyte", "mido",
            "sh4de", "trix", "vyle", "w1nd", "yuki", "zinc", "ozzy", "rxn", "frozt", "kami", "neko", "reiz"
        };

        private static readonly string[] Clown =
        {
            "NotABot", "TeabagTom", "ur_mom_lol", "BigChungus", "aim_assist_on", "Sir_Camps_Alot",
            "NoScopeNancy", "CertifiedBot", "LagSwitchLarry", "KnifeOnlyKev", "PeekABoo", "DontShootPls",
            "IAmTheDanger", "BulletSponge", "SpinBot3000", "GrandmaGamer", "Lord_of_Lag", "Ctrl_Alt_Defeat"
        };

        private static readonly string[] TimmyCore =
        {
            "Destroyer", "Killer", "Sniper", "ProGamer", "Legend", "Slayer", "Gamer", "Warrior", "Dragon", "Ninja"
        };

        private static readonly string[] Tags =
        {
            "KZN", "RUS", "EST", "SPB", "MSK", "FIN", "PL", "777", "NV", "VX", "SKS", "GG", "ZOV", "WOLF",
            "TTK", "DMG", "HS", "AIM", "FRAG", "SAS", "ODIN", "TALL", "KEK", "BEAR", "USEC", "LZR"
        };

        public static string Nick(Rng rng, Persona p)
        {
            string n;
            switch (p.Type)
            {
                case Archetype.Clown:
                    n = rng.Chance(0.75f) ? rng.Pick(Clown) : Combine(rng, rng.Pick(Soft), rng.Pick(Soft));
                    break;
                case Archetype.Timmy:
                    n = TimmyName(rng);
                    break;
                case Archetype.Sweat:
                    n = rng.Chance(0.7f) ? rng.Pick(Short) : Leet(rng, rng.Pick(Words).ToLowerInvariant());
                    break;
                default:
                    n = GeneralName(rng);
                    break;
            }
            return Trim(n);
        }

        private static string GeneralName(Rng rng)
        {
            switch (rng.Next(9))
            {
                case 0: return rng.Pick(Words) + rng.Range(1, 100);
                case 1: return rng.Pick(Words) + rng.Pick(Words);
                case 2: return rng.Pick(Given) + "_" + rng.Pick(Surname);
                case 3: return rng.Pick(Given) + rng.Range(80, 100) + (rng.Chance(0.5f) ? "" : "x");
                case 4: return Leet(rng, rng.Pick(Words));
                case 5: return rng.Pick(Short);
                case 6: return rng.Pick(Given).ToUpperInvariant().Substring(0, 1) + rng.Pick(Given).Substring(1) + "." + rng.Pick(Surname).Substring(0, 1);
                case 7: return "Mr" + rng.Pick(Soft);
                default: return Combine(rng, rng.Pick(Words), rng.Pick(Soft));
            }
        }

        private static string TimmyName(Rng rng)
        {
            switch (rng.Next(5))
            {
                case 0: return "xX_" + rng.Pick(TimmyCore) + "_Xx";
                case 1: return rng.Pick(TimmyCore) + rng.Range(2005, 2016);
                case 2: return rng.Pick(Given) + rng.Range(100, 999);
                case 3: return "Pro" + rng.Pick(TimmyCore) + rng.Range(1, 99);
                default: return rng.Pick(Soft) + rng.Pick(TimmyCore);
            }
        }

        private static string Combine(Rng rng, string a, string b)
        {
            switch (rng.Next(3))
            {
                case 0: return a + b;
                case 1: return a + "_" + b;
                default: return (a + b).ToLowerInvariant();
            }
        }

        private static string Leet(Rng rng, string w)
        {
            var sb = new StringBuilder(w.Length);
            for (int i = 0; i < w.Length; i++)
            {
                char c = w[i];
                char lc = char.ToLowerInvariant(c);
                if (rng.Chance(0.5f))
                {
                    if (lc == 'e') { sb.Append('3'); continue; }
                    if (lc == 'a') { sb.Append('4'); continue; }
                    if (lc == 'o') { sb.Append('0'); continue; }
                    if (lc == 'i') { sb.Append('1'); continue; }
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static string Trim(string n)
        {
            if (n.Length > 16) n = n.Substring(0, 16);
            if (n == "Player" || n == "Guest") n += "_";
            return n;
        }

        public static string ClanTag(Rng rng, Persona p)
        {
            float chance = 0.12f + 0.4f * p.Skill;
            if (p.Is(Archetype.Timmy)) chance *= 0.3f;
            if (p.Is(Archetype.Sweat) || p.Is(Archetype.Tactician)) chance += 0.2f;
            return rng.Chance(chance) ? rng.Pick(Tags) : string.Empty;
        }
    }
}
