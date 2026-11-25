using System.Collections.Generic;

namespace CW.Bots.Core
{
    /// <summary>A group of friends who queued together: same tag, same team, similar skill.</summary>
    public sealed class ClanPlan
    {
        public string Tag;
        /// <summary>Indexes into the lobby, leader first.</summary>
        public int[] Members;
    }

    /// <summary>
    /// Now and then a few bots arrive as a clan stack. It needs a lobby big enough that the stack is
    /// not the whole server, and it stays rare: most matches have none.
    /// </summary>
    public static class Clans
    {
        public const int MinLobby = 6;
        public const int MinSize = 3;
        public const int MaxSize = 5;

        private static readonly string[] Syllables =
        {
            "RU", "KGB", "WAR", "PRO", "GRU", "RED", "BEAR", "USEC", "ACE", "NVA", "SPQR", "ZOV", "MSK", "EST", "TLL", "GG",
            "FOX", "WOLF", "RAT", "OMON", "ALFA", "VDV", "TOP", "NFS", "KEK", "CCCP", "URAL", "SIB", "ICE", "1337", "X", "ZL"
        };

        /// <summary>Null most of the time; otherwise who is in the stack.</summary>
        public static ClanPlan Roll(Rng rng, IList<Persona> lobby, float chance)
        {
            if (lobby == null || lobby.Count < MinLobby || !rng.Chance(chance)) return null;

            int size = rng.Range(MinSize, System.Math.Min(MaxSize, lobby.Count / 2) + 1);
            int leader = rng.Next(lobby.Count);

            // Friends play at about the same level: take the people closest in skill to the leader.
            var order = new List<int>();
            for (int i = 0; i < lobby.Count; i++) if (i != leader) order.Add(i);
            float ls = lobby[leader].Skill;
            order.Sort((a, b) => System.Math.Abs(lobby[a].Skill - ls).CompareTo(System.Math.Abs(lobby[b].Skill - ls)));

            var members = new int[size];
            members[0] = leader;
            for (int i = 1; i < size; i++) members[i] = order[i - 1];

            string tag = lobby[leader].ClanTag;
            if (string.IsNullOrEmpty(tag)) tag = MakeTag(rng);
            return new ClanPlan { Tag = tag, Members = members };
        }

        /// <summary>A clan tag of two to five characters.</summary>
        public static string MakeTag(Rng rng)
        {
            string t = rng.Pick(Syllables);
            if (t.Length <= 2 && rng.Chance(0.6f))
            {
                string more = rng.Pick(Syllables);
                if (t.Length + more.Length <= 5) t += more;
            }
            return t;
        }

        /// <summary>Put the plan's tag on its members; everyone else keeps their own.</summary>
        public static void Apply(ClanPlan plan, IList<Persona> lobby)
        {
            if (plan == null) return;
            for (int i = 0; i < plan.Members.Length; i++) lobby[plan.Members[i]].ClanTag = plan.Tag;
        }
    }
}
