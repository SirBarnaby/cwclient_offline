using System;
using System.Collections.Generic;
using CW.Kex.GunGame;
using CW.Kex.UI;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.ServerCreator
{
    /// <summary>
    /// The game's own create-server form (ServerGUI), which shipped unreachable, redrawn as a full
    /// window in the style of Settings and Search Games: server, mode and bots, then CREATE.
    /// </summary>
    [HarmonyPatch]
    internal static class CreateGameWindow
    {
        private const string Blue = "#62aeea";
        private const string Label = "#dfdfdf";
        private const string Grey = "#9d9d9d";

        private static int _map, _modeIndex, _pathIndex, _difficulty, _weather, _accounts;
        private static bool _mapDrop, _modeDrop, _pathDrop, _diffDrop, _weatherDrop, _accountsDrop;
        private static Vector2 _mapScroll, _modeScroll, _pathScroll, _diffScroll, _weatherScroll, _accountsScroll;
        private static string _name;
        private static int _players, _bots;
        private static bool _realism, _mixed, _chat, _antics, _twoKills;
        private static readonly List<int> ModeIds = new List<int>();
        private static string[] _modeNames = new string[0];
        private static int[] _playable = { 0 };          // Globals.I.maps indexes that load offline
        private static string[] _playableNames = new string[0];

        /// <summary>Open the window with the last choices.</summary>
        internal static void Open()
        {
            var form = Find();
            if (form == null)
            {
                Plugin.Log.LogError("create game: the game's ServerGUI form is missing");
                return;
            }
            Load();
            EventFactory.Call("HideSearchGames", null);
            EventFactory.Call("HideSettings", null);
            Peer.Info = NewHostInfo();
            form.Show(0.5f, 0f);
        }

        /// <summary>Self-test hook: press CREATE with the saved choices.</summary>
        internal static void PressCreate()
        {
            var form = Find();
            if (form == null) return;
            Load();
            Create(form);
        }

        private static ServerGUI Find()
        {
            var form = Forms.Get(typeof(ServerGUI)) as ServerGUI;
            if (form != null) return form;
            // The form ships in the menu scene; if a build lacks it, add one beside Search Games.
            var search = Forms.Get(typeof(SearchGamesGUI)) as SearchGamesGUI;
            if (search == null) return null;
            form = search.gameObject.AddComponent<ServerGUI>();
            form.MainInitialize();
            Forms.UpdateForms();
            Plugin.Log.LogWarning("create game: ServerGUI was not in the scene, added one");
            return form;
        }

        private static HostInfo NewHostInfo()
        {
            var info = new HostInfo();
            info.MinLevel = 0;
            info.MaxLevel = 70;
            return info;
        }

        private static void Load()
        {
            BuildPlayable();
            _map = Array.IndexOf(_playable, KexConfig.Map.Value) >= 0 ? KexConfig.Map.Value : _playable[0];
            RebuildModes();
            _modeIndex = Math.Max(0, ModeIds.IndexOf(KexConfig.Mode.Value));
            _pathIndex = GunPaths.IndexOf(KexConfig.GunPreset.Value);
            _name = KexConfig.ServerName.Value;
            _players = Mathf.Clamp(KexConfig.MaxPlayers.Value, 2, 30);
            _bots = Mathf.Clamp(KexConfig.BotCount.Value, 0, _players - 1);
            _difficulty = Mathf.Clamp(KexConfig.BotDifficulty.Value, 0, 3);
            _realism = KexConfig.Realism.Value;
            _mixed = KexConfig.BotMixed.Value;
            _chat = KexConfig.BotChat.Value;
            _antics = KexConfig.BotAntics.Value;
            _twoKills = KexConfig.GunTwoKills.Value;
            _weather = Math.Max(0, Array.IndexOf(Text.WeatherIds, KexConfig.Weather.Value));
            _accounts = Math.Max(0, Array.IndexOf(Text.AccountIds, KexConfig.BotGameLevel.Value));
            _mapDrop = _modeDrop = _pathDrop = _diffDrop = _weatherDrop = _accountsDrop = false;
        }

        private static void Save()
        {
            KexConfig.Map.Value = _map;
            KexConfig.Mode.Value = CurrentMode;
            KexConfig.GunPreset.Value = GunPaths.All[_pathIndex].Id;
            KexConfig.ServerName.Value = _name ?? string.Empty;
            KexConfig.MaxPlayers.Value = _players;
            KexConfig.BotCount.Value = _bots;
            KexConfig.BotDifficulty.Value = _difficulty;
            KexConfig.Realism.Value = _realism;
            KexConfig.BotMixed.Value = _mixed;
            KexConfig.BotChat.Value = _chat;
            KexConfig.BotAntics.Value = _antics;
            KexConfig.GunTwoKills.Value = _twoKills;
            KexConfig.Weather.Value = Text.WeatherIds[Mathf.Clamp(_weather, 0, Text.WeatherIds.Length - 1)];
            KexConfig.BotGameLevel.Value = Text.AccountIds[Mathf.Clamp(_accounts, 0, Text.AccountIds.Length - 1)];
            KexConfig.File.Save();
        }

        /// <summary>
        /// Maps whose files are complete in the local cache; the rest would hang on the loading
        /// screen. If the check finds none, every map is offered as before.
        /// </summary>
        private static void BuildPlayable()
        {
            OfflineMaps.Refresh();
            var maps = Globals.I.maps;
            var keep = new List<int>();
            for (int i = 0; i < maps.Length; i++)
                if (OfflineMaps.Playable(maps[i].Name)) keep.Add(i);
            if (keep.Count == 0)
                for (int i = 0; i < maps.Length; i++) keep.Add(i);
            if (keep.Count == 0) keep.Add(0);
            _playable = keep.ToArray();
            _playableNames = new string[_playable.Length];
            for (int i = 0; i < _playable.Length; i++)
            {
                int m = _playable[i];
                _playableNames[i] = m < Globals.I.mapNames.Length ? Globals.I.mapNames[m] : maps[m].Name;
            }
        }

        /// <summary>The map's own modes, plus gun game wherever deathmatch is played.</summary>
        private static void RebuildModes()
        {
            int keep = ModeIds.Count > 0 && _modeIndex < ModeIds.Count ? ModeIds[_modeIndex] : -1;
            ModeIds.Clear();
            var map = Globals.I.maps[_map];
            foreach (var m in map.Modes)
            {
                int id = (int)m;
                if (id >= 0 && id <= 3 && !ModeIds.Contains(id)) ModeIds.Add(id);
            }
            if (ModeIds.Contains((int)GameMode.Deathmatch)) ModeIds.Add(KexMatch.GunGameMode);
            if (ModeIds.Count == 0) ModeIds.Add((int)GameMode.Deathmatch);
            _modeNames = new string[ModeIds.Count];
            for (int i = 0; i < ModeIds.Count; i++) _modeNames[i] = Text.ModeName(ModeIds[i]);
            int again = ModeIds.IndexOf(keep);
            _modeIndex = again >= 0 ? again : 0;
        }

        /// <summary>
        /// A drop-down's own clip group: its list (227 px) starts 5 px left of the 193 px button
        /// and hangs 146 px below, so the group leaves room on both sides.
        /// </summary>
        private static Rect DropRect(Rect inner, float x, float y)
        {
            return new Rect(inner.x + x - DropPos.x, inner.y + y, 240f, 160f);
        }

        private static readonly Vector2 DropPos = new Vector2(8f, 0f);

        /// <summary>The same for a list that opens upwards (rows near the bottom of the window).</summary>
        private static Rect DropUpRect(Rect inner, float x, float y)
        {
            return new Rect(inner.x + x - DropUpPos.x, inner.y + y - DropUpPos.y, 240f, DropUpPos.y + 40f);
        }

        private static readonly Vector2 DropUpPos = new Vector2(8f, 160f);

        private static bool AnyDrop => _mapDrop || _modeDrop || _pathDrop || _diffDrop || _weatherDrop || _accountsDrop;

        private static int CurrentMode => ModeIds.Count == 0 ? 0 : ModeIds[Mathf.Clamp(_modeIndex, 0, ModeIds.Count - 1)];

        private static string DefaultName()
        {
            try { return Text.DefaultServerName(Main.UserInfo.nick); }
            catch { return "Contract Wars"; }
        }


        // ---------------------------------------------------------------- patches

        [HarmonyPatch(typeof(ServerGUI), "ShowCreateServer")]
        [HarmonyPrefix]
        private static bool ShowCreateServerPrefix()
        {
            Open();
            return false;
        }

        [HarmonyPatch(typeof(ServerGUI), "Rect", MethodType.Getter)]
        [HarmonyPrefix]
        private static bool RectPrefix(ServerGUI __instance, ref Rect __result)
        {
            var gui = __instance.gui;
            int w = gui != null ? gui.Width : 800, h = gui != null ? gui.Height : 600;
            __result = new Rect(Screen.width / 2 - w / 2, Screen.height / 2 - h / 2, w, h);
            return false;
        }

        [HarmonyPatch(typeof(ServerGUI), "InterfaceGUI")]
        [HarmonyPrefix]
        private static bool InterfaceGUIPrefix(ServerGUI __instance)
        {
            if (__instance.gui != null && !KexWidgets.DrawSafely(__instance.gui, "create game window", () => Draw(__instance)))
                __instance.Hide(0.35f);
            return false;
        }

        // ---------------------------------------------------------------- drawing

        private static void Draw(ServerGUI form)
        {
            var gui = form.gui;
            if (Peer.Info == null) Peer.Info = NewHostInfo();
            if (_modeNames.Length == 0) Load();

            bool unfocused = form.windowID != gui.FocusedWindow;
            bool anyDrop = AnyDrop;
            bool gunGame = CurrentMode == KexMatch.GunGameMode;

            gui.color = new Color(1f, 1f, 1f, form.visibility);
            gui.BeginGroup(new Rect(Screen.width / 2 - gui.Width / 2, Screen.height / 2 - gui.Height / 2, gui.Width, gui.Height), unfocused);
            gui.Picture(new Vector2(50f, 40f), gui.games_bg);
            var inner = new Rect(50f, 40f, gui.games_bg.width, gui.games_bg.height);

            // Everything except the drop-down lists; frozen while a list is open, as the game does.
            gui.BeginGroup(inner, unfocused || anyDrop);
            gui.ButtonSelected(new ButtonState(h: false, c: false, s: true), new Vector2(23f, 23f), gui.server_window[14], gui.server_window[15], gui.server_window[16], Text.CreateGameTitle, 15, "#FFFFFF");

            // SERVER
            gui.Picture(new Vector2(22f, 60f), gui.server_window[11]);
            gui.TextField(new Rect(30f, 60f, 600f, 50f), Text.Server, 16, Blue);
            gui.TextField(new Rect(30f, 95f, 120f, 30f), Text.Name, 16, Label);
            if (form.servername_field != null) gui.Picture(new Vector2(130f, 95f), form.servername_field);
            gui.textMaxSize = 24;
            string shown = string.IsNullOrEmpty(_name) ? DefaultName() : _name;
            string typed = gui.TextField(new Rect(150f, 95f, 170f, 25f), shown, 16, "#FFFFFF", TextAnchor.UpperLeft, editable: !anyDrop && !unfocused, selectable: true);
            gui.textMaxSize = 16;
            if (typed != shown) _name = typed;
            gui.TextField(new Rect(30f, 130f, 120f, 30f), Text.Map, 16, Label);
            gui.TextField(new Rect(30f, 165f, 120f, 30f), Text.Mode, 16, Label);
            if (gunGame) gui.TextField(new Rect(30f, 200f, 120f, 30f), Text.Path, 16, Label);

            gui.TextField(new Rect(370f, 95f, 100f, 30f), Text.Players, 16, Label);
            // The slider (188 px) draws its value 60 px to its left, as in Settings.
            _players = Mathf.RoundToInt(gui.FloatSlider(new Vector2(480f, 103f), _players, 2f, 30f, showText: true));
            _realism = gui.HardcoreToggle(new Vector2(370f, 130f), _realism);
            gui.TextField(new Rect(410f, 132f, 280f, 30f), Text.Realism, 16, _realism ? "#FFFFFF" : Label);
            gui.TextField(new Rect(370f, 165f, 100f, 30f), Text.Weather, 16, Label);
            var box = new Rect(40f, 0f, 220f, 30f);
            if (gunGame) _twoKills = gui.CheckBox(new Vector2(370f, 200f), _twoKills, box, Text.TwoKills, 16, Label);

            string about = gunGame ? GunPaths.All[_pathIndex].Description : Text.ModeDescription(CurrentMode);
            if (gunGame) about = Text.ModeDescription(CurrentMode) + "\n" + about;
            if (gunGame && _twoKills) about += " " + Text.TwoKillsDescription;
            if (_realism) about += "\n" + Text.RealismDescription;
            gui.TextLabel(new Rect(30f, 236f, 640f, 90f), about, 14, Grey, TextAnchor.UpperLeft);

            // BOTS
            gui.Picture(new Vector2(22f, 330f), gui.server_window[11]);
            gui.TextField(new Rect(30f, 330f, 600f, 50f), Text.Bots, 16, Blue);
            gui.TextField(new Rect(30f, 365f, 120f, 30f), Text.BotCount, 16, Label);
            // Every player on this PC needs a place of their own in the match.
            int botRoom = Mathf.Max(0, _players - Couch.Couch.Players);
            _bots = Mathf.Clamp(_bots, 0, botRoom);
            _bots = Mathf.RoundToInt(gui.FloatSlider(new Vector2(150f, 373f), _bots, 0f, botRoom, showText: true));
            gui.TextField(new Rect(370f, 365f, 100f, 30f), Text.Difficulty, 16, _bots > 0 ? Label : Grey);
            gui.TextField(new Rect(30f, 405f, 120f, 30f), Text.Accounts, 16, _bots > 0 ? Label : Grey);
            _mixed = gui.CheckBox(new Vector2(370f, 405f), _mixed, box, Text.Mixed, 16, Label);
            _chat = gui.CheckBox(new Vector2(30f, 445f), _chat, box, Text.BotChat, 16, Label);
            _antics = gui.CheckBox(new Vector2(250f, 445f), _antics, box, Text.BotAntics, 16, Label);
            if (_bots == 0) gui.TextLabel(new Rect(30f, 480f, 440f, 30f), Text.NoBots, 14, Grey, TextAnchor.UpperLeft);

            if (gui.mainMenuButtons[1] != null) SelfTest.LiveTargets.Note("create", new Rect(492f, 500f, gui.mainMenuButtons[1].width, gui.mainMenuButtons[1].height));
            if (gui.Button(new Vector2(492f, 500f), gui.mainMenuButtons[0], gui.mainMenuButtons[1], gui.mainMenuButtons[1], Text.Create, 15, "#adb0af").Clicked)
            {
                gui.EndGroup();
                gui.EndGroup();
                Create(form);
                return;
            }
            bool close = GUI.Button(new Rect(656f, 25f, CWGUI.p.closeButtonSmall.normal.background.width, CWGUI.p.closeButtonSmall.normal.background.height), string.Empty, CWGUI.p.closeButtonSmall)
                         || (!anyDrop && !unfocused && Event.current.type == EventType.KeyUp && Event.current.keyCode == KeyCode.Escape);
            gui.EndGroup();

            // Lists last, lowest first, so an open list covers what is under it; each is frozen
            // while another is open so one click never reaches two controls.
            if (_bots > 0)
            {
                // Near the bottom of the window: this list opens upwards.
                gui.BeginGroup(DropUpRect(inner, 150f, 403f), unfocused || (AnyDrop && !_accountsDrop));
                KexWidgets.DropDown(gui, DropUpPos, ref _accountsScroll, ref _accountsDrop, Text.AccountNames, ref _accounts, openUp: true);
                gui.EndGroup();
                gui.BeginGroup(DropRect(inner, 465f, 363f), unfocused || (AnyDrop && !_diffDrop));
                string[] diffs = { Text.DifficultyName(0), Text.DifficultyName(1), Text.DifficultyName(2), Text.DifficultyName(3) };
                form.DropDown(DropPos, ref _diffScroll, ref _diffDrop, diffs, ref _difficulty);
                gui.EndGroup();
            }
            else _diffDrop = _accountsDrop = false;
            if (gunGame)
            {
                gui.BeginGroup(DropRect(inner, 150f, 198f), unfocused || (AnyDrop && !_pathDrop));
                form.DropDown(DropPos, ref _pathScroll, ref _pathDrop, GunPaths.All, ref _pathIndex);
                gui.EndGroup();
            }
            else _pathDrop = false;
            gui.BeginGroup(DropRect(inner, 465f, 163f), unfocused || (AnyDrop && !_weatherDrop));
            form.DropDown(DropPos, ref _weatherScroll, ref _weatherDrop, Text.WeatherNames, ref _weather);
            gui.EndGroup();
            gui.BeginGroup(DropRect(inner, 150f, 163f), unfocused || (AnyDrop && !_modeDrop));
            form.DropDown(DropPos, ref _modeScroll, ref _modeDrop, _modeNames, ref _modeIndex);
            gui.EndGroup();
            gui.BeginGroup(DropRect(inner, 150f, 128f), unfocused || (AnyDrop && !_mapDrop));
            int pick = Math.Max(0, Array.IndexOf(_playable, _map));
            form.DropDown(DropPos, ref _mapScroll, ref _mapDrop, _playableNames, ref pick);
            gui.EndGroup();
            int map = _playable[Mathf.Clamp(pick, 0, _playable.Length - 1)];
            if (map != _map)
            {
                _map = map;
                RebuildModes();
            }
            gui.EndGroup();

            if (close)
            {
                Save();
                form.Hide(0.35f);
                Peer.Info = null;
            }
        }

        // ---------------------------------------------------------------- hosting

        /// <summary>
        /// The game loads your weapon setups (suits) a moment after the menu appears, and its
        /// loader dereferences them while hosting. Until they are in, CREATE waits for them.
        /// </summary>
        internal static bool WeaponDataReady()
        {
            try
            {
                var suits = MasteringSuitsInfo.Instance.Suits;
                return suits != null && MainGUI.Instance != null && suits.ContainsKey(MainGUI.Instance.CurrentSuitIndex);
            }
            catch { return false; }
        }

        private const float WeaponDataWait = 20f;
        private static ServerGUI _pendingForm;
        private static float _pendingUntil;

        /// <summary>Called every frame: finishes a CREATE that waited for the weapon setups.</summary>
        internal static void Tick()
        {
            if (_pendingForm == null) return;
            if (WeaponDataReady() && Players.PlayerTabs.ReadyToHost())
            {
                ServerGUI form = _pendingForm;
                _pendingForm = null;
                Create(form);
            }
            else if (Time.realtimeSinceStartup > _pendingUntil)
            {
                _pendingForm = null;
                Plugin.Log.LogWarning("create game: player one's profile or weapon setups never loaded, not hosting");
                Utility.ShowDisconnectReason(Language.ServerCreation, Language.ServerCreationFailed);
            }
        }

        private static void Create(ServerGUI form)
        {
            // The match is hosted as player one, with player one's weapon setups loaded.
            if (!WeaponDataReady() || !Players.PlayerTabs.ReadyToHost())
            {
                if (_pendingForm == null)
                {
                    _pendingForm = form;
                    _pendingUntil = Time.realtimeSinceStartup + WeaponDataWait;
                    Plugin.Log.LogInfo("create game: waiting for player one's profile and weapon setups");
                }
                return;
            }
            Save();
            int mode = CurrentMode;
            bool gunGame = mode == KexMatch.GunGameMode;
            var map = Globals.I.maps[_map];

            var info = NewHostInfo();
            Peer.Info = info;
            info.MapIndex = _map;
            info.MapName = map.Name;
            info.Name = string.IsNullOrEmpty(_name) ? DefaultName() : _name;
            info.MaxPlayers = _players;
            info.GameMode = gunGame ? GameMode.Deathmatch : (GameMode)mode;
            info.Hardcore = _realism;
            info.ForceNAT = false;

            GunGameServer.Arm(gunGame, GunPaths.All[_pathIndex]);
            _bots = Mathf.Clamp(_bots, 0, Mathf.Max(0, _players - Couch.Couch.Players));
            BotsLink.Queue(_bots, _difficulty, _mixed, _chat, _antics, KexConfig.BotGameLevel.Value);
            Plugin.Log.LogInfo("create game: " + map.Name + ", " + Text.ModeName(mode)
                               + (gunGame ? " (" + GunPaths.All[_pathIndex].Id + (_twoKills ? ", two kills" : string.Empty) + ")" : string.Empty)
                               + (_realism ? ", realism" : string.Empty) + ", " + KexConfig.Weather.Value + ", " + _players + " slots, " + _bots + " bots ("
                               + KexConfig.BotGameLevel.Value + " accounts)");

            EventFactory.Call("HideSearchGames", null);
            form.Hide(0.35f);
            Peer.IsHidden = false;
            Peer.IsHost = true;
            GunGameServer.CreatingFromWindow = true;
            Peer.CreateServer();
        }
    }
}
