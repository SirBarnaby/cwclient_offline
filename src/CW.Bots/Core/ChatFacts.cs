using System;
using System.Collections.Generic;

namespace CW.Bots.Core
{
    /// <summary>
    /// Things that are true about the moment a bot might comment on. A chat line that talks about
    /// one of these (a headshot, a knife, a camper...) can only be said when the fact is set, so
    /// bots never describe something that did not happen.
    /// </summary>
    [Flags]
    public enum Fact
    {
        None = 0,
        Headshot = 1 << 0,
        Knife = 1 << 1,
        Grenade = 1 << 2,
        Mortar = 1 << 3,
        /// <summary>The kill was from far away (40 m or more).</summary>
        LongRange = 1 << 4,
        /// <summary>The kill was within a few metres.</summary>
        PointBlank = 1 << 5,
        /// <summary>The killer shot through cover without seeing the victim.</summary>
        ThroughWall = 1 << 6,
        /// <summary>The victim was facing away.</summary>
        FromBehind = 1 << 7,
        /// <summary>The other player had been sitting in one place.</summary>
        Camper = 1 << 8,
        /// <summary>Same killer and victim as the last time (at least twice in a row).</summary>
        Again = 1 << 9,
        /// <summary>The other player has killed the speaker three times or more.</summary>
        Nemesis = 1 << 10,
        /// <summary>The speaker just killed the player who last killed them.</summary>
        Revenge = 1 << 11,
        /// <summary>The speaker is on a streak of three or more.</summary>
        Streak = 1 << 12,
        /// <summary>The victim was on a streak of three or more.</summary>
        EndedStreak = 1 << 13,
        /// <summary>The other player is the human.</summary>
        Human = 1 << 14,
        TopOfBoard = 1 << 15,
        BottomOfBoard = 1 << 16,
        Winning = 1 << 17,
        Losing = 1 << 18,
        /// <summary>The speaker is the last one alive on their team.</summary>
        LastAlive = 1 << 19,
        /// <summary>The victim had been alive for under four seconds.</summary>
        SpawnKill = 1 << 20,
        /// <summary>The killer walked away with a sliver of health.</summary>
        LowHealthLeft = 1 << 21,
        /// <summary>First kill of the match.</summary>
        FirstBlood = 1 << 22,
        /// <summary>The killer emptied most of a magazine doing it.</summary>
        Spray = 1 << 23,
        /// <summary>The speaker has a long losing record against this player from earlier matches.</summary>
        Grudge = 1 << 24,
        /// <summary>The speaker is in a clan stack this match.</summary>
        Clanmate = 1 << 25,
        /// <summary>A clan stack is playing and the speaker is not in it.</summary>
        Stack = 1 << 26,
        /// <summary>Things nobody tracks (peeks, flanks, reloads). No tag sets it, so lines that claim them are never used.</summary>
        Unknowable = 1 << 30
    }

    public static class Facts
    {
        private static readonly string[] Tags =
        {
            "hs", "knife", "nade", "mortar", "long", "close", "wall", "behind", "camper", "again", "nemesis", "revenge",
            "streak", "ended", "human", "top", "bottom", "winning", "losing", "last", "spawn", "oneshot", "first", "spray",
            "grudge", "clan", "stack"
        };

        public static IList<string> AllTags { get { return Tags; } }

        /// <summary>The fact a chat-file tag stands for, or None when the tag is not a fact tag.</summary>
        public static Fact FromTag(string tag)
        {
            int i = Array.IndexOf(Tags, tag);
            return i < 0 ? Fact.None : (Fact)(1 << i);
        }
    }

    /// <summary>
    /// Checks chat lines against the facts they are filed under. A line that uses a claim word
    /// ("headshot", "camper", "again"...) must carry the tag for that claim, otherwise it could be
    /// said when the claim is false. Lines that fail are left out when the chat file is loaded,
    /// which also covers lines the player adds by hand.
    /// </summary>
    public static class ChatLint
    {
        private struct Claim
        {
            internal string Word;
            internal Fact Needs;
        }

        private static Claim C(string word, Fact needs) { return new Claim { Word = word, Needs = needs }; }

