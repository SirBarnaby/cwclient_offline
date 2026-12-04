using System.Collections;
using System.Collections.Generic;
using CW.Bots.Ai;
using CW.Bots.Brain;
using CW.Bots.Nav;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// Runs the lobby on the host: one agent per bot body, the shared map knowledge (nav grid,
    /// spots, objectives), who joins and leaves, and what everyone says. Split over
    /// BotDirector*.cs: map and frame loop here, the crowd (identities, joining, leaving) and
    /// match events (kills, chat, radio, rounds).
    /// </summary>
    internal sealed partial class BotDirector : MonoBehaviour
    {
        internal static BotDirector Instance;

        internal NavGrid Grid;
        internal NavQuery Query;
        /// <summary>Routes too long for one quick search, worked out a slice a frame.</summary>
        internal LongRoutes Long;
        internal SpotMap Spots;
        internal float Radius = 0.4f;
        internal float Height = 1.74f;
        internal int Mask;

        internal bool ShowDebug;
        internal readonly Blackboard Blackboard = new Blackboard();
        internal readonly Objectives Objectives = new Objectives();

        /// <summary>Gun game, from the 2 Hz objectives refresh (cheap enough for per-frame checks).</summary>
        internal bool IsGunGame { get { return Objectives.Mode == Modes.GunGame; } }
        internal readonly Talk Talk = new Talk();
        internal object CachedGame { get; private set; }
        internal bool IsTeamGame { get; private set; }
        internal int ObjectiveStamp { get; private set; }
        internal BotAgent Planter { get; private set; }
        internal BotAgent Defuser { get; private set; }
        internal float RoundAge { get { return Time.time - _roundStart; } }

        private readonly Dictionary<int, BotAgent> _agents = new Dictionary<int, BotAgent>();
        private readonly System.Random _rng = new System.Random(System.Environment.TickCount);
        private NavBaker _baker;
        private SpotMap _spotBake;
        private string _bakedMap = string.Empty;
        private string _lastMap = string.Empty;
        private float _nextObjectives;
        private float _nextFootsteps;
        private int _objectiveHash;
        private float _roundStart;
        private readonly Vector3[] _spawnSum = new Vector3[2];
        private readonly int[] _spawnCount = new int[2];
        /// <summary>The last places each team's bots really spawned at (a restart goes to one of them).</summary>
        private readonly List<Vector3>[] _spawnsSeen = { new List<Vector3>(), new List<Vector3>() };
        private readonly float[] _contactCall = { -99f, -99f };
        private readonly Dictionary<BotAgent, int> _heading = new Dictionary<BotAgent, int>();
        private readonly List<int> _dead = new List<int>();

        internal int AgentCount { get { return _agents.Count; } }
        internal bool Baking { get { return _baker != null && _baker.Running; } }
        internal string BakeStatus { get { return _baker == null ? "idle" : _baker.Status; } }
        internal IEnumerable<BotAgent> Agents { get { return _agents.Values; } }

        private void Awake()
        {
            Instance = this;
            Mode = Core.ModeTable.For(Core.ModeTable.TeamElimination);
            Talk.Reload();
            Roster.Load();
        }

        // Start runs a frame after every plugin's Awake, so older plugins have patched by now.
        private void Start() { RetireOldBotInput(); }

        /// <summary>
        /// CW Bot Input (EFT-SDK) kept bots idle until 'botstart', then made them copy the host's keys.
        /// CW.Bots plays the bots itself, so that plugin's patches come off and bots play from the start.
        /// </summary>
        private static void RetireOldBotInput()
        {
            const string id = "com.cw.botinput";
            try
            {
                if (!HarmonyLib.Harmony.HasAnyPatches(id)) return;
                HarmonyLib.Harmony.UnpatchID(id);
                Plugin.Log.LogInfo("CW Bot Input switched off: CW.Bots plays the bots ('botstop' holds them, 'botstart' lets them go)");
            }
            catch (System.Exception e)
            {
                Plugin.Log.LogWarning("could not switch off CW Bot Input: " + e.Message);
            }
        }

        internal BotAgent Agent(object bot)
        {
            if (bot == null) return null;
            int group;
            try { group = Refl.Group(bot); }
            catch (System.Exception) { return null; }

            BotAgent a;
            if (!_agents.TryGetValue(group, out a))
            {
                // A bot that just left still ticks for a moment while it despawns: don't bring it back.
                float gone;
                if (_departed.TryGetValue(group, out gone) && Time.time - gone < 5f) return null;
                a = new BotAgent { Group = group, Bot = bot, Brain = BrainFor(group) };
                _agents[group] = a;
            }
            a.Bot = bot;
            if (a.Brain == null) a.Brain = BrainFor(group);
            return a;
        }

        internal BotAgent AgentByGroup(int group)
        {
            BotAgent a;
            return _agents.TryGetValue(group, out a) ? a : null;
        }

        internal BotAgent AgentFor(object serverPlayer)
        {
            if (serverPlayer == null) return null;
            try { return AgentByGroup(Refl.Group(serverPlayer)); }
            catch (System.Exception) { return null; }
        }

        private void Update()
        {
            if (!Refl.Ready || !Refl.PeerUp) return;
            long t0 = Perf.Now;
            try { Tick(); }
            finally { Perf.AddDirector(Perf.Now - t0); }
        }

        private void Tick()
        {

            object game = null;
            try
            {
                if (Refl.IsServer && Refl.IsGameLoaded) game = Refl.ServerGame;
            }
            catch (System.Exception) { return; }

            if (game == null)
            {
                if (CachedGame != null || _agents.Count > 0) LeftServer();
                return;
            }

            float now = Time.time;
            bool slowTick = now >= _nextObjectives || !ReferenceEquals(game, CachedGame);
            CachedGame = game;
            if (slowTick)
            {
                // Facts that only change with the match or map: twice a second is plenty.
                IsTeamGame = Refl.IsTeamGame(game);
                string map = Refl.MapName;
                if (map != _lastMap)
                {
                    _lastMap = map;
                    OnMapChanged(map);
                }
            }

            PruneAgents();
            if (Long != null) Long.Step(Query.Learned, Time.deltaTime);
            BindBodies(game, slowTick);
            TrackMatch(game, now);
            if (slowTick) { _nextObjectives = now + 0.5f; RefreshObjectives(game); RefreshMode(game); SaveLearned(false); }
            if (now >= _nextFootsteps) { _nextFootsteps = now + 0.2f; Footsteps(game); }
            UpdateCrowd(now);
            Talk.Update(this);
        }

        private void LeftServer()
        {
            SaveLearned(true);
            CancelBakes();
            _agents.Clear();
            _brains.Clear();
            _bodies.Clear();
            _leaving.Clear();
            _departed.Clear();
            ForgetLobbyPlan();
            _heading.Clear();
            _kits.Clear();
            Talk.Clear();
            Roster.ClearLobby();
            Roster.SaveIfDirty();
            HostGuard.Clear();
            _refusalsSaid.Clear();
            _watchingSince.Clear();
            _unstickSaid = false;
            ForgetRespawnProbe();
            CachedGame = null;
            _lastMap = string.Empty;
            _lastMatchState = -1;
        }

        // ------------------------------------------------------------------ map knowledge

        private void OnMapChanged(string map)
        {
            SaveLearned(true);
            CancelBakes();
            _agents.Clear();
            _heading.Clear();
            Blackboard.Clear();
            Grid = null;
            Query = null;
            Long = null;
            Spots = null;
            _bakedMap = string.Empty;
            Mask = Refl.LevelLayers;
            for (int t = 0; t < 2; t++) { _spawnSum[t] = Vector3.zero; _spawnCount[t] = 0; _spawnsSeen[t].Clear(); }

            if (string.IsNullOrEmpty(map)) return;

            var cached = NavCache.Load(map);
            if (cached != null)
            {
                Adopt(cached);
                Plugin.Log.LogInfo("nav loaded from cache for " + map + ": " + cached.Count + " nodes");
                return;
            }
            if (Plugin.AutoBake.Value) StartBake(map, false);
        }

        internal void Adopt(NavGrid grid)
        {
            var spawns = NavBaker.SpawnGrounds(Mask);
            string lakes;
            var underWater = Water.Finder(Mask, out lakes);
            int gone = grid.Tidy(spawns, underWater);
            if (grid.Drowned > 0) Plugin.Log.LogInfo("nav for " + grid.Map + ": " + grid.Drowned + " places under water left out (water: " + lakes + ")");
            if (gone > 0 || grid.Regions > 1 || grid.Mended > 0)
                Plugin.Log.LogInfo("nav for " + grid.Map + ": " + grid.Mended + " one-way level links given their way back, "
                                   + gone + " places nobody can get to from a spawn point (or walk out of) taken off the map, "
                                   + grid.Count + " left in " + grid.Regions + " region(s), " + spawns.Count + " spawn point(s)");
            if (grid.Regions > 1 && spawns.Count > 0)
            {
                // Which part of the map each spawn point stands in: the way to tell a second play area from a link the bake missed.
                var where = new System.Text.StringBuilder();
                for (int i = 0; i < spawns.Count; i++)
                {
                    int n = grid.Nearest(spawns[i], 3f);
                    where.Append(spawns[i].x.ToString("0", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                         .Append(spawns[i].y.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append(',')
                         .Append(spawns[i].z.ToString("0", System.Globalization.CultureInfo.InvariantCulture)).Append(':')
                         .Append(n < 0 ? "off" : grid.RegionOf(n).ToString()).Append(' ');
                }
                Plugin.Log.LogInfo("nav for " + grid.Map + ": spawn points (x,y,z:region) " + where);
            }
            Grid = grid;
            Query = new NavQuery(grid);
            Long = new LongRoutes(grid);
            LoadLearned(grid);
            _bakedMap = grid.Map;
            foreach (var a in _agents.Values) { a.Destination = -1; a.ClearPath(); a.Replan(); }

            Spots = SpotMap.Load(grid.Map);
            if (Spots != null)
            {
                int lost = Spots.Bind(grid);
                Plugin.Log.LogInfo("spots for " + grid.Map + ": " + Spots.Status + (lost > 0 ? ", " + lost + " that cannot be walked to dropped" : string.Empty));
            }
            else StartCoroutine(BakeSpots(grid, false));
        }

        /// <summary>Stops bakes of a level that is going away, so a half-unloaded map is never cached.</summary>
        private void CancelBakes()
        {
            if (_baker != null && _baker.Running) _baker.Cancel();
            if (_spotBake != null) _spotBake.Cancelled = true;
            _spotBake = null;
        }

        internal void RebakeSpots()
        {
            if (Grid == null) return;
            SpotMap.Delete(Grid.Map);
            StartCoroutine(BakeSpots(Grid, true));
        }

        private IEnumerator BakeSpots(NavGrid grid, bool announce)
        {
            var map = new SpotMap();
            _spotBake = map;
            float t0 = Time.realtimeSinceStartup;
            yield return StartCoroutine(map.Bake(grid, new NavQuery(grid), Mask, Plugin.BakeBudgetMs.Value));
            if (map.Cancelled || Grid != grid) yield break;
            _spotBake = null;
            if (map.Spots.Count > 0)
            {
                Spots = map;
                map.Save();
            }
            string msg = "spots for " + grid.Map + ": " + map.Status + " in " + (Time.realtimeSinceStartup - t0).ToString("F1") + "s";
            Plugin.Log.LogInfo(msg);
            if (announce) Refl.Print(msg);
        }

        internal bool StartBake(string map, bool force)
        {
            if (Baking || string.IsNullOrEmpty(map)) return false;
            if (!force && _bakedMap == map && Grid != null) return false;

            _baker = new NavBaker { Cell = Plugin.NavCell.Value, FrameBudgetMs = Plugin.BakeBudgetMs.Value };
            StartCoroutine(BakeRoutine(map));
            return true;
        }

        private IEnumerator BakeRoutine(string map)
        {
            Plugin.Log.LogInfo("nav bake starting for " + map);
            float t0 = Time.realtimeSinceStartup;
            var baker = _baker;
            yield return StartCoroutine(baker.Bake(map));

            if (baker.Cancelled)
            {
                Plugin.Log.LogInfo("nav bake for " + map + " stopped: the match ended before it finished");
            }
            else if (baker.Result != null)
            {
                Radius = baker.Radius;
                Height = baker.Height;
                baker.Result.Tidy(NavBaker.SpawnGrounds(Mask));
                NavCache.Save(baker.Result);
                SpotMap.Delete(map);
                Adopt(baker.Result);
                string msg = "nav bake done for " + map + ": " + baker.Result.Count + " nodes, "
                             + baker.Result.LinkCount + " links in " + (Time.realtimeSinceStartup - t0).ToString("F1") + "s";
                Plugin.Log.LogInfo(msg);
                Refl.Print(msg);
            }
            else
            {
                Plugin.Log.LogWarning("nav bake failed for " + map + ": " + baker.Status);
                Refl.Print("nav bake failed: " + baker.Status);
            }
        }

        internal int PickRoamTarget(NavGrid grid, Vector3 from, int region = -1)
        {
            if (grid.Count == 0) return -1;
            int best = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < 24; i++)
            {
                int n = grid.RandomNode(_rng);
                if (n < 0 || !grid.Goable(n, region)) continue;
                float d = Vector3.Distance(grid.Pos[n], from);
                if (d < 12f) continue;
                float score = -Mathf.Abs(d - 55f) + grid.Enclosure(n) * 1.5f + (float)_rng.NextDouble() * 8f;
                if (score > bestScore) { bestScore = score; best = n; }
            }
            return best >= 0 ? best : grid.Nearest(from, 30f, true, region);
        }

        // ------------------------------------------------------------------ bodies and teams

        /// <summary>
        /// Forgets bots that are gone. A bot that has merely stopped thinking for a while (held by
        /// 'botstop', a long hitch while a map loads, waiting dead for the next round) is still on
        /// the server and stays known: forgetting it would bring a replacement in beside it.
        /// </summary>
        private void PruneAgents()
        {
            if (_agents.Count == 0) return;
            _dead.Clear();
            foreach (var kv in _agents)
                if (kv.Value.LastTick > 0f && Time.time - kv.Value.LastTick > 3f) _dead.Add(kv.Key);
            if (_dead.Count == 0) return;
            HashSet<int> present = GroupsOnServer();
            for (int i = 0; i < _dead.Count; i++)
                if (present == null || !present.Contains(_dead[i])) Forget(_dead[i]);
        }

        private readonly HashSet<int> _present = new HashSet<int>();

        /// <summary>The groups of everyone on the server or still loading in; null when the game cannot say.</summary>
        internal HashSet<int> GroupsOnServer()
        {
            object game = CachedGame;
            if (game == null) return null;
            try
            {
                _present.Clear();
                var list = Refl.ServerPlayers(game);
                if (list != null)
                    for (int i = 0; i < list.Count; i++)
                        if (list[i] != null) _present.Add(Refl.Group(list[i]));
                var loading = Refl.LoadingPlayers(game);
                if (loading != null)
                    for (int i = 0; i < loading.Count; i++)
                        if (loading[i] != null) _present.Add(Refl.Group(loading[i]));
                return _present;
            }
            catch (System.Exception) { return null; }
        }

        /// <summary>Matches bodies to agents; player ids are re-read on the slow tick or when a body changes.</summary>
        private void BindBodies(object game, bool refreshIds)
        {
            if (_agents.Count == 0) return;
            var list = Refl.ServerPlayers(game);
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                var sp = list[i];
                if (sp == null) continue;
                BotAgent a;
                if (!_agents.TryGetValue(Refl.Group(sp), out a)) continue;
                bool changed = !ReferenceEquals(a.Server, sp);
                a.BindServer(sp);
                if (changed || refreshIds) a.PlayerId = Refl.PlayerId(sp);
            }
        }

        private int _bearCount, _usecCount, _tallyFrame = -1;

        internal int ClaimTeam(object game, object bot)
        {
            if (_tallyFrame != Time.frameCount)
            {
                _tallyFrame = Time.frameCount;
                _bearCount = 0;
                _usecCount = 0;
                var list = Refl.ServerPlayers(game);
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        var info = Refl.PlayerInfo(list[i]);
                        if (info == null) continue;
                        int t = Refl.PlayerType(info);
                        if (t == 0) _bearCount++;
                        else if (t == 1) _usecCount++;
                    }
                }
            }
            int stack;
            if (StackTeam(bot, out stack))
            {
                if (stack == 0) _bearCount++; else _usecCount++;
                return stack;
            }
            if (_bearCount <= _usecCount) { _bearCount++; return 0; }
            _usecCount++;
            return 1;
        }

        internal void NoteSpawn(int team, Vector3 at)
        {
            if (team < 0 || team > 1) return;
            _spawnSum[team] += at;
            _spawnCount[team]++;
            List<Vector3> seen = _spawnsSeen[team];
            if (seen.Count >= 24) seen.RemoveAt(0);
            seen.Add(at);
        }

        /// <summary>One of the places this team's bots last spawned at, or false when none is known yet.</summary>
        internal bool SomeSpawn(int team, out Vector3 at)
        {
            at = Vector3.zero;
            if (team < 0 || team > 1 || _spawnsSeen[team].Count == 0) return false;
            at = _spawnsSeen[team][_rng.Next(_spawnsSeen[team].Count)];
            return true;
        }

        internal Vector3 SpawnCentre(int team)
        {
            if (team < 0 || team > 1 || _spawnCount[team] == 0) return Vector3.zero;
            return _spawnSum[team] / _spawnCount[team];
        }

        internal float LastContactCall(int team) { return team < 0 || team > 1 ? 0f : _contactCall[team]; }

        internal void NoteContactCall(int team) { if (team >= 0 && team <= 1) _contactCall[team] = Time.time; }

        internal void ReportGunshot(object shooter, Vector3 at, float radius)
        {
            if (_agents.Count == 0) return;
            foreach (var a in _agents.Values)
            {
                if (!a.Alive || ReferenceEquals(a.Server, shooter) || a.Brain == null) continue;
                float r = radius * a.Brain.Skill.HearingRange * Senses.Gunfire;
                float d2 = (a.Position - at).sqrMagnitude;
                if (d2 > r * r) continue;
                a.Hearing.OnNoise(at, 1f - Mathf.Sqrt(d2) / r);
            }
        }

        /// <summary>Running footsteps are audible; walking and crouching are not.</summary>
        private void Footsteps(object game)
        {
            if (_agents.Count == 0) return;
            var list = Refl.ServerPlayers(game);
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                var sp = list[i];
                if (sp == null || !Refl.IsAlive(sp)) continue;
                Vector3 v = Refl.Velocity(sp);
                if (v.x * v.x + v.z * v.z < 16f || Mathf.Abs(v.y) > 1.5f) continue;
                Vector3 at;
                if (!Refl.TryPosition(sp, out at)) continue;
                foreach (var a in _agents.Values)
                {
                    if (!a.Alive || a.Brain == null || ReferenceEquals(a.Server, sp)) continue;
                    float r = 18f * a.Brain.Skill.HearingRange * Senses.Footsteps;
                    // Distance first: it is free, the hostility check goes through reflection.
                    if ((a.Position - at).sqrMagnitude < r * r && a.IsHostile(sp, IsTeamGame)) a.Hearing.OnNoise(at, 0.3f);
                }
            }
        }

        // ------------------------------------------------------------------ objectives

        private void RefreshObjectives(object game)
        {
            _ownersBefore.Clear();
            foreach (var p in Objectives.Points) _ownersBefore.Add(p.Owner);
            Objectives.Refresh(game);
            AnnounceCaptures();

            int hash = Objectives.Mode * 31 + (Objectives.HasSite ? Objectives.SiteState * 7 : 0) + (Objectives.BeaconUp ? 1 : 0);
            for (int i = 0; i < Objectives.Points.Count; i++) hash = hash * 17 + Objectives.Points[i].Owner + 2 + (Objectives.Points[i].UnderAttack ? 5 : 0);
            if (hash != _objectiveHash) { _objectiveHash = hash; ObjectiveStamp++; }

            Planter = null;
            Defuser = null;
            if (Objectives.Mode == Modes.TargetDesignation && Objectives.HasSite)
            {
                int attackers = Objectives.AttackersBear ? 0 : 1;
                Planter = Nearest(attackers, Objectives.SitePos);
                if (Objectives.BeaconUp) Defuser = Nearest(1 - attackers, Objectives.BeaconPos);
            }

            RefreshTeams(game);
        }

        private readonly List<int> _ownersBefore = new List<int>();

        /// <summary>A point just changed hands: someone who took it says so.</summary>
        private void AnnounceCaptures()
        {
            var pts = Objectives.Points;
            if (_ownersBefore.Count != pts.Count) return;
            for (int i = 0; i < pts.Count; i++)
            {
                int owner = pts[i].Owner;
                if (owner < 0 || owner == _ownersBefore[i]) continue;
                foreach (var a in _agents.Values)
                {
                    if (!a.Alive || a.Team != owner || (a.Position - pts[i].Pos).sqrMagnitude > (pts[i].Radius + 4f) * (pts[i].Radius + 4f)) continue;
                    if (IsTeamGame && a.Brain != null && a.Brain.Rng.Chance(0.3f)) Talk.Radio(a, RadioCall.GoodWork);
                    break;
                }
            }
        }

        private BotAgent Nearest(int team, Vector3 to)
        {
            BotAgent best = null;
            float bestD = float.MaxValue;
            foreach (var a in _agents.Values)
            {
                if (!a.Alive || a.Team != team || a.QuitScheduled) continue;
                float d = (a.Position - to).sqrMagnitude;
                if (d < bestD) { bestD = d; best = a; }
            }
            return best;
        }

        internal int HeadingTo(int point, BotAgent self)
        {
            int n = 0;
            foreach (var kv in _heading)
                if (kv.Value == point && kv.Key != self && kv.Key.Team == self.Team && kv.Key.Alive) n++;
            return n;
        }

        internal void SetHeading(BotAgent a, int point) { _heading[a] = point; }

        /// <summary>How many living team-mates of <paramref name="self"/> are coming in by each lane (left, middle, right).</summary>
        internal void LanesInUse(BotAgent self, int[] used)
        {
            for (int i = 0; i < used.Length; i++) used[i] = 0;
            foreach (var a in _agents.Values)
            {
                if (a == self || a.Team != self.Team || !a.Alive) continue;
                int l = a.Lane;
                if (l >= 0 && l < used.Length) used[l]++;
            }
        }

        // ------------------------------------------------------------------ debug overlay

        private void OnGUI()
        {
            if (!ShowDebug) return;
            var style = new GUIStyle(GUI.skin.label) { fontSize = 11 };
            GUI.color = Color.white;

            float y = 4f;
            GUI.Label(new Rect(6f, y, 1100f, 18f),
                "CW.Bots  map=" + _lastMap + "  nav=" + (Grid == null ? "none" : Grid.Count + " nodes")
                + "  spots=" + (Spots == null ? "none" : Spots.Spots.Count.ToString()) + "  mode=" + Objectives.Mode
                + "  bots=" + _agents.Count + "/" + Wanted + "  skill=" + Core.SkillProfile.NameOf(SkillTier) + (Mixed ? " mixed" : string.Empty), style);
            y += 15f;

            foreach (var a in _agents.Values)
            {
                var b = a.Brain;
                string who = b == null ? "?" : b.Name + " [" + b.P.Tag + " " + b.Skill.TierName + " " + b.P.Skill.ToString("F2")
                                                + " tilt " + b.Mood.Tilt.ToString("F2") + (b.Mood.Current != Core.Episode.None ? " " + b.Mood.Current : string.Empty) + "]";
                GUI.Label(new Rect(6f, y, 1100f, 18f), "  " + who + " t" + a.Team + " " + a.StateDetail(), style);
                y += 14f;
                if (y > Screen.height - 20f) break;
            }
        }
    }
}
