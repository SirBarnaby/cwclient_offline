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
        private float _sprayUntil;
        private float _nextSprayRoll;

        private void OnEpisodeStarted(BotDirector dir, Episode e)
        {
            var b = Brain;
            _lastEpisode = e;
            switch (e)
            {
                case Episode.CrashOut:
                    dir.Talk.Say(this, "crash_out", 1.2f, false, true, b.LastKillerName);
                    _knifeRush = b.Rng.Chance(0.3f);
                    break;
                case Episode.Troll:
                    dir.Talk.Say(this, "troll_start", 0.9f, false, true, null);
                    _trollMode = b.Rng.Next(3);
                    break;
                case Episode.Afk:
                    dir.Talk.Say(this, "afk_start", 1.5f, false, true, null);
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
            if (ended == Episode.Afk) dir.Talk.Say(this, "afk_end", 1.5f, false, true, null);
            if (ended == Episode.CrashOut) _knifeRush = false;
            if (mood.WantsToQuit && !QuitScheduled) dir.RageQuit(this);
            Replan();
        }

        private int AfkThink()
        {
            State = "afk";
            var aim = Brain.Aim;
            aim.Look(aim.Yaw, 24f, _dt, 0.05f);
            return 0;
        }

        /// <summary>Back from afk, maybe because someone shot us.</summary>
        private void EndAfk()
        {
            Brain.Mood.ForceEnd(Time.time);
            var dir = BotDirector.Instance;
            if (dir != null) dir.Talk.Say(this, "afk_end", 2f, false, true, null);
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

        /// <summary>Crashing out: sometimes spray the wall the killer is hiding behind.</summary>
        private int RageSpray(float now)
        {
            if (Brain.Mood.Current != Episode.CrashOut) return 0;
            if (now >= _nextSprayRoll && Eyes.HasMemory(6f) && !Eyes.Visible)
            {
                _nextSprayRoll = now + Brain.Rng.Range(2f, 5f);
                if (Brain.Rng.Chance(0.25f)) _sprayUntil = now + Brain.Rng.Range(0.5f, 1.4f);
            }
            if (now >= _sprayUntil) return 0;
            Brain.Aim.Look(YawTo(Muzzle, Eyes.LastKnown), PitchTo(Muzzle, Eyes.LastKnown), _dt, 1f);
            return Btn.Fire;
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
                if (dir != null) dir.Talk.Say(this, "teabag", 0.5f, false, false, b.LastVictimName);
            }

            // Good players don't sit in the spot they just gave away.
            if (Camping && b.Rng.Chance(b.Skill.Skill * 0.7f)) _goalUntil = now + b.Rng.Range(0.5f, 2f);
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
