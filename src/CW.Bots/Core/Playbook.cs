using System;

namespace CW.Bots.Core
{
    /// <summary>The named moves real players pull. One row each in <see cref="Playbook.Rows"/>.</summary>
    public enum Move
    {
        StrafeDuel,
        CounterStrafe,
        CrouchInFight,
        CrouchSpam,
        JigglePeek,
        WideSwing,
        SlicePie,
        Prefire,
        JumpPeek,
        StrafeJump,
        SprayAndPray,
        Wallbang,
        Suppress,
        RetreatRepeek,
        Grenade,
        Sonar,
        Mortar,
        AccidentalShot,
        FightFromCover,
        ShootAndScoot,
        EdgeRoute,
        SidearmTravel,
        Trade,
        Quickscope,
        Flank
    }

    /// <summary>What a move needs from the game before anyone can do it.</summary>
    [Flags]
    public enum Needs
    {
        None = 0,
        /// <summary>CW Kex's Source movement is switched on (air strafing gains speed).</summary>
        SourceMovement = 1,
        /// <summary>The gun in hand goes through thin cover.</summary>
        Penetration = 2,
        /// <summary>The kill-streak support is earned and ready, as for players.</summary>
        Support = 4,
        /// <summary>A grenade is in the pouch.</summary>
        Grenades = 8
    }

    /// <summary>Which of a person's habits makes them reach for a move more or less often.</summary>
    public enum Habit
    {
        None,
        Aggression,
        Caution,
        CrouchSpam,
        JumpHabit,
        WideSwing,
        SprayHappy,
        Teamwork,
        Nerves
    }

    public sealed class MoveRow
    {
        public Move Id;
        public string Name;
        public string What;
        /// <summary>Chance per opportunity at the centre of each tier: recruit, regular, veteran, pro.</summary>
        public float[] Rate;
        public Needs Needs;
        public Habit Habit;
        /// <summary>Multiplier while panicking or tilted (spraying goes up, clean technique goes down).</summary>
        public float UnderPressure = 1f;
        /// <summary>Seconds before the same person tries the move again.</summary>
        public float Cooldown;
    }

    /// <summary>Everything the roll needs to know about the moment.</summary>
    public struct MoveContext
    {
        public float Skill;
        /// <summary>The person, already tempered by the personality strength setting (see <see cref="Persona.Tempered"/>).</summary>
        public Persona Who;
        /// <summary>0..1: panic and tilt.</summary>
        public float Pressure;
        /// <summary>What the game offers right now.</summary>
        public Needs Have;
        /// <summary>Per-mode multiplier for this kind of move (1 = neutral, 0 = not in this mode).</summary>
        public float ModeScale;
    }

