using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using BepInEx;
using CW.Kex.Audio;
using CW.Kex.GunGame;
using CW.Kex.ServerCreator;
using HarmonyLib;
using CW.Shared;
using UnityEngine;

namespace CW.Kex.SelfTest
{
    /// <summary>
    /// Unattended check of every feature in the real game, for testing on the PC.
    /// Runs when the game starts with <c>-kexselftest</c> or when
    /// <c>BepInEx\config\kex-selftest.flag</c> exists (the flag is removed on start).
    /// Writes <c>BepInEx\kex-selftest\report.txt</c> plus screenshots, then quits the game.
    ///
    /// Nobody watches these runs, so the test guards itself: every step has a time limit, an
    /// exception in a step fails it instead of silently ending the run, and a watcher thread
    /// notes a frozen game loop. Game errors reach LogOutput.log through GameLogMirror.
    /// </summary>
    internal static partial class SelfTest
    {
        private const float StepLimit = 420f;       // one step, seconds
        private const float WholeLimit = 25f * 60f; // whole run, seconds
        private const int FrozenKillSeconds = 300;  // game loop stuck this long: end the process

        private static readonly object FileGate = new object();
        private static readonly StringBuilder Report = new StringBuilder();
        private static string _dir;
        private static int _pass, _fail;
        /// <summary>The game mode hosted when the map asked for has no deathmatch (so no gun game); -1 otherwise.</summary>
        private static int _tourMode = -1;
        /// <summary>
        /// The stages <c>-kexonly=&lt;stage&gt;</c> asked for (the switch can be given more than once); null runs
        /// them all. A run always goes from the menu into a match and spawns; the stages are what it
        /// does besides: menu, gun, play, feel, record, views, display, storm, sound, split, extra. A stage
        /// that is not one of these (<c>-kexonly=spawn</c>) leaves only that short way in and out.
        /// </summary>
        private static HashSet<string> _only;
        private static int _spawnHeld;
        private static volatile string _step = "start";
        private static float _stepSince, _deadline;
        private static volatile int _frame;
        private static volatile bool _finished;

        private static bool Running => _dir != null && !_finished;

        private static bool Do(string stage) { return _only == null || _only.Contains(stage); }

        /// <summary>The run was asked for the split-screen stage (<c>-kexonly=couch</c>): it starts a second player's copy.</summary>
        internal static bool CouchTest { get { return _dir != null && _only != null && _only.Contains("couch"); } }

