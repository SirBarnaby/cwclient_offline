using System.Collections.Generic;
using CW.Bots.Ai;
using CW.Bots.Core;

namespace CW.Bots.Brain
{
    /// <summary>The person behind one bot body: who they are, how they feel, their hand on the mouse.</summary>
    internal sealed class BotBrain
    {
        /// <summary>The person as kept in the roster: the full personality and the career.</summary>
        internal readonly Persona Raw;
        /// <summary>The person as they play today: <see cref="Raw"/> at the personality strength setting.</summary>
        internal Persona P { get; private set; }
        internal readonly Rng Rng;
        internal readonly Mood Mood;
        internal SkillProfile Skill;
        internal MouseAim Aim;

        internal float LastChatAt = -99f;
        internal float SpawnedAt = -1f;
        internal float JoinedAt;
        internal bool Greeted;
        internal int SpotRerolls;
        internal int SpotDeaths;
        internal string LastKillerName;
        internal string LastVictimName;

        /// <summary>The account's level: what it brings into a match (armour, guns, skills).</summary>
        internal int Level;
        /// <summary>The level on the scoreboard: how well this person plays (see <see cref="GameLevel.ShownFor"/>).</summary>
        internal int ShownLevel { get { return GameLevel.ShownFor(Raw.Skill, Raw.Seed); } }
        internal Outfit Outfit;
        /// <summary>Queued with friends: shares a clan tag and a team with them this session.</summary>
        internal bool InStack;
        /// <summary>This match: times the human killed this bot minus times it killed the human.</summary>
        internal int GrudgeDelta;
        internal float Strength { get; private set; }

        private readonly Dictionary<string, int> _magSize = new Dictionary<string, int>();

        internal BotBrain(Persona raw, float joinedAt, float strength, LevelBand band)
        {
            Raw = raw;
            Strength = strength;
            P = raw.Tempered(strength);
            Rng = new Rng(raw.Seed ^ (ulong)(joinedAt * 1000f));
            Mood = new Mood(P);
            Skill = SkillProfile.For(raw.Skill);
            JoinedAt = joinedAt;
            SetBand(band);
        }

        /// <summary>The personality strength setting changed: same person, more or less of it showing.</summary>
        internal void Retemper(float strength)
        {
            string tag = P.ClanTag;
            Strength = strength;
            P = Raw.Tempered(strength);
            P.ClanTag = tag;
            Mood.Rebind(P);
        }

        /// <summary>The account this person brings under the "bot game level" setting.</summary>
        internal void SetBand(LevelBand band)
        {
            Level = GameLevel.LevelFor(band, Raw.Seed, Raw.Level);
            Outfit = GameLevel.OutfitFor(Level, Raw.Seed);
        }

        /// <summary>"Keep it close": game sense and movement drift a little with how the human is doing; the hand stays as it is.</summary>
        internal void ShiftSkill(float skill)
        {
            if (System.Math.Abs(skill - Skill.Skill) < 0.015f) return;
            Skill = SkillProfile.For(skill);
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

        internal Speaker AsSpeaker(bool teamGame, Fact facts)
        {
            return new Speaker
            {
                P = P,
                Tilt = Mood.Tilt,
                Confidence = Mood.Confidence,
                Raging = Mood.Current == Episode.CrashOut,
                TeamGame = teamGame,
                Facts = facts
            };
        }

        /// <summary>
        /// Nobody types two things back to back: a short gap after every line. How often anyone
        /// talks at all is the chat director's business (ChatDirector); the server's flood limit is
        /// enforced where lines are sent (Talk).
        /// </summary>
        internal bool CanChat(float now, bool urgent)
        {
            return now - LastChatAt >= (urgent ? 1.5f : 6f);
        }

        internal void Chatted(float now) { LastChatAt = now; }
    }
}