    /// <summary>
    /// The movement playbook: one row per move, with the skill it needs and how often it is used.
    /// Adding or tuning a move is one row here; the bodies in BotAgent only ask "do I do this now?".
    ///
    /// A zero in a tier's column is a hard zero for that whole tier: a recruit never jiggle-peeks,
    /// however the dice fall. Between tier centres the rate blends, so skill 0.7 sits between
    /// veteran and pro.
    /// </summary>
    public static class Playbook
    {
        public static readonly MoveRow[] Rows =
        {
            new MoveRow { Id = Move.StrafeDuel, Name = "strafe duel", What = "left-right strafing in a fight with uneven timing",
                Rate = new[] { 0.55f, 0.78f, 0.92f, 0.98f }, UnderPressure = 0.8f },
            new MoveRow { Id = Move.CounterStrafe, Name = "counter-strafe", What = "a tap the other way to stop dead before shooting",
                Rate = new[] { 0f, 0.3f, 0.68f, 0.92f }, UnderPressure = 0.6f },
            new MoveRow { Id = Move.CrouchInFight, Name = "crouch in fight", What = "drops to a crouch as it opens fire",
                Rate = new[] { 0f, 0.2f, 0.34f, 0.4f }, Habit = Habit.CrouchSpam },
            new MoveRow { Id = Move.CrouchSpam, Name = "crouch spam", What = "fast crouch taps while duelling at close range",
                Rate = new[] { 0f, 0f, 0.08f, 0.42f }, Habit = Habit.CrouchSpam, Cooldown = 4f },
            new MoveRow { Id = Move.JigglePeek, Name = "jiggle peek", What = "quick in-and-out at a corner to draw a shot",
                Rate = new[] { 0f, 0f, 0.25f, 0.5f }, Habit = Habit.Caution, UnderPressure = 0.7f, Cooldown = 6f },
            new MoveRow { Id = Move.WideSwing, Name = "wide swing", What = "runs wide around a corner to beat a held angle",
                Rate = new[] { 0.35f, 0.16f, 0.2f, 0.34f }, Habit = Habit.WideSwing, UnderPressure = 1.3f },
            new MoveRow { Id = Move.SlicePie, Name = "slice the pie", What = "clears a corner in small steps with the crosshair on the edge",
                Rate = new[] { 0f, 0.06f, 0.45f, 0.72f }, Habit = Habit.Caution, UnderPressure = 0.5f },
            new MoveRow { Id = Move.Prefire, Name = "prefire", What = "starts shooting just before a known spot comes into view",
                Rate = new[] { 0f, 0f, 0.08f, 0.36f }, Habit = Habit.Aggression, Cooldown = 5f },
            new MoveRow { Id = Move.JumpPeek, Name = "jump peek", What = "jumps out of a corner, to spot or to shoot",
                Rate = new[] { 0f, 0f, 0f, 0.26f }, Habit = Habit.JumpHabit, Cooldown = 8f },
            new MoveRow { Id = Move.StrafeJump, Name = "strafe jumping", What = "chains air-strafed jumps to travel faster",
                Rate = new[] { 0f, 0f, 0f, 0.5f }, Needs = Needs.SourceMovement, Habit = Habit.JumpHabit, UnderPressure = 0.3f, Cooldown = 10f },
            new MoveRow { Id = Move.SprayAndPray, Name = "spray and pray", What = "holds the trigger through the whole magazine",
                Rate = new[] { 0.6f, 0.28f, 0.1f, 0.04f }, Habit = Habit.SprayHappy, UnderPressure = 2.5f },
            new MoveRow { Id = Move.Wallbang, Name = "wallbang", What = "shoots through thin cover at the last place it saw someone",
                Rate = new[] { 0f, 0.12f, 0.3f, 0.46f }, Needs = Needs.Penetration, Habit = Habit.Aggression, Cooldown = 5f },
            new MoveRow { Id = Move.Suppress, Name = "suppress", What = "short bursts at a doorway to hold someone back",
                Rate = new[] { 0f, 0f, 0.24f, 0.4f }, Habit = Habit.Teamwork, Cooldown = 7f },
            new MoveRow { Id = Move.RetreatRepeek, Name = "retreat and re-peek", What = "backs off to cover, then comes out of a different side",
                Rate = new[] { 0f, 0.05f, 0.36f, 0.6f }, Habit = Habit.Caution, UnderPressure = 1.2f },
            new MoveRow { Id = Move.Grenade, Name = "grenade", What = "thrown where an enemy was last seen or heard",
                Rate = new[] { 0.15f, 0.35f, 0.6f, 0.82f }, Needs = Needs.Grenades, Cooldown = 6f },
            new MoveRow { Id = Move.Sonar, Name = "sonar", What = "the four-kill support, dropped where the fight is",
                Rate = new[] { 0.3f, 0.6f, 0.85f, 0.95f }, Needs = Needs.Support },
            new MoveRow { Id = Move.Mortar, Name = "mortar", What = "the six-kill support, called on a known position",
                Rate = new[] { 0.3f, 0.6f, 0.85f, 0.95f }, Needs = Needs.Support },
            new MoveRow { Id = Move.AccidentalShot, Name = "accidental shot", What = "a stray round when startled or just after spawning",
                Rate = new[] { 0.02f, 0.012f, 0.006f, 0.003f }, Habit = Habit.Nerves, UnderPressure = 2f, Cooldown = 60f },
            new MoveRow { Id = Move.FightFromCover, Name = "fight from cover", What = "caught in the open, gets to the nearest cover and fights from beside it",
                Rate = new[] { 0.1f, 0.4f, 0.7f, 0.88f }, Habit = Habit.Caution, UnderPressure = 1.15f },
            new MoveRow { Id = Move.ShootAndScoot, Name = "shoot and scoot", What = "after a kill moves to another spot instead of showing at the same one again",
                Rate = new[] { 0f, 0.18f, 0.48f, 0.72f }, Habit = Habit.Caution, Cooldown = 3f },
            new MoveRow { Id = Move.EdgeRoute, Name = "edge route", What = "for a life, takes the long way round the edge of the map",
                Rate = new[] { 0.08f, 0.14f, 0.22f, 0.3f }, Habit = Habit.Caution },
            new MoveRow { Id = Move.SidearmTravel, Name = "sidearm travel", What = "with a machine gun, runs with the pistol out between fights (it is faster)",
                Rate = new[] { 0f, 0.25f, 0.5f, 0.65f } },
            new MoveRow { Id = Move.Trade, Name = "trade", What = "goes straight for whoever just killed a team-mate nearby",
                Rate = new[] { 0.1f, 0.35f, 0.6f, 0.8f }, Habit = Habit.Teamwork, Cooldown = 6f },
            new MoveRow { Id = Move.Quickscope, Name = "quickscope", What = "scopes in, fires as the scope settles and drops it again",
                Rate = new[] { 0f, 0.05f, 0.25f, 0.55f }, Habit = Habit.Aggression },
            new MoveRow { Id = Move.Flank, Name = "flank", What = "goes round to the side while a team-mate has the enemy busy",
                Rate = new[] { 0f, 0.12f, 0.3f, 0.45f }, Habit = Habit.Teamwork, Cooldown = 15f }
        };