        internal static void StartIfRequested(MonoBehaviour host)
        {
            // A split-screen player's copy of the game never takes the test player one's copy was asked for.
            if (Couch.Couch.IsSeat) return;
            string flag = Path.Combine(Paths.ConfigPath, "kex-selftest.flag");
            bool requested = Array.IndexOf(Environment.GetCommandLineArgs(), "-kexselftest") >= 0 || File.Exists(flag);
            if (!requested) return;
            try { if (File.Exists(flag)) File.Delete(flag); }
            catch (IOException e) { Plugin.Log.LogWarning("selftest: flag not removed: " + e.Message); }
            _dir = Path.Combine(Paths.BepInExRootPath, "kex-selftest");
            Directory.CreateDirectory(_dir);
            KeepPreviousRun();
            Line("CW Kex self-test " + Plugin.Version + " " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            foreach (string a in Environment.GetCommandLineArgs())
            {
                if (!a.StartsWith("-kexonly=", StringComparison.OrdinalIgnoreCase)) continue;
                if (_only == null) _only = new HashSet<string>();
                _only.Add(a.Substring(9).ToLowerInvariant());
            }
            if (_only != null) Line("short run: only " + string.Join(", ", new List<string>(_only).ToArray()));
            // Nobody is at the PC, so the window may never get focus; keep the game ticking anyway.
            Application.runInBackground = true;
            // The test flips settings to show them; none of that is written to the player's settings file.
            Plugin.Instance.Config.SaveOnConfigSet = false;
            try { _settingsBefore = File.ReadAllBytes(Plugin.Instance.Config.ConfigFilePath); }
            catch (IOException) { _settingsBefore = null; }
            // The live split-screen test plays on the real desktop, in sight.
            if (KexConfig.SelfTestHideWindow.Value && !LiveTest) Diagnostics.HiddenWindow.Activate("self-test");
            _deadline = Time.realtimeSinceStartup + WholeLimit;
            Step("start");
            new Thread(Watch) { IsBackground = true, Name = "CW Kex self-test watcher" }.Start();
            host.StartCoroutine(Guarded(Run()));
        }

        /// <summary>
        /// Moves the last run's files (and anything copied next to them) to
        /// <c>BepInEx\kex-selftest-runs\&lt;time&gt;</c>, keeping the ten newest runs.
        /// </summary>
        private static void KeepPreviousRun()
        {
            string[] files = Directory.GetFiles(_dir);
            if (files.Length == 0) return;
            string runs = Path.Combine(Paths.BepInExRootPath, "kex-selftest-runs");
            string report = Path.Combine(_dir, "report.txt");
            DateTime when = File.Exists(report) ? File.GetLastWriteTime(report) : DateTime.Now;
            string dest = Path.Combine(runs, when.ToString("yyyyMMdd-HHmmss"));
            try
            {
                Directory.CreateDirectory(dest);
                foreach (string file in files)
                {
                    string target = Path.Combine(dest, Path.GetFileName(file));
                    if (!File.Exists(target)) File.Move(file, target);
                }
                string[] old = Directory.GetDirectories(runs);
                Array.Sort(old, StringComparer.Ordinal);
                for (int i = 0; i < old.Length - 10; i++) Directory.Delete(old[i], true);
            }
            catch (Exception e) { Plugin.Log.LogWarning("selftest: previous run not moved: " + e.Message); }
        }

        /// <summary>Called every frame by the runner: feeds the watcher and enforces the time limits.</summary>
        internal static void Tick()
        {
            if (!Running) return;
            _frame = Time.frameCount;
            float now = Time.realtimeSinceStartup;
            if (now - _stepSince > StepLimit)
            {
                Check("step \"" + _step + "\" finished within " + StepLimit + " s", false);
                Finish();
            }
            else if (now > _deadline)
            {
                Check("whole run finished within " + WholeLimit / 60f + " min", false);
                Finish();
            }
        }

        private static IEnumerator Run()
        {
            Check("every patch group applied", Plugin.FailedPatches == 0);

            // 1. Main menu.
            Step("main menu");
            float until = Time.realtimeSinceStartup + 240f;
            while (!MenuReady() && Time.realtimeSinceStartup < until) yield return Wait(1f);
            if (!Check("menu scene loaded", MenuReady())) { Finish(); yield break; }

            // The standalone build waits at its Sign In popup; nothing loads until you sign in.
            Step("sign in");
            if (!LoadProfile.profileLoaded)
            {
                if (!Main.StandaloneLogined)
                {
                    if (!Check("remembered sign-in e-mail available (sign in once by hand)", !string.IsNullOrEmpty(Main.StandaloneMail)))
                    {
                        Finish();
                        yield break;
                    }
                    OwnerSignIn();
                    SignIn();
                }
                until = Time.realtimeSinceStartup + 120f;
                while (!LoadProfile.profileLoaded && Time.realtimeSinceStartup < until) yield return Wait(1f);
            }
            if (!Check("signed in and profile loaded", LoadProfile.profileLoaded)) { Finish(); yield break; }
            yield return Wait(3f);
            PressStart();
            yield return Wait(3f);

            var info = Harmony.GetPatchInfo(AccessTools.Method(typeof(MainGUI), "MainGUIMainButtons"));
            Check("CREATE GAME button patched into the main menu", info != null && info.Transpilers.Count > 0);
            yield return Shot("01-main-menu");

            if (Do("menu"))
            {
            // 1b. The player tabs: over to player two and back.
            Step("player tabs");
            var tabs = Harmony.GetPatchInfo(AccessTools.Method(typeof(MainGUI), "InterfaceGUI"));
            Check("player tabs patched into the main menu", tabs != null && tabs.Postfixes.Count > 0);
            string ownerNick = Main.UserInfo.nick, ownerLogin = PlayerPrefs.GetString("Login");
            int ownerId = (int)Main.UserInfo.userID;
            if (Check("the switch to player two starts", CW.Kex.Players.PlayerTabs.Begin(2)))
            {
                // A first visit still asks the server for the player: what is on screen half a second in?
                yield return Wait(0.5f);
                Line("half a second into the switch: profile " + (Main.UserInfo != null && Main.UserInfo.ProfileLoaded ? "in the menu (" + Main.UserInfo.nick + ")" : "not yet there")
                     + (CW.Kex.Players.PlayerTabs.Busy ? ", weapon sets still loading" : ", all loaded"));
                yield return Shot("01a-player-two-half-a-second-in");
                until = Time.realtimeSinceStartup + 40f;
                while (CW.Kex.Players.PlayerTabs.Busy && Time.realtimeSinceStartup < until) yield return Wait(0.2f);
                yield return Wait(1.5f);
                Check("player two's own profile is in the menu (" + Main.UserInfo.nick + ", account " + (int)Main.UserInfo.userID + ")",
                      !CW.Kex.Players.PlayerTabs.Busy && CW.Kex.Players.PlayerTabs.Current == 2 && Main.UserInfo.ProfileLoaded && (int)Main.UserInfo.userID != ownerId);
                Check("player two's weapon setups loaded", CreateGameWindow.WeaponDataReady());
                yield return Shot("01b-player-two");
                yield return Wait(2.5f);
                Check("the remembered sign-in is still player one's", PlayerPrefs.GetString("Login") == ownerLogin);
                CW.Kex.Players.PlayerTabs.Begin(1);
                until = Time.realtimeSinceStartup + 40f;
                while (CW.Kex.Players.PlayerTabs.Busy && Time.realtimeSinceStartup < until) yield return Wait(0.2f);
                yield return Wait(1.5f);
                Check("back on player one (" + Main.UserInfo.nick + ", account " + (int)Main.UserInfo.userID + ")",
                      CW.Kex.Players.PlayerTabs.Current == 1 && (int)Main.UserInfo.userID == ownerId && Main.UserInfo.nick == ownerNick);
                yield return Shot("01c-player-one-again");
            }

            // 2. Settings rows.
            Step("settings");
            EventFactory.Call("ShowSettings", null);
            yield return Wait(1.2f);
            var settings = Forms.Get(typeof(SettingsGUI)) as SettingsGUI;
            if (Check("settings window opens", settings != null && settings.Visible))
            {
                settings.settingsState = SettingsState.GAME;
                yield return Wait(0.6f);
                yield return Shot("02-settings-game");
                settings.settingsState = SettingsState.VIDEO_AUDIO;
                yield return Wait(0.6f);
                yield return Shot("03-settings-video-audio");
                settings.settingsState = SettingsState.GAME;
                for (int g = 0; g < Text.KexGroups.Length && !Settings.KexSettingsPage.Broken; g++)
                {
                    Settings.KexSettingsPage.ShowGroup(g);
                    yield return Wait(0.6f);
                    yield return Shot("03-kex-page-" + (g + 1));
                }
                Check("CW KEX settings page draws every group", !Settings.KexSettingsPage.Broken);
                Settings.KexSettingsPage.Open = false;
                EventFactory.Call("HideSettings", null);
                yield return Wait(0.8f);
            }
            Line("second speaker devices: " + string.Join(" | ", WaveOut.DeviceNames().ToArray()));
            Line("second speaker: " + (SecondSpeaker.Active ? "on \"" + SecondSpeaker.OpenedName + "\"" : "off"));
            }

            // 2b. Split screen: player two's own copy of the game, started from player one's.
            if (CouchTest) yield return CouchStart();
            if (LiveTest)
            {
                yield return LiveStart();
                if (_liveStopped) { Finish(); yield break; }
            }

            // 3. Create game window, set up a gun game.
            Step("create game window");
            int map = DeathmatchMap();
            KexConfig.Map.Value = map;
            KexConfig.Mode.Value = _tourMode >= 0 ? _tourMode : KexMatch.GunGameMode;
            KexConfig.GunPreset.Value = "arms_race";
            KexConfig.MaxPlayers.Value = 10;
            KexConfig.BotCount.Value = 5;
            KexConfig.BotDifficulty.Value = 1;
            if (LiveTest) yield return LiveOpenCreate();
            else CreateGameWindow.Open();
            yield return Wait(1.5f);
            var form = Forms.Get(typeof(ServerGUI)) as ServerGUI;
            Check("create game window opens", form != null && form.Visible);
            yield return Shot("04-create-game");
            if (LiveTest && !(form != null && form.Visible))
            {
                Couch.Host.End("live test");
                Finish();
                yield break;
            }

            // 4. Host it, once the weapon setups the loader needs are in.
            Step("weapon setups");
            until = Time.realtimeSinceStartup + 90f;
            while (!CreateGameWindow.WeaponDataReady() && Time.realtimeSinceStartup < until) yield return Wait(1f);
            Line("weapon setups: " + SuitState());
            Check("weapon setups loaded", CreateGameWindow.WeaponDataReady());

            Step("hosting");
            Line("hosting " + (_tourMode >= 0 ? ((GameMode)_tourMode).ToString() : "gun game") + " on " + Globals.I.maps[map].Name);
            if (LiveTest) yield return LivePressCreate();
            else CreateGameWindow.PressCreate();
            Line("create pressed; waiting for the match to load");
            until = Time.realtimeSinceStartup + 300f;
            float nextNote = Time.realtimeSinceStartup + 30f;
            while (!Main.IsGameLoaded && Time.realtimeSinceStartup < until)
            {
                if (Time.realtimeSinceStartup >= nextNote)
                {
                    nextNote += 30f;
                    Line("  loading: " + LoadState());
                }
                yield return Wait(1f);
            }
            if (!Check("match loaded", Main.IsGameLoaded))
            {
                Line("  last loading state: " + LoadState());
                yield return Shot("05-load-failed");
                Finish();
                yield break;
            }
            if (_tourMode < 0) Check("gun game active on the server", GunGameServer.Active);
            Line(GuiProbe.Describe());
            Line("renderer: " + SystemInfo.graphicsDeviceVersion + " on " + SystemInfo.graphicsDeviceName + ", " + Screen.width + "x" + Screen.height);
            int errorsAtLoad = Diagnostics.GameLogMirror.Count;
            // The bots are held until the half minute of play: they shot the player before the gun checks.
            BotsLink.Console("botstop");
            yield return Wait(2f);
            ContinueFromLoading();

            Step("spawn");
            until = Time.realtimeSinceStartup + 60f;
            while (Time.realtimeSinceStartup < until && !LocalAlive() && MatchRunning())
            {
                TrySpawn();
                yield return Wait(2f);
            }
            if (!MatchRunning())
            {
                Check("match still running after loading (it closed: " + LoadState() + ")", false);
                Finish();
                yield break;
            }
            BotsLink.Console("botstop");
            Check("loading card closed after READY", LoadingCardGone());
            if (_spawnHeld > 0) Line("spawn: held back " + _spawnHeld + " time(s) until the game had told the server that loading is finished");
            if (!Check("local player spawned", LocalAlive())) { Line(SpawnState()); yield return Shot("05-no-spawn"); Finish(); yield break; }
            yield return Wait(4f);
            Line(Hud());
            Line(GuiProbe.Describe());
            yield return Shot("05-in-match");
            Line(TerrainState());
            Line(CameraEffects());
            yield return ViewInPlace();
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-kexfxprobe") >= 0) yield return EffectProbe();

            if (_tourMode < 0 && Do("gun"))
            {
            ClientNetPlayer me = Peer.ClientGame.LocalPlayer;
            int expected = GunGameServer.GunAt(0);
            int held = GunGameServer.HeldGun(me);
            Check("spawned holding the path's first gun (" + GunGameServer.GunName(expected) + ")", held == expected);
            if (held != expected) Line("in hand: " + (held < 0 ? "nothing" : GunGameServer.GunName(held)) + "; " + GunState(me));
            Line(GuiProbe.Describe());
            if (GunGameServer.HeldGun(me) == expected && me.Ammo != null)
            {
                me.Ammo.ToggleTo(WeaponEquipedState.Secondary);
                yield return Wait(1.5f);
                Check("sidearm key keeps the gun in hand", GunGameServer.HeldGun(me) == expected);
            }
            Line("players in match: " + RealPlayers());

            // 5. Level up in place.
            Step("level up");
            if (GunGameServer.ForceLevel(me.ID, 4))
            {
                yield return Wait(2.5f);
                me = Peer.ClientGame.LocalPlayer;
                expected = GunGameServer.GunAt(4);
                held = GunGameServer.HeldGun(me);
                Check("level 5 swaps to " + GunGameServer.GunName(expected) + " in place", held == expected);
                if (held != expected) Line("in hand: " + (held < 0 ? "nothing" : GunGameServer.GunName(held)) + "; " + GunState(me));
                yield return Shot("06-level-five");
            }
            else Check("level change accepted", false);
            }
            else Line("players in match: " + RealPlayers());

            if (Do("play"))
            {
            // 6. Movement and bots over half a minute.
            Step("play 30 s");
            BotsLink.Console("botstart");
            yield return Wait(4f); // the bots waking up is not part of what is measured
            Line("source movement " + (Movement.SourceMovement.Enabled ? "on" : "off") + ", view roll " + (Movement.ViewRoll.Enabled ? "on" : "off"));
            Diagnostics.FrameClock.Begin();
            yield return Wait(30f);
            Line("frames while playing: " + Diagnostics.FrameClock.End());
            yield return Shot("07-after-30s");
            if (Fx.Dx11.ShaderPack.Active)
            {
                // The game's own Direct3D 11 smoke trail drew black streaks on an HDR picture; the pack's build replaces it.
                int pack, game;
                Fx.Dx11.ShaderPack.InUse("Custom/TracerSmoke", out pack, out game);
                Line("bullet smoke trail: " + pack + " materials on the pack's shader, " + game + " on the game's own");
                if (pack + game > 0) Check("bullet smoke trail draws with the pack's shader", game == 0);
            }
            Line("players in match after 30 s: " + RealPlayers());
            foreach (var p in Peer.ClientGame.AllPlayers)
            {
                if (p == null || p.playerInfo == null || Decoy(p)) continue;
                Line("  " + p.playerInfo.Nick + (_tourMode < 0 ? ": level " + (GunGameServer.LevelOf(p.ID) + 1) : string.Empty));
            }
            }

            // 7. How moving and shooting feel (1.7): landing bob, Tarkov-style recoil, filmed.
            if (Do("feel")) yield return FeelTour();

            // 7b. Half a minute of the match as a player would see and hear it, for the harness (1.10.2).
            if (Do("record")) yield return RecordTour();

            // The effects, one after another, each with a picture.
            if (Do("views") || Do("display") || Do("storm") || Do("sound") || Do("split")) yield return EffectsTour();

            // 7c. Player two's copy joins the match and plays through its own keyboard and mouse.
            if (CouchTest) yield return CouchTour();
            if (LiveTest) yield return LiveMatch();

            // 8. Extra steps other plugins' tests add, still in the match.
            if (Do("extra")) yield return ExtraSteps();

            int matchErrors = Diagnostics.GameLogMirror.Count - errorsAtLoad;
            Check("no game errors during the match (" + matchErrors + ")", matchErrors == 0);
            if (matchErrors > 0) Line("newest game error: " + Diagnostics.GameLogMirror.LastText);

            // 8. Leave the match the way the game sends you back to the menu, and land there.
            Step("leave match");
            int errorsBeforeLeave = Diagnostics.GameLogMirror.Count;
            try
            {
                Peer.Disconnect(unloadAll: true);
                EventFactory.Call("ShowInterface");
            }
            catch (Exception e) { Line("leave: " + e.GetType().Name + ": " + e.Message); }
            until = Time.realtimeSinceStartup + 60f;
            while (!MenuReady() && Time.realtimeSinceStartup < until) yield return Wait(1f);
            Check("left the match back to the main menu", MenuReady());
            int leaveErrors = Diagnostics.GameLogMirror.Count - errorsBeforeLeave;
            Check("no game errors while leaving (" + leaveErrors + ")", leaveErrors == 0);
            if (leaveErrors > 0) Line("newest game error: " + Diagnostics.GameLogMirror.LastText);
            yield return Wait(2f);
            yield return Shot("08-back-in-menu");
            if (Fx.Hdr.HdrOutput.Active)
            {
                Fx.Hdr.HdrOutput.Preview = 1;
                yield return Wait(0.3f);
                yield return Shot("08b-menu-hdr-frame");
                Fx.Hdr.HdrOutput.Preview = 0;
                Line("HDR output at the end: " + Fx.Hdr.HdrOutput.Describe());
            }
            Fx.Hdr.HdrOutput.TestNits = null;

            Finish();
        }

        /// <summary>
        /// Switches each effect on in turn in the running match and photographs it: HDR, a storm
        /// (rain, lens drops, wet map, drops on the gun), debris, the reverb and split-screen.
        /// The bots are held meanwhile so the player lives to see it.
        /// </summary>
        /// <summary>What the map's terrain asks of the shaders: more than four ground layers need a second shader.</summary>
        private static string TerrainState()
        {
            try
            {
                Terrain t = Terrain.activeTerrain;
                if (t == null || t.terrainData == null) return "terrain: none";
                TerrainData d = t.terrainData;
                return "terrain: " + d.splatPrototypes.Length + " ground layers, " + d.treePrototypes.Length + " tree kinds, "
                    + d.treeInstances.Length + " trees, material " + (t.materialTemplate == null ? "built-in" : t.materialTemplate.shader.name);
            }
            catch (Exception e) { return "terrain: " + e.GetType().Name; }
        }

        /// <summary>
        /// -kexfxprobe: a picture with each whole-screen effect of the player's camera switched off in
        /// turn, and the shaders each one draws with, to find the one behind a fault in the picture.
        /// </summary>
        /// <summary>
        /// The player's view with the game's whole-screen effects on, set against the same view with
        /// them off. The effects tint and blur, so the two stay alike in shape; an effect that draws
        /// the view shifted, shrunk or upside down (the game's own Direct3D 11 FXAA did) does not.
        /// </summary>
        /// <summary>
        /// Test switch -kexcost: from a standing view, the frame time with one thing at a time taken
        /// away (each camera effect, the interface, shadows, fog, the far half of the map), so that the
        /// same run on both renderers shows where one of them spends more.
        /// </summary>
        private static IEnumerator CostProbe(Camera cam, int view)
        {
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var effects = new List<MonoBehaviour>();
            foreach (MonoBehaviour m in cam.GetComponents<MonoBehaviour>())
            {
                if (m == null || !m.enabled) continue;
                Type t = m.GetType();
                if (t.GetMethod("OnRenderImage", all) == null || t.Namespace != null && t.Namespace.StartsWith("CW.Kex")) continue;
                effects.Add(m);
            }
            string tag = "cost view " + view + ": ";
            yield return CostStep(tag + "as it is", null, null);
            for (int i = 0; i < effects.Count; i++)
            {
                MonoBehaviour e = effects[i];
                yield return CostStep(tag + "without " + e.GetType().Name + " (effect " + (i + 1) + ")", delegate { e.enabled = false; }, delegate { if (e != null) e.enabled = true; });
            }
            yield return CostStep(tag + "without any camera effect", delegate { foreach (MonoBehaviour e in effects) e.enabled = false; }, delegate { foreach (MonoBehaviour e in effects) if (e != null) e.enabled = true; });

            var gui = new List<MonoBehaviour>();
            foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(typeof(MonoBehaviour)))
            {
                var m = o as MonoBehaviour;
                if (m == null || !m.enabled) continue;
                Type t = m.GetType();
                if (t.Namespace != null && t.Namespace.StartsWith("CW.Kex") || t.GetMethod("OnGUI", all) == null) continue;
                if (t.Assembly != typeof(Main).Assembly) continue; // the game's own interface only
                gui.Add(m);
            }
            yield return CostStep(tag + "without the game's interface (" + gui.Count + " scripts that draw it)", delegate { foreach (MonoBehaviour m in gui) m.enabled = false; }, delegate { foreach (MonoBehaviour m in gui) if (m != null) m.enabled = true; });

            float shadows = QualitySettings.shadowDistance;
            yield return CostStep(tag + "without shadows (distance was " + shadows.ToString("F0") + ")", delegate { QualitySettings.shadowDistance = 0f; }, delegate { QualitySettings.shadowDistance = shadows; });

            bool fog = RenderSettings.fog;
            yield return CostStep(tag + "without fog (it was " + (fog ? "on" : "off") + ")", delegate { Fx.Dx11.ShaderPack.FogOffForTest = true; RenderSettings.fog = false; }, delegate { Fx.Dx11.ShaderPack.FogOffForTest = false; RenderSettings.fog = fog; });

            float far = cam.farClipPlane;
            yield return CostStep(tag + "seeing a quarter as far (" + (far * 0.25f).ToString("F0") + " of " + far.ToString("F0") + ")", delegate { cam.farClipPlane = far * 0.25f; }, delegate { if (cam != null) cam.farClipPlane = far; });

            int level = QualitySettings.GetQualityLevel();
            Line(tag + "quality level " + level + " of " + QualitySettings.names.Length + ", pixel lights " + QualitySettings.pixelLightCount + ", anti-aliasing " + QualitySettings.antiAliasing + ", v-sync " + QualitySettings.vSyncCount + ", target frame rate " + Application.targetFrameRate);
            yield return CostStep(tag + "as it is, again", null, null);
        }

