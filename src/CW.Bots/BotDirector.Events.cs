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
        private readonly Dictionary<int, int> _humanKillCount = new Dictionary<int, int>();
        private readonly Dictionary<int, List<KeyValuePair<float, Vector3>>> _humanKills = new Dictionary<int, List<KeyValuePair<float, Vector3>>>();
        private float _camperCalledAt = -99f;
        private bool _gunEventsHooked;
        private int _matchKills;
        private int _humanKillsAll, _humanDeathsAll;
        private int _lobbyStamp;
        private readonly CloseGame _close = new CloseGame();

        // ------------------------------------------------------------------ match flow

        private void TrackMatch(object game, float now)
        {
            if (!_gunEventsHooked)
            {
                _gunEventsHooked = true;
                Modes.GunLevelChanged += OnGunLevel;
            }

            // The chat director needs to know who is on the server whenever that changes.
            int stamp = _agents.Count * 397;
            foreach (var a in _agents.Values) if (a.Brain != null && !a.QuitScheduled) stamp += a.Group * 31 + 7;
            if (stamp != _lobbyStamp) { _lobbyStamp = stamp; Talk.SetLobby(this); }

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
            _humanKillCount.Clear();
            _humanKills.Clear();
            _matchKills = 0;
            _humanKillsAll = _humanDeathsAll = 0;
            _close.Reset();
            foreach (var b in _brains.Values)
            {
                b.Mood.ResetMatch();
                b.GrudgeDelta = 0;
                b.ShiftSkill(b.Raw.Skill);
            }
            Talk.Director.NewMatch();
            Talk.SetLobby(this);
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
                if (a.Brain == null || a.Team < 0 || a.Team > 1) continue;
                Talk.Say(a, a.Team == winner ? "round_win" : "round_lose", ChatEvent.RoundEnd, ScoreFacts(a), false, null);
            }
        }

        /// <summary>Is this bot's side ahead or behind on rounds won (team modes), top or bottom of the board (everyone)?</summary>
        private Fact ScoreFacts(BotAgent a)
        {
            Fact f = Fact.None;
            if (IsTeamGame && a.Team >= 0 && a.Team <= 1)
            {
                int mine = a.Team == 0 ? _bearWins : _usecWins, theirs = a.Team == 0 ? _usecWins : _bearWins;
                if (mine > theirs) f |= Fact.Winning;
                else if (mine < theirs) f |= Fact.Losing;
            }

            // Top and bottom of the board count the humans too: "top frag" has to be true.
            int kills = a.Brain.Mood.Kills, best = -1, worst = int.MaxValue, others = 0;
            foreach (var o in _agents.Values)
            {
                if (o == a || o.Brain == null) continue;
                others++;
                best = Mathf.Max(best, o.Brain.Mood.Kills);
                worst = Mathf.Min(worst, o.Brain.Mood.Kills);
            }
            foreach (var kv in _humanKillCount)
            {
                others++;
                best = Mathf.Max(best, kv.Value);
                worst = Mathf.Min(worst, kv.Value);
            }
            if (others >= 3 && kills > best && kills >= 5) f |= Fact.TopOfBoard;
            if (others >= 3 && kills < worst) f |= Fact.BottomOfBoard;
            if (!IsTeamGame && (f & Fact.TopOfBoard) != 0) f |= Fact.Winning;
            return f;
        }

        private void OnMatchEnd()
        {
            Talk.Director.MatchEnded();
            bool gunGame = Objectives.Mode == Modes.GunGame;
            foreach (var a in _agents.Values)
            {
                var b = a.Brain;
                if (b == null) continue;
                Fact facts = ScoreFacts(a);
                if (gunGame && (facts & Fact.TopOfBoard) != 0 && a.GunLevelText != null) Talk.Say(a, "gungame_win", ChatEvent.MatchEnd, facts, false, null);
                else Talk.Say(a, "match_end", ChatEvent.MatchEnd, facts, false, null);

                // The career: what the roster remembers of this person between matches.
                b.Raw.Matches++;
                b.Raw.Kills += b.Mood.Kills;
                b.Raw.Deaths += b.Mood.Deaths;
                b.Raw.Grudge = Mathf.Clamp(b.Raw.Grudge + b.GrudgeDelta, -50, 50);
                b.GrudgeDelta = 0;
            }
            Roster.MarkDirty();
            Roster.SaveIfDirty();
            SaveLearned(true);
        }

        private void OnGunLevel(int playerId, int oldLevel, int newLevel)
        {
            if (newLevel <= oldLevel) return;
            foreach (var a in _agents.Values)
            {
                if (a.PlayerId != playerId || a.Brain == null) continue;
                a.GunLevelText = (newLevel + 1).ToString();
                if (newLevel >= Modes.GunLevels - 1) Talk.Say(a, "gungame_last", ChatEvent.Status, Fact.None, false, null);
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
            Vector3 victimAt, killerAt = Vector3.zero;
            Refl.TryPosition(victim, out victimAt);
            bool haveKiller = !suicide && Refl.TryPosition(killer, out killerAt);

            var va = AgentFor(victim);
            var ka = suicide ? null : AgentFor(killer);
            Split.SplitScreen.OnKill(va, ka, victimName, killerName);

            // What is known to be true about this kill. Chat lines can only claim these.
            Fact how = Fact.None;
            if (!suicide)
            {
                if (headshot) how |= Fact.Headshot;
                if (method == WeaponKnife) how |= Fact.Knife;
                if (method == WeaponGrenade) how |= Fact.Grenade;
                if (method == WeaponMortar) how |= Fact.Mortar;
                bool gun = method != WeaponKnife && method != WeaponGrenade && method != WeaponMortar;
                if (haveKiller && gun)
                {
                    float d = Vector3.Distance(killerAt, victimAt);
                    if (d > 45f) how |= Fact.LongRange;
                    else if (d < 4f) how |= Fact.PointBlank;
                    if (Physics.Linecast(killerAt + Vector3.up * 1.5f, victimAt + Vector3.up * 1.2f, Mask)
                        && Physics.Linecast(killerAt + Vector3.up * 1.5f, victimAt + Vector3.up * 0.5f, Mask)) how |= Fact.ThroughWall;
                }
                if (ka != null && ka.Spraying && gun) how |= Fact.Spray;
                if (_matchKills == 0) how |= Fact.FirstBlood;
                _matchKills++;
            }

            int victimStreak = 0;
            if (victimHuman) _humanStreak.TryGetValue(Refl.PlayerId(victim), out victimStreak);
            else if (va != null && va.Brain != null) victimStreak = va.Brain.Mood.Streak;
            bool camping = killerHuman && HumanScored(killer, killerName, now);

            if (va != null && killerHuman) { va.Stats.KilledByHuman++; if (va.Brain != null) va.Brain.GrudgeDelta++; }
            if (va != null && va.Brain != null)
            {
                Fact f = how;
                if (killerHuman) f |= Fact.Human;
                if (camping) f |= Fact.Camper;
                if (haveKiller && Vector3.Angle(va.LookDir, killerAt - victimAt) > 115f && (how & (Fact.Grenade | Fact.Mortar)) == 0) f |= Fact.FromBehind;
                VictimReacts(va, killerName, killerHuman, headshot, suicide, f, now);
            }
            if (IsTeamGame && haveKiller) Trades(victim, victimAt, killerAt, now);

            if (ka != null && victimHuman) { ka.Stats.HumanKills++; if (ka.Brain != null) ka.Brain.GrudgeDelta--; }
            if (ka != null && ka.Brain != null)
            {
                Fact f = how;
                if (victimHuman) f |= Fact.Human;
                if (victimStreak >= 5) f |= Fact.EndedStreak;
                KillerReacts(ka, victimName, victimHuman, headshot, victimAt, f, now);
            }

            if (victimHuman)
            {
                _humanStreak[Refl.PlayerId(victim)] = 0;
                _humanDeathsAll++;
            }
            if (killerHuman) _humanKillsAll++;
            if ((victimHuman || killerHuman) && Plugin.KeepItClose.Value)
            {
                _close.Update(_humanKillsAll, _humanDeathsAll);
                foreach (var b in _brains.Values) b.ShiftSkill(_close.Apply(b.Raw.Skill));
            }
        }

        /// <summary>Up to two of the victim's team-mates nearby may go for the trade.</summary>
        private void Trades(object victim, Vector3 victimAt, Vector3 killerAt, float now)
        {
            var info = Refl.PlayerInfo(victim);
            if (info == null) return;
            int team = Refl.PlayerType(info);
            int went = 0;
            foreach (var a in _agents.Values)
            {
                if (!a.Alive || a.Team != team || a.Server == null || ReferenceEquals(a.Server, victim)) continue;
                if ((a.Position - victimAt).sqrMagnitude > 25f * 25f) continue;
                if (a.OnMateKilled(killerAt, now) && ++went >= 2) return;
            }
        }

        private void VictimReacts(BotAgent va, string killerName, bool killerHuman, bool headshot, bool suicide, Fact facts, float now)
        {
            var b = va.Brain;
            float aliveFor = b.SpawnedAt > 0f ? now - b.SpawnedAt : 30f;
            va.OnDied();
            b.Mood.OnDeath(killerName, headshot, aliveFor, now);
            if (suicide) return;
            b.LastKillerName = killerName;
            if (killerHuman) va.LastHumanContactAt = now;

            if (aliveFor < 4f) facts |= Fact.SpawnKill;
            if (killerName != null && killerName == b.Mood.Nemesis) facts |= Fact.Nemesis;
            if (b.Mood.KilledByCount(killerName) >= 3) facts |= Fact.Again;
            if (killerHuman && b.Raw.Grudge + b.GrudgeDelta >= 4) facts |= Fact.Grudge;
            Talk.Say(va, "death", ChatEvent.Death, facts, false, killerName);

            if (IsTeamGame && b.Rng.Chance(0.3f))
            {
                foreach (var mate in _agents.Values)
                    if (mate != va && mate.Alive && mate.Team == va.Team && (mate.Position - va.Position).sqrMagnitude < 900f)
                    { Talk.Radio(mate, RadioCall.TeammateDown); break; }
            }
        }

        private void KillerReacts(BotAgent ka, string victimName, bool victimHuman, bool headshot, Vector3 victimAt, Fact facts, float now)
        {
            var b = ka.Brain;
            if (victimName != null && victimName == b.LastKillerName) facts |= Fact.Revenge;
            b.Mood.OnKill(victimName, headshot, now);
            b.LastVictimName = victimName;
            ka.OnGotKill(victimAt, victimHuman);
            if (victimHuman) ka.LastHumanContactAt = now;

            int streak = b.Mood.Streak;
            bool said;
            if (streak == 5) said = Talk.Say(ka, "streak", ChatEvent.Streak, facts | Fact.Streak, false, victimName);
            else said = Talk.Say(ka, "kill", ChatEvent.Kill, facts, false, victimName);
            if (!said && IsTeamGame && b.Rng.Chance(0.2f * b.P.Teamwork)) Talk.Radio(ka, RadioCall.KillConfirmed);
        }

        /// <summary>
        /// The human scored. A long streak gets noticed in chat, and three kills from one spot inside
        /// 75 s make them a camper: the bold go and dig them out. Returns true while they are camping.
        /// </summary>
        private bool HumanScored(object human, string name, float now)
        {
            int id = Refl.PlayerId(human);
            int streak, total;
            _humanStreak.TryGetValue(id, out streak);
            _humanStreak[id] = ++streak;
            _humanKillCount.TryGetValue(id, out total);
            _humanKillCount[id] = total + 1;
            if (streak == 8 || streak == 14)
            {
                var pool = new List<BotAgent>();
                foreach (var a in _agents.Values) if (a.Brain != null && a.IsHostile(human, IsTeamGame)) pool.Add(a);
                if (pool.Count > 0) Talk.Say(pool[_rng.Next(pool.Count)], "human_streak", ChatEvent.HumanStreak, Fact.Human | Fact.Streak, false, name);
            }

            Vector3 at;
            if (!Refl.TryPosition(human, out at)) return false;
            List<KeyValuePair<float, Vector3>> kills;
            if (!_humanKills.TryGetValue(id, out kills)) { kills = new List<KeyValuePair<float, Vector3>>(); _humanKills[id] = kills; }
            kills.Add(new KeyValuePair<float, Vector3>(now, at));
            kills.RemoveAll(k => now - k.Key > 75f);

            int near = 0;
            foreach (var k in kills) if ((k.Value - at).sqrMagnitude < 49f) near++;
            if (near < 3) return false;
            if (now - _camperCalledAt < 90f) return true;

            _camperCalledAt = now;
            int hunters = 0;
            foreach (var a in _agents.Values)
            {
                if (a.Brain == null || !a.IsHostile(human, IsTeamGame)) continue;
                if (a.Brain.Mood.AggressionNow > 0.45f && hunters < 2) { a.Hearing.OnNoise(at, 1f); a.Replan(); hunters++; }
            }
            return true;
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
                    if (n == 1) Talk.Radio(a, RadioCall.Roger, true);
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
                Talk.Say(mates[0], "reply_thanks", ChatEvent.Reply, Fact.Human, true, Refl.Nick(speaker));
            }
        }

        private void Answer(BotAgent a, RadioCall call)
        {
            if (a.Brain.Rng.Chance(0.5f + 0.4f * a.Brain.P.Teamwork)) Talk.Radio(a, call, true);
        }
    }
}
