namespace CW.Bots.Core
{
    /// <summary>How one game mode changes the way everybody plays. One row per mode.</summary>
    public sealed class ModeRow
    {
        public int Id;
        public string Name;
        /// <summary>Multiplier on how readily bots push and take fights (1 = neutral).</summary>
        public float Aggression = 1f;
        /// <summary>Multiplier on the wish to hold a spot.</summary>
        public float Camping = 1f;
        /// <summary>0..1: how much bots travel with team-mates.</summary>
        public float Grouping;
        /// <summary>0..1: how much the objective (bomb, points) pulls bots compared with hunting.</summary>
        public float Objective;
        /// <summary>Multiplier on quiet walking.</summary>
        public float Sneak = 1f;
        /// <summary>0..1: how much a life is worth. One life per round = 1, instant respawn = low.</summary>
        public float LifeValue;
        /// <summary>Multiplier on unprompted chat.</summary>
        public float Chatter = 1f;
        /// <summary>Per-move multiplier, indexed by <see cref="Move"/>.</summary>
        public float[] MoveScale;
    }

    /// <summary>
    /// The mode table. A new mode is one row here; nothing else in the bots checks mode ids.
    /// Ids are the game's own (0 deathmatch, 1 team elimination, 2 target designation,
    /// 3 tactical conquest) plus CW Kex's gun game (100).
    /// </summary>
    public static class ModeTable
    {
        public const int Deathmatch = 0, TeamElimination = 1, TargetDesignation = 2, TacticalConquest = 3, GunGame = 100;

        public static readonly ModeRow[] Rows =
        {
            Row(Deathmatch, "deathmatch", 1.15f, 0.8f, 0f, 0f, 0.8f, 0.2f, 1f,
                S(Move.WideSwing, 1.25f), S(Move.SlicePie, 0.8f), S(Move.Suppress, 0.3f), S(Move.SprayAndPray, 1.1f)),
            Row(TeamElimination, "team elimination", 1f, 1f, 0.45f, 0f, 1f, 0.4f, 1f,
                S(Move.Suppress, 1.2f)),
            Row(TargetDesignation, "target designation", 0.8f, 1.25f, 0.6f, 0.85f, 1.5f, 1f, 0.7f,
                S(Move.SlicePie, 1.4f), S(Move.JigglePeek, 1.3f), S(Move.WideSwing, 0.6f), S(Move.RetreatRepeek, 1.3f),
                S(Move.SprayAndPray, 0.8f), S(Move.StrafeJump, 0.5f), S(Move.Prefire, 1.2f)),
            Row(TacticalConquest, "tactical conquest", 1.05f, 0.9f, 0.55f, 0.8f, 0.9f, 0.3f, 0.9f,
                S(Move.Suppress, 1.3f), S(Move.Grenade, 1.25f), S(Move.Wallbang, 1.15f)),
            Row(GunGame, "gun game", 1.3f, 0.45f, 0f, 0f, 0.6f, 0.1f, 1.1f,
                S(Move.WideSwing, 1.35f), S(Move.SlicePie, 0.6f), S(Move.Suppress, 0.2f), S(Move.RetreatRepeek, 0.7f),
                S(Move.Grenade, 0f), S(Move.Sonar, 0f), S(Move.Mortar, 0f))
        };

        /// <summary>The row for a mode id; unknown modes play like team elimination.</summary>
        public static ModeRow For(int id)
        {
            for (int i = 0; i < Rows.Length; i++) if (Rows[i].Id == id) return Rows[i];
            return Rows[1];
        }

        private struct Scale
        {
            internal Move Move;
            internal float By;
        }

        private static Scale S(Move m, float by) { return new Scale { Move = m, By = by }; }

        private static ModeRow Row(int id, string name, float aggression, float camping, float grouping, float objective,
            float sneak, float lifeValue, float chatter, params Scale[] scales)
        {
            var r = new ModeRow
            {
                Id = id, Name = name, Aggression = aggression, Camping = camping, Grouping = grouping,
                Objective = objective, Sneak = sneak, LifeValue = lifeValue, Chatter = chatter,
                MoveScale = new float[Playbook.Rows.Length]
            };
            for (int i = 0; i < r.MoveScale.Length; i++) r.MoveScale[i] = 1f;
            for (int i = 0; i < scales.Length; i++) r.MoveScale[(int)scales[i].Move] = scales[i].By;
            return r;
        }
    }
}
