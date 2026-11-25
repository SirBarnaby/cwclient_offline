using System;
using System.Globalization;
using System.Text;

namespace CW.Bots.Core
{
    public enum Archetype
    {
        Rusher,
        Rat,
        Tactician,
        Marksman,
        Lurker,
        Clown,
        Tilter,
        Chill,
        Timmy,
        Sweat,
        Coward
    }

    /// <summary>
    /// Who a bot is: how it plays and how it talks. Modelled on SAIN's personalities and the
    /// Counter-Strike bot profile (Aggression, Teamwork, ReactionTime...), plus the chat habits
    /// that make a lobby feel human. Stable per identity, so a bot keeps its style between matches.
    /// </summary>
    public sealed class Persona
    {
        public string Name = "Player";
        public string ClanTag = string.Empty;
        public int Level = 1;
        public float Skill = 0.5f;
        public Archetype Type;
        public ulong Seed;

        public float Aggression;
        public float Patience;
        public float Teamwork;
        public float Composure;
        public float Toxicity;
        public float Chattiness;
        public float Humor;
        public float Caution;
        public float Greed;

        public float CrouchSpam;
        public float JumpHabit;
        public float WalkHabit;
        public float WideSwing;
        public float SprayHappy;
        public float Teabag;
        public bool LowSens;

        public float TypingCps;
        public float TypoRate;
        public float CapsWhenAngry;
        public bool Lowercase;
        public bool Punctuates;
        public bool TextSpeak;
        public float Emoticons;

        /// <summary>
        /// 0..1: how much of the personality shows (the personality strength setting). Set by
        /// <see cref="Tempered"/>; also scales how often antics (meltdowns, trolling, AFK) start.
        /// </summary>
        public float Quirk = 1f;

        /// <summary>The personality strength the bots ship with: well under the 2.0 bots, which ran at 1.</summary>
        public const float DefaultStrength = 0.3f;

        // Career, kept between matches in the roster file.
        public int Matches;
        public int Kills;
        public int Deaths;
        /// <summary>Times the human killed this bot minus times it killed the human, over all matches.</summary>
        public int Grudge;

        public int Tier { get { return SkillProfile.TierOf(Skill); } }

        /// <summary>
        /// The same person with the personality turned down to <paramref name="strength"/> (0..1).
        /// At 1 this is the person as rolled. Lower values pull every trait toward what is ordinary
        /// for a player of that skill: habits and attitude scale all the way down, the tactical
        /// leanings (aggression, caution...) keep a little spread so a lobby is not eleven clones.
        /// </summary>
        public Persona Tempered(float strength)
        {
            float q = MathX.Clamp01(strength);
            float tactical = 0.3f + 0.7f * q;
            var p = (Persona)MemberwiseClone();
            p.Quirk = q;

            p.Aggression = Toward(0.5f, Aggression, tactical);
            p.Patience = Toward(0.45f, Patience, tactical);
            p.Caution = Toward(0.45f, Caution, tactical);
            p.Greed = Toward(0.45f, Greed, tactical);
            p.Teamwork = Toward(0.25f + 0.4f * Skill, Teamwork, tactical);
            p.Composure = Toward(0.35f + 0.4f * Skill, Composure, tactical);
            p.Chattiness = Toward(0.3f, Chattiness, tactical);

            p.CrouchSpam = Toward(0.1f + 0.3f * Skill, CrouchSpam, q);
            p.JumpHabit = Toward(0.25f - 0.15f * Skill, JumpHabit, q);
            p.WalkHabit = Toward(0.1f + 0.35f * Skill, WalkHabit, q);
            p.WideSwing = Toward(0.6f - 0.35f * Skill, WideSwing, q);
            p.SprayHappy = Toward(0.75f - 0.6f * Skill, SprayHappy, q);
            p.Toxicity = Toward(0.08f, Toxicity, q);
            p.Humor = Toward(0.15f, Humor, q);
            p.Teabag = Toward(0.01f, Teabag, q);
            p.CapsWhenAngry = CapsWhenAngry * tactical;
            p.Emoticons = Emoticons * tactical;
            return p;
        }

