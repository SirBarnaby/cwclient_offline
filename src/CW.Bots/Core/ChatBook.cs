using System;
using System.Collections.Generic;

namespace CW.Bots.Core
{
    public sealed class ChatLine
    {
        public string Text;
        public string[] Tags;
        /// <summary>The facts this line's tags require: any one of them being true is enough for that tag.</summary>
        public Fact Facts;
    }

    /// <summary>What the line filter needs to know about the speaker right now.</summary>
    public struct Speaker
    {
        public Persona P;
        public float Tilt;
        public float Confidence;
        public bool Raging;
        public bool TeamGame;
        /// <summary>What is true about the moment being talked about.</summary>
        public Fact Facts;
    }

    /// <summary>
    /// The chat line database. Plain text so it can be edited in Notepad:
    /// <code>
    /// [killed_by_human]
    /// nice shot
    /// noob: how did you even see me
    /// toxic,rage: ARE YOU KIDDING ME
    /// first part // second message
    /// </code>
    /// Tags: skill (noob, regular, veteran, pro), archetype (rusher, rat, tactician, marksman,
    /// lurker, clown, tilter, chill, timmy, sweat, coward), attitude (toxic, nice), mood
    /// (rage, cocky, calm) and facts (<see cref="Facts.AllTags"/>: hs, knife, camper, again...).
    /// A tagged line only fits a speaker who matches every tag, and is preferred over untagged
    /// lines because it is that kind of player's own way of talking about that exact moment.
    ///
    /// A line that claims something ("nice headshot") must carry the fact tag for it ("hs:"),
    /// otherwise it is dropped when the file loads; <see cref="Dropped"/> lists what was dropped.
    /// </summary>
    public sealed class ChatBook
    {
        private readonly Dictionary<string, List<ChatLine>> _lines = new Dictionary<string, List<ChatLine>>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<string> _recent = new Queue<string>();
        private readonly HashSet<string> _recentSet = new HashSet<string>();
        private const int RecentMemory = 40;

        private readonly List<string> _dropped = new List<string>();

        public int Categories { get { return _lines.Count; } }

        /// <summary>Lines left out because they claim a fact their tags do not require.</summary>
        public IList<string> Dropped { get { return _dropped; } }

        public IEnumerable<string> CategoryNames { get { return _lines.Keys; } }

        public IList<ChatLine> Lines(string category)
        {
            List<ChatLine> l;
            return _lines.TryGetValue(category, out l) ? l : new List<ChatLine>();
        }

        public int Count(string category)
        {
            List<ChatLine> l;
            return _lines.TryGetValue(category, out l) ? l.Count : 0;
        }

        public static ChatBook Parse(string text)
        {
            var book = new ChatBook();
            book.Load(text);
            return book;
        }

        public void Load(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            List<ChatLine> current = null;
            string category = null;
            string[] rows = text.Replace("\r", string.Empty).Split('\n');
            for (int i = 0; i < rows.Length; i++)
            {
                string row = rows[i].Trim();
                if (row.Length == 0 || row[0] == '#') continue;

                if (row[0] == '[' && row[row.Length - 1] == ']')
                {
                    category = row.Substring(1, row.Length - 2).Trim().ToLowerInvariant();
                    if (!_lines.TryGetValue(category, out current))
                    {
                        current = new List<ChatLine>();
                        _lines[category] = current;
                    }
                    continue;
                }
                if (current == null) continue;
                var line = ParseLine(row);
                if (ChatLint.Sound(line, category)) current.Add(line);
                else _dropped.Add(row);
            }
        }

        private static ChatLine ParseLine(string row)
        {
            int colon = row.IndexOf(':');
            if (colon > 0 && colon < 40)
            {
                string head = row.Substring(0, colon);
                if (LooksLikeTags(head))
                {
                    string[] tags = head.Split(',');
                    Fact facts = Fact.None;
                    for (int t = 0; t < tags.Length; t++)
                    {
                        tags[t] = tags[t].Trim().ToLowerInvariant();
                        facts |= Facts.FromTag(tags[t]);
                    }
                    return new ChatLine { Text = row.Substring(colon + 1).Trim(), Tags = tags, Facts = facts };
                }
            }
            return new ChatLine { Text = row, Tags = new string[0] };
        }

