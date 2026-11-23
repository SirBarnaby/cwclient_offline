using System;
using System.Collections;
using System.IO;
using System.Text;
using BepInEx;
using CW.Kex.Audio;
using CW.Kex.GunGame;
using CW.Kex.ServerCreator;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.SelfTest
{
    /// <summary>
    /// Unattended check of every feature in the real game, for testing on the PC.
    /// Runs when the game starts with <c>-kexselftest</c> or when
    /// <c>BepInEx\config\kex-selftest.flag</c> exists (the flag is removed on start).
    /// Writes <c>BepInEx\kex-selftest\report.txt</c> plus screenshots, then quits the game.
    /// </summary>
    internal static class SelfTest
    {
        private static string _dir;
        private static readonly StringBuilder Report = new StringBuilder();
        private static int _pass, _fail;

        internal static void StartIfRequested(MonoBehaviour host)
        {
            string flag = Path.Combine(Paths.ConfigPath, "kex-selftest.flag");
            bool requested = Array.IndexOf(Environment.GetCommandLineArgs(), "-kexselftest") >= 0 || File.Exists(flag);
            if (!requested) return;
            try { if (File.Exists(flag)) File.Delete(flag); }
            catch (IOException e) { Plugin.Log.LogWarning("selftest: flag not removed: " + e.Message); }
            _dir = Path.Combine(Paths.BepInExRootPath, "kex-selftest");
            Directory.CreateDirectory(_dir);
            foreach (string old in Directory.GetFiles(_dir))
            {
                try { File.Delete(old); }
                catch (IOException e) { Plugin.Log.LogWarning("selftest: old file kept: " + e.Message); }
            }
            Line("CW Kex self-test " + Plugin.Version + " " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            // Nobody is at the PC, so the window may never get focus; keep the game ticking anyway.
            Application.runInBackground = true;
            host.StartCoroutine(Run());
        }

        private static IEnumerator Run()
        {
            // 1. Main menu.
            float until = Time.realtimeSinceStartup + 240f;
            while (!MenuReady() && Time.realtimeSinceStartup < until) yield return new WaitForSeconds(1f);
            if (!Check("main menu reached", MenuReady())) { Finish(); yield break; }
            yield return new WaitForSeconds(6f);

            var info = Harmony.GetPatchInfo(AccessTools.Method(typeof(MainGUI), "MainGUIMainButtons"));
            Check("CREATE GAME button patched into the main menu", info != null && info.Transpilers.Count > 0);
            yield return Shot("01-main-menu");

            // 2. Settings rows.
            EventFactory.Call("ShowSettings", null);
            yield return new WaitForSeconds(1.2f);
            var settings = Forms.Get(typeof(SettingsGUI)) as SettingsGUI;
            if (Check("settings window opens", settings != null && settings.Visible))
            {
                settings.settingsState = SettingsState.GAME;
                yield return new WaitForSeconds(0.6f);
                yield return Shot("02-settings-game");
                settings.settingsState = SettingsState.VIDEO_AUDIO;
                yield return new WaitForSeconds(0.6f);
                yield return Shot("03-settings-video-audio");
                settings.settingsState = SettingsState.GAME;
                EventFactory.Call("HideSettings", null);
                yield return new WaitForSeconds(0.8f);
            }
            Line("second speaker devices: " + string.Join(" | ", WaveOut.DeviceNames().ToArray()));
            Line("second speaker: " + (SecondSpeaker.Active ? "on \"" + SecondSpeaker.OpenedName + "\"" : "off"));

            // 3. Create game window, set up a gun game.
            int map = DeathmatchMap();
            KexConfig.Map.Value = map;
            KexConfig.Mode.Value = KexMatch.GunGameMode;
            KexConfig.GunPreset.Value = "arms_race";
            KexConfig.MaxPlayers.Value = 10;
            KexConfig.BotCount.Value = 5;
            KexConfig.BotDifficulty.Value = 1;
            CreateGameWindow.Open();
            yield return new WaitForSeconds(1.5f);
            var form = Forms.Get(typeof(ServerGUI)) as ServerGUI;
            Check("create game window opens", form != null && form.Visible);
            yield return Shot("04-create-game");

            // 4. Host it.
            Line("hosting gun game on " + Globals.I.maps[map].Name);
            CreateGameWindow.PressCreate();
            until = Time.realtimeSinceStartup + 300f;
            while (!Main.IsGameLoaded && Time.realtimeSinceStartup < until) yield return new WaitForSeconds(1f);
            if (!Check("match loaded", Main.IsGameLoaded)) { Finish(); yield break; }
            Check("gun game active on the server", GunGameServer.Active);
            yield return new WaitForSeconds(2f);
            ContinueFromLoading();

            until = Time.realtimeSinceStartup + 60f;
            while (Time.realtimeSinceStartup < until && !LocalAlive())
            {
                TrySpawn();
                yield return new WaitForSeconds(2f);
            }
            if (!Check("local player spawned", LocalAlive())) { Finish(); yield break; }
            yield return new WaitForSeconds(4f);
            yield return Shot("05-in-match");

            ClientNetPlayer me = Peer.ClientGame.LocalPlayer;
            int expected = GunGameServer.GunAt(0);
            Check("spawned with the path's first gun (" + GunGameServer.GunName(expected) + ")",
                  me.PrimaryIndex == expected || me.SecondaryIndex == expected);
            Line("players in match: " + Peer.ClientGame.AllPlayers.Count);

            // 5. Level up in place.
            if (GunGameServer.ForceLevel(me.ID, 4))
            {
                yield return new WaitForSeconds(2.5f);
                me = Peer.ClientGame.LocalPlayer;
                expected = GunGameServer.GunAt(4);
                Check("level 5 swaps to " + GunGameServer.GunName(expected) + " in place",
                      me != null && (me.PrimaryIndex == expected || me.SecondaryIndex == expected));
                yield return Shot("06-level-five");
            }
            else Check("level change accepted", false);

            // 6. Movement and bots over half a minute.
            Line("source movement " + (Movement.SourceMovement.Enabled ? "on" : "off") + ", view roll " + (Movement.ViewRoll.Enabled ? "on" : "off"));
            yield return new WaitForSeconds(30f);
            yield return Shot("07-after-30s");
            Line("players in match after 30 s: " + Peer.ClientGame.AllPlayers.Count);
            foreach (var p in Peer.ClientGame.AllPlayers)
            {
                if (p == null || p.playerInfo == null) continue;
                Line("  " + p.playerInfo.Nick + ": level " + (GunGameServer.LevelOf(p.ID) + 1));
            }

            // 7. Extra steps other plugins' tests add, still in the match.
            yield return ExtraSteps();

            Finish();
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
            catch (IOException e) { Line("extra steps not read: " + e.Message); yield break; }

            Line("extra steps from kex-selftest-extra.txt");
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int cut = line.IndexOf(' ');
                string verb = (cut < 0 ? line : line.Substring(0, cut)).ToLowerInvariant();
                string arg = cut < 0 ? "" : line.Substring(cut + 1).Trim();
                if (!Main.IsGameLoaded && verb != "log") { Line("extra: match ended, stopping"); yield break; }

                switch (verb)
                {
                    case "console":
                        Line("extra: console " + arg);
                        ServerCreator.BotsLink.Console(arg);
                        break;
                    case "wait":
                        float seconds;
                        if (!float.TryParse(arg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out seconds)) seconds = 1f;
                        Line("extra: wait " + seconds + " s");
                        yield return new WaitForSeconds(Mathf.Clamp(seconds, 0f, 600f));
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

        private static void Players()
        {
            int alive = 0, total = 0;
            foreach (var p in Peer.ClientGame.AllPlayers)
            {
                if (p == null) continue;
                total++;
                if (p.IsAlive) alive++;
            }
            Line("extra: players " + total + ", alive " + alive);
        }

        private static string SafeName(string name)
        {
            var sb = new StringBuilder();
            foreach (char ch in name) sb.Append(char.IsLetterOrDigit(ch) || ch == '-' ? ch : '_');
            return sb.Length > 0 ? sb.ToString() : "shot";
        }

        private static bool MenuReady()
        {
            try
            {
                return Main.UserInfo != null && Globals.I != null && Globals.I.maps != null && Globals.I.maps.Length > 0
                       && MainGUI.Instance != null && !Main.IsGameLoaded && Peer.ClientGame == null;
            }
            catch { return false; }
        }

        private static int DeathmatchMap()
        {
            var maps = Globals.I.maps;
            for (int i = 0; i < maps.Length; i++)
                foreach (var m in maps[i].Modes)
                    if (m == GameMode.Deathmatch) return i;
            return 0;
        }

        /// <summary>What a click on the loading screen's READY does.</summary>
        private static void ContinueFromLoading()
        {
            try
            {
                var loading = Forms.Get(typeof(LoadingGUI)) as LoadingGUI;
                if (loading != null && loading.Visible) loading.Hide();
                SingletoneForm<Loader>.Instance.IsGameLoadedAndClicked = true;
                SpectactorGUI.I.timeFirstSpawn = Time.realtimeSinceStartup + 0.3f;
            }
            catch (Exception e) { Line("loading screen: " + e.Message); }
        }

        private static void TrySpawn()
        {
            try
            {
                ClientNetPlayer me = Peer.ClientGame.LocalPlayer;
                if (me == null || !me.IsDeadOrSpectactor) return;
                if (!me.IsTeamChoosed) me.ChooseTeam(PlayerType.bear);
                me.Spawn();
            }
            catch (Exception e) { Line("spawn: " + e.Message); }
        }

        private static bool LocalAlive()
        {
            try { return Peer.ClientGame != null && Peer.ClientGame.LocalPlayer != null && Peer.ClientGame.LocalPlayer.IsAlive; }
            catch { return false; }
        }

        private static IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(_dir, name + ".png");
            Application.CaptureScreenshot(path);
            Line("screenshot " + name + ".png");
            yield return new WaitForSeconds(0.5f);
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
            Report.AppendLine(text);
            Plugin.Log.LogInfo("selftest: " + text);
            try { File.WriteAllText(Path.Combine(_dir, "report.txt"), Report.ToString()); }
            catch (IOException) { /* the log line above still has it */ }
        }

        private static void Finish()
        {
            Line("done: " + _pass + " passed, " + _fail + " failed");
            Plugin.Instance.StartCoroutine(Quit());
        }

        private static IEnumerator Quit()
        {
            yield return new WaitForSeconds(3f);
            Application.Quit();
        }
    }
}