        private static float Toward(float ordinary, float own, float keep) { return ordinary + (own - ordinary) * keep; }

        public bool Is(Archetype a) { return Type == a; }

        public string Tag
        {
            get { return Type.ToString().ToLowerInvariant(); }
        }

        private static readonly float[][] ArchetypeWeights =
        {
            //            Rush  Rat  Tact Mark Lurk Clown Tilt Chill Timmy Sweat Coward
            new[] { 2.2f, 1.2f, 0.3f, 0.6f, 0.3f, 1.4f, 1.0f, 0.8f, 3.2f, 0.1f, 1.4f },
            new[] { 1.8f, 1.4f, 0.9f, 1.0f, 0.8f, 1.0f, 1.1f, 1.2f, 1.2f, 0.5f, 0.9f },
            new[] { 1.4f, 1.1f, 1.5f, 1.2f, 1.2f, 0.7f, 1.0f, 1.3f, 0.3f, 1.3f, 0.5f },
            new[] { 1.1f, 0.8f, 1.8f, 1.3f, 1.4f, 0.5f, 0.8f, 1.1f, 0.05f, 2.4f, 0.2f },
        };

        public static Persona Roll(Rng rng, float skill)
        {
            var p = new Persona { Skill = MathX.Clamp01(skill), Seed = rng.NextULong() };
            int idx = rng.Weighted(ArchetypeWeights[p.Tier]);
            p.Type = (Archetype)(idx < 0 ? 0 : idx);

            p.Aggression = Trait(rng, 0.5f);
            p.Patience = Trait(rng, 0.45f);
            p.Teamwork = Trait(rng, 0.25f + 0.4f * p.Skill);
            p.Composure = Trait(rng, 0.35f + 0.4f * p.Skill);
            p.Toxicity = Trait(rng, 0.18f);
            p.Chattiness = Trait(rng, 0.4f);
            p.Humor = Trait(rng, 0.3f);
            p.Caution = Trait(rng, 0.45f);
            p.Greed = Trait(rng, 0.45f);
            p.CrouchSpam = Trait(rng, 0.1f + 0.3f * p.Skill);
            p.JumpHabit = Trait(rng, 0.25f - 0.15f * p.Skill);
            p.WalkHabit = Trait(rng, 0.1f + 0.35f * p.Skill);
            p.WideSwing = Trait(rng, 0.6f - 0.35f * p.Skill);
            p.SprayHappy = Trait(rng, 0.75f - 0.6f * p.Skill);
            p.Teabag = Trait(rng, 0.08f);
            p.LowSens = rng.Chance(0.25f + 0.25f * p.Skill);

            ApplyArchetype(rng, p);
            RollTyping(rng, p);
            p.Name = NameGen.Nick(rng, p);
            p.ClanTag = NameGen.ClanTag(rng, p);
            p.Level = RollLevel(rng, p.Skill);
            return p;
        }

        private static float Trait(Rng rng, float centre)
        {
            return MathX.Clamp(rng.Gauss(centre, 0.17f), 0.02f, 0.98f);
        }

