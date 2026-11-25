using System;

namespace CW.Bots.Core
{
    public enum StuckStep
    {
        None,
        /// <summary>Step sideways around whatever is in the way.</summary>
        Sidestep,
        /// <summary>Hop: it may be a ledge or a crate.</summary>
        Hop,
        /// <summary>Back off a little and come at it again.</summary>
        BackOff,
        /// <summary>Plan a new route, and remember that this stretch was bad.</summary>
        Repath,
        /// <summary>Give up on the destination and go somewhere else.</summary>
        NewGoal,
        /// <summary>Move onto the nearest walkable point (only when no one is looking).</summary>
        Nudge,
        /// <summary>Nothing worked: respawn.</summary>
        Respawn
    }

    /// <summary>
    /// What a bot does about being stuck, in order, each step once per jam. Two clocks:
    /// "slow" runs while the feet are not getting anywhere and drives the quick fixes; "jam" runs
    /// for as long as the bot has not got more than <see cref="FreeDistance"/> away from where the
    /// trouble started, and drives the big ones. Wriggling on the spot does not reset the jam clock,
    /// so a bot that wants to move is always moving again or respawned by <see cref="RespawnAfter"/>.
    /// </summary>
    public sealed class StuckLadder
    {
        public const float FreeDistance = 1.5f;
        public const float RespawnAfter = 11f;

        private static readonly float[] SlowAt = { 0.25f, 0.7f, 1.3f };
        private static readonly StuckStep[] SlowStep = { StuckStep.Sidestep, StuckStep.Hop, StuckStep.BackOff };
        private static readonly float[] JamAt = { 2f, 4.5f, 7.5f, RespawnAfter };
        private static readonly StuckStep[] JamStep = { StuckStep.Repath, StuckStep.NewGoal, StuckStep.Nudge, StuckStep.Respawn };

        private float _slowFor, _jamFor;
        private int _slowDone, _jamDone;
        private float _ax, _ay, _az;
        private bool _anchored;

        public float JamFor { get { return _jamFor; } }
        public bool Jammed { get { return _jamDone > 0; } }

        public void Reset()
        {
            _slowFor = _jamFor = 0f;
            _slowDone = _jamDone = 0;
            _anchored = false;
        }

        /// <summary>
        /// One tick. <paramref name="wantsToMove"/> is false while the bot means to stand still
        /// (holding a spot, typing, dead). <paramref name="speed"/> is its real ground speed and
        /// <paramref name="expected"/> the speed its buttons ask for.
        /// </summary>
        public StuckStep Tick(float dt, float x, float y, float z, bool wantsToMove, float speed, float expected)
        {
            if (!wantsToMove) { Reset(); return StuckStep.None; }

            if (!_anchored) { _ax = x; _ay = y; _az = z; _anchored = true; }
            float dx = x - _ax, dy = y - _ay, dz = z - _az;
            if (dx * dx + dy * dy + dz * dz > FreeDistance * FreeDistance)
            {
                Reset();
                _ax = x; _ay = y; _az = z; _anchored = true;
                return StuckStep.None;
            }

            _jamFor += dt;
            if (speed < Math.Max(0.4f, expected * 0.3f)) _slowFor += dt;
            else { _slowFor = 0f; _slowDone = 0; }

            // The big steps win when both are due.
            if (_jamDone < JamAt.Length && _jamFor >= JamAt[_jamDone]) return JamStep[_jamDone++];
            if (_slowDone < SlowAt.Length && _slowFor >= SlowAt[_slowDone]) return SlowStep[_slowDone++];
            return StuckStep.None;
        }
    }
}
