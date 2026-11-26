using UnityEngine;

namespace CW.Bots.Split
{
    /// <summary>
    /// The HUD inside an extra player's view: crosshair, health, the gun and its ammunition, a red
    /// edge when hit, the name of whoever they just killed, and what to do when no gamepad is there.
    /// Player one keeps the game's own HUD.
    /// </summary>
    internal static class SplitHud
    {
        private static Texture2D _white;
        private static GUIStyle _text, _big;

        internal static void Draw(Seat s)
        {
            Ensure();
            Rect px = s.View.pixelRect;
            var r = new Rect(px.x, Screen.height - px.y - px.height, px.width, px.height);
            float unit = Mathf.Max(0.6f, r.height / 540f);
            float now = Time.time;
            // With CW Kex installed the view gets the game's own HUD art; this plain one is the fallback.
            if (SeatLink.DrawHud(s, r, now)) return;
            _text.fontSize = Mathf.RoundToInt(15f * unit);
            _big.fontSize = Mathf.RoundToInt(22f * unit);

            // Hit: the edges flash red and fade.
            float hurt = 1f - (now - s.HurtAt) / 0.45f;
            if (hurt > 0f)
            {
                var red = new Color(0.8f, 0.05f, 0.03f, 0.45f * hurt);
                float edge = 26f * unit;
                Fill(new Rect(r.x, r.y, r.width, edge), red);
                Fill(new Rect(r.x, r.yMax - edge, r.width, edge), red);
                Fill(new Rect(r.x, r.y + edge, edge, r.height - 2f * edge), red);
                Fill(new Rect(r.xMax - edge, r.y + edge, edge, r.height - 2f * edge), red);
            }

            string name = s.Agent.Brain != null ? s.Agent.Brain.Name : string.Empty;
            float pad = 14f * unit, line = 22f * unit;
            Label(new Rect(r.x + pad, r.yMax - pad - 2f * line, r.width * 0.5f, line), "P" + s.Number + "  " + name, _text, TextAnchor.LowerLeft, Color.white);

            if (!s.Connected)
            {
                Label(new Rect(r.x, r.y + r.height * 0.4f, r.width, 2f * line), "Player " + s.Number + ": " + (Controls.Device(s.Number) == Controls.KeyboardMouse ? "another player has the keyboard and mouse" : "connect " + Controls.DeviceName(s.Number)), _big, TextAnchor.MiddleCenter, Color.white);
                Label(new Rect(r.x, r.y + r.height * 0.4f + 2f * line, r.width, line), "The bot keeps this soldier still until you do.", _text, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.7f));
                return;
            }

            if (!s.Alive)
            {
                string by = string.IsNullOrEmpty(s.KilledBy) || now - s.DiedAt > 8f ? string.Empty : "Killed by " + s.KilledBy;
                Label(new Rect(r.x, r.y + r.height * 0.42f, r.width, 2f * line), by, _big, TextAnchor.MiddleCenter, Color.white);
                Label(new Rect(r.x, r.y + r.height * 0.42f + 2f * line, r.width, line), "Back in a moment", _text, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.7f));
                return;
            }

            // Crosshair: four ticks that leave the centre open, tighter while aiming.
            float cx = r.x + r.width * 0.5f, cy = r.y + r.height * 0.5f;
            float gap = (s.WantsAim ? 3f : 7f) * unit, len = 7f * unit, thick = Mathf.Max(2f, 2f * unit);
            var cross = new Color(1f, 1f, 1f, 0.9f);
            Fill(new Rect(cx - gap - len, cy - thick * 0.5f, len, thick), cross);
            Fill(new Rect(cx + gap, cy - thick * 0.5f, len, thick), cross);
            Fill(new Rect(cx - thick * 0.5f, cy - gap - len, thick, len), cross);
            Fill(new Rect(cx - thick * 0.5f, cy + gap, thick, len), cross);

            // Health, bottom left.
            if (s.Health >= 0f)
            {
                float shown = s.Health <= 1.001f ? s.Health * 100f : s.Health;
                float frac = Mathf.Clamp01(shown / 100f);
                var bar = new Rect(r.x + pad, r.yMax - pad - 10f * unit, 150f * unit, 8f * unit);
                Fill(bar, new Color(0f, 0f, 0f, 0.5f));
                Fill(new Rect(bar.x, bar.y, bar.width * frac, bar.height), frac > 0.35f ? new Color(0.85f, 0.9f, 0.85f, 0.95f) : new Color(0.9f, 0.25f, 0.2f, 0.95f));
                Label(new Rect(bar.xMax + 8f * unit, bar.y - 8f * unit, 80f * unit, line), Mathf.CeilToInt(shown).ToString(), _text, TextAnchor.MiddleLeft, Color.white);
            }

            // Gun and ammunition, bottom right.
            Label(new Rect(r.xMax - pad - r.width * 0.5f, r.yMax - pad - 2f * line, r.width * 0.5f, line), s.Weapon ?? string.Empty, _text, TextAnchor.LowerRight, new Color(1f, 1f, 1f, 0.8f));
            Label(new Rect(r.xMax - pad - r.width * 0.5f, r.yMax - pad - line, r.width * 0.5f, line), s.Clips + " / " + s.Bag, _big, TextAnchor.LowerRight,
                  s.Clips == 0 ? new Color(0.95f, 0.3f, 0.25f) : Color.white);

            float kill = 1f - (now - s.KillAt) / 2.5f;
            if (kill > 0f && !string.IsNullOrEmpty(s.KillText))
                Label(new Rect(r.x, cy + 40f * unit, r.width, 2f * line), "+ " + s.KillText, _big, TextAnchor.MiddleCenter, new Color(1f, 0.86f, 0.4f, Mathf.Clamp01(kill * 2f)));
        }

        /// <summary>Thin dark lines where the views meet.</summary>
        internal static void Borders(int views, bool stacked)
        {
            Ensure();
            var dark = new Color(0f, 0f, 0f, 0.9f);
            float w = Screen.width, h = Screen.height;
            const float t = 2f;
            if (views == 2 && !stacked) { Fill(new Rect(w * 0.5f - t * 0.5f, 0f, t, h), dark); return; }
            Fill(new Rect(0f, h * 0.5f - t * 0.5f, w, t), dark);
            if (views > 2) Fill(new Rect(w * 0.5f - t * 0.5f, 0f, t, h), dark);
            // Three players leave the fourth quarter empty: it is blacked out.
            if (views == 3) Fill(new Rect(w * 0.5f, h * 0.5f, w * 0.5f, h * 0.5f), Color.black);
        }

        private static void Fill(Rect r, Color c)
        {
            Color before = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, _white);
            GUI.color = before;
        }

        private static void Label(Rect r, string text, GUIStyle style, TextAnchor anchor, Color color)
        {
            if (string.IsNullOrEmpty(text)) return;
            style.alignment = anchor;
            // A dark copy one pixel down and right keeps the text readable on any background.
            style.normal.textColor = new Color(0f, 0f, 0f, 0.75f * color.a);
            GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, style);
            style.normal.textColor = color;
            GUI.Label(r, text, style);
        }

        private static void Ensure()
        {
            if (_white == null)
            {
                _white = new Texture2D(1, 1, TextureFormat.ARGB32, false);
                _white.SetPixel(0, 0, Color.white);
                _white.Apply();
                _white.hideFlags = HideFlags.HideAndDontSave;
            }
            if (_text == null)
            {
                _text = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, wordWrap = false };
                _big = new GUIStyle(_text);
            }
        }
    }
}
