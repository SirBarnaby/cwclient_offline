using System;
using System.Collections.Generic;

namespace CW.Bots.Core
{
    public enum Intent
    {
        None,
        Greeting,
        GoodGame,
        Easy,
        Insult,
        BotAccusation,
        Question,
        Laugh,
        Apology,
        Compliment,
        Thanks,
        Taunt,
        Farewell
    }

    /// <summary>Reads what the human typed and decides what kind of reply it deserves.</summary>
    public static class ChatBrain
    {
        private static readonly string[] GreetWords = { "hi", "hello", "hey", "yo", "sup", "hola", "privet", "tere", "hallo", "heya", "hii", "wassup", "howdy" };
        private static readonly string[] GgWords = { "gg", "ggwp", "ggs", "gg wp", "good game", "wp gg" };
        private static readonly string[] EzWords = { "ez", "ezz", "ezzz", "easy", "too easy", "ez game", "gg ez", "izi" };
        private static readonly string[] InsultWords = { "noob", "nub", "n00b", "trash", "garbage", "bad", "suck", "sucks", "idiot", "loser", "dog", "cringe", "clown", "bozo", "dogwater", "uninstall", "camper", "hacker", "cheater", "stupid" };
        private static readonly string[] BotWords = { "bot", "bots", "ai", "npc", "robot", "botted" };
        private static readonly string[] LaughWords = { "lol", "lmao", "xd", "haha", "hahaha", "kek", "ahah", "rofl", "lul", "xdd" };
        private static readonly string[] SorryWords = { "sorry", "sry", "my bad", "mb", "oops", "soz" };
        private static readonly string[] NiceWords = { "nice", "ns", "wp", "well played", "nice shot", "good shot", "gj", "nt", "nice one", "insane" };
        private static readonly string[] ThanksWords = { "ty", "thx", "thanks", "thank you", "tnx" };
        private static readonly string[] TauntWords = { "sit", "rekt", "owned", "get good", "cry", "too bad", "bye bye", "cya", "1v1" };
        private static readonly string[] ByeWords = { "bye", "gtg", "g2g", "cya later", "gn", "good night", "im out", "leaving" };
        private static readonly string[] QuestionStarts = { "how", "where", "what", "why", "who", "when", "which", "can", "do", "does", "is", "are", "anyone" };

        public static Intent Classify(string msg)
        {
            string m = Normalize(msg);
            if (m.Length == 0) return Intent.None;

            if (ContainsAny(m, BotWords) && (m.IndexOf('?') >= 0 || m.StartsWith("are") || m.StartsWith("is") || m.Contains("u bot") || m.Contains("you bot") || m.Contains(" bot") || m == "bot" || m == "bots"))
                return Intent.BotAccusation;
            if (ContainsAny(m, EzWords)) return Intent.Easy;
            if (ContainsAny(m, GgWords)) return Intent.GoodGame;
            if (ContainsAny(m, InsultWords)) return Intent.Insult;
            if (ContainsAny(m, TauntWords)) return Intent.Taunt;
            if (ContainsAny(m, SorryWords)) return Intent.Apology;
            if (ContainsAny(m, ThanksWords)) return Intent.Thanks;
            if (ContainsAny(m, NiceWords)) return Intent.Compliment;
            if (ContainsAny(m, ByeWords)) return Intent.Farewell;
            if (StartsWithAny(m, GreetWords)) return Intent.Greeting;
            if (ContainsAny(m, LaughWords)) return Intent.Laugh;
            if (m.IndexOf('?') >= 0 || StartsWithAny(m, QuestionStarts)) return Intent.Question;
            return Intent.None;
        }

        public static string CategoryFor(Intent intent)
        {
            switch (intent)
            {
                case Intent.Greeting: return "reply_hello";
                case Intent.GoodGame: return "reply_gg";
                case Intent.Easy: return "reply_ez";
                case Intent.Insult: return "reply_insult";
                case Intent.BotAccusation: return "reply_bot";
                case Intent.Question: return "reply_question";
                case Intent.Laugh: return "reply_laugh";
                case Intent.Apology: return "reply_sorry";
                case Intent.Compliment: return "reply_nice";
                case Intent.Thanks: return "reply_thanks";
                case Intent.Taunt: return "reply_taunt";
                case Intent.Farewell: return "reply_bye";
                default: return null;
            }
        }