        private static IEnumerator RainCost()
        {
            // Each part left out between two runs with all of it, so a PC that slows down or speeds up
            // as the run goes on (heat, other programs) does not read as the cost of a part.
            string[] names = { "without the puddle mirror", "without any of the rain", "without the puddle mirror", "without falling drops", "without water on walls", "without any of the rain" };
            int[] off = { 1, 63, 1, 8, 2, 63 };
            yield return CostStep("rain cost, all of the rain", null, null);
            for (int i = 0; i < off.Length; i++)
            {
                int parts = off[i];
                yield return CostStep("rain cost, " + names[i], delegate { Fx.Weather.WeatherDirector.TestOff = parts; }, delegate { Fx.Weather.WeatherDirector.TestOff = 0; });
                yield return CostStep("rain cost, all of the rain", null, null);
            }
        }

        private static IEnumerator CostStep(string label, Action apply, Action undo)
        {
            if (apply != null) { try { apply(); } catch (Exception e) { Line(label + ": could not be set (" + e.Message + ")"); apply = null; undo = null; } }
            yield return Wait(1f);
            Diagnostics.FrameClock.Begin();
            yield return Wait(3f);
            Line(label + ": " + Diagnostics.FrameClock.End());
            if (undo != null) { try { undo(); } catch (Exception) { } }
        }

        private static IEnumerator ViewInPlace()
        {
            Camera cam = Camera.main;
            if (cam == null) yield break;
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var effects = new List<MonoBehaviour>();
            foreach (MonoBehaviour m in cam.GetComponents<MonoBehaviour>())
            {
                if (m == null || !m.enabled) continue;
                Type t = m.GetType();
                if (t.GetMethod("OnRenderImage", all) == null || t.Namespace != null && t.Namespace.StartsWith("CW.Kex")) continue;
                effects.Add(m);
            }
            if (effects.Count == 0) yield break;
            yield return new WaitForEndOfFrame();
            float[] with = Brightness();
            foreach (MonoBehaviour m in effects) m.enabled = false;
            yield return Wait(0.5f);
            yield return new WaitForEndOfFrame();
            float[] without = Brightness();
            foreach (MonoBehaviour m in effects) if (m != null) m.enabled = true;
            yield return Wait(0.3f);
            if (with == null || without == null) { Line("view with camera effects on against off: no picture could be read"); yield break; }
            double a = 0, b = 0;
            for (int i = 0; i < with.Length; i++) { a += with[i]; b += without[i]; }
            a /= with.Length; b /= with.Length;
            double ab = 0, aa = 0, bb = 0;
            for (int i = 0; i < with.Length; i++)
            {
                double x = with[i] - a, y = without[i] - b;
                ab += x * y; aa += x * x; bb += y * y;
            }
            // A flat picture (looking at a wall or the sky) has no shape to compare.
            if (aa < 1e-4 || bb < 1e-4) { Line("view with camera effects on against off: too flat to compare"); yield break; }
            double alike = ab / Math.Sqrt(aa * bb);
            Line("view with camera effects on against off: " + alike.ToString("0.00", CultureInfo.InvariantCulture) + " alike (1 = same shape)");
            Check("camera effects leave the view in place", alike > 0.6);
        }

        /// <summary>The finished frame's brightness on a 64 by 36 grid; null when it cannot be read.</summary>
        private static float[] Brightness()
        {
            try
            {
                var picture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                picture.ReadPixels(new Rect(0f, 0f, Screen.width, Screen.height), 0, 0);
                picture.Apply();
                Color32[] px = picture.GetPixels32();
                int w = picture.width, h = picture.height;
                UnityEngine.Object.Destroy(picture);
                const int gw = 64, gh = 36;
                var grid = new float[gw * gh];
                for (int gy = 0; gy < gh; gy++)
                    for (int gx = 0; gx < gw; gx++)
                    {
                        int x0 = gx * w / gw, x1 = (gx + 1) * w / gw, y0 = gy * h / gh, y1 = (gy + 1) * h / gh;
                        long sum = 0; int n = 0;
                        for (int y = y0; y < y1; y += 2)
                            for (int x = x0; x < x1; x += 2) { Color32 c = px[y * w + x]; sum += c.r + 2 * c.g + c.b; n++; }
                        grid[gy * gw + gx] = n > 0 ? sum / (float)(n * 4 * 255) : 0f;
                    }
                return grid;
            }
            catch (Exception) { return null; }
        }

        private static IEnumerator EffectProbe()
        {
            Camera cam = Camera.main;
            if (cam == null) yield break;
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            foreach (MonoBehaviour m in cam.GetComponents<MonoBehaviour>())
            {
                if (m == null || !m.enabled) continue;
                Type t = m.GetType();
                if (t.GetMethod("OnRenderImage", all) == null || t.Namespace != null && t.Namespace.StartsWith("CW.Kex")) continue;
                var b = new StringBuilder("  " + t.Name + " draws with:");
                for (Type k = t; k != null && k != typeof(MonoBehaviour); k = k.BaseType)
                    foreach (System.Reflection.FieldInfo f in k.GetFields(all | System.Reflection.BindingFlags.DeclaredOnly))
                    {
                        Shader sh = null;
                        try
                        {
                            object v = f.GetValue(m);
                            if (v is Material && (Material)v != null) sh = ((Material)v).shader;
                            else if (v is Shader) sh = (Shader)v;
                        }
                        catch (Exception) { }
                        if (sh != null) b.Append(" \"" + sh.name + "\"" + (Fx.Dx11.ShaderPack.IsOurs(sh) ? " (pack)" : " (game)"));
                    }
                Line(b.ToString());
                m.enabled = false;
                yield return Wait(0.6f);
                yield return Shot("fx-off-" + t.Name);
                m.enabled = true;
            }
            yield return Wait(0.3f);
        }

