using System.Text;

namespace CW.Bots.Core
{
    /// <summary>
    /// Turns a clean line into how this person would actually type it: lowercase, no full stops,
    /// "u" and "ur", the odd typo (sometimes fixed with a "*word" follow-up), CAPS when tilted.
    /// </summary>
    public static class ChatStyle
    {
        private static readonly string[][] Speak =
        {
            new[] { "you", "u" }, new[] { "your", "ur" }, new[] { "you're", "ur" }, new[] { "are", "r" },
            new[] { "okay", "ok" }, new[] { "because", "cuz" }, new[] { "please", "pls" }, new[] { "people", "ppl" },
            new[] { "though", "tho" }, new[] { "really", "rly" }, new[] { "thanks", "thx" }, new[] { "what", "wat" },
            new[] { "going to", "gonna" }, new[] { "want to", "wanna" }, new[] { "don't know", "dunno" }
        };

        private const string Rows = "qwertyuiop|asdfghjkl|zxcvbnm";

        /// <summary>Returns the styled text; fix receives a "*word" correction line or null.</summary>
        public static string Apply(Rng rng, string text, Persona p, bool angry, out string fix)
        {
            fix = null;
            if (string.IsNullOrEmpty(text)) return text;

            bool keepCase = HasCapsWord(text);
            string s = text;

            if (p.TextSpeak) s = TextSpeak(rng, s);

            if (angry && rng.Chance(p.CapsWhenAngry)) return s.ToUpperInvariant();

            if (p.Lowercase && !keepCase) s = s.ToLowerInvariant();
            if (!p.Punctuates) s = StripEndPunctuation(s);

            string typoWord;
            s = Typo(rng, s, p.TypoRate * (angry ? 1.6f : 1f), out typoWord);
            if (typoWord != null && rng.Chance(0.25f + 0.4f * p.Skill)) fix = "*" + typoWord;
            return s;
        }

        private static bool HasCapsWord(string s)
        {
            int run = 0;
            for (int i = 0; i < s.Length; i++)
            {
                run = char.IsUpper(s[i]) ? run + 1 : 0;
                if (run >= 3) return true;
            }
            return false;
        }

        private static string TextSpeak(Rng rng, string s)
        {
            string padded = " " + s + " ";
            for (int i = 0; i < Speak.Length; i++)
            {
                if (!rng.Chance(0.75f)) continue;
                padded = ReplaceWord(padded, Speak[i][0], Speak[i][1]);
            }
            return padded.Substring(1, padded.Length - 2);
        }

        private static string ReplaceWord(string padded, string word, string with)
        {
            var sb = new StringBuilder(padded.Length);
            int i = 0;
            while (i < padded.Length)
            {
                if (i + word.Length <= padded.Length
                    && string.Compare(padded, i, word, 0, word.Length, System.StringComparison.OrdinalIgnoreCase) == 0
                    && i > 0 && !char.IsLetter(padded[i - 1])
                    && (i + word.Length >= padded.Length || !char.IsLetter(padded[i + word.Length])))
                {
                    sb.Append(with);
                    i += word.Length;
                }
                else
                {
                    sb.Append(padded[i]);
                    i++;
                }
            }
            return sb.ToString();
        }

        private static string StripEndPunctuation(string s)
        {
            int end = s.Length;
            while (end > 0 && s[end - 1] == '.') end--;
            return end == s.Length ? s : s.Substring(0, end);
        }

        private static string Typo(Rng rng, string s, float rate, out string fixedWord)
        {
            fixedWord = null;
            if (rate <= 0f) return s;
            string[] words = s.Split(' ');
            for (int w = 0; w < words.Length; w++)
            {
                string word = words[w];
                if (word.Length < 4 || !IsWord(word) || !rng.Chance(rate)) continue;
                fixedWord = word;
                words[w] = Mangle(rng, word);
                break;
            }
            return string.Join(" ", words);
        }

        private static bool IsWord(string w)
        {
            for (int i = 0; i < w.Length; i++) if (!char.IsLetter(w[i])) return false;
            return true;
        }

        private static string Mangle(Rng rng, string w)
        {
            int i = rng.Range(1, w.Length - 1);
            switch (rng.Next(4))
            {
                case 0: return w.Substring(0, i) + w[i + 1] + w[i] + w.Substring(i + 2);
                case 1: return w.Remove(i, 1);
                case 2: return w.Insert(i, w[i].ToString());
                default:
                    char n = Neighbour(rng, w[i]);
                    return w.Substring(0, i) + n + w.Substring(i + 1);
            }
        }

        private static char Neighbour(Rng rng, char c)
        {
            char lc = char.ToLowerInvariant(c);
            string[] rows = Rows.Split('|');
            for (int r = 0; r < rows.Length; r++)
            {
                int k = rows[r].IndexOf(lc);
                if (k < 0) continue;
                int j = k == 0 ? 1 : (k == rows[r].Length - 1 ? k - 1 : k + (rng.Chance(0.5f) ? 1 : -1));
                return char.IsUpper(c) ? char.ToUpperInvariant(rows[r][j]) : rows[r][j];
            }
            return c;
        }

        /// <summary>Seconds a person needs to read, think and type this.</summary>
        public static float TypingTime(Rng rng, string text, Persona p)
        {
            float think = rng.Range(0.5f, 1.8f);
            return think + (text == null ? 0 : text.Length) / MathX.Clamp(p.TypingCps, 1.5f, 12f);
        }
    }
}
