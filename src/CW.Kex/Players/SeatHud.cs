using System;
using UnityEngine;

namespace CW.Kex.Players
{
    /// <summary>
    /// The HUD in an extra player's split-screen view, drawn with the game's own HUD art, fonts and
    /// layout (BattleScreenGUI.GameGUI): health bottom left, ammunition and the gun's name bottom right,
    /// the four-piece crosshair. It is scaled into the view the same way player one's HUD is.
    /// CW.Bots owns the soldier and hands the numbers over; nothing here reads a player object.
    /// </summary>
    internal static class SeatHud
    {
        private static BattleScreenGUI _hud;

        // numbers: 0 health (0-100, -1 unknown), 1 rounds in the gun, 2 rounds in the bag, 3 alive, 4 aiming, 5 hurt fade,
        //          6 kill fade, 7 device connected, 8 seconds since death, 9 device, 10 keyboard player, 11 views
        // texts:   0 name, 1 gun, 2 kill line, 3 killed by, 4 device name
        internal static bool Draw(int player, Rect view, float[] n, string[] t)
        {
            if (n == null || t == null || n.Length < 12 || t.Length < 5) return false;
            MainGUI gui = MainGUI.Instance;
            if (_hud == null) _hud = Forms.Get(typeof(BattleScreenGUI)) as BattleScreenGUI;
            if (gui == null || _hud == null || _hud.hp == null || CWGUI.p == null) return false;
            if (Event.current.type != EventType.Repaint) return true;

            float w = Screen.width, h = Screen.height;
            float scale = Mathf.Min(view.width / w, view.height / h);
            float x = view.x + (view.width - w * scale) * 0.5f, y = view.y + (view.height - h * scale) * 0.5f;
            Matrix4x4 before = GUI.matrix;
            Color guiColor = GUI.color, menuColor = gui.color;
            GUI.matrix = Matrix4x4.TRS(new Vector3(x, y, 0f), Quaternion.identity, new Vector3(scale, scale, 1f)) * before;
            try
            {
                Body(gui, _hud, player, w, h, n, t);
            }
            finally
            {
                GUI.matrix = before;
                GUI.color = guiColor;
                gui.color = menuColor;
            }
            return true;
        }

