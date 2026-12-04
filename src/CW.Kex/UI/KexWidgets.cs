using System;
using UnityEngine;

namespace CW.Kex.UI
{
    /// <summary>Copies of the game's own widgets where it has no reusable one.</summary>
    internal static class KexWidgets
    {
        /// <summary>
        /// Draws extra interface on top of a game window. The game's groups leave their
        /// "disabled" flag set for whatever draws next, so it is restored; after an error any
        /// group left open is closed so the rest of the interface keeps its offsets.
        /// </summary>
        internal static bool DrawSafely(MainGUI gui, string what, Action draw)
        {
            bool wasDisabled = gui.disabled;
            int depth = gui.lastUpper.Count;
            try
            {
                draw();
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError(what + ": " + e);
                while (gui.lastUpper.Count > depth) gui.EndGroup();
                return false;
            }
            finally
            {
                gui.disabled = wasDisabled;
            }
        }

        /// <summary>Shortens <paramref name="text"/> with an ellipsis so it fits a drop-down button.</summary>
        internal static string Fit(MainGUI gui, string text, float width = 160f, int size = 17)
        {
            if (string.IsNullOrEmpty(text) || gui.fontDNC57 == null || gui.CalcWidth(text, gui.fontDNC57, size) <= width) return text;
            string cut = text;
            while (cut.Length > 1 && gui.CalcWidth(cut + "...", gui.fontDNC57, size) > width) cut = cut.Substring(0, cut.Length - 1);
            return cut.TrimEnd() + "...";
        }

        /// <summary>
        /// The game's drop-down (ServerGUI.DropDown / SettingsGUI lists): same button, arrow,
        /// list art, rows and close-on-outside-click. <paramref name="openUp"/> hangs the list
        /// above the button for rows near the bottom of a window.
        /// </summary>
        internal static void DropDown(MainGUI gui, Vector2 pos, ref Vector2 scroll, ref bool open, string[] items, ref int index, bool openUp = false)
        {
            if (items.Length == 0) return;
            if (index < 0 || index >= items.Length) index = 0;

            Texture2D button = gui.mainMenuButtons[0];
            Texture2D back = gui.settings_window[4];
            if (gui.Button(pos, button, gui.mainMenuButtons[1], gui.mainMenuButtons[1], items[index], 17, "#FFFFFF").Clicked)
                open = !open;
            if (!open)
            {
                gui.Picture(new Vector2(pos.x + 165f, pos.y + 8f), gui.settings_window[2]);
                return;
            }

            float row = button.height + 5;
            float backY = openUp ? pos.y - back.height : pos.y + button.height;
            var listRect = new Rect(pos.x - 5f, backY + 4f, back.width - 5, back.height - 8);
            gui.Picture(new Vector2(pos.x - 5f, backY), back);

            float maxScroll = items.Length * row - 112f;
            if (scroll.y > maxScroll) scroll.y = maxScroll;
            gui.BeginGroup(new Rect(0f, 0f, 4096f, 4096f), false);
            bool scrolls = items.Length > 4;
            if (scrolls)
            {
                gui.Picture(new Vector2(pos.x + 200f, backY + 3f), gui.settings_window[7]);
                scroll = gui.BeginScrollView(listRect, scroll, new Rect(0f, 0f, back.width - 25, items.Length * row + 40f));
            }
            else
            {
                gui.BeginGroup(listRect);
            }
            for (int i = 0; i < items.Length; i++)
            {
                if (gui.Button(new Vector2(4f, row * i + 3f), null, gui.mainMenuButtons[1], gui.mainMenuButtons[1], items[i], 17).Clicked)
                {
                    open = false;
                    index = i;
                }
            }
            if (scrolls) gui.EndScrollView();
            else gui.EndGroup();
            gui.EndGroup();

            if (open && Couch.CouchInput.GetMouseButtonDown(0) && !gui.inRect(listRect, gui.upper, gui.cursorPosition)
                && !gui.inRect(new Rect(pos.x, pos.y, button.width, button.height), gui.upper, gui.cursorPosition))
                open = false;
        }
    }
}
