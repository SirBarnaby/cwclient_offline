using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using CW.Bots.Brain;
using HarmonyLib;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// Unattended in-game test, for checking the bots without anyone at the keyboard. Runs when
    /// BepInEx/config/cw-bots-selftest.txt exists. Each line of that file is one run, for example
    /// "mode=2 bots=9 difficulty=2 mixed=1 seconds=180". The game signs in once, then for each line
    /// hosts that match through CW.Kex's create-game window, watches the bots, leaves back to the
    /// menu and takes the next line, writing BepInEx/cw-bots-selftest/report.txt as it goes, and quits
    /// when the file is used up. Lines are taken one at a time, so if the game dies the rest wait for
    /// the next launch.
    /// </summary>
    internal static class SelfTest
    {
        private const string FlagName = "cw-bots-selftest.txt";
        private static string _dir;
        private static string _shotPrefix;
        private static readonly Dictionary<ConfigEntryBase, object> Restore = new Dictionary<ConfigEntryBase, object>();
        private static MonoBehaviour _host;
        private static string _flag;
        private static int _pass, _fail, _totalPass, _totalFail, _errorsAtStart;
        private static bool _hosted, _backInMenu;

        private sealed class RunSpec
        {
            internal int Mode;
            internal int Bots = 9;
            internal int Difficulty = 1;
            internal bool Mixed = true;
            internal int Seconds = 180;
            internal int Map = -1;
            internal string Text;
        }

        internal static void StartIfRequested(MonoBehaviour host)
        {
            // A split-screen player's copy of the game never takes the test player one's copy was asked for.
            if (Split.CouchSeat.Player > 1) return;
            string flag = Path.Combine(Paths.ConfigPath, FlagName);
            if (!File.Exists(flag)) return;
            RunSpec spec;
            try { spec = TakeFirstRun(flag); }
            catch (IOException e) { Plugin.Log.LogWarning("selftest flag: " + e.Message); return; }
            if (spec == null) return;
            _host = host;
            _flag = flag;
            // Unattended launches may never get window focus; Unity would otherwise pause the game loop.
            Application.runInBackground = true;
            _dir = Path.Combine(Paths.BepInExRootPath, "cw-bots-selftest");
            Directory.CreateDirectory(_dir);
            WatchGameConsole();
            host.StartCoroutine(Guarded(Suite(spec)));
        }

        /// <summary>Signs in once, then plays every run in turn, leaving each match back to the menu.</summary>
        private static IEnumerator Suite(RunSpec spec)
        {
            BeginRun(spec);
            yield return SignIn();
            while (true)
            {
                yield return Run(spec);
                EndRun();
                if (!_hosted) break; // hosting is broken; the remaining lines would fail the same way
                yield return Leave();
                if (!_backInMenu) break;
                spec = NextRun();
                if (spec == null) break;
                BeginRun(spec);
            }
            Finish();
        }

        private static void BeginRun(RunSpec spec)
        {
            _pass = _fail = 0;
            _hosted = false;
            _errorsAtStart = Telemetry.Errors;
            _shotPrefix = "mode" + spec.Mode + "-" + DateTime.Now.ToString("HHmmss") + "-";
            Line("");
            Line("=== CW.Bots self-test " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ": " + spec.Text);
        }

        private static void EndRun()
        {
            Line("run done: " + _pass + " passed, " + _fail + " failed");
            _totalPass += _pass;
            _totalFail += _fail;
            _pass = _fail = 0;
        }

        private static RunSpec NextRun()
        {
            try { return File.Exists(_flag) ? TakeFirstRun(_flag) : null; }
            catch (IOException e) { Line("selftest file: " + e.Message); return null; }
        }

        /// <summary>Leaves the match the way the game does when a host quits (Peer.Disconnect, then the menu).</summary>
        private static IEnumerator Leave()
        {
            _backInMenu = false;
            AccessTools.Method(Refl.TPeer, "Disconnect", new[] { typeof(bool) }).Invoke(null, new object[] { true });
            CallEvent("ShowInterface", null);
            float left = Time.realtimeSinceStartup, until = left + 120f;
            while (!MenuReady() && Time.realtimeSinceStartup < until) yield return new WaitForSeconds(1f);
            _backInMenu = MenuReady();
            Line(_backInMenu ? "left the match, back in the menu after " + (Time.realtimeSinceStartup - left).ToString("F0") + " s"
                             : "FAIL could not get back to the menu after leaving the match");
            if (_backInMenu) yield return new WaitForSeconds(3f);
        }

        private static void CallEvent(string name, object value)
        {
            AccessTools.Method(AccessTools.TypeByName("EventFactory"), "Call", new[] { typeof(string), typeof(object) }).Invoke(null, new[] { name, value });
        }

        private static RunSpec TakeFirstRun(string flag)
        {
            var lines = new List<string>(File.ReadAllLines(flag));
            RunSpec spec = null;
            while (lines.Count > 0 && spec == null)
            {
                string l = lines[0].Trim();
                lines.RemoveAt(0);
                if (l.Length == 0 || l[0] == '#') continue;
                spec = Parse(l);
            }
            if (lines.Count == 0) File.Delete(flag);
            else File.WriteAllLines(flag, lines.ToArray());
            return spec;
        }

        private static RunSpec Parse(string line)
        {
            var s = new RunSpec { Text = line };
            foreach (var part in line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string k = part.Substring(0, eq).ToLowerInvariant(), v = part.Substring(eq + 1);
                if (k == "mixed") { s.Mixed = v == "1" || v == "true"; continue; }
                int n;
                if (!int.TryParse(v, out n)) continue;
                switch (k)
                {
                    case "mode": s.Mode = n; break;
                    case "bots": s.Bots = Mathf.Clamp(n, 1, 29); break;
                    case "difficulty": s.Difficulty = Mathf.Clamp(n, 0, 3); break;
                    case "seconds": s.Seconds = Mathf.Clamp(n, 30, 1800); break;
                    case "map": s.Map = n; break;
                }
            }
            return s;
        }

        /// <summary>
        /// Runs the test coroutine, turning an exception into a FAIL line and a clean quit. Unity 4 does not step
        /// a yielded IEnumerator itself (it only waits a frame), so nested steps such as Shot run from a stack here.
        /// </summary>
        private static IEnumerator Guarded(IEnumerator root)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                object current;
                try
                {
                    var top = stack.Peek();
                    if (!top.MoveNext()) { stack.Pop(); continue; }
                    current = top.Current;
                }
                catch (Exception e)
                {
                    Check("test ran without an exception (" + e.GetType().Name + ": " + e.Message + ")", false);
                    Line(e.ToString());
                    Finish();
                    yield break;
                }
                var nested = current as IEnumerator;
                if (nested != null) stack.Push(nested);
                else yield return current;
            }
        }

        private static IEnumerator Run(RunSpec spec)
        {
            float until = Time.realtimeSinceStartup + 300f;
            while (!MenuReady() && Time.realtimeSinceStartup < until) yield return new WaitForSeconds(1f);
            if (!Check("main menu reached", MenuReady())) yield break;
            yield return new WaitForSeconds(5f);

            var kexConfig = AccessTools.TypeByName("CW.Kex.KexConfig");
            var window = AccessTools.TypeByName("CW.Kex.ServerCreator.CreateGameWindow");
            if (!Check("CW.Kex create-game window found", kexConfig != null && window != null)) yield break;

            int map = spec.Map >= 0 ? spec.Map : PickMap(spec.Mode == Modes.GunGame ? Modes.Deathmatch : spec.Mode);
            if (!Check("a map for mode " + spec.Mode + " has its content on disk", map >= 0)) yield break;
            SetEntry(kexConfig, "Map", map);
            SetEntry(kexConfig, "Mode", spec.Mode);
            SetEntry(kexConfig, "MaxPlayers", Mathf.Min(30, spec.Bots + 4));
            SetEntry(kexConfig, "BotCount", spec.Bots);
            SetEntry(kexConfig, "BotDifficulty", spec.Difficulty);
            SetEntry(kexConfig, "BotMixed", spec.Mixed);
            SetEntry(kexConfig, "BotChat", true);
            SetEntry(kexConfig, "BotAntics", true);
            Line("hosting map " + map + " (" + MapName(map) + "), mode " + spec.Mode + ", " + spec.Bots + " bots, difficulty " + spec.Difficulty + (spec.Mixed ? " mixed" : string.Empty));

            AccessTools.Method(window, "Open").Invoke(null, null);
            yield return new WaitForSeconds(1.5f);
            yield return Shot("01-create-game");
            AccessTools.Method(window, "PressCreate").Invoke(null, null);

            until = Time.realtimeSinceStartup + 300f;
            while (!Loaded() && Time.realtimeSinceStartup < until) yield return new WaitForSeconds(1f);
            if (!Check("match loaded", Loaded())) yield break;
            _hosted = true;
            yield return new WaitForSeconds(2f);
            ContinueFromLoading();

            var dir = BotDirector.Instance;
            if (!Check("bot director running", dir != null)) { _hosted = false; yield break; }
            bool modeOk = spec.Mode == Modes.GunGame ? Modes.IsGunGame : Modes.Current == spec.Mode; // live read, not the 2 Hz cache
            Check("mode is " + spec.Mode + " (game says " + Modes.Current + ", map " + Refl.MapName + ")", modeOk);
            dir.ShowDebug = true;

            float start = Time.time;
            float gridAt = -1f, spotsAt = -1f;
            int maxBodies = 0, humanDeaths = 0, plantersSeen = 0, roundsSeen = 0;
            int winsBefore = SafeWins();
            bool humanWasAlive = false, saidChat = false, saidRadio = false;
            float spawnAt = 0f;
            int chatBeforeMessage = 0;
            float chatProbeAt = -1f;
            object lastPlanter = null;
            float nextReport = start + 30f, nextShot = start + 25f;
            int shotN = 2;

            while (Time.time - start < spec.Seconds && Loaded())
            {
                float now = Time.time;
                bool alive = HumanAlive();
                if (humanWasAlive && !alive) { humanDeaths++; spawnAt = now + 3f; }
                humanWasAlive = alive;
                if (!alive && now >= spawnAt) { TrySpawn(); spawnAt = now + 2f; }

                maxBodies = Mathf.Max(maxBodies, dir.BodyCount);
                if (gridAt < 0f && dir.Grid != null) { gridAt = now - start; Line("nav grid ready after " + gridAt.ToString("F0") + " s (" + dir.Grid.Count + " nodes)"); }
                if (spotsAt < 0f && dir.Spots != null && dir.Spots.Spots.Count > 0) { spotsAt = now - start; Line("camping spots ready after " + spotsAt.ToString("F0") + " s: " + dir.Spots.Status); }
                if (dir.Planter != null && !ReferenceEquals(dir.Planter, lastPlanter)) { plantersSeen++; lastPlanter = dir.Planter; }
                int wins = SafeWins();
                if (wins > winsBefore) { roundsSeen += wins - winsBefore; winsBefore = wins; }

                // Say something in chat like a person would, then see if anyone answers.
                if (!saidChat && now - start > spec.Seconds * 0.35f && HumanSays("nice shot lol"))
                {
                    saidChat = true;
                    chatBeforeMessage = LobbyTotals.Of(dir).Chat;
                    chatProbeAt = now + 10f;
                    Line("human said \"nice shot lol\" in chat");
                }
                if (chatProbeAt > 0f && now >= chatProbeAt)
                {
                    chatProbeAt = -1f;
                    Line("chat lines in the 10 s after the human spoke: " + (LobbyTotals.Of(dir).Chat - chatBeforeMessage));
                }
                if (!saidRadio && dir.IsTeamGame && alive && now - start > spec.Seconds * 0.5f && HumanRadio("bear_followme1"))
                {
                    saidRadio = true;
                    Line("human used radio \"follow me\"");
                }

                if (now >= nextReport) { nextReport = now + 45f; Telemetry.Report(dir); }
                if (now >= nextShot) { nextShot = now + 50f; yield return Shot((shotN++).ToString("00") + "-match"); }
                yield return new WaitForSeconds(1f);
            }

            Telemetry.Report(dir);
            yield return Shot((shotN).ToString("00") + "-end");
            Verdicts(dir, spec, maxBodies, gridAt, spotsAt, humanDeaths, plantersSeen, roundsSeen, saidRadio);
        }

        private static void Verdicts(BotDirector dir, RunSpec spec, int maxBodies, float gridAt, float spotsAt, int humanDeaths, int plantersSeen, int roundsSeen, bool saidRadio)
        {
            var t = LobbyTotals.Of(dir);
            float median = t.MedianFirstShot;

            Check("bots joined (" + maxBodies + " of " + spec.Bots + ")", maxBodies >= spec.Bots - 1);
            Check("every bot is its own person (" + t.Named + " distinct names of " + t.Bots + ")", t.Bots > 0 && t.Named == t.Bots);
            Check("nav grid ready" + (gridAt >= 0f ? " after " + gridAt.ToString("F0") + " s" : string.Empty), gridAt >= 0f);
            Check("camping spots ready" + (spotsAt >= 0f ? " after " + spotsAt.ToString("F0") + " s" : string.Empty), spotsAt >= 0f);
            Check("bots move around (" + t.Moved + " of " + t.Bots + " moved over 25 m)", t.Bots > 0 && t.Moved * 4 >= t.Bots * 3);
            Check("bots fight (" + t.Shooters + " fired, " + t.Kills + " kills, human died " + humanDeaths + " times)", t.Kills > 0 && t.Shooters > 0);
            Check("bots talk (" + t.Chat + " chat lines, " + t.Radio + " radio calls)", t.Chat > 0);
            int errors = Telemetry.Errors - _errorsAtStart;
            Check("bot code threw no errors (" + errors + ")", errors == 0);
            Check("first shot after sighting looks human (median " + (median < 0f ? "-" : median.ToString("F2") + " s") + " over " + t.FirstShots.Count + ")",
                  median >= 0.12f && median <= 1.6f);
            // The fastest hand (pro) tops out at 1500 deg/s; a 50 ms window over that is a snap or a spin.
            Check("no instant flicks (fastest turn " + t.MaxTurn.ToString("F0") + " deg/s, while " + (t.MaxTurnState ?? "-") + ")", t.MaxTurn < 2000f);
            if (spec.Mode == Modes.TargetDesignation)
            {
                Check("target designation: a planter was picked (" + plantersSeen + " times)", plantersSeen > 0);
                Check("target designation: bots played the site", Has(t.States, "plant", "planting", "push", "guard", "retake", "defuse", "defusing", "hold"));
            }
            if (spec.Mode == Modes.TacticalConquest) Check("tactical conquest: bots went for points", Has(t.States, "capture"));
            if (spec.Mode == Modes.TeamElimination || spec.Mode == Modes.TargetDesignation) Line("rounds won while watching: " + roundsSeen);
            if (saidRadio) Line("bots that followed the human after the radio call: " + t.Following);
            if (spec.Mode == Modes.GunGame) Line("gun game levels: " + GunLevels(dir));
            Line("time spent, all bots: " + BotStats.FormatStates(t.States, 99, false));
        }

        private static bool Has(Dictionary<string, float> states, params string[] keys)
        {
            foreach (var k in keys) if (states.ContainsKey(k)) return true;
            return false;
        }

        private static string GunLevels(BotDirector dir)
        {
            var sb = new StringBuilder();
            foreach (var a in dir.Agents)
                if (a.Brain != null) sb.Append(a.Brain.Name).Append('=').Append(a.PlayerId >= 0 ? (Modes.GunLevel(a.PlayerId) + 1).ToString() : "?").Append(' ');
            return sb.ToString();
        }

        private static int SafeWins()
        {
            var dir = BotDirector.Instance;
            try { return dir == null ? 0 : Refl.BearWins(dir.CachedGame) + Refl.UsecWins(dir.CachedGame); }
            catch (Exception) { return 0; }
        }

        // ------------------------------------------------------------------ the human's side

        private static object HumanServerPlayer()
        {
            var dir = BotDirector.Instance;
            var list = dir == null ? null : Refl.ServerPlayers(dir.CachedGame);
            if (list == null) return null;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && !Refl.IsBotPlayer(list[i])) return list[i];
            return null;
        }

        private static bool HumanSays(string text)
        {
            var me = HumanServerPlayer();
            return me != null && Refl.ServerChat(me, text, Refl.ChatAll);
        }

        private static bool HumanRadio(string radioName)
        {
            var me = HumanServerPlayer();
            if (me == null || Refl.TRadioEnum == null || !Enum.IsDefined(Refl.TRadioEnum, radioName)) return false;
            int value = (int)Enum.Parse(Refl.TRadioEnum, radioName);
            var m = AccessTools.Method(me.GetType(), "RadioFromClient", new[] { typeof(int) });
            if (m == null) return false;
            m.Invoke(me, new object[] { value });
            return true;
        }

        private static object LocalPlayer()
        {
            var game = Refl.ClientGame;
            return game == null ? null : Traverse.Create(game).Property("LocalPlayer").GetValue();
        }

        private static bool HumanAlive()
        {
            var lp = LocalPlayer();
            return lp != null && Refl.IsAlive(lp);
        }

        private static void TrySpawn()
        {
            var lp = LocalPlayer();
            if (lp == null) return;
            var t = Traverse.Create(lp);
            if (!t.Property("IsDeadOrSpectactor").GetValue<bool>()) return;
            if (!t.Property("IsTeamChoosed").GetValue<bool>())
                AccessTools.Method(lp.GetType(), "ChooseTeam").Invoke(lp, new[] { Enum.ToObject(AccessTools.TypeByName("PlayerType"), 0) });
            AccessTools.Method(lp.GetType(), "Spawn", Type.EmptyTypes).Invoke(lp, null);
        }

        private static void ContinueFromLoading()
        {
            var loadingType = AccessTools.TypeByName("LoadingGUI");
            var loading = AccessTools.Method(AccessTools.TypeByName("Forms"), "Get").Invoke(null, new object[] { loadingType });
            if (loading != null && Traverse.Create(loading).Property("Visible").GetValue<bool>())
                AccessTools.Method(loadingType, "Hide", new[] { typeof(float) }).Invoke(loading, new object[] { 0.35f });
            var loaderSingleton = AccessTools.TypeByName("SingletoneForm`1").MakeGenericType(AccessTools.TypeByName("Loader"));
            var loader = Traverse.Create(loaderSingleton).Property("Instance").GetValue();
            if (loader != null) Traverse.Create(loader).Field("IsGameLoadedAndClicked").SetValue(true);
            var spect = Traverse.CreateWithType("SpectactorGUI").Field("I").GetValue();
            if (spect != null) Traverse.Create(spect).Field("timeFirstSpawn").SetValue(Time.realtimeSinceStartup + 0.3f);
        }

        // ------------------------------------------------------------------ sign-in

        /// <summary>
        /// Standalone builds stop at the Login popup, and nothing loads the profile (or the weapon setups that
        /// hosting needs) until its Sign In button runs, so do what that button does.
        /// </summary>
        private static IEnumerator SignIn()
        {
            float until = Time.realtimeSinceStartup + 120f;
            bool sent = false;
            while (!ProfileLoaded() && Time.realtimeSinceStartup < until)
            {
                if (!sent && LoginPending()) sent = SendSignIn();
                yield return new WaitForSeconds(1f);
            }
            Check("signed in, profile loaded" + (sent ? " (self-test pressed Sign In)" : string.Empty), ProfileLoaded());
            if (ProfileLoaded()) yield return PressStart();
        }

        /// <summary>
        /// After sign-in the game shows its title screen over the menu until START is clicked; do what that
        /// button does (SplashGUI.LateGUI) so the menu, the create window and the match are what get tested.
        /// </summary>
        private static IEnumerator PressStart()
        {
            float until = Time.realtimeSinceStartup + 20f;
            object splash = null;
            while (Time.realtimeSinceStartup < until)
            {
                splash = Traverse.CreateWithType("SplashGUI").Field("I").GetValue();
                if (splash != null && Traverse.Create(splash).Property("Visible").GetValue<bool>()) break;
                splash = null;
                yield return new WaitForSeconds(0.5f);
            }
            if (splash == null) { Line("title screen not showing; nothing to press"); yield break; }
            Traverse.CreateWithType("LoadProfile").Field("splashScreenOn").SetValue(false);
            AccessTools.Method(splash.GetType(), "Hide", new[] { typeof(float) }).Invoke(splash, new object[] { 0.35f });
            var button = Traverse.Create(splash).Field("buttonA").GetValue();
            if (button != null) AccessTools.Method(button.GetType(), "Hide", new[] { typeof(float), typeof(float) }).Invoke(button, new object[] { 0.5f, 0f });
            Line("pressed START on the title screen");
            yield return new WaitForSeconds(1.5f);
            yield return Shot("00-menu");
        }

        private static bool ProfileLoaded()
        {
            try { return Traverse.CreateWithType("LoadProfile").Field("profileLoaded").GetValue<bool>(); }
            catch (Exception) { return false; }
        }

        /// <summary>The login request is waiting on the popup: the game's Login event exists and nobody signed in yet.</summary>
        private static bool LoginPending()
        {
            if (!Refl.MainUp || Traverse.CreateWithType("Main").Field("StandaloneLogined").GetValue<bool>()) return false;
            return LoginEvent() != null;
        }

        private static Component LoginEvent()
        {
            var main = Traverse.CreateWithType("Main").Field("instance").GetValue() as Component;
            var tLogin = AccessTools.TypeByName("Login");
            return main == null || tLogin == null ? null : main.GetComponentInChildren(tLogin);
        }

        /// <summary>
        /// Presses the popup's Sign In for the remembered email, through the same request the button uses. Without a
        /// saved password this is the button with an empty password field: the local CW.Server keys accounts by email
        /// only and leaves the stored password alone when none is sent. True once handled.
        /// </summary>
        private static bool SendSignIn()
        {
            var main = Traverse.CreateWithType("Main");
            string mail = main.Field("StandaloneMail").GetValue<string>();
            if (string.IsNullOrEmpty(mail))
            {
                Line("login popup is waiting and no email is remembered; sign in once by hand");
                return true;
            }
            if (!main.Field("SavePass").GetValue<bool>() || !main.Field("PassHashed").GetValue<bool>())
            {
                main.Field("StandalonePass").SetValue(string.Empty);
                main.Field("PassHashed").SetValue(false);
            }
            string pass = main.Field("StandalonePass").GetValue<string>();

            var tEvent = AccessTools.TypeByName("DatabaseEvent");
            var tRequest = AccessTools.TypeByName("StandaloneLoginRequest");
            var tAction = tEvent == null ? null : tEvent.GetNestedType("SomeAction", BindingFlags.Public | BindingFlags.NonPublic);
            var add = AccessTools.Method(AccessTools.TypeByName("Main"), "AddDatabaseRequestCallBack");
            if (tRequest == null || tAction == null || add == null) { Line("sign-in: game login types not found"); return true; }

            var cb = new SignInCallbacks(LoginEvent());
            var ok = Delegate.CreateDelegate(tAction, cb, typeof(SignInCallbacks).GetMethod("Ok"));
            var fail = Delegate.CreateDelegate(tAction, cb, typeof(SignInCallbacks).GetMethod("Fail"));
            Line("login popup is waiting; pressing Sign In for the remembered email" + (pass.Length > 0 ? " (saved password)" : string.Empty));
            add.MakeGenericMethod(tRequest).Invoke(null, new object[] { ok, fail, new object[] { mail, pass } });
            return true;
        }

        /// <summary>The Sign In button's own callbacks (PopupGUI.StandaloneLogin), bound by reflection.</summary>
        private sealed class SignInCallbacks
        {
            private readonly Component _login;

            internal SignInCallbacks(Component login) { _login = login; }

            public void Ok()
            {
                try
                {
                    var main = Traverse.CreateWithType("Main");
                    main.Field("StandalonePass").SetValue(string.Empty);
                    var next = Traverse.Create(_login).Field("SuccessAction").GetValue() as Delegate;
                    if (next != null) next.DynamicInvoke();
                    main.Field("StandaloneLogined").SetValue(true);
                    CallEvent("HidePopup", LoginPopup());
                    CallEvent("StartSplash", null);
                    Line("Sign In accepted; waiting for the profile");
                }
                catch (Exception e) { Line("sign-in callback failed: " + e); }
            }

            public void Fail() { Line("sign-in refused by the server"); }

            /// <summary>The popup the game shows for the login, so HidePopup closes that one.</summary>
            private static object LoginPopup()
            {
                var tPopup = AccessTools.TypeByName("Popup");
                var tId = AccessTools.TypeByName("WindowsID");
                var tState = AccessTools.TypeByName("PopupState");
                var ctor = AccessTools.Constructor(tPopup, new[] { tId, typeof(string), typeof(string), tState, typeof(bool), typeof(bool), typeof(string), typeof(string) });
                string caption = Traverse.CreateWithType("Language").Property("StandaloneLoginCaption").GetValue<string>();
                return ctor.Invoke(new object[] { Enum.Parse(tId, "Invite"), caption, string.Empty, Enum.Parse(tState, "StandaloneLogin"), false, true, "ExitGame", string.Empty });
            }
        }

        // ------------------------------------------------------------------ menus and config

        private static bool MenuReady()
        {
            if (!Refl.MainUp || !Refl.PeerUp || !ProfileLoaded()) return false;
            try
            {
                var maps = Maps();
                return Traverse.CreateWithType("Main").Property("UserInfo").GetValue() != null && maps != null && maps.Length > 0
                       && Traverse.CreateWithType("MainGUI").Field("Instance").GetValue() != null
                       && !Refl.IsGameLoaded && Refl.ClientGame == null && KexDataReady();
            }
            catch (Exception) { return false; }
        }

        /// <summary>CW.Kex's own check that the weapon setups (MasteringSuitsInfo) have loaded; hosting before that throws in the game's loader.</summary>
        private static bool KexDataReady()
        {
            if (_kexDataReady == null)
            {
                var window = AccessTools.TypeByName("CW.Kex.ServerCreator.CreateGameWindow");
                var m = window == null ? null : AccessTools.Method(window, "WeaponDataReady");
                _kexDataReady = m == null ? () => true : (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), m);
            }
            return _kexDataReady();
        }

        private static Func<bool> _kexDataReady;

        private static bool Loaded()
        {
            if (!Refl.PeerUp) return false;
            try { return Refl.IsGameLoaded && Refl.ClientGame != null && !string.IsNullOrEmpty(Refl.MapName); }
            catch (Exception) { return false; }
        }

        private static Array Maps()
        {
            var globals = Traverse.CreateWithType("Globals").Property("I").GetValue();
            return globals == null ? null : Traverse.Create(globals).Field("maps").GetValue<Array>();
        }

        private static string MapName(int index)
        {
            var maps = Maps();
            return index >= 0 && index < maps.Length ? Traverse.Create(maps.GetValue(index)).Property("Name").GetValue<string>() : "?";
        }

        private static Func<string, bool> _playable;

        /// <summary>
        /// Whether a map's content can load offline. Uses CW.Kex's check when it has one; otherwise both
        /// bundles must be in Cache\ as real asset bundles (a failed download leaves a 0-4 byte stub).
        /// </summary>
        private static bool Playable(string map)
        {
            if (_playable == null)
            {
                var m = AccessTools.Method(AccessTools.TypeByName("CW.Kex.OfflineMaps"), "Playable", new[] { typeof(string) });
                _playable = m != null ? (Func<string, bool>)Delegate.CreateDelegate(typeof(Func<string, bool>), m) : CachedBundles;
            }
            return _playable(map);
        }

        private static bool CachedBundles(string map)
        {
            string cache = Path.Combine(Path.Combine(Application.dataPath, ".."), "Cache");
            return IsBundle(Path.Combine(cache, map + ".unity3d")) && IsBundle(Path.Combine(cache, map + "_add.unity3d"));
        }

        private static bool IsBundle(string path)
        {
            try
            {
                using (var f = File.OpenRead(path))
                {
                    if (f.Length < 64) return false;
                    var head = new byte[12];
                    int got = f.Read(head, 0, head.Length);
                    string text = Encoding.ASCII.GetString(head, 0, got);
                    return text.IndexOf("Unity", StringComparison.Ordinal) >= 0; // UnityWeb/UnityRaw, after the 4-byte version
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>A map that offers the mode and can load offline, preferring one whose nav grid is already baked.</summary>
        private static int PickMap(int mode)
        {
            var maps = Maps();
            int first = -1;
            for (int i = 0; i < maps.Length; i++)
            {
                var modes = Traverse.Create(maps.GetValue(i)).Property("Modes").GetValue() as IEnumerable;
                if (modes == null) continue;
                bool offers = false;
                foreach (var m in modes) if (Convert.ToInt32(m) == mode) { offers = true; break; }
                if (!offers || !Playable(MapName(i))) continue;
                if (first < 0) first = i;
                if (Nav.NavCache.Exists(MapName(i))) return i;
            }
            return first;
        }

        /// <summary>Sets a CW.Kex create-game setting for this run, remembering the player's own value for Finish.</summary>
        private static void SetEntry(Type owner, string field, object value)
        {
            var f = AccessTools.Field(owner, field);
            var entry = f == null ? null : f.GetValue(null) as ConfigEntryBase;
            if (entry == null) { Line("CW.Kex setting " + field + " not found"); return; }
            if (!Restore.ContainsKey(entry)) Restore[entry] = entry.BoxedValue;
            entry.BoxedValue = value;
        }

        /// <summary>Puts the player's create-game settings back, so a test run leaves the window as they had it.</summary>
        private static void RestoreSettings()
        {
            ConfigFile file = null;
            foreach (var kv in Restore)
            {
                try { kv.Key.BoxedValue = kv.Value; file = kv.Key.ConfigFile; }
                catch (Exception e) { Line("could not restore " + kv.Key.Definition + ": " + e.Message); }
            }
            Restore.Clear();
            if (file != null) file.Save();
        }

        // ------------------------------------------------------------------ report

        private static IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
#if !TYPECHECK
            Application.CaptureScreenshot(Path.Combine(_dir, _shotPrefix + name + ".png"));
#endif
            yield return new WaitForSeconds(0.3f);
        }

        private static bool Check(string what, bool ok)
        {
            if (ok) _pass++;
            else _fail++;
            Line((ok ? "PASS " : "FAIL ") + what);
            return ok;
        }

        private static void Line(string text)
        {
            Plugin.Log.LogInfo("selftest: " + text);
            try { File.AppendAllText(Path.Combine(_dir, "report.txt"), text + Environment.NewLine); }
            catch (IOException) { /* the log above still has the line */ }
        }

        private static void Finish()
        {
            RestoreSettings();
            RetireLeftoverRuns();
            KeepLog();
            Line("done: " + (_totalPass + _pass) + " passed, " + (_totalFail + _fail) + " failed");
            _host.StartCoroutine(Quit());
        }

        /// <summary>The next launch starts a fresh LogOutput.log, so keep this run's copy next to the report.</summary>
        private static void KeepLog()
        {
            try
            {
                string log = Path.Combine(Paths.BepInExRootPath, "LogOutput.log");
                using (var src = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var dst = File.Create(Path.Combine(_dir, "LogOutput-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log")))
                {
                    var buf = new byte[65536];
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0) dst.Write(buf, 0, n);
                }
            }
            catch (IOException e) { Line("could not keep LogOutput.log: " + e.Message); }
        }

        /// <summary>
        /// The game's own console (sign-in steps, downloads, level loading) only shows on screen; while
        /// testing, copy it into the log, and have the game log every content request it makes.
        /// </summary>
        private static void WatchGameConsole()
        {
            try
            {
                var cvars = AccessTools.TypeByName("CVars");
                AccessTools.Field(cvars, "n_httpDebug").SetValue(null, true);
                AccessTools.Field(cvars, "n_httpAssetsDebug").SetValue(null, true);
                var print = AccessTools.Method(AccessTools.TypeByName("Console"), "printI_base");
                new Harmony(Plugin.Guid + ".selftest").Patch(print, postfix: new HarmonyMethod(AccessTools.Method(typeof(SelfTest), nameof(ConsoleLine))));
            }
            catch (Exception e) { Line("game console not mirrored: " + e.Message); }
        }

        private static void ConsoleLine(string str)
        {
            if (!string.IsNullOrEmpty(str)) Plugin.Log.LogInfo("game console: " + str);
        }

        /// <summary>
        /// A suite that stopped early leaves its remaining lines behind; park them so the
        /// player's next normal launch is not taken over by a self-test.
        /// </summary>
        private static void RetireLeftoverRuns()
        {
            if (!File.Exists(_flag)) return;
            string dir = Path.GetDirectoryName(_flag);
            string parked = Path.Combine(dir, "cw-bots-selftest.stopped.txt");
            // An older parked file is the player's to keep: take a new name instead of replacing it.
            if (File.Exists(parked)) parked = Path.Combine(dir, "cw-bots-selftest.stopped-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            try
            {
                File.Move(_flag, parked);
                Line("unplayed runs moved to " + Path.GetFileName(parked));
            }
            catch (IOException e) { Line("FAIL could not park the unplayed runs: " + e.Message); }
            catch (UnauthorizedAccessException e) { Line("FAIL could not park the unplayed runs: " + e.Message); }
        }

        private static IEnumerator Quit()
        {
            yield return new WaitForSeconds(3f);
            Application.Quit();
        }
    }
}