        private static void Body(MainGUI gui, BattleScreenGUI hud, int player, float w, float h, float[] n, string[] t)
        {
            bool alive = n[3] > 0.5f, connected = n[7] > 0.5f, hardcore = Peer.HardcoreMode;
            string name = SeatProfiles.NickOf(player) ?? t[0];

            if (!connected)
            {
                gui.color = Color.white;
                // n[9] is CW.Bots' device number; n[12] says the keyboards and mice are being told apart.
                int device = Mathf.RoundToInt(n[9]);
                bool own = n.Length > 12 && n[12] > 0.5f;
                string what;
                if (device >= 1 && device <= 4) what = Text.ConnectDevice(t[4]);
                else if (device >= 7 && device <= 9) what = Text.UseOwnDevice(device - 5, false);
                else if (own) what = Text.UseOwnDevice(1, device == 10);
                else what = device == 10 ? Text.MouseTaken : Text.KeyboardTaken;
                gui.TextLabel(new Rect(0f, h * 0.42f, w, 40f), what, 20, "#FFFFFF_Micra", TextAnchor.MiddleCenter);
                gui.TextLabel(new Rect(0f, h * 0.42f + 44f, w, 30f), name, 16, "#62AEEA", TextAnchor.MiddleCenter);
                return;
            }
            if (!alive)
            {
                if (!string.IsNullOrEmpty(t[3]) && n[8] < 8f)
                {
                    gui.color = Color.white;
                    gui.TextLabel(new Rect(0f, h * 0.42f, w, 30f), Language.YouKilled, 16, "#FFFFFF_Micra", TextAnchor.MiddleCenter);
                    gui.TextLabel(new Rect(0f, h * 0.42f + 30f, w, 40f), t[3], 22, "#CC0000_Micra", TextAnchor.MiddleCenter);
                }
                return;
            }
            if (Main.UserInfo.settings.graphics.HideInterface) return;

            // Health: the icon and number go red while hurt, and show as the game's own setting says.
            float health = n[0];
            if (health >= 0f)
            {
                float hit = health < 25f ? 1f : (n[5] > 0f ? n[5] : -1f);
                bool show = hardcore ? health < 15f : (Main.UserInfo.settings.graphics.AllwaysShowHP || hit > 0f || health < 25f);
                GUI.color = new Color(hit < 0f ? 1f : 0.72f + (1f - hit), hit > 0f ? 1f - hit : 1f, hit > 0f ? 1f - hit : 1f, show ? 1f : 0f);
                GUI.DrawTexture(new Rect(10f, h - 55f, hud.hp.width, hud.hp.height), hud.hp);
                GUI.Label(new Rect(18 + hud.hp.width, h - 53f, 150f, 300f), health.ToString("F0"), CWGUI.p.healthStyle);
                GUI.color = Color.white;
            }

            // Ammunition and the gun, bottom right. Without hardcore rules it is always there.
            int clips = Mathf.RoundToInt(n[1]), bag = Mathf.RoundToInt(n[2]);
            if (!hardcore)
            {
                gui.color = clips < 6 ? new Color(0.72f, 0f, 0f, 1f) : Color.white;
                gui.TextLabel(new Rect(w - 194f, h - 110f, 110f, 100f), clips, 30, "#FFFFFF_Micra", TextAnchor.LowerRight);
                gui.TextLabel(new Rect(w - 167f, h - 112f, 110f, 100f), "/", 30, "#FFFFFF_Micra", TextAnchor.LowerRight);
                gui.color = Color.white;
                gui.TextLabel(new Rect(w - 59f, h - 36f, 100f, 100f), bag, 14, "#FFFFFF_Micra");
                gui.TextLabel(new Rect(w - 528f, h - 37f, 350f, 100f), t[1] ?? string.Empty, 14, "#FFFFFF_Micra", TextAnchor.UpperRight);
                if (clips == 0 && bag == 0 && hud.NO_AMMO != null) gui.Picture(new Vector2(w - 158f, h - 63f), hud.NO_AMMO);
            }
            else if (clips == 0 && bag == 0 && hud.NO_AMMO != null)
            {
                gui.color = Color.white;
                gui.Picture(new Vector2(w - 125f, h - 50f), hud.NO_AMMO);
            }

            // The kill line, where the game's own banner sits.
            if (n[6] > 0f && !string.IsNullOrEmpty(t[2]))
            {
                gui.color = new Color(1f, 1f, 1f, Mathf.Clamp01(n[6] * 2f));
                gui.TextLabel(new Rect(0f, h * 0.27f, w, 30f), t[2], 16, "#FFFFFF_Micra", TextAnchor.MiddleCenter);
            }

            // Crosshair: the game's four pieces around the centre; it closes up and fades while aiming.
            if (!hardcore && hud.crossLeft != null && hud.crossRight != null && hud.crossUp != null && hud.crossDown != null)
            {
                bool aiming = n[4] > 0.5f;
                int gap = aiming ? 8 : 16;
                float cx = (int)(w / 2f) - 1, cy = (int)(h / 2f) - 1;
                gui.color = new Color(1f, 1f, 1f, aiming ? 0.15f : 1f);
                gui.PictureCentereNoScale(new Vector2(cx - gap, cy), hud.crossLeft, Vector2.one);
                gui.PictureCentereNoScale(new Vector2(cx + gap, cy), hud.crossRight, Vector2.one);
                gui.PictureCentereNoScale(new Vector2(cx, cy - gap), hud.crossUp, Vector2.one);
                gui.PictureCentereNoScale(new Vector2(cx, cy + gap), hud.crossDown, Vector2.one);
            }
        }
    }
}