        private static readonly Claim[] Claims =
        {
            C("headshot", Fact.Headshot), C("hs", Fact.Headshot), C("head", Fact.Headshot), C("dome", Fact.Headshot), C("domed", Fact.Headshot),
            C("knife", Fact.Knife), C("knifed", Fact.Knife), C("stab", Fact.Knife), C("stabbed", Fact.Knife), C("shanked", Fact.Knife),
            C("nade", Fact.Grenade), C("grenade", Fact.Grenade), C("nades", Fact.Grenade), C("naded", Fact.Grenade),
            C("mortar", Fact.Mortar), C("mortars", Fact.Mortar),
            C("snipe", Fact.LongRange), C("sniped", Fact.LongRange), C("across the map", Fact.LongRange), C("range", Fact.LongRange),
            C("point blank", Fact.PointBlank), C("in my face", Fact.PointBlank),
            C("wall", Fact.ThroughWall), C("walls", Fact.ThroughWall), C("wallbang", Fact.ThroughWall), C("through", Fact.ThroughWall),
            C("behind", Fact.FromBehind), C("backstab", Fact.FromBehind), C("my back", Fact.FromBehind),
            C("camp", Fact.Camper), C("camper", Fact.Camper), C("camping", Fact.Camper), C("campers", Fact.Camper), C("corner", Fact.Camper),
            C("again", Fact.Again | Fact.Nemesis | Fact.Grudge), C("every time", Fact.Nemesis), C("stop killing me", Fact.Nemesis), C("same guy", Fact.Again | Fact.Nemesis),
            C("revenge", Fact.Revenge), C("payback", Fact.Revenge), C("got you back", Fact.Revenge),
            C("streak", Fact.Streak | Fact.EndedStreak), C("shut down", Fact.EndedStreak), C("unstoppable", Fact.Streak),
            C("top frag", Fact.TopOfBoard), C("carrying", Fact.TopOfBoard), C("carry", Fact.TopOfBoard),
            C("last place", Fact.BottomOfBoard), C("bottom frag", Fact.BottomOfBoard),
            C("winning", Fact.Winning), C("losing", Fact.Losing), C("comeback", Fact.Losing),
            C("last alive", Fact.LastAlive), C("clutch", Fact.LastAlive), C("1v", Fact.LastAlive),
            C("spawn", Fact.SpawnKill), C("spawned", Fact.SpawnKill), C("spawnkill", Fact.SpawnKill),
            C("one hp", Fact.LowHealthLeft), C("1hp", Fact.LowHealthLeft), C("1 hp", Fact.LowHealthLeft), C("one shot", Fact.LowHealthLeft), C("so low", Fact.LowHealthLeft),
            C("first blood", Fact.FirstBlood),
            C("spray", Fact.Spray), C("sprayed", Fact.Spray), C("whole mag", Fact.Spray),
            C("clan", Fact.Clanmate | Fact.Stack), C("stack", Fact.Stack), C("stacked", Fact.Stack), C("premade", Fact.Stack),
            C("peek", Fact.Unknowable), C("peeked", Fact.Unknowable), C("flank", Fact.Unknowable), C("flanked", Fact.Unknowable),
            C("rushed", Fact.Unknowable), C("reload", Fact.Unknowable), C("reloading", Fact.Unknowable), C("jumped", Fact.Unknowable),
            C("crouched", Fact.Unknowable), C("prefire", Fact.Unknowable), C("prefired", Fact.Unknowable), C("he's low", Fact.Unknowable),
            C("hes low", Fact.Unknowable), C("lit", Fact.Unknowable)
        };

        /// <summary>Facts that are true whenever a category is used at all, because of when the bots use it.</summary>
        public static Fact Implied(string category)
        {
            switch (category)
            {
                case "streak":
                case "human_streak": return Fact.Streak;
                case "team_last": return Fact.LastAlive;
                default: return Fact.None;
            }
        }

        /// <summary>
        /// The facts this line's wording claims but nothing guarantees; None when the line is sound.
        /// <paramref name="given"/> is what is known to be true besides the line's own tags.
        /// </summary>
        public static Fact Ungrounded(ChatLine line, Fact given)
        {
            if (line == null || string.IsNullOrEmpty(line.Text)) return Fact.None;
            Fact tagged = line.Facts | given;
            string text = line.Text.ToLowerInvariant();
            Fact missing = Fact.None;
            for (int i = 0; i < Claims.Length; i++)
            {
                if ((Claims[i].Needs & tagged) != Fact.None) continue;
                if (ChatBrain.HasWord(text, Claims[i].Word)) missing |= Claims[i].Needs;
            }
            return missing;
        }

        public static bool Sound(ChatLine line, string category) { return Ungrounded(line, Implied(category)) == Fact.None; }
    }
}