        /// <summary>The whole-screen effects on the player's camera, in the order they run; "(off)" marks a disabled one.</summary>
        private static string CameraEffects()
        {
            try
            {
                Camera cam = Camera.main;
                if (cam == null) return "camera effects: no main camera";
                var b = new StringBuilder("camera effects:");
                foreach (MonoBehaviour m in cam.GetComponents<MonoBehaviour>())
                {
                    if (m == null) continue;
                    Type t = m.GetType();
                    if (t.GetMethod("OnRenderImage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic) == null) continue;
                    b.Append(' ').Append(t.Name).Append(m.enabled ? string.Empty : "(off)");
                }
                return b.ToString();
            }
            catch (Exception e) { return "camera effects: " + e.GetType().Name; }
        }

        private static IEnumerator EffectsTour()
        {
            Step("effects tour");
            if (!MatchRunning()) yield break;
            BotsLink.Console("botstop");
            KexConfig.Weather.Value = "clear";
            KexConfig.Hdr.Value = false;
            KexConfig.PhysXEffects.Value = 0;
            yield return Alive();
            yield return Wait(1f);
            yield return Shot("10-plain");
            if (Fx.Dx11.ShaderPack.Active)
            {
                Line("Direct3D 11: " + Fx.Dx11.ShaderPack.Describe());
                Check("the engine accepted every Direct3D 11 shader of the pack", Fx.Dx11.ShaderPack.Refused.Count == 0);
            }
            if (Do("views")) yield return ViewTour("20-view", 6);
            Line("smooth hosting " + (KexConfig.SmoothHosting.Value ? "on" : "off") + ": own view sent " + OwnSendRate() + " times a second, shown " + CVars.p_interpolateTime.ToString("F3") + " s late");

            KexConfig.Hdr.Value = true;
            KexConfig.HdrMuzzleFlash.Value = true;
            KexConfig.HdrSunGlow.Value = true;
            yield return Wait(4f);
            Check("HDR rendering runs", Fx.Hdr.HdrPipeline.Active);
            if (Fx.Hdr.GameBloom.Count > 0) Check("the game's bloom lays its glow over the HDR picture with CW Kex's blend (" + Fx.Hdr.GameBloom.Count + " held)", Fx.Hdr.GameBloom.OwnBlend);
            yield return Shot("11-hdr");
            if (Do("views")) yield return ViewTour("21-hdr-view", 6);

            if (Fx.Dx11.ShaderPack.OnDirect3D11 && Do("display"))
            {
                // HDR on the display. The test cannot see an HDR screen, so it checks that frames reach
                // the 16-bit swap chain and photographs the frame it sends, with paper white as white.
                KexConfig.HdrDisplay.Value = 1;
                Fx.Hdr.HdrOutput.TestNits = new[] { 200, 1000, 200 };
                yield return Wait(3f);
                int sent = Fx.Hdr.HdrOutput.Presented();
                yield return Wait(2f);
                sent = Fx.Hdr.HdrOutput.Presented() - sent;
                Line("HDR output: " + Fx.Hdr.HdrOutput.Describe());
                Line(GuiProbe.Describe());
                Check("the HDR frame reaches its own swap chain (" + sent + " frames in 2 s)", Fx.Hdr.HdrOutput.Active && sent > 20);
                yield return Alive();
                yield return Shot("22-hdr-display-engine-picture");
                Fx.Hdr.HdrOutput.Preview = 1;
                yield return Wait(0.3f);
                yield return Shot("23-hdr-display-frame");
                Fx.Hdr.HdrOutput.Preview = 0;
                yield return ViewTour("24-hdr-display-view", 6, true);
            }

            if (Do("storm"))
            {
            KexConfig.Weather.Value = "storm";
            KexConfig.ScreenDrops.Value = true;
            KexConfig.WetSurfaces.Value = true;
            KexConfig.PuddleReflections.Value = true;
            KexConfig.RainQuality.Value = 2;
            yield return Wait(10f);
            yield return Alive();
            Check("rain is falling (" + Fx.Weather.WeatherDirector.Amount.ToString("F2") + ", open sky " + Fx.Weather.WeatherDirector.OpenSky.ToString("F2") + ")", Fx.Weather.WeatherDirector.Amount > 0.9f);
            Line("frame rate " + (1f / Mathf.Max(0.0001f, Time.smoothDeltaTime)).ToString("F0") + ", above the player: " + Overhead());
            Line("rain on the gun: " + Fx.Weather.WeatherDirector.GunRainReport);
            yield return Shot("12-storm");
            yield return Wait(_only != null ? 5f : 14f);
            yield return Alive();
            Line("rain on the gun: " + Fx.Weather.WeatherDirector.GunRainReport);
            Line("wet world: " + Fx.Weather.WeatherDirector.WorldReport);
            Line("puddles near: " + Fx.Weather.WeatherDirector.NearestPuddles);
            Line("puddle mirror: " + Fx.Weather.WeatherDirector.MirrorReport);
            Line("walls: " + Fx.Weather.WeatherDirector.WallReport);
            yield return Shot("13-storm-wet");
            // The drops on the gun, close. The spawn is often under a roof, where none reach the gun:
            // there the test lets them land anyway, since the picture is of how they are drawn.
            bool roofed = Fx.Weather.WeatherDirector.OpenSky < 0.5f;
            Fx.Weather.WeatherDirector.GunUnderOpenSky = roofed;
            if (roofed) Line("under a roof: drops are let onto the gun for the next pictures");
            yield return Wait(3f);
            Check("drops sit on the gun (" + Fx.Weather.WeatherDirector.GunRainReport + ")", Fx.Weather.WeatherDirector.GunBeads > 0);
            Line("drops drawn: " + Fx.Weather.WeatherDirector.GunRainDraw);
            yield return Shot("12b-gun-rain");
            yield return FrameClip.Record(Path.Combine(_dir, "clip-gun-rain.rgb"), 4f, 20f, null);
            Line(FrameClip.Last);
            // The same drops big and red: behind what covers them, then on top of everything.
            Fx.Weather.GunRain.Probe = 1;
            yield return Wait(0.5f);
            Line("drops drawn (big, red): " + Fx.Weather.WeatherDirector.GunRainDraw);
            yield return Shot("12c-gun-rain-probe");
            Fx.Weather.GunRain.Probe = 2;
            yield return Wait(0.5f);
            yield return Shot("12d-gun-rain-probe-on-top");
            Fx.Weather.GunRain.Probe = 0;
            Fx.Weather.WeatherDirector.GunUnderOpenSky = false;
            // The ground ahead: puddles, drips off edges, splashes, filmed with the view tipped down.
            yield return LookDown(22f);
            yield return Wait(2f);
            yield return Shot("13b-storm-ground");
            yield return FrameClip.Record(Path.Combine(_dir, "clip-storm.rgb"), 5f, 20f, null);
            Line(FrameClip.Last);
            Line("wet world after a look around: " + Fx.Weather.WeatherDirector.WorldReport);
            Line("puddle mirror: " + Fx.Weather.WeatherDirector.MirrorReport);
            Line("walls: " + Fx.Weather.WeatherDirector.WallReport);
            Line("puddles near: " + Fx.Weather.WeatherDirector.NearestPuddles);
            // Where the puddles and the water on the walls are: red, behind what covers them, then on top of everything.
            yield return Picture("13e-puddle-mirror-picture", Fx.Weather.WeatherDirector.MirrorPicture);
            Fx.Weather.RainWorld.Probe = 1;
            Fx.Weather.WallWater.Probe = 1;
            yield return Wait(0.5f);
            yield return Shot("13c-puddles-walls-probe");
            Fx.Weather.RainWorld.Probe = 2;
            Fx.Weather.WallWater.Probe = 2;
            yield return Wait(0.5f);
            yield return Shot("13d-puddles-walls-probe-on-top");
            Fx.Weather.RainWorld.Probe = 0;
            Fx.Weather.WallWater.Probe = 0;
            Line("walls: " + Fx.Weather.WeatherDirector.WallReport);
            // What each part of the rain costs, looking at the wet ground: one part left out at a time.
            yield return RainCost();
            yield return LookDown(-22f);

            KexConfig.PhysXEffects.Value = 2;
            yield return Wait(0.5f);
            Camera cam = Camera.main;
            RaycastHit hit;
            if (cam != null && Fx.FxHost.MapRay(cam.transform.position, (cam.transform.forward + Vector3.down * 0.25f).normalized, 40f, out hit))
            {
                for (int i = 0; i < 6; i++) Fx.FxHost.OnImpact(hit.point + UnityEngine.Random.insideUnitSphere * 0.3f, hit.normal);
                Fx.FxHost.OnExplosion(hit.point + hit.normal * 0.2f, 5f);
                Fx.FxHost.OnGunshot(cam.transform.position + cam.transform.forward * 1.2f, cam.transform.forward, false, false);
                yield return Wait(0.25f);
                yield return Shot("14-debris-and-blast");
            }
            else Line("debris: nothing solid in front of the camera to hit");
            }

            if (Do("sound"))
            {
            // The game pauses its sound while its window is not the one in use. For this check the
            // sound engine runs, at no volume, so nothing is heard over the player's own work.
            bool wasPaused = AudioListener.pause;
            float wasVolume = AudioListener.volume;
            AudioListener.volume = 0f;
            AudioListener.pause = false;
            KexConfig.SteamAudio.Value = true;
            // A sound of the test's own, silent, with a counter on it: tells a sound engine that is
            // standing still from a reverb that is not being fed.
            var probeObject = new GameObject("CW Kex self-test sound probe");
            var probeSource = probeObject.AddComponent<AudioSource>();
            probeSource.clip = AudioClip.Create("silence", 4410, 1, 44100, false, false);
            probeSource.loop = true;
            probeSource.volume = 0f;
            var probe = probeObject.AddComponent<SoundProbe>();
            Fx.Audio.Loudness.Leave(probeSource);
            probeSource.Play();
            double clock = AudioSettings.dspTime;
            yield return Wait(12f);
            double ran = AudioSettings.dspTime - clock;
            int probeBlocks = probe.Blocks;
            UnityEngine.Object.Destroy(probeObject);
            AudioListener.pause = wasPaused;
            AudioListener.volume = wasVolume;
            Line("reverb: " + Fx.Audio.Reverb.Status);
            Line(Fx.Audio.Loudness.Report());
            Line("reverb: " + Fx.Audio.Reverb.Describe() + "; sound clock ran " + ran.ToString("F1") + " s of 12, the test's own sound got " + probeBlocks + " blocks"
                 + ", output " + AudioSettings.outputSampleRate + " Hz, " + AudioSettings.driverCaps + ", was paused " + wasPaused + ", volume " + wasVolume.ToString("F2"));
            bool ringing = Fx.Audio.Reverb.Status != null && Fx.Audio.Reverb.Status.IndexOf("ring", StringComparison.Ordinal) >= 0;
            if (!ringing && ran < 1.0 && probeBlocks == 0)
                Line("SKIP Steam Audio reverb: the game's sound engine stands still while its window is hidden, so this can only be checked with the game in front");
            else
                Check("Steam Audio reverb started", ringing);
            KexConfig.SteamAudio.Value = false;
            }

            if (BotsLink.Available && Do("split"))
            {
                BotsLink.Console("split 2");
                yield return Wait(6f);
                yield return Shot("15-split-two");
                if (Fx.Hdr.HdrOutput.Active)
                {
                    Fx.Hdr.HdrOutput.Preview = 2;
                    yield return Wait(0.3f);
                    yield return Shot("15b-split-two-hdr-frame-marked");
                    Fx.Hdr.HdrOutput.Preview = 0;
                }
                BotsLink.Console("split 4");
                yield return Wait(6f);
                yield return Shot("16-split-four");
                BotsLink.Console("split 1");
                yield return Wait(2f);
            }

            string failed = Fx.FxHost.FailureSummary;
            Check("no effect threw an error" + (failed.Length > 0 ? " (" + failed + ")" : string.Empty), failed.Length == 0);
            KexConfig.Weather.Value = "clear";
            KexConfig.Hdr.Value = false;
            KexConfig.PhysXEffects.Value = 0;
            BotsLink.Console("botstart");
            yield return Wait(1f);
        }

        /// <summary>
        /// The same fixed views of the map on every run, whatever the player's soldier is doing: the
        /// main camera is put at spawn points (sorted, so the order never changes) for the length of
        /// a picture. Two runs on different renderers can then be laid side by side, and the frame
        /// rate of each view is a like-for-like number.
        /// </summary>
        private static IEnumerator ViewTour(string name, int views, bool hdrFrame = false)
        {
            Camera cam = Camera.main;
            var points = new List<SpawnPoint>();
            foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(typeof(SpawnPoint))) points.Add((SpawnPoint)o);
            if (cam == null || points.Count == 0)
            {
                Line("view tour skipped: " + (cam == null ? "no main camera" : "the map has no spawn points"));
                yield break;
            }
            points.Sort(delegate(SpawnPoint a, SpawnPoint b)
            {
                Vector3 p = a.transform.position, q = b.transform.position;
                int c = p.x.CompareTo(q.x);
                if (c == 0) c = p.z.CompareTo(q.z);
                return c != 0 ? c : p.y.CompareTo(q.y);
            });
            Vector3 middle = Vector3.zero;
            foreach (SpawnPoint sp in points) middle += sp.transform.position;
            middle /= points.Count;
            Vector3 toSun = Vector3.up;
            float brightest = 0f;
            foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(typeof(Light)))
            {
                var l = (Light)o;
                if (l.type != LightType.Directional || !l.enabled || l.intensity <= brightest) continue;
                brightest = l.intensity;
                toSun = -l.transform.forward;
            }

            var view = cam.gameObject.AddComponent<TourView>();
            for (int i = 0; i < views && MatchRunning(); i++)
            {
                Transform at = points[i * points.Count / views].transform;
                Vector3 eye = at.position + Vector3.up * 1.7f;
                Vector3 flat = middle - eye;
                flat.y = 0f;
                Vector3 look;
                if (i == views - 1) look = (toSun + Vector3.down * 0.15f).normalized;       // the sky, sun in view
                else if (i % 2 == 0 && flat.sqrMagnitude > 4f) look = flat.normalized;      // across the map
                else look = at.forward;                                                      // the way a spawning player faces
                view.Position = eye;
                view.Rotation = Quaternion.LookRotation(look, Vector3.up);
                view.On = true;
                yield return Wait(1.5f);
                Diagnostics.FrameClock.Begin();
                yield return Wait(3f);
                Line(name + "-" + (i + 1) + " from " + eye.ToString("F1") + " looking " + look.ToString("F2") + ": " + Diagnostics.FrameClock.End());
                yield return Shot(name + "-" + (i + 1));
                if (name == "20-view" && (i == 2 || i == 3) && Array.IndexOf(Environment.GetCommandLineArgs(), "-kexcost") >= 0) yield return CostProbe(cam, i + 1);
                string exposure = Fx.Hdr.HdrCamera.ExposureState(cam);
                if (exposure != null) Line("  " + exposure);
                if (hdrFrame && (i == 0 || i == views - 1))
                {
                    // The frame sent to the display; what is brighter than paper white is tinted magenta.
                    Fx.Hdr.HdrOutput.Preview = 2;
                    yield return Wait(0.3f);
                    yield return Shot(name + "-" + (i + 1) + "-frame-marked");
                    Fx.Hdr.HdrOutput.Preview = 0;
                }
            }
            view.On = false;
            yield return null;
            UnityEngine.Object.Destroy(view);
        }

