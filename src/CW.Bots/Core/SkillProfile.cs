namespace CW.Bots.Core
{
    /// <summary>
    /// Everything that separates a recruit from a pro, as one continuous skill value
    /// (0 = brand new, 1 = top player). Tiers are bands of it; "mixed" rolls a value per bot.
    ///
    /// Skill is mostly movement and game sense: which <see cref="Playbook"/> moves a player knows,
    /// how they hold the crosshair, clear corners, use sound and choose fights. The hand gets better
    /// too, but only inside the range real people cover (<see cref="AimGap"/> documents how far apart
    /// a recruit and a pro are), so a pro is not an aimbot and a recruit can still win a duel.
    /// </summary>
    public sealed class SkillProfile
    {
        public const int TierCount = 4;
        private static readonly string[] TierNames = { "recruit", "regular", "veteran", "pro" };

        public float Skill;

        public float ReactionMedian;
        public float ReactionSpread;
        public float FittsA;
        public float FittsB;
        public float EndpointError;
        public float EndpointBias;
        public float CorrectionDelay;
        public float TrackGain;
        public float TrackLag;
        public float Tremor;
        public float MaxTurnSpeed;
        public float HeadBias;
        public float CrosshairPlacement;
        public float CornerChecking;
        public float FovDegrees;
        public float SightRange;
        public float HearingRange;
        public float BurstDiscipline;
        public float CounterStrafe;
        public float CrouchShoot;
        public float GrenadeIq;
        public float SpotMemory;
        public float FlinchScale;
        public float PeekSkill;
        /// <summary>Reading the game: predicting where enemies are, using sound, timing pushes (0..1).</summary>
        public float GameSense;
        /// <summary>How cleanly the feet follow a route: cutting corners, not bumping walls (0..1).</summary>
        public float PathSmoothing;
        /// <summary>Choosing where to stand and when to give ground (0..1).</summary>
        public float Positioning;

        public int Tier { get { return TierOf(Skill); } }
        public string TierName { get { return TierNames[Tier]; } }

        public static int TierOf(float skill)
        {
            int t = (int)(MathX.Clamp01(skill) * TierCount);
            return t >= TierCount ? TierCount - 1 : t;
        }

        public static string NameOf(int tier)
        {
            if (tier < 0) tier = 0;
            if (tier >= TierCount) tier = TierCount - 1;
            return TierNames[tier];
        }

        /// <summary>Centre of a tier's band, used when mixed difficulty is off.</summary>
        public static float CentreOf(int tier)
        {
            if (tier < 0) tier = 0;
            if (tier >= TierCount) tier = TierCount - 1;
            return (tier + 0.5f) / TierCount;
        }

        /// <summary>
        /// Skill for one bot. Fixed: a little spread inside the tier so no two bots are clones.
        /// Mixed: the tier is only the lobby's average, bots range from fresh accounts to sweats.
        /// </summary>
        public static float Roll(Rng rng, int tier, bool mixed)
        {
            float centre = CentreOf(tier);
            if (!mixed) return MathX.Clamp(rng.Gauss(centre, 0.045f), centre - 0.12f, centre + 0.12f);

            float s = rng.Gauss(centre, 0.24f);
            if (rng.Chance(0.12f)) s = rng.Value;
            return MathX.Clamp(s, 0.02f, 0.99f);
        }

        public static SkillProfile For(float skill)
        {
            float s = MathX.Clamp01(skill);
            var p = new SkillProfile { Skill = s };

            // The hand: a narrow, human band. See AimGap for the numbers the 2.0 bots used.
            p.ReactionMedian = MathX.Lerp(AimGap.ReactionRecruit, AimGap.ReactionPro, Ease(s));
            p.ReactionSpread = MathX.Lerp(0.30f, 0.21f, s);
            p.FittsA = MathX.Lerp(0.095f, 0.052f, s);
            p.FittsB = MathX.Lerp(0.088f, 0.05f, Ease(s));
            p.EndpointError = MathX.Lerp(AimGap.ErrorRecruit, AimGap.ErrorPro, s);
            p.EndpointBias = MathX.Lerp(-0.055f, -0.012f, s);
            p.CorrectionDelay = MathX.Lerp(0.135f, 0.1f, s);
            p.TrackGain = MathX.Lerp(0.72f, 0.92f, s);
            p.TrackLag = MathX.Lerp(0.24f, 0.14f, s);
            p.Tremor = MathX.Lerp(0.42f, 0.2f, s);
            p.MaxTurnSpeed = MathX.Lerp(600f, 1150f, s * s);
            p.HeadBias = MathX.Lerp(0.12f, 0.55f, s * s);
            p.FlinchScale = MathX.Lerp(1.35f, 0.7f, s);

            // The head and the feet: the wide band, where skill really shows.
            p.CrosshairPlacement = MathX.Lerp(0.05f, 0.97f, s);
            p.CornerChecking = MathX.Lerp(0.03f, 0.95f, s);
            p.FovDegrees = MathX.Lerp(80f, 120f, s);
            p.SightRange = MathX.Lerp(60f, 160f, s);
            p.HearingRange = MathX.Lerp(0.5f, 1.15f, s);
            p.BurstDiscipline = MathX.Lerp(0.03f, 0.97f, s);
            p.CounterStrafe = Playbook.Rate(Move.CounterStrafe, s);
            p.CrouchShoot = Playbook.Rate(Move.CrouchInFight, s);
            p.GrenadeIq = MathX.Lerp(0.1f, 0.95f, s);
            p.SpotMemory = MathX.Lerp(2f, 10f, s);
            p.PeekSkill = MathX.Lerp(0.0f, 0.97f, s);
            p.GameSense = MathX.Lerp(0.0f, 1f, Ease(s));
            p.PathSmoothing = MathX.Lerp(0.15f, 1f, s);
            p.Positioning = MathX.Lerp(0.05f, 0.95f, s * s);
            return p;
        }

        private static float Ease(float t) { return 1f - (1f - t) * (1f - t); }
    }

    /// <summary>
    /// How far apart a recruit's and a pro's hand are. The 2.0 bots separated tiers mostly by aim
    /// (reaction 0.46 s against 0.17 s, flick error 13% against 4.5%); 3.0 halves both gaps and moves
    /// the difference into movement and tactics. The old numbers stay here so the tests can hold the line.
    /// </summary>
    public static class AimGap
    {
        public const float OldReactionRecruit = 0.46f, OldReactionPro = 0.17f;
        public const float OldErrorRecruit = 0.13f, OldErrorPro = 0.045f;

        public const float ReactionRecruit = 0.345f, ReactionPro = 0.205f;
        public const float ErrorRecruit = 0.10f, ErrorPro = 0.058f;
    }
}
