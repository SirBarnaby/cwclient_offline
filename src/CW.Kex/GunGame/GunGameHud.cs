using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.GunGame
{
    /// <summary>
    /// Gun game on screen, in the game's own banner style: a level strip above the XP bars and the
    /// task-progress banner (right side) whenever your level changes.
    /// </summary>
    [HarmonyPatch]
    internal static class GunGameHud
    {
        private const float BannerTime = 3f;
        private static float _bannerStart = -10f;
        private static int _bannerLevel;
        private static bool _bannerUp;
        private static readonly Queue<int[]> Pending = new Queue<int[]>();

        /// <summary>Server side; the HUD only cares about this PC's own player.</summary>
        internal static void OnLevelChanged(int playerId, int oldLevel, int newLevel)
        {
            Pending.Enqueue(new[] { playerId, oldLevel, newLevel });
        }

        private static int LocalId()
        {
            try
            {
                var local = Peer.ClientGame != null ? Peer.ClientGame.LocalPlayer : null;
                return local != null ? (int)local.ID : int.MinValue;
            }
            catch { return int.MinValue; }
        }

        private static BannerGUI _banner;

        // Drawn after every in-match form rather than from BannerGUI.GameGUI, which reads
        // IsAlive and must stay unpatched (see GunGameServer, "guns at spawn").
        [HarmonyPatch(typeof(Forms), nameof(Forms.GameGUI))]
        [HarmonyPostfix]
        private static void FormsGameGUIPostfix()
        {
            if (!GunGameServer.Active) { Pending.Clear(); return; }
            try
            {
                // Not over the loading card: it stays up until the player presses READY.
                if (!SingletoneForm<Loader>.Instance.IsGameLoadedAndClicked) return;
                var banner = Banner();
                if (banner != null && banner.isRendering) Draw(banner);
            }
            catch (System.Exception e) { Plugin.Log.LogError("gun game hud: " + e.Message); }
        }

        private static BannerGUI Banner()
        {
            if (_banner != null) return _banner;
            var forms = SingletoneComponent<Forms>.instance != null ? SingletoneComponent<Forms>.instance.forms : null;
            if (forms == null) return null;
            foreach (var form in forms)
            {
                var banner = form as BannerGUI;
                if (banner != null) return _banner = banner;
            }
            return null;
        }

        private static bool LocalAlive()
        {
            try
            {
                var local = Peer.ClientGame != null ? Peer.ClientGame.LocalPlayer : null;
                return local != null && local.playerInfo != null && !local.playerInfo.dead;
            }
            catch { return false; }
        }

        private static void Draw(BannerGUI banner)
        {
            var gui = banner.gui;
            int me = LocalId();
            while (Pending.Count > 0)
            {
                var change = Pending.Dequeue();
                if (change[0] != me) continue;
                _bannerLevel = change[2];
                _bannerUp = change[2] > change[1];
                _bannerStart = Time.realtimeSinceStartup;
                if (_bannerUp && banner.weaponLevelUp != null) global::Audio.Play(banner.weaponLevelUp);
                else if (!_bannerUp && gui.error_sound != null) global::Audio.Play(gui.error_sound);
            }
            if (me == int.MinValue || Peer.HardcoreMode && !LocalAlive()) return;

            int level = GunGameServer.LevelOf(me);
            int gun = GunGameServer.GunAt(level);
            bool last = level >= GunPaths.Levels - 1;
            Color keep = gui.color;

            // Level strip, centred above the XP bars.
            if (LocalAlive())
            {
                string kills = GunGameServer.KillsPerGun > 1 && !last
                    ? "   " + Text.Kills + " " + GunGameServer.KillsOnCurrentGun(me) + "/" + GunGameServer.KillsPerGun
                    : string.Empty;
                string strip = Text.GunGameUpper + "   " + Text.Level + " " + (level + 1) + "/" + GunPaths.Levels + "   " + GunGameServer.GunName(gun) + kills
                               + (last ? "   " + Text.FinalGun.ToUpper() : "   " + Text.Next + ": " + GunGameServer.GunName(GunGameServer.GunAt(level + 1)));
                float w = gui.CalcWidth(strip, gui.fontDNC57, 16) + 24f;
                gui.color = new Color(1f, 1f, 1f, 0.9f);
                gui.TextFieldBacgr(new Rect((Screen.width - w) / 2f, Screen.height - 44f, w, 22f), strip, 16, last ? "#ff9314" : "#ffffff", TextAnchor.UpperCenter, 0.6f);
            }

            // Level-change banner, the same frame the game uses for weapon task progress.
            float t = Time.realtimeSinceStartup - _bannerStart;
            if (t >= 0f && t < BannerTime && banner.task_progress != null)
            {
                float a = 1f;
                if (t < 0.25f) a = t / 0.25f;
                else if (t > BannerTime - 0.5f) a = (BannerTime - t) / 0.5f;
                gui.color = new Color(1f, 1f, 1f, a);
                var tex = banner.task_progress;
                gui.BeginGroup(new Rect(Screen.width - tex.width, (Screen.height - gui.Height) / 2 + 160, tex.width, tex.height));
                gui.Picture(new Vector2(0f, 0f), tex);
                gui.TextLabel(new Rect(0f, 0f, tex.width, 18f), _bannerUp ? Text.LevelUp : Text.LevelLost, 10, _bannerUp ? "#fe7800_Micra" : "#ff3c3c_Micra", TextAnchor.MiddleCenter);
                gui.TextLabel(new Rect(-6f, 14f, 200f, 40f), GunGameServer.GunName(GunGameServer.GunAt(_bannerLevel)), 16, "#ffffff", TextAnchor.MiddleCenter);
                gui.TextLabel(new Rect(25f, 16f, 200f, 40f), (_bannerLevel + 1).ToString(), 22, "#ffffff", TextAnchor.UpperRight);
                gui.TextLabel(new Rect(223f, 26f, 200f, 40f), "/" + GunPaths.Levels, 17, "#ffffff");
                gui.EndGroup();
            }
            gui.color = keep;
        }
    }

    /// <summary>Loads every gun of the path with the map, so a level-up never waits on a download.</summary>
    [HarmonyPatch(typeof(Loader), nameof(Loader.DownloadGameData))]
    internal static class GunGameLoad
    {
        private static void Postfix()
        {
            // Player one's copy hosts the gun game; a split-screen player's copy joins it and
            // learns the guns from player one.
            int[] guns = GunGameServer.Armed ? GunGameServer.Guns : Couch.Couch.IsSeat ? Couch.SeatSide.HostGuns : null;
            if (guns == null || guns.Length == 0) return;
            var loader = SingletoneForm<Loader>.Instance;
            int added = 0;
            foreach (int gun in guns)
            {
                string name = EnumNames.Weapons(gun);
                loader.Download("GameData", WWWUtil.weaponsUrl(name));
                loader.Download("GameData", WWWUtil.handsUrl(name));
                loader.Download("GameData", WWWUtil.lodsUrl(name));
                added++;
            }
            Plugin.Log.LogInfo("gun game: preloading " + added + " guns");
        }
    }
}