        /// <summary>Tips the local player's view down by <paramref name="degrees"/> (negative: up), as the mouse would.</summary>
        private static IEnumerator LookDown(float degrees)
        {
            ClientNetPlayer me = Peer.ClientGame != null ? Peer.ClientGame.LocalPlayer : null;
            var mover = me != null ? me.Controller as ClientMoveController : null;
            if (mover != null && mover.state != null) mover.state.euler.x = Mathf.Clamp(mover.state.euler.x + degrees, 180f, 360f);
            yield return null;
        }

        /// <summary>
        /// Half a minute of the match with the bots playing, recorded for the harness: the mix the player would
        /// hear (<c>mix.wav</c> and its cue sheet, heard by nobody: see MixTap), where the view and every player
        /// stood each frame (<c>motion.csv</c>, with notes on when the clip ended and the soldier died or came
        /// back) and a clip of the first six seconds (<c>clip-record.rgb</c>). Nobody is at the keys of a hidden
        /// run, so the soldier is played the simplest way a person could: running forward while the view turns
        /// at a steady rate (a wide circle), and back in as soon as they die. On the cloud side
        /// <c>test/sound.py</c> listens to the mix and <c>tests/harness/cw_motion.py</c> looks at how evenly
        /// things move.
        /// </summary>
        private static IEnumerator RecordTour()
        {
            const float seconds = 30f;
            const float turnRate = 30f; // degrees a second, a steady hand on the mouse
            Step("record " + seconds + " s");
            BotsLink.Console("botstart");
            yield return Alive();
            yield return Wait(3f);
            bool wasPaused = AudioListener.pause;
            AudioListener.pause = false; // the game pauses its sound while its window is not the one in use
            double clock = AudioSettings.dspTime;
            Diagnostics.MixTap.Begin(seconds + 3f);
            Diagnostics.MotionLog.Begin();
            float start = Time.realtimeSinceStartup, nextSpawn = 0f, ran = 0f;
            bool alive = LocalAlive();
            int deaths = 0, spawns = 0;
            Vector3 was = Feet();
            Action<float> each = t =>
            {
                Diagnostics.MixTap.Follow();
                Diagnostics.MotionLog.Frame();
                bool now = LocalAlive();
                if (now != alive)
                {
                    if (now) spawns++;
                    else deaths++;
                    Diagnostics.MotionLog.Note(now ? "spawned" : "died");
                    alive = now;
                }
                if (now)
                {
                    ScriptedKeys.Hold((int)UKeyCode.up, 0.5f);
                    Turn(turnRate * Time.deltaTime);
                    Vector3 feet = Feet();
                    float step = Vector3.Distance(feet, was);
                    if (step < 2f) ran += step; // a spawn is not running
                    was = feet;
                }
                else
                {
                    ScriptedKeys.Hold(0, 0f);
                    if (Time.realtimeSinceStartup >= nextSpawn)
                    {
                        nextSpawn = Time.realtimeSinceStartup + 1.5f;
                        TrySpawn();
                    }
                }
            };
            yield return FrameClip.Record(Path.Combine(_dir, "clip-record.rgb"), 6f, 24f, each);
            Diagnostics.MotionLog.Note("clip ended");
            Line(FrameClip.Last);
            while (Time.realtimeSinceStartup - start < seconds && !_finished)
            {
                yield return new WaitForEndOfFrame();
                each(0f);
            }
            ScriptedKeys.Hold(0, 0f);
            double heard = AudioSettings.dspTime - clock;
            float took = Time.realtimeSinceStartup - start;
            Line(Diagnostics.MixTap.End(Path.Combine(_dir, "mix.wav")) + "; the sound clock ran " + heard.ToString("F1") + " s of " + took.ToString("F1"));
            Line(Diagnostics.MotionLog.End(Path.Combine(_dir, "motion.csv")));
            Line("players in match while recording: " + RealPlayers());
            Check("the soldier ran forward turning " + turnRate + " deg a second: " + ran.ToString("F0") + " m, died " + deaths + " times, came back " + spawns + " times",
                  ran > 10f);
            AudioListener.pause = wasPaused;
        }

        private static int _couchScreenW, _couchScreenH;

        /// <summary>From the main menu: split screen for two, player two's copy started and in its menu.</summary>
        /// <summary>
        /// Settings, CW KEX, PLAYERS: CHANGE is pressed as a player would, the page listens for a
        /// keyboard and mouse for a while (the game must keep running), and DONE ends it. A hidden run
        /// has no hands at the keyboard, so no key or click reaches the page: it is the start and the
        /// listening that are checked here.
        /// </summary>
        private static IEnumerator PlayersPage()
        {
            Step("players page");
            KexConfig.CouchPlayers.Value = 2;
            EventFactory.Call("ShowSettings", null);
            yield return Wait(1.2f);
            var settings = Forms.Get(typeof(SettingsGUI)) as SettingsGUI;
            if (!Check("settings window opens", settings != null && settings.Visible)) yield break;
            settings.settingsState = SettingsState.GAME;
            Settings.KexSettingsPage.ShowGroup(Settings.KexSettingsPage.PlayersGroupIndex);
            yield return Wait(0.8f);
            yield return Shot("03x-players-page");
            Settings.KexSettingsPage.TestPressChange = true;
            yield return Wait(1f);
            Check("CHANGE on the Players page listens for player two's keyboard and mouse",
                  Settings.KexSettingsPage.Listening && Couch.CouchRaw.Running);
            int frames = Time.frameCount;
            yield return Wait(8f);
            yield return Shot("03y-players-listening");
            Check("the game keeps running while the page listens (" + (Time.frameCount - frames) + " frames in 8 s)",
                  Time.frameCount - frames > 40 && Settings.KexSettingsPage.Listening && !Settings.KexSettingsPage.Broken);
            Settings.KexSettingsPage.TestPressChange = true;
            yield return Wait(1f);
            Check("DONE stops listening and reading the keyboards and mice", !Settings.KexSettingsPage.Listening && !Couch.CouchRaw.Running);
            // Twice more in a row, as an impatient player would.
            for (int i = 0; i < 2; i++)
            {
                Settings.KexSettingsPage.TestPressChange = true;
                yield return Wait(1.5f);
                Settings.KexSettingsPage.TestPressChange = true;
                yield return Wait(1f);
            }
            Check("CHANGE and DONE again, twice: still running, nothing left listening",
                  !Settings.KexSettingsPage.Listening && !Couch.CouchRaw.Running && !Settings.KexSettingsPage.Broken);
            Settings.KexSettingsPage.Open = false;
            EventFactory.Call("HideSettings", null);
            yield return Wait(0.8f);
        }

        private static IEnumerator CouchStart()
        {
            yield return PlayersPage();
            Step("split screen start");
            _couchScreenW = Screen.width;
            _couchScreenH = Screen.height;
            KexConfig.CouchPlayers.Value = 2;
            string problem = Couch.Host.Start();
            if (!Check("split screen starts" + (problem == null ? string.Empty : " (" + problem + ")"), problem == null)) yield break;
            float until = Time.realtimeSinceStartup + 240f;
            while (Couch.Host.StageOf(2) != "menu" && Couch.Host.Running && Time.realtimeSinceStartup < until) yield return Wait(1f);
            Line("player two's copy: " + Couch.Host.StageOf(2) + " as " + Couch.Host.NickOf(2) + "; player one's part " + Screen.width + "x" + Screen.height);
            Check("player two's copy signed in and is in its main menu", Couch.Host.StageOf(2) == "menu");
            yield return Shot("03z-split-menu");
        }

        /// <summary>In the match: player two's copy joins it, then runs and turns on its own made-up keyboard and mouse.</summary>
        private static IEnumerator CouchTour()
        {
            Step("split screen match");
            if (!Couch.Host.Running) { Check("split screen still running in the match", false); yield break; }
            float until = Time.realtimeSinceStartup + 150f;
            while (Couch.Host.StageOf(2) != "match" && Time.realtimeSinceStartup < until) yield return Wait(1f);
            if (!Check("player two's copy joined the match (" + Couch.Host.StageOf(2) + ")", Couch.Host.StageOf(2) == "match")) yield break;
            string nick = Couch.Host.NickOf(2);
            bool listed = false;
            until = Time.realtimeSinceStartup + 30f;
            while (!listed && Time.realtimeSinceStartup < until)
            {
                foreach (var p in Peer.ClientGame.AllPlayers)
                    if (p != null && p.playerInfo != null && p.playerInfo.Nick == nick) listed = true;
                if (!listed) yield return Wait(1f);
            }
            Check("player two (" + nick + ") is in player one's list of players", listed);

            string report = Path.Combine(_dir, "seat2.txt");
            until = Time.realtimeSinceStartup + 90f;
            while (!File.Exists(report) && Time.realtimeSinceStartup < until) yield return Wait(1f);
            yield return Shot("09-split-in-match");
            Couch.CouchLink seat = Couch.CouchLink.Read(report);
            if (Check("player two's copy reported its run", seat != null))
            {
                foreach (string line in File.ReadAllLines(report)) if (line != "end=1") Line("  seat 2: " + line);
                Check("player two's soldier ran on its own keyboard: " + seat["moved"] + " m", seat.Float("moved", 0f) > 3f);
                Check("player two's view turned with its own mouse: " + seat["turned"] + " degrees", Mathf.Abs(seat.Float("turned", 0f)) > 20f);
                if (GunGame.GunGameServer.Active)
                    Check("player two's gun game level shows on its own screen (" + seat["gungame"] + ")", seat.Int("gungame", -1) >= 0);
            }

            Step("split screen end");
            Couch.Host.End("self-test");
            until = Time.realtimeSinceStartup + 20f;
            while (Couch.Host.Running && Time.realtimeSinceStartup < until) yield return Wait(0.5f);
            Check("split screen ended and player two's copy closed", !Couch.Host.Running);
            yield return Wait(2f);
            Check("player one's window back to " + _couchScreenW + "x" + _couchScreenH + " (now " + Screen.width + "x" + Screen.height + ")",
                  Screen.width == _couchScreenW && Screen.height == _couchScreenH);
        }