        /// <summary>How much this message stings (feeds tilt).</summary>
        public static float Sting(Intent intent)
        {
            switch (intent)
            {
                case Intent.Easy: return 0.12f;
                case Intent.Insult: return 0.08f;
                case Intent.Taunt: return 0.07f;
                case Intent.BotAccusation: return 0.03f;
                default: return 0f;
            }
        }

        /// <summary>
        /// Chance that one particular bot answers. Addressed bots almost always do; otherwise only
        /// a few in the lobby speak up, the chatty and the provoked first, like a real server.
        /// </summary>
        public static float ReplyChance(Intent intent, Persona p, bool addressed, bool involved, int lobbySize)
        {
            if (intent == Intent.None) return addressed ? 0.55f * (0.4f + p.Chattiness) : 0f;
            float crowd = 1f / Math.Max(1f, (float)Math.Sqrt(Math.Max(1, lobbySize)));
            float c = p.Chattiness * crowd;
            switch (intent)
            {
                case Intent.Greeting: c *= 1.2f; break;
                case Intent.GoodGame: c = 0.25f + 0.6f * p.Chattiness; break;
                case Intent.Easy: c *= 0.7f + p.Toxicity * 2f; break;
                case Intent.Insult: c *= 0.6f + p.Toxicity * 1.6f + (1f - p.Composure); break;
                case Intent.BotAccusation: c *= 1.5f + p.Humor; break;
                case Intent.Question: c *= 0.9f; break;
                case Intent.Laugh: c *= 0.5f + p.Humor; break;
                case Intent.Taunt: c *= 0.5f + p.Toxicity * 1.5f; break;
                default: c *= 0.8f; break;
            }
            if (involved) c = c * 2f + 0.25f;
            if (addressed) c = 0.9f;
            return MathX.Clamp01(c);
        }

        public static bool Mentions(string msg, string nick)
        {
            if (string.IsNullOrEmpty(msg) || string.IsNullOrEmpty(nick)) return false;
            string m = msg.ToLowerInvariant();
            string n = nick.ToLowerInvariant();
            // Whole words only: "Ace" is not addressed by "nice race".
            if (HasWord(m, n)) return true;
            string core = Core(n);
            return core.Length >= 4 && HasWord(m, core);
        }

        private static string Core(string nick)
        {
            var chars = new List<char>();
            for (int i = 0; i < nick.Length; i++) if (char.IsLetter(nick[i])) chars.Add(nick[i]);
            string s = new string(chars.ToArray());
            if (s.StartsWith("xx")) s = s.Substring(2);
            if (s.EndsWith("xx")) s = s.Substring(0, s.Length - 2);
            return s;
        }

        private static string Normalize(string msg)
        {
            if (msg == null) return string.Empty;
            return msg.Trim().ToLowerInvariant();
        }

        private static bool ContainsAny(string m, string[] words)
        {
            for (int i = 0; i < words.Length; i++)
                if (HasWord(m, words[i]) || HasWord(m, words[i] + "s")) return true;
            return false;
        }

        private static bool StartsWithAny(string m, string[] words)
        {
            for (int i = 0; i < words.Length; i++)
            {
                string w = words[i];
                if (m.StartsWith(w, StringComparison.Ordinal) && (m.Length == w.Length || !char.IsLetter(m[w.Length]))) return true;
            }
            return false;
        }

        /// <summary>Whole-word (or whole-phrase) match.</summary>
        public static bool HasWord(string m, string w)
        {
            int from = 0;
            while (true)
            {
                int i = m.IndexOf(w, from, StringComparison.Ordinal);
                if (i < 0) return false;
                bool left = i == 0 || !char.IsLetterOrDigit(m[i - 1]);
                int end = i + w.Length;
                bool right = end >= m.Length || !char.IsLetterOrDigit(m[end]);
                if (left && right) return true;
                from = i + 1;
            }
        }
    }
}