        private static void ApplyArchetype(Rng rng, Persona p)
        {
            switch (p.Type)
            {
                case Archetype.Rusher:
                    p.Aggression = Raise(p.Aggression, 0.85f); p.Patience = Lower(p.Patience, 0.15f);
                    p.WideSwing = Raise(p.WideSwing, 0.7f); p.Greed = Raise(p.Greed, 0.8f);
                    break;
                case Archetype.Rat:
                    p.Patience = Raise(p.Patience, 0.9f); p.Aggression = Lower(p.Aggression, 0.2f);
                    p.Caution = Raise(p.Caution, 0.75f); p.WalkHabit = Raise(p.WalkHabit, 0.7f);
                    break;
                case Archetype.Tactician:
                    p.Teamwork = Raise(p.Teamwork, 0.9f); p.Caution = Raise(p.Caution, 0.6f);
                    p.Composure = Raise(p.Composure, 0.75f); p.Chattiness = Raise(p.Chattiness, 0.55f);
                    break;
                case Archetype.Marksman:
                    p.Patience = Raise(p.Patience, 0.75f); p.Aggression = Lower(p.Aggression, 0.3f);
                    p.SprayHappy = Lower(p.SprayHappy, 0.2f);
                    break;
                case Archetype.Lurker:
                    p.Teamwork = Lower(p.Teamwork, 0.2f); p.WalkHabit = Raise(p.WalkHabit, 0.85f);
                    p.Patience = Raise(p.Patience, 0.6f); p.Caution = Raise(p.Caution, 0.6f);
                    break;
                case Archetype.Clown:
                    p.Humor = Raise(p.Humor, 0.9f); p.Teabag = Raise(p.Teabag, 0.7f);
                    p.JumpHabit = Raise(p.JumpHabit, 0.6f); p.Chattiness = Raise(p.Chattiness, 0.75f);
                    p.CrouchSpam = Raise(p.CrouchSpam, 0.6f);
                    break;
                case Archetype.Tilter:
                    p.Composure = Lower(p.Composure, 0.12f); p.Toxicity = Raise(p.Toxicity, 0.75f);
                    p.Chattiness = Raise(p.Chattiness, 0.7f);
                    break;
                case Archetype.Chill:
                    p.Composure = Raise(p.Composure, 0.9f); p.Toxicity = Lower(p.Toxicity, 0.04f);
                    p.Teamwork = Raise(p.Teamwork, 0.6f);
                    break;
                case Archetype.Timmy:
                    p.Caution = Lower(p.Caution, 0.25f); p.JumpHabit = Raise(p.JumpHabit, 0.45f);
                    p.SprayHappy = Raise(p.SprayHappy, 0.85f); p.Chattiness = Raise(p.Chattiness, 0.5f);
                    break;
                case Archetype.Sweat:
                    p.Aggression = Raise(p.Aggression, 0.7f); p.CrouchSpam = Raise(p.CrouchSpam, 0.65f);
                    p.Composure = Raise(p.Composure, 0.6f); p.Toxicity = Raise(p.Toxicity, 0.35f);
                    p.WideSwing = Lower(p.WideSwing, 0.15f);
                    break;
                case Archetype.Coward:
                    p.Aggression = Lower(p.Aggression, 0.1f); p.Caution = Raise(p.Caution, 0.95f);
                    p.Composure = Lower(p.Composure, 0.3f);
                    break;
            }
            if (rng.Chance(0.08f)) p.Toxicity = Raise(p.Toxicity, 0.7f);
        }

        private static float Raise(float v, float floor) { return v < floor ? (v + floor * 2f) / 3f + 0.1f : v; }

        private static float Lower(float v, float ceil) { return v > ceil ? (v + ceil * 2f) / 3f - 0.05f : v; }

        private static void RollTyping(Rng rng, Persona p)
        {
            p.TypingCps = MathX.Clamp(rng.Gauss(4.5f + 3f * p.Skill, 1.4f), 2f, 10f);
            p.TypoRate = MathX.Clamp(rng.Gauss(0.05f - 0.03f * p.Skill, 0.025f), 0f, 0.12f);
            if (p.Is(Archetype.Timmy)) p.TypoRate += 0.03f;
            p.CapsWhenAngry = MathX.Clamp01(p.Toxicity * 0.8f + (1f - p.Composure) * 0.4f);
            p.Lowercase = rng.Chance(0.7f);
            p.Punctuates = !p.Lowercase && rng.Chance(0.5f);
            p.TextSpeak = rng.Chance(0.35f + (p.Is(Archetype.Timmy) ? 0.3f : 0f));
            p.Emoticons = MathX.Clamp01(p.Humor * 0.6f + (p.Is(Archetype.Clown) ? 0.3f : 0f));
        }

        private static int RollLevel(Rng rng, float skill)
        {
            float l = rng.Gauss(4f + skill * 52f, 6f);
            return (int)MathX.Clamp(l, 1f, 70f);
        }

        // ---- persistence (one line per identity in the roster file) ----