        /// <summary>Where the local soldier's body is (zero without one).</summary>
        private static Vector3 Feet()
        {
            ClientNetPlayer me = Peer.ClientGame != null ? Peer.ClientGame.LocalPlayer : null;
            return me != null && me.PlayerTransform != null ? me.PlayerTransform.position : Vector3.zero;
        }

        /// <summary>Turns the local soldier's view <paramref name="degrees"/> to the right, as the mouse would.</summary>
        private static void Turn(float degrees)
        {
            ClientNetPlayer me = Peer.ClientGame != null ? Peer.ClientGame.LocalPlayer : null;
            var mover = me != null ? me.Controller as ClientMoveController : null;
            if (mover != null && mover.state != null) mover.state.euler.y = Mathf.Repeat(mover.state.euler.y + degrees, 360f);
        }

        /// <summary>
        /// The feel of 1.7, each filmed: a hard landing and a small one (the view sinks and comes
        /// back), then a burst with Tarkov-style recoil (the view climbs, wanders and settles back).
        /// The shots are the game's own per-shot recoil step, without bullets.
        /// </summary>
        private static IEnumerator FeelTour()
        {
            Step("feel");
            if (!MatchRunning()) yield break;
            BotsLink.Console("botstop");
            yield return Alive();
            yield return Wait(1f);

            float bobBefore = KexConfig.JumpBob.Value;
            KexConfig.JumpBob.Value = 1f;
            float deepest = 0f;
            bool hard = false, soft = false;
            yield return FrameClip.Record(Path.Combine(_dir, "clip-landing-bob.rgb"), 3f, 24f, t =>
            {
                if (!hard && t >= 0.4f) { hard = true; Movement.JumpBob.Land(9f); }
                if (!soft && t >= 1.8f) { soft = true; Movement.JumpBob.Land(4.5f); }
                deepest = Mathf.Min(deepest, Movement.JumpBob.Dip);
            });
            Line(FrameClip.Last);
            Check("a hard landing sinks the view and it comes back (deepest " + (deepest * 100f).ToString("F1") + " cm, now " + (Movement.JumpBob.Dip * 100f).ToString("F1") + " cm)",
                  deepest < -0.03f && Mathf.Abs(Movement.JumpBob.Dip) < 0.005f);
            KexConfig.JumpBob.Value = bobBefore;

            ClientNetPlayer me = Peer.ClientGame.LocalPlayer;
            BaseWeapon gun = me != null && me.Ammo != null ? me.Ammo.CurrentWeapon : null;
            if (gun == null || gun.weaponNature == WeaponNature.knife || gun.weaponNature == WeaponNature.grenade)
            {
                Line("recoil: no gun in hand");
                yield break;
            }
            bool recoilBefore = KexConfig.TarkovRecoil.Value;
            KexConfig.TarkovRecoil.Value = true;
            float next = 0.5f, highest = 0f, spreadBefore = gun.currentAccuracy, spreadMost = spreadBefore;
            int shots = 0;
            yield return FrameClip.Record(Path.Combine(_dir, "clip-tarkov-recoil.rgb"), 4f, 24f, t =>
            {
                while (t >= next && t < 2f)
                {
                    gun.AddAccuracy();
                    shots++;
                    next += 60f / 650f;
                }
                highest = Mathf.Max(highest, Movement.TarkovRecoil.Climb);
                spreadMost = Mathf.Max(spreadMost, gun.currentAccuracy);
            });
            Line(FrameClip.Last);
            Check("Tarkov recoil: " + shots + " shots climbed the gun " + highest.ToString("F1") + " deg and it settled back (" + Movement.TarkovRecoil.Climb.ToString("F2") + " deg left)",
                  shots > 10 && highest > 1f && Mathf.Abs(Movement.TarkovRecoil.Climb) < 0.3f);
            Line("Tarkov recoil: spread grew at most " + (spreadMost - spreadBefore).ToString("F2") + " over the burst (a quarter of the game's own growth), " + gun.currentAccuracy.ToString("F2") + " after");
            KexConfig.TarkovRecoil.Value = recoilBefore;
            BotsLink.Console("botstart");
        }

        /// <summary>Respawns the player if they died, so the next picture is of the match and not of the respawn screen.</summary>
        private static IEnumerator Alive()
        {
            float until = Time.realtimeSinceStartup + 20f;
            while (MatchRunning() && !LocalAlive() && Time.realtimeSinceStartup < until)
            {
                TrySpawn();
                yield return Wait(2f);
            }
        }

        private static string Overhead()
        {
            Camera cam = Camera.main;
            if (cam == null) return "no camera";
            RaycastHit hit;
            return Fx.FxHost.MapRay(cam.transform.position, Vector3.up, 40f, out hit)
                ? hit.collider.name + " at " + hit.distance.ToString("F1") + " m (layer " + LayerMask.LayerToName(hit.collider.gameObject.layer) + ")"
                : "open sky";
        }

        private static string OwnSendRate()
        {
            try
            {
                int me = Peer.ClientGame.LocalPlayer.ID;
                foreach (var p in Peer.ServerGame.serverNetPlayers)
                    if (p != null && p.ID == me && p.myView != null) return p.myView.cached_sendRate.ToString("F0");
            }
            catch (Exception) { /* reported as unknown */ }
            return "?";
        }

