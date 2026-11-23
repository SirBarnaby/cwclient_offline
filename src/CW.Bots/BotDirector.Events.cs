using System.Collections.Generic;
using CW.Bots.Brain;
using CW.Bots.Core;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// Reactions to what happens in the match: kills (mood, grudges, kill and death chat, radio),
    /// the human's chat and radio, rounds and match end, gun game levels, and the human's form
    /// (streaks, camping) which the bots notice and answer.
    /// </summary>
    internal sealed partial class BotDirector
    {
        private const int WeaponMortar = 122, WeaponSelf = 123, WeaponKnife = 124, WeaponGrenade = 126;

        private int _lastMatchState = -1;
        private int _bearWins, _usecWins;
        private readonly Dictionary<int, int> _humanStreak = new Dictionary<int, int>();
        private readonly Dictionary<int, List<KeyValuePair<float, Vector3>>> _humanKills = new Dictionary<int, List<KeyValuePair<float, Vector3>>>();
        private float _camperCalledAt = -99f;
        private bool _gunEventsHooked;

        // ------------------------------------------------------------------ match flow

        private void TrackMatch(object game, float now)
        {
            if (!_gunEventsHooked)
            {
                _gunEventsHooked = true;
                Modes.GunLevelChanged += OnGunLevel;
            }

            int ms = Refl.MatchState(game);
            if (ms == _lastMatchState) return;
            int last = _lastMatchState;
            _lastMatchState = ms;

            bool fresh = last == -1 || last == Refl.MatchStopped || last == Refl.MatchAlone || last == Refl.MatchResult;
            if ((ms == Refl.MatchStarted || ms == Refl.RoundGoing) && fresh) OnMatchStart(game);
            if (ms == Refl.RoundGoing) OnRoundStart(now);
            if ((ms == Refl.RoundPreEnded || ms == Refl.RoundEnded) && last == Refl.RoundGoing) OnRoundEnd(game);
            if (ms == Refl.MatchResult) OnMatchEnd();
        }

        private void OnMatchStart(object game)
        {
            _bearWins = Refl.BearWins(game);
            _usecWins = Refl.UsecWins(game);
            _humanStreak.Clear();
            _humanKills.Clear();
            foreach (var b in _brains.Values) b.Mood.ResetMatch();
            SayRandom(-1, "hello", 0.4f, null);
        }

        private void OnRoundStart(float now)
        {
            _roundStart = now;
            _lastSaid[0] = _lastSaid[1] = false;
            _heading.Clear();
            foreach (var a in _agents.Values) a.Replan();
            if (IsTeamGame)
            {
                for (int t = 0; t < 2; t++)
                {
                    BotAgent caller = null;
                    foreach (var a in _agents.Values)
                        if (a.Team == t && a.Brain != null && (caller == null || a.Brain.P.Teamwork > caller.Brain.P.Teamwork)) caller = a;
                    if (caller != null && caller.Brain.Rng.Chance(0.25f + 0.5f * caller.Brain.P.Teamwork))
                        Talk.Radio(caller, caller.Brain.Rng.Chance(0.6f) ? RadioCall.Go : RadioCall.FollowMe);
                }
            }
        }

        private void OnRoundEnd(object game)
        {
            int bw = Refl.BearWins(game), uw = Refl.UsecWins(game);
            int winner = bw > _bearWins ? 0 : (uw > _usecWins ? 1 : -1);
            _bearWins = bw;
            _usecWins = uw;
            if (winner < 0 || !IsTeamGame) return;
            foreach (var a in _agents.Values)
            {
                if (a.Brain == null) continue;
                Talk.Say(a, a.Team == winner ? "round_win" : "round_lose", 0.18f, false, false, null);
            }
        }

        private void OnMatchEnd()
        {
            string top = null;
            int topKills = -1;
            foreach (var a in _agents.Values)
            {
                if (a.Brain == null) continue;
                if (a.Brain.Mood.Kills > topKills) { topKills = a.Brain.Mood.Kills; top = a.Brain.Name; }
            }
            foreach (var a in _agents.Values)
            {
                if (a.Brain == null) continue;
                if (Objectives.Mode == Modes.GunGame && a.Brain.Name == top && a.GunLevelText != null) Talk.Say(a, "gungame_win", 0.8f, false, true, null);
                else Talk.Say(a, "match_end", 0.45f, false, false, null);
            }
            Roster.SaveIfDirty();
        }

        private void OnGunLevel(int playerId, int oldLevel, int newLevel)
        {
            if (newLevel <= oldLevel) return;
            foreach (var a in _agents.Values)
            {
                if (a.PlayerId != playerId || a.Brain == null) continue;
                a.GunLevelText = (newLevel + 1).ToString();
                if (newLevel >= Modes.GunLevels - 1) Talk.Say(a, "gungame_last", 0.8f, false, false, null);
                else Talk.Say(a, "gungame_level", 0.1f, false, false, null);
                return;
            }
        }

        // ------------------------------------------------------------------ kills

        internal void OnKill(object victim, object killer, int method, bool headshot)
        {
            float now = Time.time;
            bool suicide = killer == null || ReferenceEquals(killer, victim) || method == WeaponSelf;
            string victimName = Refl.Nick(victim);
            string killerName = suicide ? null : Refl.Nick(killer);
            bool victimHuman = !Refl.IsBotPlayer(victim);
            bool killerHuman = !suicide && !Refl.IsBotPlayer(killer);
            bool knife = method == WeaponKnife;
            bool nade = method == WeaponGrenade || method == WeaponMortar;
            Vector3 victimAt;
            Refl.TryPosition(victim, out victimAt);

            var va = AgentFor(victim);
            if (va != null && killerHuman) va.Stats.KilledByHuman++;
            if (va != null && va.Brain != null) VictimReacts(va, killerName, killerHuman, headshot, knife, nade, suicide, now);

            var ka = suicide ? null : AgentFor(killer);
            if (ka != null && victimHuman) ka.Stats.HumanKills++;
            if (ka != null && ka.Brain != null) KillerReacts(ka, victimName, victimHuman, headshot, knife, nade, victimAt, now);

            if (victimHuman) _humanStreak[Refl.PlayerId(victim)] = 0;
            if (killerHuman) HumanScored(killer, killerName, now);
        }

        private void VictimReacts(BotAgent va, string killerName, bool killerHuman, bool headshot, bool knife, bool nade, bool suicide, float now)
        {
            var b = va.Brain;
            float aliveFor = b.SpawnedAt > 0f ? now - b.SpawnedAt : 30f;
            va.OnDied();
            b.Mood.OnDeath(killerName, headshot, aliveFor, now);
            if (suicide) return;
            b.LastKillerName = killerName;
            if (killerHuman) va.LastHumanContactAt = now;

            bool nemesis = killerName != null && killerName == b.Mood.Nemesis;
            string cat;
            if (b.Mood.Current == Episode.CrashOut) cat = "crash_out_more";
            else if (knife) cat = "killed_by_knife";
            else if (nade) cat = "killed_by_nade";
            else if (nemesis) cat = "killed_by_nemesis";
            else if (killerHuman && b.Mood.KilledByCount(killerName) >= 3) cat = "killed_by_human_again";
            else if (headshot) cat = "killed_by_human_hs";
            else cat = "killed_by_human";

            float chance = killerHuman ? 0.4f : 0.12f;
            if (!Talk.Say(va, cat, chance, false, false, killerName) && b.Mood.DeathStreak >= 4)
                Talk.Say(va, "death_streak", 0.5f, false, false, killerName);

            if (IsTeamGame && b.Rng.Chance(0.3f))
            {
                foreach (var mate in _agents.Values)
                    if (mate != va && mate.Alive && mate.Team == va.Team && (mate.Position - va.Position).sqrMagnitude < 900f)
                    { Talk.Radio(mate, RadioCall.TeammateDown); break; }
            }
        }

        private void KillerReacts(BotAgent ka, string victimName, bool victimHuman, bool headshot, bool knife, bool nade, Vector3 victimAt, float now)
        {
            var b = ka.Brain;
            bool nemesis = victimName != null && victimName == b.Mood.Nemesis;
            b.Mood.OnKill(victimName, headshot, now);
            b.LastVictimName = victimName;
            ka.OnGotKill(victimAt, victimHuman);
            if (victimHuman) ka.LastHumanContactAt = now;

            string cat;
            if (knife) cat = "kill_knife";
            else if (nade) cat = "kill_nade";
            else if (nemesis) cat = "kill_nemesis";
            else if (headshot) cat = "kill_human_hs";
            else cat = "kill_human";

            bool said = Talk.Say(ka, cat, victimHuman ? 0.3f : 0.08f, false, false, victimName);
            int streak = b.Mood.Streak;
            if (!said && (streak == 3 || streak == 5 || streak == 8)) said = Talk.Say(ka, "streak_" + streak, 0.55f, false, false, victimName);
            if (!said && IsTeamGame && b.Rng.Chance(0.2f * b.P.Teamwork)) Talk.Radio(ka, RadioCall.KillConfirmed);
        }

        /// <summary>The human is on a roll, or camping a corner and farming: the lobby notices.</summary>
        private void HumanScored(object human, string name, float now)
        {
            int id = Refl.PlayerId(human);
            int streak;
            _humanStreak.TryGetValue(id, out streak);
            _humanStreak[id] = ++streak;
            if (streak == 5 || streak == 8 || streak == 12 || streak == 16)
            {
                var pool = new List<BotAgent>();
                foreach (var a in _agents.Values) if (a.Brain != null && a.IsHostile(human, IsTeamGame)) pool.Add(a);
                if (pool.Count > 0)
                {
                    var who = pool[_rng.Next(pool.Count)];
                    Talk.Say(who, "human_streak", 0.75f, false, false, name);
                }
            }

            Vector3 at;
            if (!Refl.TryPosition(human, out at)) return;
            List<KeyValuePair<float, Vector3>> kills;
            if (!_humanKills.TryGetValue(id, out kills)) { kills = new List<KeyValuePair<float, Vector3>>(); _humanKills[id] = kills; }
            kills.Add(new KeyValuePair<float, Vector3>(now, at));
            kills.RemoveAll(k => now - k.Key > 75f);

            int near = 0;
            foreach (var k in kills) if ((k.Value - at).sqrMagnitude < 49f) near++;
            if (near < 3 || now - _camperCalledAt < 90f) return;

            _camperCalledAt = now;
            int hunters = 0;
            foreach (var a in _agents.Values)
            {
                if (a.Brain == null || !a.IsHostile(human, IsTeamGame)) continue;
                if (hunters == 0) Talk.Say(a, "human_camping", 0.9f, false, false, name);
                if (a.Brain.Mood.AggressionNow > 0.45f && hunters < 2) { a.Hearing.OnNoise(at, 1f); a.Replan(); hunters++; }
            }
        }

        // ------------------------------------------------------------------ the human's chat and radio

        internal void OnHumanChat(object speaker, string msg, int chatInfo)
        {
            if (chatInfo != Refl.ChatAll && chatInfo != Refl.ChatTeam) return;
            Talk.OnHumanChat(this, Refl.Nick(speaker), msg, chatInfo == Refl.ChatTeam);
        }

        internal void OnHumanRadio(object speaker, int radio)
        {
            if (!IsTeamGame) return;
            string name = Refl.RadioName(radio);
            if (string.IsNullOrEmpty(name) || !name.StartsWith("bear_", System.StringComparison.Ordinal)) return;
            int team = Refl.PlayerType(Refl.PlayerInfo(speaker));
            Vector3 at;
            if (!Refl.TryPosition(speaker, out at)) return;
            float now = Time.time;

            var mates = new List<BotAgent>();
            foreach (var a in _agents.Values)
                if (a.Alive && a.Brain != null && a.Team == team && !a.QuitScheduled) mates.Add(a);
            if (mates.Count == 0) return;
            mates.Sort((x, y) => (x.Position - at).sqrMagnitude.CompareTo((y.Position - at).sqrMagnitude));

            if (name.Contains("followme") || name.Contains("coverme"))
            {
                int want = name.Contains("followme") ? 2 : 1;
                int n = 0;
                foreach (var a in mates)
                {
                    if (n >= want) break;
                    if (!a.Brain.Rng.Chance(0.35f + 0.6f * a.Brain.P.Teamwork)) continue;
                    a.FollowTarget = speaker;
                    a.FollowUntil = now + 35f + a.Brain.P.Teamwork * 30f;
                    a.Replan();
                    n++;
                    if (n == 1) Talk.Radio(a, RadioCall.Roger);
                }
                if (n == 0) Answer(mates[0], RadioCall.Negative);
            }
            else if (name.Contains("needhelp"))
            {
                for (int i = 0; i < mates.Count && i < 2; i++)
                {
                    mates[i].Hearing.OnNoise(at, 1f);
                    mates[i].PushUntil = now + 10f;
                    mates[i].Replan();
                }
                Answer(mates[0], RadioCall.Roger);
            }
            else if (name.Contains("gogogo"))
            {
                foreach (var a in mates) { a.PushUntil = now + 20f; a.HoldUntil = 0f; a.Replan(); }
                Answer(mates[0], RadioCall.Roger);
            }
            else if (name.Contains("stop"))
            {
                foreach (var a in mates)
                {
                    if ((a.Position - at).sqrMagnitude > 1600f || !a.Brain.Rng.Chance(0.4f + 0.6f * a.Brain.P.Teamwork)) continue;
                    a.HoldAt = a.Position;
                    a.HoldUntil = now + 15f;
                    a.FollowUntil = 0f;
                    a.Replan();
                }
                Answer(mates[0], RadioCall.Roger);
            }
            else if (name.Contains("goodwork"))
            {
                Talk.Say(mates[0], "reply_thanks", 0.5f, true, true, Refl.Nick(speaker));
            }
        }

        private void Answer(BotAgent a, RadioCall call)
        {
            if (a.Brain.Rng.Chance(0.5f + 0.4f * a.Brain.P.Teamwork)) Talk.Radio(a, call);
        }
    }
}