        public string Serialize()
        {
            var sb = new StringBuilder();
            sb.Append(Escape(Name)).Append('|').Append(Escape(ClanTag)).Append('|')
              .Append(Level.ToString(CultureInfo.InvariantCulture)).Append('|')
              .Append(F(Skill)).Append('|').Append((int)Type).Append('|')
              .Append(Seed.ToString(CultureInfo.InvariantCulture));
            float[] v = Vector();
            for (int i = 0; i < v.Length; i++) sb.Append('|').Append(F(v[i]));
            sb.Append('|').Append(LowSens ? 1 : 0).Append('|').Append(Lowercase ? 1 : 0)
              .Append('|').Append(Punctuates ? 1 : 0).Append('|').Append(TextSpeak ? 1 : 0);
            sb.Append('|').Append(CareerMark).Append('|').Append(I(Matches)).Append('|').Append(I(Kills))
              .Append('|').Append(I(Deaths)).Append('|').Append(I(Grudge));
            return sb.ToString();
        }

        public static Persona Parse(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            string[] f = line.Split('|');
            if (f.Length < 6 + VectorLength + 4) return null;
            try
            {
                var p = new Persona
                {
                    Name = Unescape(f[0]),
                    ClanTag = Unescape(f[1]),
                    Level = int.Parse(f[2], CultureInfo.InvariantCulture),
                    Skill = P(f[3]),
                    Type = (Archetype)int.Parse(f[4], CultureInfo.InvariantCulture),
                    Seed = ulong.Parse(f[5], CultureInfo.InvariantCulture)
                };
                var v = new float[VectorLength];
                for (int i = 0; i < v.Length; i++) v[i] = P(f[6 + i]);
                p.SetVector(v);
                int b = 6 + VectorLength;
                p.LowSens = f[b] == "1";
                p.Lowercase = f[b + 1] == "1";
                p.Punctuates = f[b + 2] == "1";
                p.TextSpeak = f[b + 3] == "1";
                // Rosters written before 3.0 end here; the career starts empty.
                if (f.Length >= b + 9 && f[b + 4] == CareerMark)
                {
                    p.Matches = int.Parse(f[b + 5], CultureInfo.InvariantCulture);
                    p.Kills = int.Parse(f[b + 6], CultureInfo.InvariantCulture);
                    p.Deaths = int.Parse(f[b + 7], CultureInfo.InvariantCulture);
                    p.Grudge = int.Parse(f[b + 8], CultureInfo.InvariantCulture);
                }
                if (string.IsNullOrEmpty(p.Name)) return null;
                return p;
            }
            catch (FormatException) { return null; }
            catch (OverflowException) { return null; }
        }

        private const int VectorLength = 20;
        private const string CareerMark = "v3";

        private static string I(int v) { return v.ToString(CultureInfo.InvariantCulture); }

        private float[] Vector()
        {
            return new[]
            {
                Aggression, Patience, Teamwork, Composure, Toxicity, Chattiness, Humor, Caution, Greed,
                CrouchSpam, JumpHabit, WalkHabit, WideSwing, SprayHappy, Teabag,
                TypingCps, TypoRate, CapsWhenAngry, Emoticons, 0f
            };
        }

        private void SetVector(float[] v)
        {
            Aggression = v[0]; Patience = v[1]; Teamwork = v[2]; Composure = v[3]; Toxicity = v[4];
            Chattiness = v[5]; Humor = v[6]; Caution = v[7]; Greed = v[8];
            CrouchSpam = v[9]; JumpHabit = v[10]; WalkHabit = v[11]; WideSwing = v[12]; SprayHappy = v[13]; Teabag = v[14];
            TypingCps = v[15]; TypoRate = v[16]; CapsWhenAngry = v[17]; Emoticons = v[18];
        }

        private static string F(float v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        private static float P(string s) { return float.Parse(s, CultureInfo.InvariantCulture); }

        private static string Escape(string s) { return (s ?? string.Empty).Replace("|", "/"); }

        private static string Unescape(string s) { return s ?? string.Empty; }
    }
}