        /// <summary>
        /// Runs <c>BepInEx\config\kex-selftest-extra.txt</c> if it exists, one step per line:
        /// <c>console &lt;line&gt;</c>, <c>wait &lt;seconds&gt;</c>, <c>shot &lt;name&gt;</c>, <c>players</c>, <c>log &lt;text&gt;</c>.
        /// Lines starting with # are comments. The file is kept so the steps run every time.
        /// </summary>
        private static IEnumerator ExtraSteps()
        {
            string path = Path.Combine(Paths.ConfigPath, "kex-selftest-extra.txt");
            if (!File.Exists(path)) yield break;
            string[] lines;
            try { lines = File.ReadAllLines(path); }
            catch (IOException e)
            {
                Line("extra steps not read: " + e.Message);
                yield break;
            }

            Line("extra steps from kex-selftest-extra.txt");
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int cut = line.IndexOf(' ');
                string verb = (cut < 0 ? line : line.Substring(0, cut)).ToLowerInvariant();
                string arg = cut < 0 ? string.Empty : line.Substring(cut + 1).Trim();
                if (!Main.IsGameLoaded && verb != "log")
                {
                    Line("extra: match ended, stopping");
                    yield break;
                }
                Step("extra: " + line);

                switch (verb)
                {
                    case "console":
                        Line("extra: console " + arg);
                        BotsLink.Console(arg);
                        break;
                    case "wait":
                        float seconds;
                        if (!float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds)) seconds = 1f;
                        seconds = Mathf.Clamp(seconds, 0f, 300f);
                        Line("extra: wait " + seconds + " s");
                        yield return Wait(seconds);
                        break;
                    case "shot":
                        yield return Shot("extra-" + SafeName(arg));
                        break;
                    case "players":
                        Players();
                        break;
                    case "log":
                        Line("extra: " + arg);
                        break;
                    default:
                        Line("extra: unknown step '" + line + "'");
                        break;
                }
            }
        }

        // ---------------------------------------------------------------- guards

        /// <summary>
        /// Runs a coroutine one step at a time: nested enumerators run inline (Unity 4 does not
        /// run a yielded IEnumerator by itself) and an exception fails the step and ends the run.
        /// </summary>
        private static IEnumerator Guarded(IEnumerator root)
        {
            var stack = new Stack<IEnumerator>();
            stack.Push(root);
            while (stack.Count > 0 && !_finished)
            {
                IEnumerator top = stack.Peek();
                object current = null;
                bool moved;
                try
                {
                    moved = top.MoveNext();
                    if (moved) current = top.Current;
                }
                catch (Exception e)
                {
                    Check("step \"" + _step + "\" ran without an exception", false);
                    Line(e.ToString());
                    Finish();
                    yield break;
                }
                if (!moved)
                {
                    stack.Pop();
                    continue;
                }
                var nested = current as IEnumerator;
                if (nested != null) stack.Push(nested);
                else yield return current;
            }
        }

        /// <summary>Waits in real time, so a paused or slowed game clock cannot stall the run.</summary>
        private static IEnumerator Wait(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end && !_finished) yield return null;
        }

        private static void Step(string name)
        {
            _step = name;
            _stepSince = Time.realtimeSinceStartup;
        }

        /// <summary>Background watcher: notes a frozen game loop, and ends the process if it stays frozen.</summary>
        private static void Watch()
        {
            int lastFrame = -1;
            int frozenFor = 0;
            while (!_finished)
            {
                Thread.Sleep(30000);
                if (_finished) return;
                int frame = _frame;
                if (frame == lastFrame) frozenFor += 30;
                else frozenFor = 0;
                lastFrame = frame;
                if (frozenFor == 60) Line("watcher: game loop frozen for 60 s at step \"" + _step + "\" (frame " + frame + ")");
                if (frozenFor >= FrozenKillSeconds)
                {
                    Line("FAIL game loop frozen for " + frozenFor + " s at step \"" + _step + "\"; ending the game process");
                    try { Process.GetCurrentProcess().Kill(); }
                    catch (Exception e) { Line("watcher: could not end the process: " + e.Message); }
                    return;
                }
            }
        }

        // ---------------------------------------------------------------- game helpers

        private static bool MenuReady()
        {
            try
            {
                return Main.UserInfo != null && Globals.I != null && Globals.I.maps != null && Globals.I.maps.Length > 0
                       && MainGUI.Instance != null && !Main.IsGameLoaded && Peer.ClientGame == null;
            }
            catch { return false; }
        }

        private static string LoadState()
        {
            try
            {
                var loader = SingletoneForm<Loader>.Instance;
                return "loader " + (loader == null ? "missing" : "loaded=" + loader.IsGameLoaded + ", progress=" + Loader.Progress("GameData").ToString("0.00"))
                       + ", server game " + (Peer.ServerGame != null ? "up" : "none")
                       + ", client game " + (Peer.ClientGame != null ? "up" : "none")
                       + ", frame " + Time.frameCount;
            }
            catch (Exception e) { return "unknown (" + e.GetType().Name + ")"; }
        }

        /// <summary>
        /// What the Sign In popup's button does, with the e-mail the game remembered. With a saved
        /// password the stored hash goes along; without one the field is empty, exactly as when you
        /// press Sign In with it empty. The local CW.Server keys accounts by e-mail and leaves the
        /// stored password alone when an empty one arrives, so this opens the same profile.
        /// Nothing is typed into the game and no password is read out.
        /// </summary>
        private static void SignIn()
        {
            bool saved = Main.SavePass && Main.PassHashed;
            if (!saved)
            {
                Main.StandalonePass = string.Empty;
                Main.PassHashed = false;
            }
            Login login = SingletoneComponent<Main>.Instance.GetComponentInChildren<Login>();
            Main.AddDatabaseRequestCallBack<StandaloneLoginRequest>(delegate
            {
                Main.StandalonePass = string.Empty;
                if (login != null) login.SuccessAction();
                Main.StandaloneLogined = true;
                EventFactory.Call("HidePopup", new Popup(WindowsID.Invite, Language.StandaloneLoginCaption, string.Empty, PopupState.StandaloneLogin, false, true, "ExitGame", string.Empty));
                EventFactory.Call("StartSplash");
                Line("signed in");
            }, delegate
            {
                if (login != null) login.FailedAction();
                Line("sign in refused by the server");
            }, Main.StandaloneMail, Main.StandalonePass);
            Line("signing in with the remembered e-mail" + (saved ? " and saved password" : ""));
        }

        private static string SuitState()
        {
            try
            {
                var suits = MasteringSuitsInfo.Instance.Suits;
                int index = MainGUI.Instance != null ? MainGUI.Instance.CurrentSuitIndex : -1;
                return (suits == null ? "not loaded" : suits.Count + " loaded") + ", current suit " + index;
            }
            catch (Exception e) { return "unknown (" + e.GetType().Name + ")"; }
        }

        /// <summary>
        /// After sign-in the title screen waits over the menu for START; do what that button does.
        /// </summary>
        private static void PressStart()
        {
            if (!LoadProfile.splashScreenOn) return;
            LoadProfile.splashScreenOn = false;
            if (SplashGUI.I != null)
            {
                SplashGUI.I.Hide(0.35f);
                SplashGUI.I.buttonA.Hide(0.5f, 0f);
            }
            Line("title screen: START pressed");
        }

        /// <summary>Open-air maps first, so the weather has a sky to fall from.</summary>
        private static readonly string[] Outdoors = { "lake", "lighthouse", "old_sawmill2", "old_sawmill", "bridge", "evac", "evac2", "carpound", "site", "interchange", "interchange_dm" };

        private static bool HasMode(Map map, int mode)
        {
            foreach (var m in map.Modes)
                if ((int)m == mode) return true;
            return false;
        }

        private static bool HasDeathmatch(Map map) => HasMode(map, (int)GameMode.Deathmatch);

        /// <summary>-kexmap=&lt;name&gt; on the command line, letters and digits only ("oldsawmill2"); null without it.</summary>
        private static string AskedMap()
        {
            string asked = null;
            foreach (string a in Environment.GetCommandLineArgs())
                if (a.StartsWith("-kexmap=", StringComparison.OrdinalIgnoreCase)) asked = Plain(a.Substring(8));
            return asked;
        }

        private static string Plain(string name)
        {
            var b = new StringBuilder();
            foreach (char c in name.ToLowerInvariant()) if (char.IsLetterOrDigit(c)) b.Append(c);
            return b.ToString();
        }

        /// <summary>
        /// -kexowner=&lt;e-mail&gt;: the PC's own account, when the PC's remembered sign-in is not it (an
        /// older build let a split-screen player's copy leave its own account there). The sign-in then
        /// keeps the password, as the owner's own sign-in had it.
        /// </summary>
        private static void OwnerSignIn()
        {
            string owner = null;
            foreach (string a in Environment.GetCommandLineArgs())
                if (a.StartsWith("-kexowner=", StringComparison.OrdinalIgnoreCase)) owner = a.Substring(10);
            if (string.IsNullOrEmpty(owner) || string.Equals(Main.StandaloneMail, owner, StringComparison.OrdinalIgnoreCase)) return;
            Line("the PC remembered the sign-in \"" + Main.StandaloneMail + "\"; signing in as the PC's own account \"" + owner + "\" and keeping it");
            Main.StandaloneMail = owner;
            Main.StandalonePass = string.Empty;
            Main.SavePass = true;
            Main.PassHashed = false;
        }

        /// <summary>-kexmode=&lt;0..3&gt; on the command line: host that game mode (a team mode for watching the bots) instead of the gun game; -1 without it.</summary>
        private static int AskedMode()
        {
            foreach (string a in Environment.GetCommandLineArgs())
            {
                int mode;
                if (a.StartsWith("-kexmode=", StringComparison.OrdinalIgnoreCase) && int.TryParse(a.Substring(9), out mode) && mode >= 0 && mode <= 3) return mode;
            }
            return -1;
        }

        /// <summary>The -kexmap map if it has <paramref name="mode"/>, else the first open-air map that has it, else any.</summary>
        private static int MapWithMode(Map[] maps, int mode)
        {
            string asked = AskedMap();
            int best = -1, bestRank = int.MaxValue;
            for (int i = 0; i < maps.Length; i++)
            {
                if (!OfflineMaps.Playable(maps[i].Name) || !HasMode(maps[i], mode)) continue;
                int rank;
                if (asked != null && Plain(maps[i].Name) == asked) rank = -1;
                else
                {
                    rank = Array.IndexOf(Outdoors, maps[i].Name);
                    if (rank < 0) rank = Outdoors.Length;
                }
                if (rank < bestRank) { bestRank = rank; best = i; }
            }
            return best;
        }

        private static int DeathmatchMap()
        {
            var maps = Globals.I.maps;
            var playable = new List<string>();
            for (int i = 0; i < maps.Length; i++)
                if (OfflineMaps.Playable(maps[i].Name)) playable.Add(maps[i].Name);
            Line("maps that load offline: " + (playable.Count == 0 ? "none" : string.Join(", ", playable.ToArray())));
            int mode = AskedMode();
            if (mode >= 0)
            {
                int at = MapWithMode(maps, mode);
                if (at >= 0)
                {
                    _tourMode = mode;
                    Line("mode " + mode + " asked for on the command line: hosting it on \"" + maps[at].Name + "\", the gun game checks are left out");
                    return at;
                }
                Line("no map that loads offline has mode " + mode + "; taking the usual gun game");
            }
            // -kexmap=<name> on the command line asks for one map.
            string asked = AskedMap();
            if (asked != null)
            {
                for (int i = 0; i < maps.Length; i++)
                    if (Plain(maps[i].Name) == asked && OfflineMaps.Playable(maps[i].Name) && HasDeathmatch(maps[i])) return i;
                // A map without deathmatch cannot host a gun game. It is played in its own first mode,
                // without the gun game checks, so that its pictures can still be looked at.
                for (int i = 0; i < maps.Length; i++)
                {
                    if (Plain(maps[i].Name) != asked || !OfflineMaps.Playable(maps[i].Name)) continue;
                    foreach (var m in maps[i].Modes)
                    {
                        if ((int)m < 0 || (int)m > 3) continue;
                        _tourMode = (int)m;
                        Line("map \"" + maps[i].Name + "\" has no deathmatch: hosting its " + m + " mode, the gun game checks are left out");
                        return i;
                    }
                }
                Line("map \"" + asked + "\" asked for on the command line is not one that loads offline; taking the usual one");
            }
            foreach (string want in Outdoors)
                for (int i = 0; i < maps.Length; i++)
                    if (maps[i].Name == want && OfflineMaps.Playable(want) && HasDeathmatch(maps[i])) return i;
            for (int i = 0; i < maps.Length; i++)
                if (OfflineMaps.Playable(maps[i].Name) && HasDeathmatch(maps[i])) return i;
            return 0;
        }

        /// <summary>Does what a click on the loading card's READY does (LoadingGUI.GameGUI).</summary>
        /// <summary>What READY on the loading card does.</summary>
        internal static void ContinueFromLoading()
        {
            var loading = Forms.Get(typeof(LoadingGUI)) as LoadingGUI;
            if (loading != null)
            {
                loading.Hide();
                loading.backgroundAlpha.Hide(0.5f, 0f);
                loading.CancelInvoke("LoadNewHint");
            }
            SingletoneForm<Loader>.Instance.IsGameLoadedAndClicked = true;
            if (Peer.ClientGame != null && Peer.ClientGame.IsTeamGame)
            {
                EventFactory.Call("ShowTeamChoose", 1f);
                SpectactorGUI.I.teamChoosing = true;
            }
            SpectactorGUI.I.timeFirstSpawn = Time.realtimeSinceStartup + 0.3f;
        }

        /// <summary>Why the game's own HUD (crosshair, ammo, health, radar) is or is not on the picture.</summary>
        /// <summary>Why the held-gun check sees what it sees (no tamper-checked getter is read).</summary>
        private static string GunState(ClientNetPlayer me)
        {
            try
            {
                if (me == null) return "no local player";
                var ammo = me.Ammo;
                if (ammo == null) return "local player has no ammunition object";
                if (ammo.state == null) return "ammunition has no state";
                return "equipped " + ammo.state.equiped + ", primary " + (ammo.cPrimary != null ? "made (index " + ammo.state.primaryIndex + ")" : "not made")
                     + ", secondary " + (ammo.cSecondary != null ? "made (index " + ammo.state.secondaryIndex + ")" : "not made")
                     + ", dead flag " + (me.playerInfo != null ? me.playerInfo.dead.ToString() : "?")
                     + ", local player object " + me.name + (me.gameObject.activeInHierarchy ? string.Empty : " (inactive)");
            }
            catch (Exception e) { return "gun state: " + e.GetType().Name + ": " + e.Message; }
        }

        private static string Hud()
        {
            try
            {
                var battle = Forms.Get(typeof(BattleScreenGUI)) as Form;
                var radar = Forms.Get(typeof(RadarGUI)) as Form;
                return "hud: \"Hide interface\" setting " + (Main.UserInfo.settings.graphics.HideInterface ? "ON" : "off")
                       + ", battle screen " + (battle == null ? "missing" : "visibility " + battle.visibility.ToString("F2"))
                       + ", radar " + (radar == null ? "missing" : "visibility " + radar.visibility.ToString("F2"))
                       + ", match state " + Peer.ClientGame.MatchState + ", hardcore " + Peer.HardcoreMode;
            }
            catch (Exception e) { return "hud: " + e.GetType().Name + ": " + e.Message; }
        }

        private static bool LoadingCardGone()
        {
            var loading = Forms.Get(typeof(LoadingGUI)) as LoadingGUI;
            return loading == null || !loading.Visible && !loading.backgroundAlpha.Visible;
        }

        private static void TrySpawn()
        {
            try
            {
                ClientNetPlayer me = Peer.ClientGame.LocalPlayer;
                if (me == null || me.playerInfo == null || !me.playerInfo.dead && !me.IsSpectactor) return;
                // The game tells the server that loading is finished two seconds after the map is in.
                // Until then the server answers nobody: a spawn asked for earlier happens there and the
                // client never hears of it, and stays a spectator for the rest of the match.
                if (me.loadingState != LoadingState.clientFinishedLoading) { _spawnHeld++; return; }
                if (!me.IsTeamChoosed) me.ChooseTeam(PlayerType.bear);
                // Tactical conquest only spawns at a point the team holds (the spawn menu's choice).
                int point = OwnPoint();
                if (point >= 0) me.Spawn(point);
                else me.Spawn();
            }
            catch (Exception e) { Line("spawn: " + e.Message); }
        }

        /// <summary>In tactical conquest, the number of a point bear holds (its home base first); -1 in other modes.</summary>
        private static int OwnPoint()
        {
            if (_tourMode != (int)GameMode.TacticalConquest) return -1;
            int best = -1;
            foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(typeof(TacticalPoint)))
            {
                var tp = (TacticalPoint)o;
                if (tp.pointState == TacticalPointState.bear_homeBase) return tp.NumberOfPoint;
                if (tp.pointState == TacticalPointState.bear_captured) best = tp.NumberOfPoint;
            }
            return best;
        }

        /// <summary>Why nobody spawned: the server lets players in only while a round is going (or one player is alone).</summary>
        private static string SpawnState()
        {
            try
            {
                ClientNetPlayer me = Peer.ClientGame.LocalPlayer;
                return "spawn: server match state " + Peer.ServerGame.MatchState + ", client's " + Peer.ClientGame.MatchState + ", players in match " + RealPlayers()
                     + (me == null ? ", no local player" : ", local player: team chosen " + me.IsTeamChoosed + ", spectator " + me.IsSpectactor
                        + ", dead " + (me.playerInfo == null ? "?" : me.playerInfo.dead.ToString()));
            }
            catch (Exception e) { return "spawn: state could not be read (" + e.Message + ")"; }
        }

        private static bool MatchRunning()
        {
            try { return Main.IsGameLoaded && Peer.Info != null && Peer.ServerGame != null && Peer.ClientGame != null; }
            catch { return false; }
        }

        private static bool LocalAlive()
        {
            // playerInfo, never IsAlive: the game reacts when code outside it reads IsAlive.
            try { var me = Peer.ClientGame != null ? Peer.ClientGame.LocalPlayer : null; return me != null && me.playerInfo != null && !me.playerInfo.dead; }
            catch { return false; }
        }

        /// <summary>
        /// The game keeps a handful of made-up entries in its own player list ("Player_123456789[70]",
        /// see EntityNetPlayer); they are nobody, so the test does not count them.
        /// </summary>
        private static bool Decoy(EntityNetPlayer p)
        {
            string nick = p.playerInfo == null ? null : p.playerInfo.Nick;
            return nick != null && nick.StartsWith("Player_", StringComparison.Ordinal) && nick.EndsWith("]", StringComparison.Ordinal);
        }

        private static int RealPlayers()
        {
            int n = 0;
            foreach (var p in Peer.ClientGame.AllPlayers)
                if (p != null && !Decoy(p)) n++;
            return n;
        }

        private static void Players()
        {
            int alive = 0, total = 0;
            foreach (var p in Peer.ClientGame.AllPlayers)
            {
                if (p == null || Decoy(p)) continue;
                total++;
                if (p.playerInfo != null && !p.playerInfo.dead) alive++;
            }
            Line("extra: players " + total + ", alive " + alive);
        }

        private static string SafeName(string name)
        {
            var sb = new StringBuilder();
            foreach (char ch in name) sb.Append(char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_');
            return sb.Length > 0 ? sb.ToString() : "shot";
        }

        // ---------------------------------------------------------------- report

        private static IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(_dir, name + ".png");
            // The finished frame is read back from the game's own drawing surface. Application.CaptureScreenshot
            // is not used: with the game in a window parked off screen it crashed the game at the first picture.
            string problem = null;
            try
            {
                var picture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                picture.ReadPixels(new Rect(0f, 0f, Screen.width, Screen.height), 0, 0);
                picture.Apply();
                byte[] png = picture.EncodeToPNG();
                UnityEngine.Object.Destroy(picture);
                File.WriteAllBytes(file, png);
            }
            catch (Exception e) { problem = e.GetType().Name + ": " + e.Message; }
            yield return Wait(1.5f);
            // A locked or sleeping screen loses the game's Direct3D device: nothing is drawn, so
            // the picture is black or missing, while the rest of the test still runs.
            Line(problem == null && File.Exists(file)
                ? "screenshot " + name + ".png (" + Screen.width + "x" + Screen.height + ")"
                : "screenshot " + name + ".png not saved (" + (problem ?? "no file was written") + ")");
        }

        /// <summary>Saves a picture drawn off screen (the puddle mirror's), as it is.</summary>
        private static IEnumerator Picture(string name, RenderTexture source)
        {
            yield return new WaitForEndOfFrame();
            if (source == null) { Line("picture " + name + ".png not saved (none drawn)"); yield break; }
            string problem = null;
            RenderTexture before = RenderTexture.active;
            try
            {
                RenderTexture.active = source;
                var picture = new Texture2D(source.width, source.height, TextureFormat.RGB24, false);
                picture.ReadPixels(new Rect(0f, 0f, source.width, source.height), 0, 0);
                picture.Apply();
                File.WriteAllBytes(Path.Combine(_dir, name + ".png"), picture.EncodeToPNG());
                UnityEngine.Object.Destroy(picture);
            }
            catch (Exception e) { problem = e.GetType().Name + ": " + e.Message; }
            finally { RenderTexture.active = before; }
            Line("picture " + name + ".png " + (problem == null ? "(" + source.width + "x" + source.height + ")" : "not saved (" + problem + ")"));
        }

        private static bool Check(string what, bool ok)
        {
            if (ok) Interlocked.Increment(ref _pass);
            else Interlocked.Increment(ref _fail);
            Line((ok ? "PASS " : "FAIL ") + what);
            return ok;
        }

        private static void Line(string text)
        {
            Plugin.Log.LogInfo("selftest: " + text);
            lock (FileGate)
            {
                Report.AppendLine(text);
                try { File.WriteAllText(Path.Combine(_dir, "report.txt"), Report.ToString()); }
                catch (IOException) { /* the log line above still has it */ }
            }
        }

        private static byte[] _settingsBefore;

        /// <summary>
        /// The player's settings file as it was before the test. Pressing Create saves the create game
        /// window's choices like any click would; the test's choices are not the player's.
        /// </summary>
        private static void PutSettingsBack()
        {
            if (_settingsBefore == null) return;
            try
            {
                string path = Plugin.Instance.Config.ConfigFilePath;
                byte[] now = File.Exists(path) ? File.ReadAllBytes(path) : new byte[0];
                bool same = now.Length == _settingsBefore.Length;
                for (int i = 0; same && i < now.Length; i++) same = now[i] == _settingsBefore[i];
                if (same) return;
                File.WriteAllBytes(path, _settingsBefore);
                Line("settings file put back as it was before the test");
            }
            catch (IOException e) { Line("settings file not put back: " + e.Message); }
        }

        private static void Finish()
        {
            if (_finished) return;
            _finished = true;
            PutSettingsBack();
            Line("done: " + _pass + " passed, " + _fail + " failed");
            Plugin.Instance.StartCoroutine(Quit());
        }

        private static IEnumerator Quit()
        {
            if (LiveTest)
            {
                LiveInput.StopWatching();
                LiveTargets.On = false;
            }
            if (Couch.Host.Running) Couch.Host.End("self-test done");
            float end = Time.realtimeSinceStartup + 3f, split = Time.realtimeSinceStartup + 15f;
            while (Time.realtimeSinceStartup < end || (Couch.Host.Running && Time.realtimeSinceStartup < split)) yield return null;
            Plugin.Log.LogInfo("selftest: quitting the game");
            // A quit that never finishes is written down for the next look, then the test's copy ends itself.
            var watchdog = new System.Threading.Thread(() =>
            {
                System.Threading.Thread.Sleep(20000);
                Plugin.Log.LogWarning("selftest: the game was still quitting after 20 s; it is ended");
                System.Threading.Thread.Sleep(300);
                System.Diagnostics.Process.GetCurrentProcess().Kill();
            }) { IsBackground = true, Name = "CW Kex self-test quit" };
            watchdog.Start();
            Application.Quit();
        }
    }

    /// <summary>Counts the blocks of sound Unity hands to a filter (the self-test's own silent sound).</summary>
    internal sealed class SoundProbe : MonoBehaviour
    {
        internal volatile int Blocks;

        private void OnAudioFilterRead(float[] data, int channels) { Blocks++; }
    }

    /// <summary>Holds the camera it sits on at a given place while that camera draws, and lets it go after the frame.</summary>
    internal sealed class TourView : MonoBehaviour
    {
        internal Vector3 Position;
        internal Quaternion Rotation;
        internal bool On;
        private Vector3 _localPosition;
        private Quaternion _localRotation;
        private bool _held;

        private void OnPreCull()
        {
            if (!On || _held) return;
            _localPosition = transform.localPosition;
            _localRotation = transform.localRotation;
            transform.position = Position;
            transform.rotation = Rotation;
            _held = true;
        }

        private IEnumerator Start()
        {
            var endOfFrame = new WaitForEndOfFrame();
            while (true)
            {
                yield return endOfFrame;
                Release();
            }
        }

        private void OnDisable() { Release(); }

        private void Release()
        {
            if (!_held) return;
            transform.localPosition = _localPosition;
            transform.localRotation = _localRotation;
            _held = false;
        }
    }

    /// <summary>Looks at the GUI's draw pass from inside: where it draws to and with what state, and which cameras drew before it.</summary>
    internal sealed class GuiProbe : MonoBehaviour
    {
        private static GuiProbe _one;
        private int _repaints, _offScreen;
        private string _target = "the screen", _state = "not drawn yet";

        internal static string Describe()
        {
            if (_one == null)
            {
                var go = new GameObject("CW Kex GUI probe");
                DontDestroyOnLoad(go);
                _one = go.AddComponent<GuiProbe>();
                return "gui probe started; " + Cameras();
            }
            return "gui: " + _one._repaints + " draw passes seen, " + _one._offScreen + " of them not to the screen (last target: " + _one._target + "), " + _one._state + "; " + Cameras();
        }

        private static string Cameras()
        {
            var sb = new System.Text.StringBuilder("cameras:");
            Camera[] all = Camera.allCameras;
            System.Array.Sort(all, delegate(Camera a, Camera b) { return a.depth.CompareTo(b.depth); });
            foreach (Camera c in all)
            {
                int effects = 0;
                foreach (MonoBehaviour m in c.GetComponents<MonoBehaviour>())
                    if (m != null && m.enabled && m.GetType().GetMethod("OnRenderImage", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic) != null) effects++;
                sb.Append(" [").Append(c.name).Append(" depth ").Append(c.depth).Append(", clear ").Append(c.clearFlags)
                  .Append(c.targetTexture != null ? ", to a texture" : string.Empty).Append(c.hdr ? ", hdr" : string.Empty)
                  .Append(", ").Append(effects).Append(" effects, rect ").Append(c.pixelRect.width).Append('x').Append(c.pixelRect.height).Append(']');
            }
            return sb.ToString();
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            _repaints++;
            RenderTexture rt = RenderTexture.active;
            if (rt != null)
            {
                _offScreen++;
                _target = "render texture " + rt.name + " " + rt.width + "x" + rt.height;
            }
            _state = "colour " + GUI.color + ", enabled " + GUI.enabled + ", depth " + GUI.depth + ", matrix " + (GUI.matrix == Matrix4x4.identity ? "plain" : "changed");
        }
    }
}
