using System;
using BepInEx.Configuration;
using CW.Kex.Audio;
using CW.Kex.ServerCreator;
using CW.Kex.UI;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Settings
{
    /// <summary>
    /// Every CW Kex setting on one page of the game's Settings window, in groups: movement, gun
    /// game, sound, weather, HDR and PhysX, split-screen, each player's controls. The page is opened with the CW KEX button
    /// on the Game and Video &amp; Audio tabs and drawn with the game's own widgets, in place of the
    /// tab that was showing. If the page ever fails to draw, it closes for the session and the old
    /// rows on the two tabs come back (see <see cref="SettingsRows"/>).
    /// </summary>
    [HarmonyPatch(typeof(SettingsGUI), "InterfaceGUI")]
    internal static class KexSettingsPage
    {
        private const string Blue = "#62aeea", Label = "#dfdfdf", Grey = "#9d9d9d";
        private const float X = 240f, Step = 31f, Top = 70f;

        /// <summary>The page is showing instead of the game's tabs.</summary>
        internal static bool Open;

        /// <summary>Drawing failed once: the page stays shut and the old rows are used.</summary>
        internal static bool Broken;

        private static int _group;

        /// <summary>Opens the page on one of its groups (the self-test photographs each).</summary>
        internal static void ShowGroup(int group)
        {
            _group = Mathf.Clamp(group, 0, Text.KexGroups.Length - 1);
            Open = true;
        }
        private static float _y;

        // Device lists: 0 the second speaker, 1 to 3 the speakers of players two to four.
        private static readonly bool[] Drops = new bool[4];
        private static readonly Vector2[] DropScroll = new Vector2[4];
        private static readonly float[] DropY = new float[4];
        private static readonly bool[] DropShown = new bool[4];
        private static string[] _playerItems = new string[0];

        private static bool AnyDrop { get { return Drops[0] || Drops[1] || Drops[2] || Drops[3]; } }

        [HarmonyPrefix]
        private static bool Prefix(SettingsGUI __instance)
        {
            if (!Open || Broken) return true;
            MainGUI gui = __instance.gui;
            if (gui == null || gui.games_bg == null) return true;
            if (KexWidgets.DrawSafely(gui, "CW Kex settings page", () => Draw(__instance, gui))) return false;
            Broken = true;
            Open = false;
            Plugin.Log.LogWarning("the CW Kex settings page could not be drawn; its settings stay in BepInEx\\config\\com.cw.kex.cfg and the old rows are back on the Game and Video & Audio tabs");
            return true;
        }

        private static void Draw(SettingsGUI form, MainGUI gui)
        {
            bool unfocused = form.windowID != gui.FocusedWindow;
            bool frozen = unfocused || AnyDrop;
            for (int i = 0; i < DropShown.Length; i++) DropShown[i] = false;

            gui.color = new Color(1f, 1f, 1f, form.visibility);
            gui.BeginGroup(new Rect(Screen.width / 2 - gui.Width / 2, Screen.height / 2 - gui.Height / 2, gui.Width, gui.Height), unfocused);
            gui.Picture(new Vector2(50f, 40f), gui.games_bg);
            var inner = new Rect(50f, 40f, gui.games_bg.width, gui.games_bg.height);

            gui.BeginGroup(inner, frozen);
            gui.ButtonSelected(new ButtonState(h: false, c: false, s: true), new Vector2(23f, 23f), gui.server_window[14], gui.server_window[15], gui.server_window[16], Text.KexSettingsTitle, 15, "#FFFFFF");
            gui.Picture(new Vector2(22f, 60f), gui.server_window[11]);

            string[] groups = Text.KexGroups;
            for (int i = 0; i < groups.Length; i++)
            {
                if (gui.Button(new Vector2(22f, Top + 5f + i * 38f), gui.mainMenuButtons[0], gui.mainMenuButtons[1], gui.mainMenuButtons[1], groups[i], 15, i == _group ? "#FFFFFF" : "#8c8f8e").Clicked)
                    _group = i;
            }
            bool back = gui.Button(new Vector2(22f, 500f), gui.mainMenuButtons[0], gui.mainMenuButtons[1], gui.mainMenuButtons[1], Text.Back, 15, "#adb0af").Clicked;

            _y = Top;
            switch (_group)
            {
                case 0: Movement(gui); break;
                case 1: GunGame(gui); break;
                case 2: Sound(gui); break;
                case 3: Weather(gui); break;
                case 4: HdrAndPhysX(gui); break;
                case 5: Display(gui); break;
                case 6: SplitScreen(gui); break;
                default: Controls(gui); break;
            }

            bool close = GUI.Button(new Rect(656f, 25f, CWGUI.p.closeButtonSmall.normal.background.width, CWGUI.p.closeButtonSmall.normal.background.height), string.Empty, CWGUI.p.closeButtonSmall);
            bool escape = !frozen && Event.current.type == EventType.KeyUp && Event.current.keyCode == KeyCode.Escape;
            gui.EndGroup();

            // The device lists last, so an open list covers the rows under it; each is frozen while another is open.
            for (int i = DropShown.Length - 1; i >= 0; i--)
            {
                if (!DropShown[i]) { Drops[i] = false; continue; }
                DrawDeviceList(gui, inner, i, unfocused);
            }
            gui.EndGroup();

            if (back || escape) Leave();
            if (close)
            {
                Leave();
                EventFactory.Call("HideSettings", null);
            }
        }

        private static void Leave()
        {
            Open = false;
            for (int i = 0; i < Drops.Length; i++) Drops[i] = false;
        }

        // ---------------------------------------------------------------- groups

        private static void Movement(MainGUI gui)
        {
            Check(gui, Text.SourceMovement, KexConfig.SourceMovement);
            Check(gui, Text.ViewRoll, KexConfig.ViewRoll);
            Check(gui, Text.GroundStick, KexConfig.GroundStick, KexConfig.SourceMovement.Value);
            Check(gui, Text.SmoothCrouch, KexConfig.SmoothCrouch);
            Slide(gui, Text.CrouchTime, KexConfig.CrouchTime, 0.05f, 0.4f, KexConfig.CrouchTime.Value.ToString("0.00") + Text.Seconds, 0.01f);
            Check(gui, Text.SmoothHosting, KexConfig.SmoothHosting);
            Note(gui, Text.MovementNote);
        }

        private static void GunGame(MainGUI gui)
        {
            Check(gui, Text.KnifeSteals, KexConfig.GunKnifeSteals);
            Check(gui, Text.SuicideDemotes, KexConfig.GunSuicideDemotes);
            Check(gui, Text.TwoKills, KexConfig.GunTwoKills);
            Check(gui, Text.GunHolster, KexConfig.GunHolster);
            int minutes = Mathf.RoundToInt(Slider(gui, Text.TimeLimit, KexConfig.GunTimeLimitMinutes.Value, 5f, 60f, KexConfig.GunTimeLimitMinutes.Value + Text.Minutes));
            if (minutes != KexConfig.GunTimeLimitMinutes.Value) KexConfig.GunTimeLimitMinutes.Value = minutes;
            Note(gui, Text.GunGameNote);
        }

        private static void Sound(MainGUI gui)
        {
            Header(gui, Text.SecondSpeakerHeader);
            DeviceRow(gui, 0, Text.SecondSpeaker);
            bool menu = KexConfig.SecondSpeakerPlays.Value >= 1;
            bool newMenu = gui.CheckBox(new Vector2(X, _y), menu, new Rect(40f, 0f, 400f, 30f), Text.MenuSoundsToo, 16, string.IsNullOrEmpty(KexConfig.SecondSpeakerDevice.Value) ? Grey : Label);
            if (newMenu != menu) KexConfig.SecondSpeakerPlays.Value = newMenu ? 1 : 0;
            _y += Step;
            Slide(gui, Text.Volume, KexConfig.SecondSpeakerVolume, 0f, 1f, Percent(KexConfig.SecondSpeakerVolume.Value), 0.01f);

            Header(gui, Text.SteamAudioHeader);
            Check(gui, Text.SteamAudio, KexConfig.SteamAudio);
            bool on = KexConfig.SteamAudio.Value;
            if (on && !string.IsNullOrEmpty(Fx.Audio.Reverb.Status)) Note(gui, Fx.Audio.Reverb.Status, 1);
            Slide(gui, Text.ReverbAmount, KexConfig.ReverbAmount, 0f, 2f, Percent(KexConfig.ReverbAmount.Value), 0.01f);
            Slide(gui, Text.GunfireRing, KexConfig.GunfireRing, 0f, 1f, Percent(KexConfig.GunfireRing.Value), 0.01f);
            Check(gui, Text.TraceMap, KexConfig.ReverbTrace, on);
            Check(gui, Text.Muffle, KexConfig.MuffleBehindWalls, on);
        }

        private static void Weather(MainGUI gui)
        {
            Choice(gui, Text.RainDetail, KexConfig.RainQuality, Text.LowMediumHigh);
            Check(gui, Text.RainOnLens, KexConfig.ScreenDrops);
            Check(gui, Text.WetSurfaces, KexConfig.WetSurfaces);
            Slide(gui, Text.WeatherVolume, KexConfig.WeatherVolume, 0f, 1f, Percent(KexConfig.WeatherVolume.Value), 0.01f);
            Note(gui, Text.WeatherNote);
        }

        private static void HdrAndPhysX(MainGUI gui)
        {
            Header(gui, "HDR");
            Check(gui, Text.Hdr, KexConfig.Hdr);
            bool on = KexConfig.Hdr.Value;
            if (on && !string.IsNullOrEmpty(Fx.Hdr.HdrPipeline.Problem)) Note(gui, Fx.Hdr.HdrPipeline.Problem, 1);
            Slide(gui, Text.HdrSun, KexConfig.HdrSun, 1f, 2.5f, "x" + KexConfig.HdrSun.Value.ToString("0.0"), 0.1f);
            Check(gui, Text.HdrEye, KexConfig.HdrEyeAdaptation, on);
            Slide(gui, Text.HdrExposure, KexConfig.HdrExposure, 0.5f, 2f, "x" + KexConfig.HdrExposure.Value.ToString("0.0"), 0.1f);
            Slide(gui, Text.HdrBloom, KexConfig.HdrBloom, 0f, 1.5f, Percent(KexConfig.HdrBloom.Value), 0.01f);
            Check(gui, Text.HdrMuzzle, KexConfig.HdrMuzzleFlash, on);
            Check(gui, Text.HdrSunGlow, KexConfig.HdrSunGlow, on);

            Header(gui, "PHYSX");
            Choice(gui, Text.PhysX, KexConfig.PhysXEffects, Text.OffLowHigh);
            Check(gui, Text.PhysXCasings, KexConfig.PhysXCasings, KexConfig.PhysXEffects.Value > 0);
        }

        /// <summary>Which renderer the game starts with, and HDR on the display.</summary>
        private static void Display(MainGUI gui)
        {
            Header(gui, Text.RendererHeader);
            bool eleven = string.Equals(KexConfig.Renderer.Value, "Direct3D11", StringComparison.OrdinalIgnoreCase);
            string[] renderers = Text.RendererNames;
            int picked = Mathf.RoundToInt(Slider(gui, Text.Renderer, eleven ? 1f : 0f, 0f, 1f, renderers[eleven ? 1 : 0], 110f));
            if (picked != (eleven ? 1 : 0)) KexConfig.Renderer.Value = picked == 1 ? "Direct3D11" : "Direct3D9";
            bool running11 = Fx.Dx11.ShaderPack.OnDirect3D11;
            string running = SystemInfo.graphicsDeviceVersion ?? string.Empty;
            int cut = running.IndexOf('[');
            if (cut > 0) running = running.Substring(0, cut).Trim();
            Note(gui, Text.RendererNote(running, (picked == 1) != running11), 2);

            Header(gui, Text.HdrDisplayHeader);
            gui.color = new Color(1f, 1f, 1f, running11 ? 1f : 0.45f);
            Choice(gui, Text.HdrDisplay, KexConfig.HdrDisplay, Text.AutoOnOff);
            string status = Fx.Hdr.HdrOutput.Status;
            if (!string.IsNullOrEmpty(status)) Note(gui, status, 2);
            int peak = KexConfig.HdrPeak.Value;
            int shownPeak = Fx.Hdr.HdrOutput.DisplayPeak > 0 ? Fx.Hdr.HdrOutput.DisplayPeak : 1000;
            int newPeak = Mathf.RoundToInt(Slider(gui, Text.HdrPeak, peak < 400 ? 350f : peak, 350f, 4000f, peak < 400 ? Text.HdrPeakAuto(shownPeak) : peak + Text.Nits, 120f) / 50f) * 50;
            if (newPeak < 400) newPeak = 0;
            if (newPeak != peak && running11) KexConfig.HdrPeak.Value = newPeak;
            SlideInt(gui, Text.HdrPaper, KexConfig.HdrPaperWhite, 80, 500, 10, running11);
            SlideInt(gui, Text.HdrUi, KexConfig.HdrUi, 80, 500, 10, running11);
            gui.color = Color.white;
            Note(gui, Text.HdrDisplayNote, 3);
        }

        private static void SlideInt(MainGUI gui, string text, ConfigEntry<int> entry, int min, int max, int snap, bool live)
        {
            int v = Mathf.RoundToInt(Slider(gui, text, entry.Value, min, max, entry.Value + Text.Nits, 90f) / snap) * snap;
            if (live && v != entry.Value) entry.Value = Mathf.Clamp(v, min, max);
        }

        private static void SplitScreen(MainGUI gui)
        {
            if (!BotsLink.HasBots)
            {
                Note(gui, Text.SplitNeedsBots, 2);
                return;
            }
            int players = BotsLink.Get("SplitPlayers", 1);
            string[] names = Text.SplitPlayerNames;
            int picked = Mathf.RoundToInt(Slider(gui, Text.SplitPlayers, players, 1f, 4f, names[Mathf.Clamp(players, 1, 4) - 1]));
            if (picked != players) BotsLink.SetNow("SplitPlayers", picked);
            BotCheck(gui, Text.SplitStacked, "SplitStacked", false, players == 2);

            Header(gui, Text.SplitSpeakers);
            DeviceRow(gui, 1, Text.SplitPlayerNames[1]);
            DeviceRow(gui, 2, Text.SplitPlayerNames[2]);
            DeviceRow(gui, 3, Text.SplitPlayerNames[3]);
            Note(gui, Text.SplitNote(BotsLink.Get("Gamepads", "0000")), 2);
        }

        private static int _controlsPlayer = 1;

        /// <summary>What each of the four players plays with. CW.Bots reads the devices and keeps these settings.</summary>
        private static void Controls(MainGUI gui)
        {
            if (!BotsLink.HasBots)
            {
                Note(gui, Text.SplitNeedsBots, 2);
                return;
            }
            int p = Mathf.Clamp(Mathf.RoundToInt(Slider(gui, Text.ControlsPlayer, _controlsPlayer, 1f, 4f, Text.PlayerName(_controlsPlayer), 120f)), 1, 4);
            _controlsPlayer = p;

            string[] devices = Text.DeviceNames;
            int device = Mathf.Clamp(Mathf.RoundToInt(BotsLink.Ask("GetPlayer", p == 1 ? 0f : p - 1f, p, "Device")), 0, devices.Length - 1);
            int newDevice = Mathf.RoundToInt(Slider(gui, Text.ControlsDevice, device, 0f, devices.Length - 1, devices[device], 160f));
            if (newDevice != device) BotsLink.Call("SetPlayer", p, "Device", (float)newDevice);
            bool pad = device != 0;

            float look = BotsLink.Ask("GetPlayer", 1f, p, "LookSpeed");
            float newLook = Mathf.Round(Slider(gui, pad ? Text.SplitStickSpeed : Text.ControlsMouseSpeed, look, 0.3f, 3f, "x" + look.ToString("0.0")) * 10f) / 10f;
            if (Mathf.Abs(newLook - look) > 0.001f) BotsLink.Call("SetPlayer", p, "LookSpeed", newLook);
            PlayerCheck(gui, Text.SplitInvertY, p, "InvertLook", true);
            PlayerCheck(gui, Text.SplitAimAssist, p, "AimSlowdown", pad);

            string[] layouts = Text.PadLayouts;
            int layout = Mathf.Clamp(Mathf.RoundToInt(BotsLink.Ask("GetPlayer", 0f, p, "PadLayout")), 0, layouts.Length - 1);
            gui.color = new Color(1f, 1f, 1f, pad ? 1f : 0.45f);
            int newLayout = Mathf.RoundToInt(Slider(gui, Text.ControlsButtons, layout, 0f, layouts.Length - 1, layouts[layout], 140f));
            gui.color = Color.white;
            if (pad && newLayout != layout) BotsLink.Call("SetPlayer", p, "PadLayout", (float)newLayout);
            if (pad) Note(gui, Text.PadLayoutHelp(layout), 3);

            Note(gui, Text.ControlsNote(BotsLink.Get("KeyboardPlayer", 1), BotsLink.Get("Gamepads", "0000")), 4);
        }

        private static void PlayerCheck(MainGUI gui, string text, int player, string name, bool matters)
        {
            bool now = BotsLink.Ask("GetPlayer", 0f, player, name) > 0.5f;
            bool v = gui.CheckBox(new Vector2(X, _y), now, new Rect(40f, 0f, 400f, 30f), text, 16, matters ? Label : Grey);
            if (v != now) BotsLink.Call("SetPlayer", player, name, v ? 1f : 0f);
            _y += Step;
        }

        // ---------------------------------------------------------------- rows

        private static void Header(MainGUI gui, string text)
        {
            gui.TextField(new Rect(X, _y, 430f, 30f), text, 16, Blue);
            _y += Step;
        }

        private static void Note(MainGUI gui, string text, int lines = 3)
        {
            gui.TextLabel(new Rect(X, _y + 4f, 440f, 20f * lines), text, 14, Grey, TextAnchor.UpperLeft);
            _y += 6f + 20f * lines;
        }

        private static void Check(MainGUI gui, string text, ConfigEntry<bool> entry, bool matters = true)
        {
            bool v = gui.CheckBox(new Vector2(X, _y), entry.Value, new Rect(40f, 0f, 400f, 30f), text, 16, matters ? Label : Grey);
            if (v != entry.Value) entry.Value = v;
            _y += Step;
        }

        private static void BotCheck(MainGUI gui, string text, string name, bool fallback, bool matters)
        {
            bool now = BotsLink.Get(name, fallback);
            bool v = gui.CheckBox(new Vector2(X, _y), now, new Rect(40f, 0f, 400f, 30f), text, 16, matters ? Label : Grey);
            if (v != now) BotsLink.SetNow(name, v);
            _y += Step;
        }

        /// <summary>A labelled slider with its value written out; returns the slider's position.</summary>
        private static float Slider(MainGUI gui, string text, float value, float min, float max, string shown, float shownWidth = 70f)
        {
            gui.TextField(new Rect(X, _y, 260f - shownWidth, 30f), text, 16, Label);
            gui.TextLabel(new Rect(X + 235f - shownWidth, _y, shownWidth, 30f), shown, 16, "#FFFFFF", TextAnchor.UpperRight);
            float v = gui.FloatSlider(new Vector2(X + 245f, _y + 8f), Mathf.Clamp(value, min, max), min, max, showText: false);
            _y += Step;
            return v;
        }

        private static void Slide(MainGUI gui, string text, ConfigEntry<float> entry, float min, float max, string shown, float snap)
        {
            float v = Mathf.Round(Slider(gui, text, entry.Value, min, max, shown) / snap) * snap;
            if (Mathf.Abs(v - entry.Value) > snap * 0.5f) entry.Value = v;
        }

        private static void Choice(MainGUI gui, string text, ConfigEntry<int> entry, string[] names)
        {
            int now = Mathf.Clamp(entry.Value, 0, names.Length - 1);
            int v = Mathf.RoundToInt(Slider(gui, text, now, 0f, names.Length - 1, names[now]));
            if (v != entry.Value) entry.Value = v;
        }

        private static string Percent(float v) { return Mathf.RoundToInt(v * 100f) + "%"; }

        // ---------------------------------------------------------------- device lists

        private static ConfigEntry<string> DeviceEntry(int which)
        {
            switch (which)
            {
                case 0: return KexConfig.SecondSpeakerDevice;
                case 1: return KexConfig.SplitSpeaker2;
                case 2: return KexConfig.SplitSpeaker3;
                default: return KexConfig.SplitSpeaker4;
            }
        }

        /// <summary>A row whose device list is drawn later, on top of everything else.</summary>
        private static void DeviceRow(MainGUI gui, int which, string text)
        {
            gui.TextField(new Rect(X, _y, 200f, 30f), text, 16, Label);
            DropY[which] = _y;
            DropShown[which] = true;
            _y += Step + 4f;
        }

        private static void DrawDeviceList(MainGUI gui, Rect inner, int which, bool unfocused)
        {
            SettingsRows.RefreshDevices(gui, AnyDrop, KexConfig.SecondSpeakerDevice.Value, KexConfig.SplitSpeaker2.Value, KexConfig.SplitSpeaker3.Value, KexConfig.SplitSpeaker4.Value);
            string[] names = SettingsRows.DeviceNames, items = SettingsRows.DeviceItems;
            if (which > 0)
            {
                // For a player, the first choice is not "off" but "the same speakers as player one".
                if (_playerItems.Length != items.Length) _playerItems = new string[items.Length];
                Array.Copy(items, _playerItems, items.Length);
                if (_playerItems.Length > 0) _playerItems[0] = Text.SameAsPlayerOne;
                items = _playerItems;
            }
            ConfigEntry<string> entry = DeviceEntry(which);
            int index = Math.Max(0, Array.IndexOf(names, entry.Value));
            int picked = index;
            bool frozen = unfocused || (AnyDrop && !Drops[which]);
            // Rows low in the window open their list upwards.
            bool up = DropY[which] > 300f;
            const float listX = 485f - 8f;
            if (up)
            {
                gui.BeginGroup(new Rect(inner.x + listX, inner.y + DropY[which] - 2f - 160f, 240f, 200f), frozen);
                KexWidgets.DropDown(gui, new Vector2(8f, 160f), ref DropScroll[which], ref Drops[which], items, ref picked, openUp: true);
            }
            else
            {
                gui.BeginGroup(new Rect(inner.x + listX, inner.y + DropY[which] - 2f, 240f, 200f), frozen);
                KexWidgets.DropDown(gui, new Vector2(8f, 0f), ref DropScroll[which], ref Drops[which], items, ref picked);
            }
            gui.EndGroup();
            if (picked != index && picked < names.Length)
            {
                entry.Value = names[picked];
                if (which == 0) SecondSpeakerPreview.Queue();
            }
        }
    }
}
