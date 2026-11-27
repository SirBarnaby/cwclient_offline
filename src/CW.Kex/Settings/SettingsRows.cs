using System;
using System.Collections.Generic;
using CW.Kex.Audio;
using CW.Kex.UI;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Settings
{
    /// <summary>
    /// The way into the CW Kex settings from the game's own Settings window: a CW KEX tab in the
    /// game's tab strip, after its own tabs. Before the page existed, a few switches sat on the
    /// GAME and VIDEO &amp; AUDIO tabs; they are still here and come back if the page cannot be drawn.
    /// </summary>
    [HarmonyPatch(typeof(SettingsGUI), "InterfaceGUI")]
    internal static class SettingsRows
    {
        private const string LabelColor = "#dfdfdf";

        private static bool _speakerDrop;
        private static Vector2 _speakerScroll;
        private static string[] _speakerItems = new string[0];
        private static string[] _speakerNames = new string[0];
        private static float _nextDeviceList;

        [HarmonyPostfix]
        private static void Postfix(SettingsGUI __instance)
        {
            bool rows = __instance.settingsState == SettingsState.GAME || __instance.settingsState == SettingsState.VIDEO_AUDIO;
            if (KexSettingsPage.Open || (KexSettingsPage.Broken && !rows))
            {
                _speakerDrop = false;
                return;
            }
            MainGUI gui = __instance.gui;
            if (gui == null || gui.games_bg == null) return;

            bool nativeListOpen = __instance.resDropDown || __instance.textureDropDown || __instance.shadowDropDown
                                  || __instance.lightingDropDown || __instance.physicsDropDown;
            bool unfocused = __instance.windowID != gui.FocusedWindow;
            KexWidgets.DrawSafely(gui, "settings rows", () =>
            {
                gui.color = new Color(1f, 1f, 1f, __instance.visibility);
                gui.BeginGroup(new Rect(Screen.width / 2 - gui.Width / 2, Screen.height / 2 - gui.Height / 2, gui.Width, gui.Height), unfocused);
                gui.BeginGroup(new Rect(50f, 40f, gui.games_bg.width, gui.games_bg.height), unfocused || nativeListOpen);
                bool game = __instance.settingsState == SettingsState.GAME;
                if (!KexSettingsPage.Broken)
                {
                    // The game's tabs stand at 23, 112, 201, 290 (network) and 379 (bonuses); ours is the next one.
                    if (gui.Button(new Vector2(468f, 23f), gui.server_window[14], gui.server_window[15], gui.server_window[16], Text.KexSettingsButton, 15, "#FFFFFF").Clicked)
                        KexSettingsPage.Open = true;
                }
                else if (game) DrawGameTab(gui);
                else DrawAudioRows(gui);
                gui.EndGroup();
                gui.EndGroup();
            });
        }

        /// <summary>Two more rows in the game tab's check box column (it steps 30 px from 175).</summary>
        private static void DrawGameTab(MainGUI gui)
        {
            var label = new Rect(40f, 0f, 600f, 50f);
            bool source = gui.CheckBox(new Vector2(110f, 415f), KexConfig.SourceMovement.Value, label, Text.SourceMovement, 16, LabelColor);
            if (source != KexConfig.SourceMovement.Value) KexConfig.SourceMovement.Value = source;
            bool roll = gui.CheckBox(new Vector2(110f, 445f), KexConfig.ViewRoll.Value, label, Text.ViewRoll, 16, LabelColor);
            if (roll != KexConfig.ViewRoll.Value) KexConfig.ViewRoll.Value = roll;
        }

        /// <summary>Right of the volume sliders: name, device list (opens upwards), menu sounds.</summary>
        private static void DrawAudioRows(MainGUI gui)
        {
            RefreshDevices(gui, _speakerDrop, KexConfig.SecondSpeakerDevice.Value);
            gui.TextField(new Rect(480f, 410f, 200f, 50f), Text.SecondSpeaker, 16, LabelColor);

            bool menu = KexConfig.SecondSpeakerPlays.Value >= 1;
            bool newMenu = gui.CheckBox(new Vector2(480f, 470f), menu, new Rect(40f, 0f, 200f, 50f), Text.MenuSoundsToo, 16,
                                        string.IsNullOrEmpty(KexConfig.SecondSpeakerDevice.Value) ? "#9d9d9d" : LabelColor);
            if (newMenu != menu) KexConfig.SecondSpeakerPlays.Value = newMenu ? 1 : 0;

            int index = Array.IndexOf(_speakerNames, KexConfig.SecondSpeakerDevice.Value);
            if (index < 0) index = 0;
            int picked = index;
            KexWidgets.DropDown(gui, new Vector2(485f, 440f), ref _speakerScroll, ref _speakerDrop, _speakerItems, ref picked, openUp: true);
            if (picked != index)
            {
                KexConfig.SecondSpeakerDevice.Value = _speakerNames[picked];
                SecondSpeakerPreview.Queue();
            }
        }

        /// <summary>Device names as saved in the settings, in list order; the first, empty, is "off".</summary>
        internal static string[] DeviceNames { get { return _speakerNames; } }

        /// <summary>The same list as shown: shortened to fit the list's width.</summary>
        internal static string[] DeviceItems { get { return _speakerItems; } }

        /// <summary>"Off", every output Windows lists, and each saved one that is unplugged.</summary>
        internal static void RefreshDevices(MainGUI gui, bool listOpen, params string[] saved)
        {
            if (Time.realtimeSinceStartup < _nextDeviceList && !listOpen) return;
            if (listOpen && _speakerItems.Length > 0) return; // keep the list still while it is open
            _nextDeviceList = Time.realtimeSinceStartup + 2f;

            var names = new List<string> { string.Empty };
            var items = new List<string> { Text.Off };
            foreach (string n in WaveOut.DeviceNames())
            {
                if (names.Contains(n)) continue;
                names.Add(n);
                items.Add(KexWidgets.Fit(gui, n));
            }
            foreach (string one in saved)
            {
                if (string.IsNullOrEmpty(one) || names.Contains(one)) continue;
                names.Add(one);
                items.Add(KexWidgets.Fit(gui, one + " " + Text.SpeakerUnplugged));
            }
            _speakerNames = names.ToArray();
            _speakerItems = items.ToArray();
        }
    }
}
