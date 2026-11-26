using System;
using System.Collections.Generic;
using CW.Kex.ServerCreator;
using UnityEngine;

namespace CW.Kex.Players
{
    /// <summary>
    /// A split-screen player takes a soldier in the match this PC hosts. The host loads that player's
    /// profile into the soldier exactly as it loads any joining player's (ServerNetPlayer.ActionLoad and
    /// what follows it): unlocked weapons and skills, level, nick, clan tag, camouflages. Their keys go
    /// to CW.Bots for when they hold the keyboard. The soldier stays a body the server owns.
    /// </summary>
    internal static class SeatProfiles
    {
        private static readonly int[] Ticket = new int[5];
        private static readonly string[] Nick = new string[5];

        /// <summary>The nick of the player in that seat; null until their profile is in.</summary>
        internal static string NickOf(int player)
        {
            return player >= 2 && player <= 4 ? Nick[player] : null;
        }

        internal static void Taken(int player, ServerNetPlayer body)
        {
            if (player < 2 || player > 4 || body == null) return;
            int ticket = ++Ticket[player];
            Nick[player] = null;
            int user = PlayerStore.UserOf(player);
            if (user <= 0) return; // their tab was never opened: they play as the soldier they took

            HtmlLayer.RequestCompressed("?action=idload&user_id=" + user,
                delegate(string json, string url) { Guarded(player, "profile", delegate { OnProfile(player, ticket, body, user, json); }); },
                delegate(Exception e, string url) { Plugin.Log.LogWarning("player " + player + "'s profile did not load: " + e.Message); },
                string.Empty, string.Empty);
        }

        internal static void Left(int player)
        {
            if (player < 2 || player > 4) return;
            Ticket[player]++;
            Nick[player] = null;
            BotsLink.Call("SetPlayerBinds", player, null);
        }

        private static bool Current(int player, int ticket, ServerNetPlayer body)
        {
            return Ticket[player] == ticket && body && Peer.IsHost && Peer.ServerGame != null;
        }

        private static void OnProfile(int player, int ticket, ServerNetPlayer body, int user, string json)
        {
            if (!Current(player, ticket, body)) return;
            Dictionary<string, object> dict = ArrayUtility.FromJSON(json, string.Empty);
            object result;
            if (!dict.TryGetValue("result", out result) || (int)result != 0)
            {
                Plugin.Log.LogWarning("player " + player + "'s profile: the server answered " + (result ?? "nothing"));
                return;
            }

            UserInfo info = body.UserInfo;
            info.weaponsStates = new WeaponInfo[Globals.I.weapons.Length];
            for (int i = 0; i < info.weaponsStates.Length; i++)
            {
                info.weaponsStates[i] = new WeaponInfo();
                info.weaponsStates[i].Init(true, i);
            }
            info.Read(dict, true);
            info.userID = IDUtil.BotID; // the match keeps counting the body as one of its own

            HtmlLayer.Request("adm.php?q=customization/server/load/" + user,
                delegate(string text, string url) { Guarded(player, "weapon tasks", delegate { OnCustomization(player, ticket, body, text); }); },
                delegate(Exception e, string url) { Plugin.Log.LogWarning("player " + player + "'s weapon tasks did not load: " + e.Message); },
                string.Empty, string.Empty);
        }

        private static void OnCustomization(int player, int ticket, ServerNetPlayer body, string text)
        {
            if (!Current(player, ticket, body)) return;
            UserInfo info = body.UserInfo;
            PlayerInfo shown = body.playerInfo;
            info.Mastering.Initialize(text);
            shown.Camouflages = ArrayUtility.ToJSON(info.Mastering.Camouflages);
            shown.level = info.currentLevel;
            shown.Nick = info.nick;
            shown.NickColor = info.nickColor;
            shown.clanTag = info.clanTag;
            shown.skillsInfos = info.skillArray;
            shown.playerClass = info.playerClass;
            shown.clanSkillsInfos = info.clanSkillArray;
            Nick[player] = info.nick;

            if (info.settings != null) BotsLink.Call("SetPlayerBinds", player, info.settings.binds);
            // Everybody's scoreboard hears about the new name and level the way a joining player's is announced.
            if (Peer.ClientGame != null && Peer.ClientGame.LocalPlayer != null) Peer.ClientGame.LocalPlayer.FullUpdateRequest();
            Plugin.Log.LogInfo("split-screen: player " + player + " plays as " + info.nick + " (level " + shown.level + ")");
        }

        private static void Guarded(int player, string what, Action work)
        {
            try { work(); }
            catch (Exception e) { Plugin.Log.LogError("player " + player + "'s " + what + ": " + e); }
        }
    }
}
