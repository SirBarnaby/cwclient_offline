using System.Collections.Generic;
using CW.Bots.Ai;
using CW.Bots.Core;

namespace CW.Bots.Brain
{
    /// <summary>The person behind one bot body: who they are, how they feel, their hand on the mouse.</summary>
    internal sealed class BotBrain
    {
        internal readonly Persona P;
        internal readonly Rng Rng;
        internal readonly Mood Mood;
        internal SkillProfile Skill;
        internal MouseAim Aim;

        internal float NextChatAt;
        internal float LastChatAt = -99f;
        internal float SpawnedAt = -1f;
        internal float JoinedAt;
        internal bool Greeted;
        internal int SpotRerolls;
        internal int SpotDeaths;
        internal string LastKillerName;
        internal string LastVictimName;

        private readonly Dictionary<string, int> _magSize = new Dictionary<string, int>();

        internal BotBrain(Persona p, float joinedAt)
        {
            P = p;
            Rng = new Rng(p.Seed ^ (ulong)(joinedAt * 1000f));
            Mood = new Mood(p);
            Skill = SkillProfile.For(p.Skill);
            JoinedAt = joinedAt;
        }

        internal string Name { get { return P.Name; } }

        /// <summary>Largest magazine seen for this gun, so "how full is my mag" works for any weapon.</summary>
        internal int FullMag(WeaponView w)
        {
            string key = w.Name ?? w.Nature.ToString();
            int known;
            if (!_magSize.TryGetValue(key, out known) || w.Clips > known) { known = w.Clips; _magSize[key] = known; }
            return known;
        }

        internal MouseAim AimFor(float yaw, float pitch)
        {
            if (Aim == null) Aim = new MouseAim(Rng, Skill, P.LowSens, yaw, pitch);
            return Aim;
        }

        internal Speaker AsSpeaker(bool teamGame)
        {
            return new Speaker
            {
                P = P,
                Tilt = Mood.Tilt,
                Confidence = Mood.Confidence,
                Raging = Mood.Current == Episode.CrashOut,
                TeamGame = teamGame
            };
        }

        /// <summary>
        /// Chat pacing per person: how often this person feels like talking. Urgent lines (answers,
        /// goodbyes) always may. The server's flood limit is enforced where lines are sent (Talk).
        /// </summary>
        internal bool CanChat(float now, bool urgent)
        {
            return urgent || (now - LastChatAt >= 3.6f && now >= NextChatAt);
        }

        internal void Chatted(float now)
        {
            LastChatAt = now;
            float quiet = MathX.Lerp(40f, 8f, P.Chattiness);
            NextChatAt = now + Rng.Range(quiet * 0.6f, quiet * 1.4f);
        }
    }
}
