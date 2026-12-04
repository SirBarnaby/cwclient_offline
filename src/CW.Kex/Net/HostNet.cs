using System;
using UnityEngine;

namespace CW.Kex.Net
{
    /// <summary>
    /// Makes a match hosted on this PC feel local. The game was built for internet play: the host
    /// sends every player the whole match ten times a second, shows other players a tenth of a
    /// second late and judges hits a fifth of a second back. Offline that reads as high ping.
    /// Two things change while this PC hosts with nobody connected from outside:
    /// the player's own copy of the match is sent thirty times a second, with the hit rewind
    /// shortened to match, and bots are sent theirs twice a second, because a bot throws its copy
    /// away unread (each copy boxes several hundred values, which was most of the garbage a full
    /// lobby made).
    /// </summary>
    internal static class HostNet
    {
        private const int StockRate = 10;
        private const float StockRewind = 0.2f;
        private const float BotRate = 2f;

        private static float _next;
        private static bool _applied;

        /// <summary>Every frame from the runner; does its work once a second.</summary>
        internal static void Tick()
        {
            if (Time.realtimeSinceStartup < _next) return;
            _next = Time.realtimeSinceStartup + 1f;
            try
            {
                Apply();
            }
            catch (NullReferenceException)
            {
                // The game's own objects are not up yet (first seconds after launch): nothing is hosted.
            }
            catch (Exception e)
            {
                if (!_said) { _said = true; Plugin.Log.LogWarning("smooth hosting: " + e.Message); }
            }
        }

        private static bool _said;

        private static void Apply()
        {
            if (Couch.Couch.IsSeat)
            {
                SeatApply();
                return;
            }
            BaseServerGame game = Main.IsGameLoaded && Peer.IsHost ? Peer.ServerGame : null;
            // Split-screen players' copies connect from this PC: they are as local as the host's own player.
            bool on = KexConfig.SmoothHosting.Value && game != null && !OutsidePlayers();
            if (!on)
            {
                if (_applied) Restore(game);
                return;
            }

            int rate = Mathf.Clamp(KexConfig.HostUpdateRate.Value, StockRate, CVars.g_tickrate);
            // Other players are drawn between the last two copies, so they are up to two copies old.
            CVars.p_interpolateTime = Mathf.Min(StockRewind, 2f / rate);
            int local = LocalId();
            foreach (ServerNetPlayer p in game.serverNetPlayers)
            {
                if (p == null || p.myView == null || p.networkPlayer == null) continue;
                if (!p.networkPlayer.IsVirtual)
                {
                    // A split-screen player's own copy of the match, as often as the host's own player gets theirs.
                    p.myView.sendRate = rate;
                    continue;
                }
                int id = p.ID;
                p.myView.sendRate = id == local ? rate : BotRate;
            }
            if (!_applied) Plugin.Log.LogInfo("smooth hosting: own view " + rate + " updates a second, hit rewind " + CVars.p_interpolateTime.ToString("0.000") + " s, bots " + BotRate + " a second");
            _applied = true;
        }

        /// <summary>Someone plays from another PC: the match is sent as the game always sends it.</summary>
        private static bool OutsidePlayers()
        {
            foreach (NetworkPlayer c in Network.connections)
                if (c.ipAddress != "127.0.0.1" && c.ipAddress != "::1") return true;
            return false;
        }

        /// <summary>
        /// A split-screen player's copy in player one's match: player one's copy sends it the match as
        /// often as its own view, so the other players are drawn as little behind as there.
        /// </summary>
        private static void SeatApply()
        {
            bool on = KexConfig.SmoothHosting.Value && Main.IsGameLoaded && Peer.ClientGame != null && !Peer.IsHost;
            if (on)
            {
                int rate = Mathf.Clamp(KexConfig.HostUpdateRate.Value, StockRate, CVars.g_tickrate);
                CVars.p_interpolateTime = Mathf.Min(StockRewind, 2f / rate);
                if (!_applied) Plugin.Log.LogInfo("smooth hosting: in player one's match, others drawn " + CVars.p_interpolateTime.ToString("0.000") + " s back");
                _applied = true;
            }
            else if (_applied)
            {
                _applied = false;
                CVars.p_interpolateTime = StockRewind;
            }
        }

        private static void Restore(BaseServerGame game)
        {
            _applied = false;
            CVars.p_interpolateTime = StockRewind;
            if (game == null) return;
            foreach (ServerNetPlayer p in game.serverNetPlayers)
            {
                if (p != null && p.myView != null) p.myView.sendRate = CVars.n_updaterate;
            }
        }

        private static int LocalId()
        {
            ClientNetPlayer me = Peer.ClientGame != null ? Peer.ClientGame.LocalPlayer : null;
            if (me == null) return -1;
            int id = me.ID;
            return id;
        }
    }
}
