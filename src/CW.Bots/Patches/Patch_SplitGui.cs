using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CW.Bots.Patches
{
    /// <summary>
    /// In split-screen, player one's view is part of the screen, so the game's in-match HUD (which
    /// always draws for the whole screen) is scaled into that part, centred, for as long as the
    /// mouse is captured by the game. With the cursor free (team choice, scoreboard, menus) the
    /// HUD draws full size as usual, so everything on it stays clickable where it is drawn.
    /// Forms.GameGUI only walks the list of forms; it reads none of the game's guarded properties.
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_SplitGui
    {
        private static bool _scaled;
        private static Matrix4x4 _before;

        private static MethodBase TargetMethod()
        {
            Type forms = AccessTools.TypeByName("Forms");
            return forms == null ? null : AccessTools.Method(forms, "GameGUI");
        }

        private static bool Prepare() { return TargetMethod() != null; }

        private static void Prefix()
        {
            _scaled = false;
            if (Split.SplitScreen.Views <= 1 || !Screen.lockCursor) return;
            Rect r = Split.SplitScreen.MainGuiRect;
            float scale = Mathf.Min(r.width / Screen.width, r.height / Screen.height);
            float x = r.x + (r.width - Screen.width * scale) * 0.5f, y = r.y + (r.height - Screen.height * scale) * 0.5f;
            _before = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(new Vector3(x, y, 0f), Quaternion.identity, new Vector3(scale, scale, 1f)) * _before;
            _scaled = true;
        }

        private static Exception Finalizer(Exception __exception)
        {
            if (_scaled) GUI.matrix = _before;
            _scaled = false;
            return __exception;
        }
    }
}
