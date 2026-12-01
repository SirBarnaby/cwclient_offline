using System;
using System.Collections.Generic;

namespace CW.Bots.Core
{
    public enum Episode
    {
        None,
        CrashOut,
        Troll,
        Afk
    }

    /// <summary>
    /// Emotional state that real players carry between fights: tilt from dying, confidence from
    /// winning, grudges against whoever keeps killing them. It bends aim, aggression and chat, and
    /// occasionally boils over into an episode (crash-out, trolling, a short afk).
    /// </summary>
    public sealed class Mood
    {
        public float Tilt;
        public float Confidence = 0.5f;
        public int Streak;
        public int DeathStreak;
        public int Kills;
        public int Deaths;

        public Episode Current = Episode.None;
        public float EpisodeUntil;
        public bool WantsToQuit;

        private readonly Dictionary<string, int> _killedBy = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _killed = new Dictionary<string, int>();
        private float _lastEpisodeEnd = -999f;
        private Persona _p;

        public Mood(Persona p) { _p = p; }

        /// <summary>The same person with the personality turned up or down (the strength setting changed).</summary>
        public void Rebind(Persona p) { if (p != null) _p = p; }

        public float AggressionNow
        {
            get
            {
                float a = _p.Aggression + Tilt * 0.45f + (Confidence - 0.5f) * 0.3f + Desperation * MathX.Lerp(0.45f, 0.1f, _p.Caution);
                if (Current == Episode.CrashOut) a = 1f;
                return MathX.Clamp01(a);
            }
        }

        /// <summary>
        /// Losing badly (deaths piling up, far more deaths than kills): a player who keeps losing the
        /// slow game tries something else, pushes and takes fights. Cautious ones change least.
        /// Wears off with every kill.
        /// </summary>
        public float Desperation
        {
            get
            {
                float behind = Math.Max(0, Deaths - Kills - 2) * 0.06f;
                float streak = Math.Max(0, DeathStreak - 1) * 0.15f;
                return MathX.Clamp01(behind + streak);
            }
        }

        /// <summary>Multiplier on aim error: tilted players miss more, confident ones a little less.</summary>
        public float AimScale { get { return 1f + Tilt * 0.7f - (Confidence - 0.5f) * 0.2f; } }

        public float ReactionScale { get { return 1f + Tilt * 0.25f - (Confidence - 0.5f) * 0.1f; } }

        public float DisciplineScale { get { return MathX.Clamp01(1f - Tilt * 0.6f); } }

        public int KilledByCount(string who)
        {
            int n;
            return who != null && _killedBy.TryGetValue(who, out n) ? n : 0;
        }

        public int KilledCount(string who)
        {
            int n;
            return who != null && _killed.TryGetValue(who, out n) ? n : 0;
        }

        /// <summary>The player who has killed this bot the most, if it is a real grudge (3+ more than we got back).</summary>
        public string Nemesis
        {
            get
            {
                string best = null;
                int bestMargin = 2;
                foreach (var kv in _killedBy)
                {
                    int margin = kv.Value - KilledCount(kv.Key);
                    if (margin > bestMargin) { bestMargin = margin; best = kv.Key; }
                }
                return best;
            }
        }

        public void OnKill(string victim, bool headshot, float now)
        {
            Kills++;
            Streak++;
            DeathStreak = 0;
            if (victim != null) _killed[victim] = KilledCount(victim) + 1;
            Confidence = MathX.Clamp01(Confidence + (headshot ? 0.09f : 0.06f));
            Tilt = MathX.Clamp01(Tilt - 0.12f - (victim != null && victim == Nemesis ? 0.2f : 0f));
            if (Current == Episode.CrashOut && Tilt < 0.35f) EndEpisode(now);
        }

        public void OnDeath(string killer, bool headshot, float aliveFor, float now)
        {
            Deaths++;
            DeathStreak++;
            Streak = 0;
            if (killer != null) _killedBy[killer] = KilledByCount(killer) + 1;

            float t = 0.08f + 0.05f * DeathStreak;
            if (headshot) t += 0.03f;
            if (aliveFor < 6f) t += 0.08f;
            if (killer != null && KilledByCount(killer) >= 3) t += 0.06f;
            t *= MathX.Lerp(1.6f, 0.35f, _p.Composure);
            Tilt = MathX.Clamp01(Tilt + t);
            Confidence = MathX.Clamp01(Confidence - 0.07f);
        }

        public void OnTaunted(float amount)
        {
            Tilt = MathX.Clamp01(Tilt + amount * MathX.Lerp(1.4f, 0.2f, _p.Composure));
        }

        public void Tick(float dt, float now)
        {
            float calm = MathX.Lerp(0.004f, 0.02f, _p.Composure);
            Tilt = MathX.Clamp01(Tilt - calm * dt);
            Confidence += (0.5f - Confidence) * 0.004f * dt;
            if (Current != Episode.None && now >= EpisodeUntil) EndEpisode(now);
        }

        /// <summary>
        /// Rolled every few seconds. Returns the episode that starts now, or None. A crash-out needs
        /// real tilt and a short fuse; trolling needs a calm, playful bot; afk is rare and only when nothing is going on.
        /// </summary>
        public Episode RollEpisode(Rng rng, float now, bool antics, bool calmMoment, bool teamGame)
        {
            if (!antics || Current != Episode.None || now - _lastEpisodeEnd < 45f) return Episode.None;

            // The personality strength setting scales how often any of this starts.
            float q = _p.Quirk;
            float fuse = 1f - _p.Composure;
            if (Tilt > MathX.Lerp(0.55f, 0.85f, _p.Composure) && rng.Chance(q * (0.08f + 0.25f * fuse * _p.Toxicity)))
            {
                Begin(Episode.CrashOut, now, rng.Range(18f, 40f));
                return Current;
            }

            if (calmMoment && Tilt < 0.3f && rng.Chance(q * (0.004f + 0.05f * _p.Humor * _p.Humor)))
            {
                Begin(Episode.Troll, now, rng.Range(10f, 25f));
                return Current;
            }

            if (calmMoment && !teamGame && rng.Chance(q * 0.0015f))
            {
                Begin(Episode.Afk, now, rng.Range(8f, 22f));
                return Current;
            }
            return Episode.None;
        }

        private void Begin(Episode e, float now, float length)
        {
            Current = e;
            EpisodeUntil = now + length;
        }

        private void EndEpisode(float now)
        {
            if (Current == Episode.CrashOut && Tilt > 0.8f && _p.Toxicity > 0.55f && _p.Composure < 0.35f) WantsToQuit = true;
            Current = Episode.None;
            _lastEpisodeEnd = now;
        }

        public void ForceEnd(float now) { if (Current != Episode.None) EndEpisode(now); }

        public void ResetMatch()
        {
            Kills = Deaths = Streak = DeathStreak = 0;
            Tilt *= 0.4f;
            Confidence = 0.5f;
            _killedBy.Clear();
            _killed.Clear();
            Current = Episode.None;
            WantsToQuit = false;
        }
    }
}
