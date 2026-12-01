using CW.Bots.Core;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// The human moments: crash-outs after a bad run (rage chat, revenge hunts, knife rushes,
    /// spraying the wall the killer is behind), playful trolling (following the human around,
    /// jumping, crouch-spamming, shooting the sky, knife out), a short afk, teabagging, rage quits.
    /// All of it can be switched off with the Antics setting.
    /// </summary>
    internal sealed partial class BotAgent
    {
        private Episode _lastEpisode = Episode.None;
        private float _trollActAt;
        private int _trollMode;
        private float _skyShotUntil;

        private void OnEpisodeStarted(BotDirector dir, Episode e)
        {
            var b = Brain;
            _lastEpisode = e;
            switch (e)
            {
                case Episode.CrashOut:
                    dir.Talk.Say(this, "crash_out", ChatEvent.Outburst, Fact.None, false, b.LastKillerName);
                    _knifeRush = b.Rng.Chance(0.3f);
                    break;
                case Episode.Troll:
                    _trollMode = b.Rng.Next(3);
                    break;
                case Episode.Afk:
                    dir.Talk.Say(this, "afk_start", ChatEvent.Status, Fact.None, false, null);
                    break;
            }
            Replan();
            Plugin.Log.LogInfo(b.Name + " starts " + e.ToString().ToLowerInvariant());
        }

        /// <summary>Called each frame after the mood ticks, to notice an episode ending on its own.</summary>
        private void TrackEpisode(BotDirector dir)
        {
            var mood = Brain.Mood;
            if (mood.Current == _lastEpisode) return;
            var ended = _lastEpisode;
            _lastEpisode = mood.Current;
            if (ended == Episode.Afk) dir.Talk.Say(this, "afk_end", ChatEvent.Status, Fact.None, false, null);
            if (ended == Episode.CrashOut) _knifeRush = false;
            if (mood.WantsToQuit && !QuitScheduled) dir.RageQuit(this);
            Replan();
        }

        private int AfkThink()
        {
            State = "afk";
            var aim = Brain.Aim;
            aim.Look(aim.Yaw, RestPitch, _dt, 0.05f);
            return 0;
        }

        /// <summary>Back from afk, maybe because someone shot us.</summary>
        private void EndAfk()
        {
            Brain.Mood.ForceEnd(Time.time);
            var dir = BotDirector.Instance;
            if (dir != null) dir.Talk.Say(this, "afk_end", ChatEvent.Status, Fact.None, false, null);
            _lastEpisode = Episode.None;
        }

        private int TrollHabits(float now)
        {
            int buttons = 0;
            var b = Brain;
            if (now >= _trollActAt)
            {
                _trollActAt = now + b.Rng.Range(0.15f, 0.5f);
                switch (_trollMode)
                {
                    case 0:
                        if (b.Rng.Chance(0.6f)) buttons |= Btn.Jump;
                        break;
                    case 1:
                        if (b.Rng.Chance(0.7f)) buttons |= Btn.Sit;
                        break;
                    default:
                        if (b.Rng.Chance(0.08f) && !Eyes.Visible) _skyShotUntil = now + b.Rng.Range(0.3f, 0.9f);
                        break;
                }
            }
            if (now < _skyShotUntil)
            {
                // A celebratory burst into the sky, well away from anyone.
                b.Aim.Look(b.Aim.Yaw, -65f, _dt, 1f);
                buttons |= Btn.Fire;
            }
            return buttons;
        }

        /// <summary>This bot got a kill: celebrate, relocate, or both.</summary>
        internal void OnGotKill(Vector3 victimAt, bool victimHuman)
        {
            var b = Brain;
            float now = Time.time;
            if (b.P.Teabag > 0.2f && Plugin.Antics.Value && (victimAt - Position).sqrMagnitude < 144f
                && b.Rng.Chance(b.P.Teabag * (victimHuman ? 1f : 0.4f)))
            {
                TeabagAt = victimAt;
                TeabagUntil = now + b.Rng.Range(1.8f, 3.2f);
                var dir = BotDirector.Instance;
                if (dir != null) dir.Talk.Say(this, "teabag", ChatEvent.Outburst, Fact.None, false, b.LastVictimName);
            }

            // Good players don't sit in the spot they just gave away.
            if (Camping && b.Rng.Chance(b.Skill.Skill * 0.7f)) _goalUntil = now + b.Rng.Range(0.5f, 2f);
            Scoot(victimAt, now);
        }

        /// <summary>
        /// Shoot and scoot: after a kill, a few steps to a new spot with cover, off to the side of
        /// the line the shot came down, so whoever saw it does not find them at the same angle.
        /// </summary>
        private void Scoot(Vector3 victimAt, float now)
        {
            var dir = BotDirector.Instance;
            if (dir == null || dir.Grid == null || dir.Grid.Shelter == null || TeabagUntil > now || !TryMove(dir, Move.ShootAndScoot)) return;
            var grid = dir.Grid;
            Vector3 line = victimAt - Position;
            line.y = 0f;
            if (line.sqrMagnitude < 1f) return;
            line.Normalize();
            Candidates.Clear();
            grid.Around(Position, 10f, Candidates);
            int best = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < Candidates.Count; i++)
            {
                int n = Candidates[i];
                Vector3 d = grid.Pos[n] - Position;
                if (Mathf.Abs(d.y) > 1.5f) continue;
                d.y = 0f;
                float r = d.magnitude;
                if (r < 4f || grid.Funnel(n) || !grid.Goable(n, _region)) continue;
                float across = 1f - Mathf.Abs(Vector3.Dot(d / r, line));
                float score = across * 10f - Mathf.Abs(r - 6.5f) - grid.Shelter[n] * 2f + Brain.Rng.Range(0f, 3f);
                if (Vector3.Dot(d, line) > r * 0.5f) score -= 8f; // not toward where the fight was
                if (score > bestScore) { bestScore = score; best = n; }
            }
            if (best < 0) return;
            SetGoal(Goal.Hold, grid.Pos[best], now + Brain.Rng.Range(4f, 6.5f), 0.8f, "moving after the kill");
        }

        /// <summary>
        /// A team-mate was just killed nearby by someone at <paramref name="killerAt"/>: some go
        /// straight for the trade while the killer is still busy or reloading. True when this bot went.
        /// </summary>
        internal bool OnMateKilled(Vector3 killerAt, float now)
        {
            var dir = BotDirector.Instance;
            if (dir == null || Brain == null || Seat != 0 || Eyes.Noticed || (_goal == Goal.Objective && _interactState != null)) return false;
            if ((killerAt - Position).sqrMagnitude > 60f * 60f || !TryMove(dir, Move.Trade)) return false;
            SetGoal(Goal.Investigate, killerAt, now + 9f, 3f, "trade");
            PushUntil = now + 4f;
            return true;
        }

        /// <summary>This bot died: a spot that keeps getting you killed is burned for a while.</summary>
        internal void OnDied()
        {
            var b = Brain;
            if (!Camping || _campSpot == null) return;
            b.SpotDeaths++;
            if (b.SpotDeaths >= 2 || b.Rng.Chance(b.Skill.Skill * 0.5f))
            {
                _campSpot.BurnedUntil = Time.time + Mathf.Lerp(60f, 180f, b.Skill.Skill);
                b.SpotRerolls++;
                b.SpotDeaths = 0;
            }
        }
    }
}
