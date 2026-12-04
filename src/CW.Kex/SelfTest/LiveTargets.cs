using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.SelfTest
{
    /// <summary>
    /// Where the buttons the live self-test clicks were last drawn, in the game window's own pixels
    /// (top left 0,0), so that it can move the real cursor onto them and click as a person would.
    /// Only kept while a live test runs.
    /// </summary>
    internal static class LiveTargets
    {
        internal static bool On;

        private static readonly Dictionary<string, Rect> Rects = new Dictionary<string, Rect>();
        private static readonly Dictionary<string, int> Frames = new Dictionary<string, int>();

        /// <summary>From a drawing pass: the button <paramref name="name"/> is at <paramref name="gui"/> (GUI coordinates of the current group).</summary>
        internal static void Note(string name, Rect gui)
        {
            if (!On || Event.current == null || Event.current.type != EventType.Repaint) return;
            Vector2 a = GUIUtility.GUIToScreenPoint(new Vector2(gui.xMin, gui.yMin));
            Vector2 b = GUIUtility.GUIToScreenPoint(new Vector2(gui.xMax, gui.yMax));
            Rects[name] = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
            Frames[name] = Time.frameCount;
        }

        /// <summary>The button's place if it was drawn in the last few frames.</summary>
        internal static bool Find(string name, out Rect rect)
        {
            int frame;
            if (Rects.TryGetValue(name, out rect) && Frames.TryGetValue(name, out frame) && Time.frameCount - frame <= 5) return true;
            rect = default(Rect);
            return false;
        }
    }

    /// <summary>The main menu's column of buttons, each noted as "menu:" and its text while a live test runs.</summary>
    [HarmonyPatch(typeof(MainGUI), "IncrementedHeightButton")]
    internal static class LiveMenuButtons
    {
        private static void Prefix(ref Vector2 pos, Texture2D over, string text)
        {
            if (!LiveTargets.On || string.IsNullOrEmpty(text)) return;
            LiveTargets.Note("menu:" + text, new Rect(pos.x, pos.y, over != null ? over.width : 64f, over != null ? over.height : 64f));
        }
    }
}
