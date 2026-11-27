using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CW.Bots.Split
{
    /// <summary>The loadout a split-screen player picked in the main menu, as their own client would send it.</summary>
    internal struct SeatKit
    {
        internal bool Has;
        internal int Secondary, Primary, WeaponKit, MpExp;
        internal bool SecondaryMod, PrimaryMod;
        internal string SecondaryMods, PrimaryMods;
    }

    /// <summary>
    /// The link to CW Kex for the extra players: CW Kex knows each player's profile (their tab in the
    /// main menu) and draws their HUD with the game's own art; this plugin owns the bodies. Either
    /// plugin works without the other: without CW Kex the players keep the bot's kit and the plain HUD.
    /// </summary>
    internal static class SeatLink
    {
        internal static readonly SeatKit[] Kits = new SeatKit[3];

        private static bool _bound;
        private static MethodInfo _taken, _left, _hud;
        private static PropertyInfo _piNick;
        private static readonly float[] Numbers = new float[13];
        private static readonly string[] Texts = new string[5];
        private static readonly object[] HudArgs = new object[4];

        internal static SeatKit KitOf(int player)
        {
            return player >= 2 && player <= 4 ? Kits[player - 2] : default(SeatKit);
        }

        /// <summary>A player took a body: CW Kex gives it that player's profile.</summary>
        internal static void Taken(int player, BotAgent agent)
        {
            Bind();
            if (_taken == null || agent == null || agent.Server == null) return;
            try { _taken.Invoke(null, new object[] { player, agent.Server }); }
            catch (Exception e) { Plugin.Log.LogWarning("player " + player + "'s profile: " + Inner(e)); }
        }

        /// <summary>The player left: the bot gets its own name, level and kit back.</summary>
        internal static void Left(int player, BotAgent agent)
        {
            Bind();
            try
            {
                if (_left != null && agent != null && agent.Server != null) _left.Invoke(null, new object[] { player, agent.Server });
            }
            catch (Exception e) { Plugin.Log.LogWarning("player " + player + " leaving: " + Inner(e)); }
            try
            {
                var dir = BotDirector.Instance;
                if (dir == null || agent == null || agent.Server == null || agent.Brain == null) return;
                object userInfo = Refl.UserInfo(agent.Server), playerInfo = Refl.PlayerInfo(agent.Server);
                if (userInfo == null || playerInfo == null) return;
                var brain = dir.BindIdentity(agent.Group, userInfo);
                if (_piNick == null && Refl.TPlayerInfo != null) _piNick = AccessTools.Property(Refl.TPlayerInfo, "Nick");
                if (_piNick != null && _piNick.CanWrite) _piNick.SetValue(playerInfo, brain.Name, null);
                Refl.SetPlayerIdentity(playerInfo, brain.ShownLevel, brain.P.ClanTag, BotDirector.NickColour(brain.P));
                var kit = Plugin.RandomKits.Value ? dir.KitFor(agent.Group, userInfo) : null;
                if (kit != null) Ai.Loadout.Apply(userInfo, playerInfo, kit);
            }
            catch (Exception e) { Plugin.Log.LogWarning("giving the body back to its bot: " + e.Message); }
        }

        /// <summary>
        /// CW Kex draws the player's HUD with the game's own art and fonts; false when it is not there
        /// (or failed), and the plain HUD is drawn instead.
        /// </summary>
        internal static bool DrawHud(Seat s, Rect view, float now)
        {
            Bind();
            if (_hud == null) return false;
            float health = s.Health < 0f ? -1f : (s.Health <= 1.001f ? s.Health * 100f : s.Health);
            Numbers[0] = health;
            Numbers[1] = s.Clips;
            Numbers[2] = s.Bag;
            Numbers[3] = s.Alive ? 1f : 0f;
            Numbers[4] = s.WantsAim ? 1f : 0f;
            Numbers[5] = Mathf.Clamp01(1f - (now - s.HurtAt) / 0.45f);
            Numbers[6] = Mathf.Clamp01(1f - (now - s.KillAt) / 2.5f);
            Numbers[7] = s.Connected ? 1f : 0f;
            Numbers[8] = now - s.DiedAt;
            Numbers[9] = Controls.Device(s.Number);
            Numbers[10] = Controls.KeyboardPlayer;
            Numbers[11] = SplitScreen.Views;
            Numbers[12] = Controls.OwnKeyboards ? 1f : 0f;
            Texts[0] = s.Agent != null && s.Agent.Brain != null ? s.Agent.Brain.Name : string.Empty;
            Texts[1] = s.Weapon ?? string.Empty;
            Texts[2] = s.KillText ?? string.Empty;
            Texts[3] = s.KilledBy ?? string.Empty;
            Texts[4] = Controls.DeviceName(s.Number);
            HudArgs[0] = s.Number;
            HudArgs[1] = view;
            HudArgs[2] = Numbers;
            HudArgs[3] = Texts;
            try { return (bool)_hud.Invoke(null, HudArgs); }
            catch (Exception e)
            {
                _hud = null;
                Plugin.Log.LogWarning("the game-style HUD for extra players failed, using the plain one: " + Inner(e));
                return false;
            }
        }

        private static string Inner(Exception e)
        {
            var t = e as TargetInvocationException;
            return t != null && t.InnerException != null ? t.InnerException.ToString() : e.Message;
        }

        private static void Bind()
        {
            if (_bound) return;
            Type t = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                t = asm.GetType("CW.Kex.KexMatch", false);
                if (t != null) break;
            }
            if (t == null) { _bound = Time.time > 30f; return; }
            _bound = true;
            const BindingFlags F = BindingFlags.Public | BindingFlags.Static;
            _taken = t.GetMethod("SeatTaken", F, null, new[] { typeof(int), typeof(object) }, null);
            _left = t.GetMethod("SeatLeft", F, null, new[] { typeof(int), typeof(object) }, null);
            _hud = t.GetMethod("SeatHud", F, null, new[] { typeof(int), typeof(Rect), typeof(float[]), typeof(string[]) }, null);
        }
    }
}
