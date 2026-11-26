using System;
using CW.Kex.GunGame;

namespace CW.Kex
{
    /// <summary>
    /// What the hosted match is, for other plugins (CW.Bots reads this by name).
    /// Everything here describes the match this PC hosts; joined matches report Mode -1.
    /// </summary>
    public static class KexMatch
    {
        public const int GunGameMode = 100;

        /// <summary>0 Deathmatch, 1 Team Elimination, 2 Target Designation, 3 Tactical Conquest, 100 Gun Game, -1 not hosting.</summary>
        public static int Mode
        {
            get
            {
                try
                {
                    if (!Peer.IsHost || Peer.Info == null) return -1;
                    if (GunGameServer.Active) return GunGameMode;
                    return (int)Peer.Info.GameMode;
                }
                catch { return -1; }
            }
        }

        public static bool IsGunGame => GunGameServer.Active;

        /// <summary>Hardcore rules (the game's own Hardcore flag).</summary>
        public static bool Realism
        {
            get
            {
                try { return Peer.Info != null && Peer.Info.Hardcore; }
                catch { return false; }
            }
        }

        public static string GunGamePreset => GunGameServer.Active ? GunGameServer.Path.Id : string.Empty;

        public static int GunGameLevels => GunPaths.Levels;

        /// <summary>Kills each gun asks for in the running gun game: 1, or 2 with the two-kill switch.</summary>
        public static int GunKillsPerLevel => GunGameServer.KillsPerGun;

        /// <summary>Weather the host picked for this match: "clear", "rain" or "storm".</summary>
        public static string Weather => KexConfig.Weather.Value;

        /// <summary>
        /// Split-screen (CW.Bots) says where player <paramref name="player"/> (2 to 4) looks and listens from
        /// (the transform of that player's camera), so the player's own speaker can be mixed for that spot
        /// and rain and HDR reach that view too; null when the player leaves.
        /// </summary>
        public static void SplitListener(int player, UnityEngine.Transform ear) { Fx.FxHost.SetExtraView(player, ear); }

        /// <summary>
        /// Split-screen (CW.Bots): player <paramref name="player"/> (2 to 4) took the soldier <paramref name="serverPlayer"/>.
        /// The soldier gets that player's own profile: what they unlocked and chose on their tab of the main menu.
        /// </summary>
        public static void SeatTaken(int player, object serverPlayer) { Players.SeatProfiles.Taken(player, serverPlayer as ServerNetPlayer); }

        /// <summary>The player gave the soldier back.</summary>
        public static void SeatLeft(int player, object serverPlayer) { Players.SeatProfiles.Left(player); }

        /// <summary>
        /// Draws an extra player's HUD in <paramref name="view"/> (screen pixels, y down) with the game's own HUD art.
        /// Numbers and texts are listed in <see cref="Players.SeatHud"/>. False when it could not, and the caller draws its own.
        /// </summary>
        public static bool SeatHud(int player, UnityEngine.Rect view, float[] numbers, string[] texts) { return Players.SeatHud.Draw(player, view, numbers, texts); }

        /// <summary>The player's gun level, 0 to 31; -1 outside gun game.</summary>
        public static int GunLevel(int playerId) { return GunGameServer.LevelOf(playerId); }

        /// <summary>Weapons index of the player's current gun; -1 outside gun game.</summary>
        public static int GunWeapon(int playerId) { return GunGameServer.WeaponOf(playerId); }

        /// <summary>Source-style movement is on (it applies to everyone in a match this PC hosts).</summary>
        public static bool SourceMovement => KexConfig.SourceMovement.Value;

        /// <summary>What the create game window asked for.</summary>
        public static int BotCount => KexConfig.BotCount.Value;
        public static int BotDifficulty => KexConfig.BotDifficulty.Value;
        public static bool BotMixed => KexConfig.BotMixed.Value;

        /// <summary>A hosted match started (server side).</summary>
        public static event Action MatchStarted;

        /// <summary>(playerId, oldLevel, newLevel) whenever a gun game level changes.</summary>
        public static event Action<int, int, int> GunLevelChanged;

        internal static void RaiseMatchStarted()
        {
            var h = MatchStarted;
            if (h == null) return;
            try { h(); }
            catch (Exception e) { Plugin.Log.LogError("MatchStarted handler: " + e); }
        }

        internal static void RaiseGunLevelChanged(int playerId, int oldLevel, int newLevel)
        {
            var h = GunLevelChanged;
            if (h == null) return;
            try { h(playerId, oldLevel, newLevel); }
            catch (Exception e) { Plugin.Log.LogError("GunLevelChanged handler: " + e); }
        }
    }
}
