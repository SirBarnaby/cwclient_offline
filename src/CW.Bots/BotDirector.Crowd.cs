using System.Collections;
using System.Collections.Generic;
using CW.Bots.Ai;
using CW.Bots.Brain;
using CW.Bots.Core;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// The crowd: who the bots are, joining and leaving like real people (staggered joins, a
    /// greeting, a farewell, rage quits followed by someone new joining a bit later), and the
    /// per-team facts every bot needs.
    /// </summary>
    internal sealed partial class BotDirector
    {
        private static readonly string[] NickColours = { "#FFD24A", "#6FD3FF", "#FF8A3D", "#C77DFF", "#7CFC9A", "#FF6B8A" };

        internal readonly Roster Roster = new Roster((ulong)System.DateTime.Now.Ticks);

        internal int Wanted;
        internal int SkillTier = 1;
        internal bool Mixed;
        internal int KitSeed = 1337;
        /// <summary>The "bot game level" setting: how far along their accounts the bots are.</summary>
        internal LevelBand Band = LevelBand.Mixed;
        /// <summary>The personality strength setting, 0..1.</summary>
        internal float Strength = Persona.DefaultStrength;

        // The lobby as planned when it first fills: who is coming, and whether a few of them are a clan stack.
        private readonly Queue<Persona> _drafted = new Queue<Persona>();
        private readonly HashSet<string> _stackNames = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        private readonly Rng _crowdRng = new Rng((ulong)System.DateTime.Now.Ticks ^ 0x9E3779B97F4A7C15UL);
        private string _stackTag;
        private int _stackTeam = -1;
        private bool _lobbyPlanned;

        /// <summary>The clan tag of the stack on the server this session, or null.</summary>
        internal string StackTag { get { return _stackTag; } }

        private struct Leaving
        {
            internal BotAgent Agent;
            internal float At;
        }

        private readonly Dictionary<int, BotBrain> _brains = new Dictionary<int, BotBrain>();
        private readonly Dictionary<int, float> _departed = new Dictionary<int, float>();
        private readonly Dictionary<int, float> _bodies = new Dictionary<int, float>();
        private readonly Dictionary<int, Kit> _kits = new Dictionary<int, Kit>();
        private readonly List<Leaving> _leaving = new List<Leaving>();
        private readonly List<int> _scratch = new List<int>();
        private float _nextTopUp;
        private float _nextTrim;
        private int _humanTeam = -1;
        private readonly int[] _aliveCount = new int[2];
        private readonly bool[] _lastSaid = new bool[2];

        internal int BodyCount { get { return _bodies.Count; } }

        // ------------------------------------------------------------------ identity

        internal void RegisterBotBody(int group)
        {
            if (!_bodies.ContainsKey(group)) Telemetry.Joins++;
            _bodies[group] = Time.time;
        }

        internal bool IsBotBody(int group) { return _bodies.ContainsKey(group); }

        private BotBrain BrainFor(int group)
        {
            BotBrain b;
            return _brains.TryGetValue(group, out b) ? b : null;
        }

        /// <summary>
        /// Called as a bot's profile loads, before the game copies the nick into the scoreboard:
        /// picks the person (a regular from the roster or a new face) and dresses the profile.
        /// </summary>
        internal BotBrain BindIdentity(int group, object userInfo)
        {
            BotBrain b;
            if (!_brains.TryGetValue(group, out b))
            {
                if (!_lobbyPlanned && _brains.Count == 0) PlanLobby();
                Persona p = null;
                if (_drafted.Count > 0) p = _drafted.Dequeue();
                if (p == null)
                {
                    var taken = new List<string>();
                    foreach (var other in _brains.Values) taken.Add(other.Name);
                    p = Roster.Draft(SkillTier, Mixed, taken) ?? Persona.Roll(new Rng((ulong)System.DateTime.Now.Ticks ^ (ulong)group), SkillProfile.CentreOf(SkillTier));
                }
                b = new BotBrain(p, Time.time, Strength, Band);
                if (_stackTag != null && _stackNames.Contains(p.Name))
                {
                    b.InStack = true;
                    b.P.ClanTag = _stackTag;
                }
                _brains[group] = b;
                Roster.SaveIfDirty();
                var a = AgentByGroup(group);
                if (a != null) a.Brain = b;
                Plugin.Log.LogInfo("bot g" + group + " is " + (b.P.ClanTag.Length > 0 ? "[" + b.P.ClanTag + "] " : string.Empty) + p.Name + " (" + p.Tag + ", "
                                   + SkillProfile.NameOf(p.Tier) + " " + p.Skill.ToString("F2") + ", lvl " + b.ShownLevel + " on the scoreboard, kit of lvl " + b.Level + (b.InStack ? ", clan stack" : string.Empty) + ")");
            }
            Refl.SetProfileIdentity(userInfo, b.P.Name, b.P.ClanTag, NickColour(b.P));
            return b;
        }

        /// <summary>
        /// The lobby is about to fill from empty: decide who is coming. Most of the time everyone
        /// arrives alone; rarely three to five of them are friends with one clan tag who stay on one team.
        /// </summary>
        private void PlanLobby()
        {
            _lobbyPlanned = true;
            ReleaseDraft();
            _stackNames.Clear();
            _stackTag = null;
            _stackTeam = -1;

            var lobby = new List<Persona>();
            for (int i = 0; i < Mathf.Clamp(Wanted, 0, 30); i++)
            {
                var p = Roster.Draft(SkillTier, Mixed, null);
                if (p == null) break;
                lobby.Add(p);
            }
            var plan = Clans.Roll(_crowdRng, lobby, Mathf.Clamp01(Plugin.ClanChance.Value));
            if (plan != null)
            {
                _stackTag = plan.Tag;
                for (int i = 0; i < plan.Members.Length; i++) _stackNames.Add(lobby[plan.Members[i]].Name);
                Plugin.Log.LogInfo("a clan stack is joining: [" + plan.Tag + "] x" + plan.Members.Length);
            }
            for (int i = 0; i < lobby.Count; i++) _drafted.Enqueue(lobby[i]);
        }

        /// <summary>People planned for the lobby who never joined go back to the pool.</summary>
        private void ReleaseDraft()
        {
            while (_drafted.Count > 0) Roster.Leave(_drafted.Dequeue().Name);
        }

        private void ForgetLobbyPlan()
        {
            ReleaseDraft();
            _stackNames.Clear();
            _stackTag = null;
            _stackTeam = -1;
            _lobbyPlanned = false;
        }

        /// <summary>The team a clan stack plays on: wherever its first member lands, the rest follow.</summary>
        private bool StackTeam(object bot, out int team)
        {
            team = -1;
            if (_stackTag == null || bot == null || !IsTeamGame) return false;
            BotBrain b;
            try { b = BrainFor(Refl.Group(bot)); }
            catch (System.Exception) { return false; }
            if (b == null || !b.InStack) return false;
            if (_stackTeam < 0) _stackTeam = _bearCount <= _usecCount ? 0 : 1;
            team = _stackTeam;
            return true;
        }

        /// <summary>The personality strength setting changed: everyone on the server tones up or down.</summary>
        internal void SetStrength(float strength)
        {
            Strength = Mathf.Clamp01(strength);
            foreach (var b in _brains.Values) b.Retemper(Strength);
            _lobbyStamp = -1;
        }

        /// <summary>The bot game level setting changed: accounts, scoreboard levels and kits follow.</summary>
        internal void SetBand(LevelBand band)
        {
            Band = band;
            foreach (var kv in _brains) kv.Value.SetBand(band);
            _kits.Clear();
            foreach (var a in _agents.Values)
            {
                if (a.Brain == null || a.Server == null) continue;
                try { Refl.SetPlayerIdentity(Refl.PlayerInfo(a.Server), a.Brain.ShownLevel, a.Brain.P.ClanTag, NickColour(a.Brain.P)); }
                catch (System.Exception e) { Telemetry.Error("bot level", e); }
            }
        }

        internal static string NickColour(Persona p)
        {
            if (p.Skill < 0.55f || p.Seed % 100 >= 7) return null;
            return NickColours[(int)((p.Seed >> 8) % (ulong)NickColours.Length)];
        }

        internal Kit KitFor(int group, object userInfo)
        {
            Kit kit;
            if (_kits.TryGetValue(group, out kit)) return kit;
            var b = BrainFor(group);
            ulong basis = b != null ? b.P.Seed : (ulong)group * 7919UL;
            int seed = (int)(Rng.Mix(basis ^ (ulong)(uint)KitSeed) & 0x7fffffff);
            var outfit = b != null ? b.Outfit : GameLevel.OutfitFor(GameLevel.LevelFor(Band, basis, 20), basis);
            kit = Loadout.Roll(userInfo, seed, outfit, Plugin.SkillCount.Value, Plugin.Grenades.Value, b == null ? null : b.P);
            _kits[group] = kit;
            return kit;
        }

        internal Kit PeekKit(int group)
        {
            Kit kit;
            return _kits.TryGetValue(group, out kit) ? kit : null;
        }

        internal void RerollKits()
        {
            KitSeed = _rng.Next(int.MaxValue);
            _kits.Clear();
        }

        // ------------------------------------------------------------------ joining and leaving

        private void UpdateCrowd(float now)
        {
            ProcessLeaving(now);
            ForgetLostBodies(now);
            UnstickSpectators(now);
            ProbeRespawns(now);

            // Split-screen players each need a body on top of the bots asked for.
            int target = Mathf.Min(30, Wanted + Split.SplitScreen.SeatsWanted);
            int active = _bodies.Count - _leaving.Count;
            if (active < target && now >= _nextTopUp)
            {
                int add = Mathf.Min(target - active, 4);
                Refl.AddBot(add);
                // People trickle in: a burst at the start, then one at a time.
                _nextTopUp = now + (active == 0 ? 2f : (float)(1.5 + _rng.NextDouble() * 4.0));
            }
            else if (active > target && now >= _nextTrim)
            {
                var a = PickLeaver();
                if (a != null) Leave(a, target == 0 ? null : "leave", target == 0 ? 0.3f : (float)(1.5 + _rng.NextDouble() * 2.5));
                _nextTrim = now + (target == 0 ? 0.25f : (float)(1.2 + _rng.NextDouble() * 2.0));
            }

            if (_bodies.Count == 0 && _brains.Count == 0 && target == 0 && _lobbyPlanned) ForgetLobbyPlan();
            Greetings(now);
        }

        private BotAgent PickLeaver()
        {
            BotAgent pick = null;
            float best = float.MinValue;
            foreach (var a in _agents.Values)
            {
                if (a.QuitScheduled || a.Seat != 0) continue;
                float score = (float)_rng.NextDouble() - (a.Eyes.Noticed ? 2f : 0f);
                if (score > best) { best = score; pick = a; }
            }
            return pick;
        }

        /// <summary>Leave the server like a person: maybe a line in chat, then the native disconnect.</summary>
        internal void Leave(BotAgent a, string category, float delay)
        {
            if (a == null || a.QuitScheduled) return;
            // The goodbye goes in before the bot counts as leaving (a leaving bot starts no new lines).
            if (category != null) Talk.Say(a, category, category == "rage_quit" ? ChatEvent.Outburst : ChatEvent.Status, Fact.None, false, null);
            a.QuitScheduled = true;
            Telemetry.Leaves++;
            _leaving.Add(new Leaving { Agent = a, At = Time.time + delay });
        }

        internal void RageQuit(BotAgent a)
        {
            if (a == null || a.QuitScheduled || a.Seat != 0 || !Plugin.Antics.Value) return;
            Plugin.Log.LogInfo(a.Brain.Name + " rage quits");
            Telemetry.RageQuits++;
            Leave(a, "rage_quit", 2.5f + (float)_rng.NextDouble() * 3f);
            // Somebody new turns up a little later.
            _nextTopUp = Mathf.Max(_nextTopUp, Time.time + 15f + (float)_rng.NextDouble() * 30f);
        }

        // ------------------------------------------------------------------ the server dropping bots

        private readonly HashSet<string> _refusalsSaid = new HashSet<string>();

        /// <summary>
        /// The server is dropping a bot (a kick, a failed profile load, or a leave we asked for).
        /// Our own leaves are already known; anything else is worth one log line.
        /// </summary>
        internal void NoteServerDrop(object serverPlayer, string reason)
        {
            int group;
            try { group = Refl.Group(serverPlayer); }
            catch (System.Exception) { return; }
            var a = AgentByGroup(group);
            if ((a != null && a.QuitScheduled) || RecentlyDeparted(group)) return;
            Telemetry.Drops++;
            var b = BrainFor(group);
            Plugin.Log.LogInfo((b != null ? b.Name : "bot g" + group) + " is dropped by the server" + (string.IsNullOrEmpty(reason) ? string.Empty : ": " + reason));
        }

        /// <summary>The server closed a bot's connection: only the bot goes, so despawn its own client and forget it.</summary>
        internal void BotConnectionClosed(int group, string reason)
        {
            if (RecentlyDeparted(group)) return;
            var a = AgentByGroup(group);
            object client = a != null ? a.Bot : Refl.FindBotClient(group);
            try { Refl.QuitBotClient(client); }
            catch (System.Exception e) { Plugin.Log.LogWarning("bot client cleanup failed: " + e.Message); }
            _departed[group] = Time.time;
            Forget(group);
            // A replacement turns up a little later, like someone new joining.
            _nextTopUp = Mathf.Max(_nextTopUp, Time.time + 4f + (float)_rng.NextDouble() * 6f);
        }

        /// <summary>Peer.AddBot turned a bot away (server full and the like): say why once, then wait before trying again.</summary>
        internal void JoinRefused(string reason)
        {
            Telemetry.Refusals++;
            string key = reason ?? string.Empty;
            if (_refusalsSaid.Add(key)) Plugin.Log.LogInfo("the server turned a bot away" + (key.Length > 0 ? ": " + key : string.Empty));
            _nextTopUp = Mathf.Max(_nextTopUp, Time.time + 15f);
        }

        // ------------------------------------------------------------------ bots stuck watching

        private readonly Dictionary<int, float> _watchingSince = new Dictionary<int, float>();
        private float _nextWatchCheck;
        private bool _unstickSaid;

        /// <summary>
        /// The game reuses bot clients from a pool and never clears BotNetPlayer._isTeamChoosen, so from the
        /// second match on a bot believes it already picked a team, never asks, and spectates the whole match
        /// (round modes and gun game never spawn a spectator). A bot that has been a spectator for 3 s picks again.
        /// </summary>
        private void UnstickSpectators(float now)
        {
            if (now < _nextWatchCheck) return;
            _nextWatchCheck = now + 1f;
            foreach (var a in _agents.Values)
            {
                if (a.Server == null || a.Bot == null || a.QuitScheduled) continue;
                object info;
                try { info = Refl.PlayerInfo(a.Server); }
                catch (System.Exception) { continue; }
                if (info == null || Refl.PlayerType(info) != 2) { _watchingSince.Remove(a.Group); continue; }

                float since;
                if (!_watchingSince.TryGetValue(a.Group, out since)) { _watchingSince[a.Group] = now; continue; }
                if (now - since < 3f) continue;
                _watchingSince[a.Group] = now;
                try
                {
                    if (Refl.ResetTeamChoice(a.Bot) && !_unstickSaid)
                    {
                        _unstickSaid = true;
                        Plugin.Log.LogInfo("bots left over from the last match pick a team again");
                    }
                }
                catch (System.Exception e) { Telemetry.Error("team re-pick", e); }
            }
        }

        private bool RecentlyDeparted(int group)
        {
            float gone;
            return _departed.TryGetValue(group, out gone) && Time.time - gone < 10f;
        }

        private void ProcessLeaving(float now)
        {
            for (int i = 0; i < _leaving.Count; i++)
            {
                var l = _leaving[i];
                if (l.At > now) continue;
                _leaving.RemoveAt(i--);
                try { Refl.DisconnectBot(l.Agent.Server, l.Agent.Bot); }
                catch (System.Exception e) { Plugin.Log.LogWarning("bot disconnect failed: " + e.Message); }
                _departed[l.Agent.Group] = now;
                Forget(l.Agent.Group);
            }
        }

        private void Forget(int group)
        {
            var b = BrainFor(group);
            if (b != null) Roster.Leave(b.Name);
            var a = AgentByGroup(group);
            if (a != null)
            {
                _heading.Remove(a);
                if (Long != null) Long.Forget(a);
            }
            _agents.Remove(group);
            _brains.Remove(group);
            _bodies.Remove(group);
            _kits.Remove(group);
        }

        /// <summary>Bodies registered but never seen thinking (failed to load) stop counting after a while.</summary>
        private void ForgetLostBodies(float now)
        {
            _scratch.Clear();
            foreach (var kv in _bodies)
                if (!_agents.ContainsKey(kv.Key) && now - kv.Value > 25f) _scratch.Add(kv.Key);
            if (_scratch.Count == 0) return;
            // Only bodies the server no longer has: one that is slow to load or held still is not lost.
            HashSet<int> present = GroupsOnServer();
            for (int i = 0; i < _scratch.Count; i++)
                if (present == null || !present.Contains(_scratch[i])) Forget(_scratch[i]);
        }

        private void Greetings(float now)
        {
            foreach (var a in _agents.Values)
            {
                var b = a.Brain;
                if (b == null || b.Greeted || a.Server == null) continue;
                if (now - b.JoinedAt < 3f + (b.P.Seed % 7)) continue;
                b.Greeted = true;

                // What a hello may truthfully mention: its own clan, the stack on the other side, an old score with the human.
                Fact facts = Fact.None;
                string name = null;
                if (b.InStack) facts |= Fact.Clanmate;
                else if (_stackTag != null && IsTeamGame && _stackTeam >= 0 && a.Team >= 0 && a.Team != _stackTeam) facts |= Fact.Stack;
                if (b.Raw.Grudge >= 4)
                {
                    var human = NearestHuman(a.Position);
                    if (human != null) { facts |= Fact.Grudge | Fact.Human; name = Refl.Nick(human); }
                }
                Talk.Say(a, "hello", ChatEvent.Hello, facts, false, name);
            }
        }

        // ------------------------------------------------------------------ teams and humans

        private void RefreshTeams(object game)
        {
            var list = Refl.ServerPlayers(game);
            if (list == null) return;
            _aliveCount[0] = _aliveCount[1] = 0;
            int aliveAll = 0;
            _humanTeam = -1;
            for (int i = 0; i < list.Count; i++)
            {
                var sp = list[i];
                var info = sp == null ? null : Refl.PlayerInfo(sp);
                if (info == null) continue;
                int t = Refl.PlayerType(info);
                if (!Refl.IsBotPlayer(sp) && t != 2 && _humanTeam < 0) _humanTeam = t;
                if (Refl.Dead(info) || t == 2) continue;
                aliveAll++;
                if (t == 0 || t == 1) _aliveCount[t]++;
            }

            bool gunGame = Objectives.Mode == Modes.GunGame;
            foreach (var a in _agents.Values)
            {
                a.SameTeamAsHuman = IsTeamGame && a.Team == _humanTeam;
                a.EnemiesAlive = IsTeamGame && a.Team >= 0 && a.Team <= 1 ? _aliveCount[1 - a.Team] : Mathf.Max(0, aliveAll - 1);
                int level = gunGame ? Modes.GunLevel(a.PlayerId) : -1;
                a.GunLevelText = level >= 0 ? (level + 1).ToString() : null;
            }

            // Last one standing in a round mode says so.
            if (Objectives.Mode == Modes.TeamElimination || Objectives.Mode == Modes.TargetDesignation)
            {
                for (int t = 0; t < 2; t++)
                {
                    if (_aliveCount[t] != 1 || _aliveCount[1 - t] < 2 || _lastSaid[t]) continue;
                    foreach (var a in _agents.Values)
                        if (a.Alive && a.Team == t) { _lastSaid[t] = true; Talk.Say(a, "team_last", ChatEvent.Status, Fact.LastAlive, false, null); break; }
                }
            }
        }

        internal object NearestHuman(Vector3 from)
        {
            var list = Refl.ServerPlayers(CachedGame);
            if (list == null) return null;
            object best = null;
            float bestD = float.MaxValue;
            for (int i = 0; i < list.Count; i++)
            {
                var sp = list[i];
                if (sp == null || Refl.IsBotPlayer(sp) || !Refl.IsAlive(sp)) continue;
                Vector3 at;
                if (!Refl.TryPosition(sp, out at)) continue;
                float d = (at - from).sqrMagnitude;
                if (d < bestD) { bestD = d; best = sp; }
            }
            return best;
        }

        internal bool FindPlayer(string nick, out Vector3 at)
        {
            at = Vector3.zero;
            if (string.IsNullOrEmpty(nick)) return false;
            var list = Refl.ServerPlayers(CachedGame);
            if (list == null) return false;
            for (int i = 0; i < list.Count; i++)
            {
                var sp = list[i];
                if (sp != null && Refl.IsAlive(sp) && Refl.Nick(sp) == nick) return Refl.TryPosition(sp, out at);
            }
            return false;
        }

        /// <summary>Lobby size and difficulty; also saves Skill and Mixed to the config.</summary>
        internal void ApplySettings(int count, int tier, bool mixed)
        {
            Wanted = Mathf.Clamp(count, 0, 30);
            bool changed = tier != SkillTier || mixed != Mixed;
            SkillTier = Mathf.Clamp(tier, 0, SkillProfile.TierCount - 1);
            Mixed = mixed;
            // The one place settings change: the saved config always matches what the lobby does.
            Plugin.Skill.Value = SkillTier;
            Plugin.Mixed.Value = Mixed;
            if (!changed) return;
            ReleaseDraft();

            // A new difficulty swaps people over gradually rather than rewriting who is on the server.
            int swaps = 0;
            foreach (var a in new List<BotAgent>(_agents.Values))
            {
                if (a.Brain == null || a.QuitScheduled || a.Seat != 0) continue;
                bool fits = Mixed || a.Brain.P.Tier == SkillTier;
                if (!fits) { Leave(a, "leave", 1f + swaps * 2.5f); swaps++; }
            }
            if (swaps > 0) _nextTopUp = Time.time + 3f;
        }
    }
}
