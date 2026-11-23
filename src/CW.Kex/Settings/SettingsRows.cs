using System;
using System.Collections.Generic;
using CW.Kex.Audio;
using CW.Kex.UI;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Settings
{
    /// <summary>
    /// Our switches inside the game's own Settings window, drawn with its widgets:
    /// GAME tab - Source-style movement and view roll, under the existing check boxes;
    /// VIDEO &amp; AUDIO tab - the second speaker, beside the volume sliders.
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
            if (__instance.settingsState != SettingsState.GAME && __instance.settingsState != SettingsState.VIDEO_AUDIO)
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
                if (__instance.settingsState == SettingsState.GAME) DrawGameTab(gui);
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
            RefreshDevices(gui);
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

        /// <summary>"Off", every output Windows lists, and the saved one if it is unplugged.</summary>
        private static void RefreshDevices(MainGUI gui)
        {
            if (Time.realtimeSinceStartup < _nextDeviceList && !_speakerDrop) return;
            if (_speakerDrop && _speakerItems.Length > 0) return; // keep the list still while it is open
            _nextDeviceList = Time.realtimeSinceStartup + 2f;

            var names = new List<string> { string.Empty };
            var items = new List<string> { Text.Off };
            foreach (string n in WaveOut.DeviceNames())
            {
                if (names.Contains(n)) continue;
                names.Add(n);
                items.Add(KexWidgets.Fit(gui, n));
            }
            string saved = KexConfig.SecondSpeakerDevice.Value;
            if (!string.IsNullOrEmpty(saved) && !names.Contains(saved))
            {
                names.Add(saved);
                items.Add(KexWidgets.Fit(gui, saved + " " + Text.SpeakerUnplugged));
            }
            _speakerNames = names.ToArray();
            _speakerItems = items.ToArray();
        }
    }
}