        private static bool LooksLikeTags(string head)
        {
            for (int i = 0; i < head.Length; i++)
            {
                char c = head[i];
                if (!(char.IsLetter(c) || c == ',' || c == ' ')) return false;
            }
            string[] parts = head.Split(',');
            for (int i = 0; i < parts.Length; i++) if (!IsKnownTag(parts[i].Trim().ToLowerInvariant())) return false;
            return true;
        }

        private static readonly string[] KnownTags =
        {
            "noob", "regular", "veteran", "pro", "elite",
            "rusher", "rat", "tactician", "marksman", "lurker", "clown", "tilter", "chill", "timmy", "sweat", "coward",
            "toxic", "nice", "rage", "cocky", "calm", "team", "ffa"
        };

        private static bool IsKnownTag(string t) { return Array.IndexOf(KnownTags, t) >= 0 || Facts.FromTag(t) != Fact.None; }

        public static bool Fits(ChatLine line, Speaker s)
        {
            for (int i = 0; i < line.Tags.Length; i++) if (!TagFits(line.Tags[i], s)) return false;
            return true;
        }

        private static bool TagFits(string tag, Speaker s)
        {
            var p = s.P;
            switch (tag)
            {
                case "noob": return p.Tier == 0;
                case "regular": return p.Tier == 1;
                case "veteran": return p.Tier == 2;
                case "pro":
                case "elite": return p.Tier == 3;
                case "toxic": return p.Toxicity >= 0.5f;
                case "nice": return p.Toxicity < 0.3f;
                case "rage": return s.Raging || s.Tilt > 0.7f;
                case "cocky": return s.Confidence > 0.68f;
                case "calm": return s.Tilt < 0.35f;
                case "team": return s.TeamGame;
                case "ffa": return !s.TeamGame;
                default:
                    Fact f = Facts.FromTag(tag);
                    if (f != Fact.None) return (s.Facts & f) != Fact.None;
                    return string.Equals(tag, p.Tag, StringComparison.Ordinal);
            }
        }

        /// <summary>A line for this speaker, or null when the category has nothing that fits.</summary>
        public string Pick(Rng rng, string category, Speaker s)
        {
            List<ChatLine> all;
            if (!_lines.TryGetValue(category, out all) || all.Count == 0) return null;

            var pool = new List<ChatLine>();
            var weights = new List<float>();
            for (int i = 0; i < all.Count; i++)
            {
                var l = all[i];
                if (!Fits(l, s)) continue;
                float w = l.Tags.Length == 0 ? 1f : 2.5f + l.Tags.Length;
                if (_recentSet.Contains(l.Text)) w *= 0.05f;
                pool.Add(l);
                weights.Add(w);
            }
            if (pool.Count == 0) return null;

            int idx = rng.Weighted(weights.ToArray());
            string text = pool[idx < 0 ? 0 : idx].Text;
            Remember(text);
            return text;
        }

        private void Remember(string text)
        {
            if (_recentSet.Contains(text)) return;
            _recent.Enqueue(text);
            _recentSet.Add(text);
            while (_recent.Count > RecentMemory) _recentSet.Remove(_recent.Dequeue());
        }

        /// <summary>Fill {name}, {me}, {k}, {d}, {streak}, {map}, {weapon}.</summary>
        public static string Fill(string text, IDictionary<string, string> vars)
        {
            if (text.IndexOf('{') < 0 || vars == null) return text;
            foreach (var kv in vars) text = text.Replace("{" + kv.Key + "}", kv.Value ?? string.Empty);
            return text;
        }
    }
}