        public static MoveRow Row(Move m)
        {
            // Rows are in enum order (checked by the tests), so this is an index, not a search.
            return Rows[(int)m];
        }

        /// <summary>Chance per opportunity for a player of this skill, before habits and the moment.</summary>
        public static float Rate(Move m, float skill)
        {
            float[] r = Row(m).Rate;
            float s = MathX.Clamp01(skill);
            int tier = SkillProfile.TierOf(s);
            if (r[tier] <= 0f) return 0f;

            float centre = SkillProfile.CentreOf(tier);
            float band = 1f / SkillProfile.TierCount;
            if (s >= centre)
            {
                if (tier == SkillProfile.TierCount - 1) return r[tier];
                return MathX.Lerp(r[tier], r[tier + 1], (s - centre) / band);
            }
            if (tier == 0) return r[0];
            return MathX.Lerp(r[tier], r[tier - 1], (centre - s) / band);
        }

        public static bool Knows(Move m, float skill) { return Rate(m, skill) > 0f; }

        /// <summary>The chance right now: skill, then the person's habits, pressure, what the game offers and the mode.</summary>
        public static float Chance(Move m, MoveContext c)
        {
            var row = Row(m);
            if ((row.Needs & ~c.Have) != Needs.None) return 0f;
            float p = Rate(m, c.Skill);
            if (p <= 0f) return 0f;

            if (c.Who != null && row.Habit != Habit.None)
            {
                p *= 0.6f + 0.8f * HabitOf(c.Who, row.Habit);
            }
            if (c.Pressure > 0f) p *= MathX.Lerp(1f, row.UnderPressure, c.Pressure);
            p *= c.ModeScale;
            return MathX.Clamp01(p);
        }

        public static bool Roll(Rng rng, Move m, MoveContext c) { return rng.Chance(Chance(m, c)); }

        private static float HabitOf(Persona p, Habit h)
        {
            switch (h)
            {
                case Habit.Aggression: return p.Aggression;
                case Habit.Caution: return p.Caution;
                case Habit.CrouchSpam: return p.CrouchSpam;
                case Habit.JumpHabit: return p.JumpHabit;
                case Habit.WideSwing: return p.WideSwing;
                case Habit.SprayHappy: return p.SprayHappy;
                case Habit.Teamwork: return p.Teamwork;
                case Habit.Nerves: return 1f - p.Composure;
                default: return 0.5f;
            }
        }
    }

    /// <summary>
    /// Per-person memory of when each move was last used, so cooldowns hold and the debug report
    /// can show what a bot actually pulled.
    /// </summary>
    public sealed class MoveLog
    {
        private readonly float[] _lastAt;
        private readonly int[] _count;

        public MoveLog()
        {
            int n = Playbook.Rows.Length;
            _lastAt = new float[n];
            _count = new int[n];
            for (int i = 0; i < n; i++) _lastAt[i] = -999f;
        }

        public bool Ready(Move m, float now) { return now - _lastAt[(int)m] >= Playbook.Row(m).Cooldown; }

        public void Used(Move m, float now)
        {
            _lastAt[(int)m] = now;
            _count[(int)m]++;
        }

        public int Count(Move m) { return _count[(int)m]; }

        /// <summary>Roll a move that is off cooldown; marks it used when it comes up.</summary>
        public bool Try(Rng rng, Move m, MoveContext c, float now)
        {
            if (!Ready(m, now) || !Playbook.Roll(rng, m, c)) return false;
            Used(m, now);
            return true;
        }
    }
}
