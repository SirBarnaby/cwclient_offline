namespace CW.Bots.Core
{
    /// <summary>
    /// "Keep it close" (off unless switched on): nudges how sharp the bots are by how the human is
    /// doing, a little and slowly, so a stomp either way drifts back toward an even match. It moves
    /// game sense only by a small skill offset and never past <see cref="MaxOffset"/>.
    /// </summary>
    public sealed class CloseGame
    {
        public const float MaxOffset = 0.12f;
        private const int MinFights = 6;
        private const float TargetRatio = 1.1f;

        private float _offset;

        public float Offset { get { return _offset; } }

        public void Reset() { _offset = 0f; }

        /// <summary>Call after each of the human's kills or deaths.</summary>
        public float Update(int humanKills, int humanDeaths)
        {
            if (humanKills + humanDeaths < MinFights) return _offset;
            float ratio = (humanKills + 1f) / (humanDeaths + 1f);
            float want = MathX.Clamp((ratio - TargetRatio) * 0.1f, -MaxOffset, MaxOffset);
            _offset += (want - _offset) * 0.2f;
            return _offset;
        }

        public float Apply(float skill) { return MathX.Clamp(skill + _offset, 0.02f, 0.99f); }
    }
}
