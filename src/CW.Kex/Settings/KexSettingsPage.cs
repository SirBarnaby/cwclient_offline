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
    /// Every CW Kex setting in the game's Settings window, under tabs of its own in the game's tab
    /// strip: movement, gun game, sound, weather, HDR and PhysX, display, players. The page is
    /// opened with the CW KEX tab that <see cref="SettingsRows"/> adds to the game's own strip and
    /// drawn with the game's own widgets. If the page ever fails to draw, it closes for the session
    /// and the old rows on the Game and Video &amp; Audio tabs come back.
    /// </summary>
    [HarmonyPatch(typeof(SettingsGUI), "InterfaceGUI")]
    internal static class KexSettingsPage
    {
        private const string Blue = "#62aeea", Label = "#dfdfdf", Grey = "#9d9d9d";
        private const float X = 120f, Step = 31f, Top = 70f;
        // The game's own tabs stand at 23, 112, 201... on this line.
        private const float TabX = 23f, TabStep = 89f, TabY = 23f;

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
            // The groups are tabs in the game's own strip, drawn the way the game draws GAME, VIDEO/AUDIO and CONTROLS.
            string[] groups = Text.KexGroups;
            _group = TabStrip(gui, groups, _group, new Vector2(TabX, TabY));
            // Where the game's tabs have OK.
            bool back = gui.Button(new Vector2(295f, 500f), gui.mainMenuButtons[0], gui.mainMenuButtons[1], gui.mainMenuButtons[1], Text.Back, 15, "#adb0af").Clicked;

            _y = Top;
            switch (_group)
            {
                case 0: Movement(gui); break;
                case 1: GunGame(gui); break;
                case 2: Sound(gui); break;
                case 3: Weather(gui); break;
                case 4: HdrAndPhysX(gui); break;
                case 5: Display(gui); break;
                default: Players(gui); break;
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
            Check(gui, Text.LenientJump, KexConfig.LenientJump, KexConfig.SourceMovement.Value);
            Slide(gui, Text.JumpBob, KexConfig.JumpBob, 0f, 2f, Percent(KexConfig.JumpBob.Value), 0.01f);
            Choice(gui, Text.WalkingBob, KexConfig.ViewBobStyle, Text.WalkingBobStyles);
            if (KexConfig.ViewBobStyle.Value == 1) Slide(gui, Text.WalkingBobAmount, KexConfig.ViewBobAmount, 0f, 2f, Percent(KexConfig.ViewBobAmount.Value), 0.01f);
            Check(gui, Text.TarkovRecoil, KexConfig.TarkovRecoil);
            Slide(gui, Text.TarkovRecoilStrength, KexConfig.TarkovRecoilStrength, 0.5f, 1.5f, Percent(KexConfig.TarkovRecoilStrength.Value), 0.01f);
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

        private static int _soundPage;

        /// <summary>Three pages under SOUND, picked with the game's own tab buttons in a second row.</summary>
        private static void Sound(MainGUI gui)
        {
            _soundPage = SubTabs(gui, Text.SoundPages, _soundPage);
            switch (_soundPage)
            {
                case 0: Speakers(gui); break;
                case 1: SteamAudio(gui); break;
                default: Gunfire(gui); break;
            }
        }

        private static void Speakers(MainGUI gui)
        {
            Header(gui, Text.SecondSpeakerHeader);
            DeviceRow(gui, 0, Text.SecondSpeaker);
            bool menu = KexConfig.SecondSpeakerPlays.Value >= 1;
            bool newMenu = gui.CheckBox(new Vector2(X, _y), menu, new Rect(40f, 0f, 400f, 30f), Text.MenuSoundsToo, 16, string.IsNullOrEmpty(KexConfig.SecondSpeakerDevice.Value) ? Grey : Label);
            if (newMenu != menu) KexConfig.SecondSpeakerPlays.Value = newMenu ? 1 : 0;
            _y += Step;
            Slide(gui, Text.Volume, KexConfig.SecondSpeakerVolume, 0f, 1f, Percent(KexConfig.SecondSpeakerVolume.Value), 0.01f);
        }

        private static void SteamAudio(MainGUI gui)
        {
            Header(gui, Text.SteamAudioHeader);
            Check(gui, Text.SteamAudio, KexConfig.SteamAudio);
            bool on = KexConfig.SteamAudio.Value;
            if (on && !string.IsNullOrEmpty(Fx.Audio.Reverb.Status)) Note(gui, Fx.Audio.Reverb.Status, 1);
            Slide(gui, Text.ReverbAmount, KexConfig.ReverbAmount, 0f, 4f, Percent(KexConfig.ReverbAmount.Value), 0.01f);
            Slide(gui, Text.GunfireRing, KexConfig.GunfireRing, 0f, 4f, Percent(KexConfig.GunfireRing.Value), 0.01f);
            Check(gui, Text.TraceMap, KexConfig.ReverbTrace, on);
            Check(gui, Text.Muffle, KexConfig.MuffleBehindWalls, on);
            Check(gui, Text.ReverbPerSound, KexConfig.ReverbPerSound, on);
        }

        private static void Gunfire(MainGUI gui)
        {
            Header(gui, Text.GunfireHeader);
            Check(gui, Text.FarGunfire, KexConfig.FarGunfire);
            Check(gui, Text.GunfireEchoes, KexConfig.GunfireEchoes);
            Slide(gui, Text.EchoLevel, KexConfig.EchoLevel, 0f, 4f, Percent(KexConfig.EchoLevel.Value), 0.01f);
            Slide(gui, Text.EchoTail, KexConfig.EchoTail, 0.5f, 3f, Percent(KexConfig.EchoTail.Value), 0.01f);
            Header(gui, Text.AudioHdrHeader);
            Slide(gui, Text.LoudMoments, KexConfig.AudioHdr, 0f, 2f, KexConfig.AudioHdr.Value <= 0f ? Text.Off : Percent(KexConfig.AudioHdr.Value), 0.01f);
            Slide(gui, Text.HdrRange, KexConfig.HdrRange, 20f, 60f, KexConfig.HdrRange.Value.ToString("0") + " dB", 1f);
            Slide(gui, Text.HdrRecovery, KexConfig.HdrRecovery, 1f, 10f, KexConfig.HdrRecovery.Value.ToString("0.0") + Text.Seconds, 0.1f);
            Note(gui, Text.AudioHdrNote, 3);
        }

        /// <summary>A second row of the game's tab buttons under the main strip; returns the one picked.</summary>
        private static int SubTabs(MainGUI gui, string[] names, int picked)
        {
            picked = TabStrip(gui, names, picked, new Vector2(X, _y - 6f));
            _y += Step + 12f;
            return picked;
        }

        /// <summary>A row of tabs drawn the way the game draws GAME, VIDEO/AUDIO and CONTROLS; returns the one picked.</summary>
        private static int TabStrip(MainGUI gui, string[] names, int picked, Vector2 origin)
        {
            for (int i = 0; i < names.Length; i++)
            {
                var at = new Vector2(origin.x + i * TabStep, origin.y);
                if (i == picked) gui.ButtonSelected(new ButtonState(h: false, c: false, s: true), at, gui.server_window[14], gui.server_window[15], gui.server_window[16], names[i], 15, "#FFFFFF");
                else if (gui.Button(at, gui.server_window[14], gui.server_window[15], gui.server_window[16], names[i], 15, "#FFFFFF").Clicked) picked = i;
            }
            return picked;
        }

        private static void Weather(MainGUI gui)
        {
            Choice(gui, Text.RainDetail, KexConfig.RainQuality, Text.LowMediumHigh);
            Check(gui, Text.RainOnLens, KexConfig.ScreenDrops);
            Check(gui, Text.WetSurfaces, KexConfig.WetSurfaces);
            Check(gui, Text.PuddleReflections, KexConfig.PuddleReflections);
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
        }

        /// <summary>Which renderer the game starts with, and HDR on the display.</summary>
        private static void Display(MainGUI gui)
        {
            Header(gui, Text.RendererHeader);
            bool eleven = string.Equals(KexConfig.Renderer.Value, "Direct3D11", StringComparison.OrdinalIgnoreCase);
            string[] renderers = Text.RendererNames;
            int picked = Steps(gui, Text.Renderer, eleven ? 1 : 0, 2, renderers[eleven ? 1 : 0], 110f);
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

        private static int _controlsPlayer = 1;
        // The device being dragged to, and whose: it is set when the mouse lets go, so the devices
        // the knob passes on its way are not taken from the players who have them.
        private static int _dragDevice = -1, _dragPlayer;

        /// <summary>
        /// How many play on this PC, and what each of the four plays with and hears through. CW.Bots
        /// reads the devices and keeps these settings.
        /// </summary>
        private static void Players(MainGUI gui)
        {
            if (!BotsLink.HasBots)
            {
                Note(gui, Text.SplitNeedsBots, 2);
                return;
            }
            int players = BotsLink.Get("SplitPlayers", 1);
            string[] names = Text.SplitPlayerNames;
            int count = Steps(gui, Text.SplitPlayers, players - 1, 4, names[Mathf.Clamp(players, 1, 4) - 1]) + 1;
            if (count != players) BotsLink.SetNow("SplitPlayers", count);
            BotCheck(gui, Text.SplitStacked, "SplitStacked", false, players == 2);
            _y += 8f;

            int p = Mathf.Clamp(Steps(gui, Text.ControlsPlayer, _controlsPlayer - 1, 4, Text.PlayerName(_controlsPlayer), 120f) + 1, 1, 4);
            _controlsPlayer = p;

            string[] devices = Text.DeviceNames;
            int device = Mathf.Clamp(Mathf.RoundToInt(BotsLink.Ask("GetPlayer", p == 1 ? 0f : p - 1f, p, "Device")), 0, devices.Length - 1);
            int shown = _dragDevice >= 0 && _dragPlayer == p ? Mathf.Clamp(_dragDevice, 0, devices.Length - 1) : device;
            int picked = Steps(gui, Text.ControlsDevice, shown, devices.Length, devices[shown], 180f);
            if (picked != shown)
            {
                _dragDevice = picked;
                _dragPlayer = p;
            }
            if (_dragDevice >= 0 && !Input.GetMouseButton(0))
            {
                if (_dragPlayer == p && _dragDevice != device) BotsLink.Call("SetPlayer", p, "Device", (float)_dragDevice);
                _dragDevice = -1;
            }
            // CW.Bots' device numbers: gamepads, the two sets of keys on a shared keyboard, the mouse alone.
            bool pad = device >= 1 && device <= 4, keys = device == 5 || device == 6, mouseAlone = device == 10;
            // While some player has a keyboard and mouse of their own, CW.Bots tells them all apart.
            string seen = BotsLink.Get("InputDevices", string.Empty);
            bool own = !pad && !keys && seen.Length > 0;

            float look = BotsLink.Ask("GetPlayer", 1f, p, "LookSpeed");
            string speed = pad ? Text.SplitStickSpeed : keys ? Text.ControlsKeySpeed : Text.ControlsMouseSpeed;
            float newLook = Mathf.Round(Slider(gui, speed, look, 0.3f, 3f, "x" + look.ToString("0.0")) * 10f) / 10f;
            if (Mathf.Abs(newLook - look) > 0.001f) BotsLink.Call("SetPlayer", p, "LookSpeed", newLook);
            PlayerCheck(gui, Text.SplitInvertY, p, "InvertLook", true);
            PlayerCheck(gui, Text.SplitAimAssist, p, "AimSlowdown", pad || keys);

            int layout = 0;
            if (own)
            {
                // In place of the gamepad's buttons: which keyboards and mice have shown up, and counting them again.
                gui.TextField(new Rect(X, _y, 330f, 30f), Text.OwnDevices(seen), 16, Label);
                if (gui.Button(new Vector2(X + 340f, _y - 4f), gui.server_window[14], gui.server_window[15], gui.server_window[16], Text.Renumber, 15, "#FFFFFF").Clicked)
                    BotsLink.Call("ForgetInputDevices");
                _y += Step;
            }
            else
            {
                string[] layouts = Text.PadLayouts;
                layout = Mathf.Clamp(Mathf.RoundToInt(BotsLink.Ask("GetPlayer", 0f, p, "PadLayout")), 0, layouts.Length - 1);
                gui.color = new Color(1f, 1f, 1f, pad ? 1f : 0.45f);
                int newLayout = Steps(gui, Text.ControlsButtons, layout, layouts.Length, layouts[layout], 140f);
                gui.color = Color.white;
                if (pad && newLayout != layout) BotsLink.Call("SetPlayer", p, "PadLayout", (float)newLayout);
            }
            // Players two to four can each have a speaker of their own; player one has the PC's.
            if (p > 1) DeviceRow(gui, p - 1, Text.PlayerSpeaker);

            if (pad)
            {
                Note(gui, Text.PadLayoutHelp(layout), 3);
                Note(gui, Text.PlayersNote(BotsLink.Get("KeyboardPlayer", 1), BotsLink.Get("Gamepads", "0000")), 3);
            }
            else if (keys)
            {
                string set = string.Empty;
                try { set = BotsLink.AskText("KeySet", string.Empty, device); }
                catch (Exception) { /* an older CW.Bots: the help shows dashes */ }
                Note(gui, Text.KeySetHelp(set, device == 6), 4);
                // The game's own keys walk on W A S D as well.
                int keyboard = BotsLink.Get("KeyboardPlayer", 0);
                Note(gui, device == 5 && keyboard >= 1 && keyboard != p && seen.Length == 0 ? Text.KeyClash(keyboard) : Text.KeySetNote, 2);
            }
            else if (own)
            {
                Note(gui, Text.OwnDevicesHelp, 4);
                Note(gui, Text.OwnDevicesNote, 2);
            }
            else if (mouseAlone)
            {
                Note(gui, Text.MouseAloneHelp, 3);
                Note(gui, Text.ThreeOnOne, 2);
            }
            else
            {
                Note(gui, Text.PlayersNote(BotsLink.Get("KeyboardPlayer", 1), BotsLink.Get("Gamepads", "0000")), 3);
                Note(gui, Text.SharedKeyboardHint, 3);
            }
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
            int v = Steps(gui, text, now, names.Length, names[now]);
            if (v != entry.Value) entry.Value = v;
        }

        private static Texture2D _white;

        /// <summary>
        /// A slider for a handful of choices. The game's slider picture has six marks at fixed places,
        /// so a knob with fewer stops came to rest between them; this one draws a track of the same
        /// look with one mark for each choice, right where the knob stops.
        /// </summary>
        private static int Steps(MainGUI gui, string text, int value, int count, string shown, float shownWidth = 70f)
        {
            gui.TextField(new Rect(X, _y, 260f - shownWidth, 30f), text, 16, Label);
            gui.TextLabel(new Rect(X + 235f - shownWidth, _y, shownWidth, 30f), shown, 16, "#FFFFFF", TextAnchor.UpperRight);
            Texture2D picture = gui.settings_window[3];
            float x = X + 245f, y = _y + 8f, w = picture.width, h = picture.height;
            _y += Step;
            if (count < 2) return value;

            if (_white == null)
            {
                _white = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                _white.SetPixel(0, 0, Color.white);
                _white.Apply();
            }
            Color before = GUI.color;
            GUI.color = new Color(72f / 255f, 76f / 255f, 79f / 255f, before.a);
            float mid = y + Mathf.Floor(h / 2f) - 1f, from = x;
            for (int i = 0; i < count; i++)
            {
                bool end = i == 0 || i == count - 1;
                float left = Mathf.Clamp(Mathf.Round(x + i * w / (count - 1)) - 1f, x, x + w - 2f);
                if (end) GUI.DrawTexture(new Rect(left, y, 2f, h), _white);
                else GUI.DrawTexture(new Rect(left, y + 2f, 2f, h - 4f), _white);
                // The line between two marks, with the small gap the game leaves beside a mark in the middle.
                if (i > 0)
                {
                    float to = end ? left : left - 3f;
                    if (to > from) GUI.DrawTexture(new Rect(from, mid, to - from, 2f), _white);
                }
                from = end ? left + 2f : left + 5f;
            }
            GUI.color = before;
            if (gui.disabled) return value;
            return Mathf.Clamp(Mathf.RoundToInt(GUI.HorizontalSlider(new Rect(x - 5f, y, w + 10f, h), value, 0f, count - 1)), 0, count - 1);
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
            gui.TextField(new Rect(X, _y, 240f, 30f), text, 16, Label);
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
            const float listX = X + 245f - 8f;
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
