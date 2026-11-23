namespace CW.Bots.Core
{
    /// <summary>
    /// Everything that separates a recruit from an elite player, as one continuous skill value
    /// (0 = brand new, 1 = top player). Tiers are bands of it; "mixed" rolls a value per bot.
    /// Numbers follow human data: visual reaction ~180-450 ms, Fitts' law flick times, endpoint
    /// error that grows with movement amplitude, and pursuit tracking that lags a moving target.
    /// </summary>
    public sealed class SkillProfile
    {
        public const int TierCount = 4;
        private static readonly string[] TierNames = { "recruit", "regular", "veteran", "elite" };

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

            p.ReactionMedian = MathX.Lerp(0.46f, 0.17f, Ease(s));
            p.ReactionSpread = MathX.Lerp(0.34f, 0.16f, s);
            p.FittsA = MathX.Lerp(0.11f, 0.04f, s);
            p.FittsB = MathX.Lerp(0.105f, 0.042f, Ease(s));
            p.EndpointError = MathX.Lerp(0.13f, 0.045f, s);
            p.EndpointBias = MathX.Lerp(-0.075f, 0.01f, s);
            p.CorrectionDelay = MathX.Lerp(0.15f, 0.08f, s);
            p.TrackGain = MathX.Lerp(0.62f, 0.97f, s);
            p.TrackLag = MathX.Lerp(0.30f, 0.09f, s);
            p.Tremor = MathX.Lerp(0.55f, 0.10f, s);
            p.MaxTurnSpeed = MathX.Lerp(400f, 1500f, s * s);
            p.HeadBias = MathX.Lerp(0.0f, 0.78f, s * s);
            p.CrosshairPlacement = MathX.Lerp(0.05f, 0.95f, s);
            p.CornerChecking = MathX.Lerp(0.05f, 0.9f, s);
            p.FovDegrees = MathX.Lerp(80f, 120f, s);
            p.SightRange = MathX.Lerp(60f, 160f, s);
            p.HearingRange = MathX.Lerp(0.55f, 1.1f, s);
            p.BurstDiscipline = MathX.Lerp(0.05f, 0.95f, s);
            p.CounterStrafe = MathX.Lerp(0.0f, 0.92f, s * s);
            p.CrouchShoot = MathX.Lerp(0.05f, 0.55f, s);
            p.GrenadeIq = MathX.Lerp(0.15f, 0.9f, s);
            p.SpotMemory = MathX.Lerp(2.5f, 9f, s);
            p.FlinchScale = MathX.Lerp(1.6f, 0.45f, s);
            p.PeekSkill = MathX.Lerp(0.0f, 0.95f, s);
            return p;
        }

        private static float Ease(float t) { return 1f - (1f - t) * (1f - t); }
    }
}
