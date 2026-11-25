using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>Reflection bindings added for the 2.0 brain: chat, radio, identity, match state, objectives.</summary>
    internal static partial class Refl
    {
        internal static Type TChatInfo, TRadioEnum, TLanguage, TServerNetPlayer, TTacticalPoint, TPlacement;

        private static MethodInfo _serverChat, _serverRadio, _piNickGet, _idGet;
        private static MethodInfo _matchStateGet, _placementGet, _playerDisconnected, _quitFromServer, _beaconGet;
        private static Core.FastField _fUiNick, _fUiClanTag, _fUiNickColor, _fPiLevel, _fPiClanTag, _fPiUserId, _fPiNickColor;
        private static Core.FastField _fTacticalPoints, _fTpState, _fPlacementState;
        private static MethodInfo _obscuredToInt;
        private static Core.FastField _fWpName, _fWpShortName, _fPiBuffs, _fBearPlacement, _fBearWins, _fUsecWins;
        private static MethodInfo _gameModeInfo, _pointInAction;
        private static Core.FastField _fIsWalk, _fBotMove, _fTeamChosen;
        private static MethodInfo _netPlayerGet, _isRoundedGet, _serverUtcGet;
        private static Core.FastField _fCanSpawn, _fRespawnTime;

        private static void InitEx()
        {
            TServerNetPlayer = AccessTools.TypeByName("ServerNetPlayer");
            TChatInfo = AccessTools.TypeByName("ChatInfo");
            TRadioEnum = AccessTools.TypeByName("RadioEnum");
            TLanguage = AccessTools.TypeByName("Language");
            TTacticalPoint = AccessTools.TypeByName("TacticalPoint");
            TPlacement = AccessTools.TypeByName("Placement");
            var serverGame = AccessTools.TypeByName("BaseServerGame");

            if (serverGame != null && TChatInfo != null)
                _serverChat = AccessTools.Method(serverGame, "Chat", new[] { TBaseNetPlayer, typeof(string), TChatInfo });
            if (serverGame != null && TRadioEnum != null)
                _serverRadio = AccessTools.Method(serverGame, "Radio", new[] { TRadioEnum, typeof(bool) });

            // Never BaseNetPlayer.Nick/IsAlive/Health, PlayerInfo.Health or EntityNetPlayer.IsClientPlayer: the game
            // treats any caller outside its own assembly as tampering and disconnects (see TamperSafeTests).
            _piNickGet = AccessTools.PropertyGetter(TPlayerInfo, "Nick");
            _idGet = AccessTools.PropertyGetter(TBaseNetPlayer, "ID");
            _matchStateGet = AccessTools.PropertyGetter(TBaseGame, "MatchState");
            _placementGet = AccessTools.PropertyGetter(TBaseGame, "Placement");
            if (TServerNetPlayer != null)
                _playerDisconnected = AccessTools.Method(TServerNetPlayer, "PlayerDisconnected", new[] { typeof(string) });
            _quitFromServer = AccessTools.Method(TBotNetPlayer, "QuitFromServer");
            _netPlayerGet = AccessTools.PropertyGetter(TBaseRpcNetPlayer, "NetworkPlayer");
            _fBotMove = AccessTools.Field(TCVars, "g_botmove");
            _fTeamChosen = AccessTools.Field(TBotNetPlayer, "_isTeamChoosen");
            _isRoundedGet = AccessTools.PropertyGetter(TBaseGame, "IsRounedGame");
            _serverUtcGet = AccessTools.PropertyGetter(AccessTools.TypeByName("HtmlLayer"), "serverUtc");
            if (TServerNetPlayer != null)
            {
                _fCanSpawn = AccessTools.Field(TServerNetPlayer, "canSpawn");
                _fRespawnTime = AccessTools.Field(TServerNetPlayer, "_respawnTime");
            }
            if (TPlacement != null) _beaconGet = AccessTools.PropertyGetter(TPlacement, "Beacon");
            _fPlacementState = TPlacement == null ? null : AccessTools.Field(TPlacement, "state");

            var overview = AccessTools.TypeByName("OverviewInfo");
            _fUiNick = AccessTools.Field(overview, "nick");
            _fUiClanTag = AccessTools.Field(overview, "clanTag");
            _fUiNickColor = AccessTools.Field(overview, "nickColor");
            _fPiLevel = AccessTools.Field(TPlayerInfo, "level");
            _fPiClanTag = AccessTools.Field(TPlayerInfo, "clanTag");
            _fPiNickColor = AccessTools.Field(TPlayerInfo, "NickColor");
            _fPiUserId = AccessTools.Field(TPlayerInfo, "userID");

            var tc = AccessTools.TypeByName("ServerTacticalConquestGame");
            if (tc != null) _fTacticalPoints = AccessTools.Field(tc, "tacticalPoints");
            if (TTacticalPoint != null)
            {
                _fTpState = AccessTools.Field(TTacticalPoint, "pointState");
                _pointInAction = AccessTools.PropertyGetter(TTacticalPoint, "InAction");
            }
            _fWpName = AccessTools.Field(TBaseWeapon, "Name");
            _fWpShortName = AccessTools.Field(TBaseWeapon, "ShortName");
            _fPiBuffs = AccessTools.Field(TPlayerInfo, "buffs");
            _fIsWalk = AccessTools.Field(TMoveState, "isWalk");
            _gameModeInfo = AccessTools.PropertyGetter(TMain, "GameModeInfo");
            var gmi = AccessTools.TypeByName("GameModeInfo");
            if (gmi != null) _fBearPlacement = AccessTools.Field(gmi, "isBearPlacement");
            _fBearWins = AccessTools.Field(TBaseGame, "bearWinCount");
            _fUsecWins = AccessTools.Field(TBaseGame, "usecWinCount");

            if (_fPiUserId != null)
            {
                foreach (var m in _fPiUserId.Field.FieldType.GetMethods(BindingFlags.Public | BindingFlags.Static))
                {
                    if (m.Name == "op_Implicit" && m.ReturnType == typeof(int)) { _obscuredToInt = m; break; }
                }
            }
        }

        internal static int ToInt(object obscured)
        {
            if (obscured == null) return -1;
            if (obscured is int) return (int)obscured;
            if (_obscuredToInt != null && _obscuredToInt.GetParameters()[0].ParameterType == obscured.GetType())
                return (int)_obscuredToInt.Invoke(null, new[] { obscured });
            try { return Convert.ToInt32(obscured); }
            catch (InvalidCastException) { return -1; }
        }

        // ---- identity ----

        /// <summary>What BaseNetPlayer.Nick returns ("unknown" reads as empty), read from its PlayerInfo.</summary>
        internal static string Nick(object netPlayer)
        {
            if (netPlayer == null || _piNickGet == null) return string.Empty;
            try
            {
                var info = PlayerInfo(netPlayer);
                string nick = info == null ? null : (string)_piNickGet.Invoke(info, null);
                return nick == null || nick == "unknown" ? string.Empty : nick;
            }
            catch (TargetInvocationException) { return string.Empty; }
        }

        private static FieldInfo _fHealth;
        private static MethodInfo _healthToFloat;
        private static bool _healthBound;

        /// <summary>
        /// A player's health from the stored field, or -1 when it cannot be read. Never the Health
        /// property: the game treats a call to that from outside its own code as tampering.
        /// </summary>
        internal static float HealthOf(object playerInfo)
        {
            if (playerInfo == null) return -1f;
            if (!_healthBound)
            {
                _healthBound = true;
                _fHealth = AccessTools.Field(TPlayerInfo, "_health");
                if (_fHealth != null && !_fHealth.FieldType.IsPrimitive)
                {
                    foreach (var m in _fHealth.FieldType.GetMethods(BindingFlags.Public | BindingFlags.Static))
                        if (m.Name == "op_Implicit" && (m.ReturnType == typeof(float) || m.ReturnType == typeof(int))) { _healthToFloat = m; break; }
                }
            }
            if (_fHealth == null) return -1f;
            try
            {
                object raw = _fHealth.GetValue(playerInfo);
                if (raw == null) return -1f;
                if (_healthToFloat != null) raw = _healthToFloat.Invoke(null, new[] { raw });
                return Convert.ToSingle(raw);
            }
            catch (Exception) { return -1f; }
        }

        internal static int PlayerId(object netPlayer)
        {
            return netPlayer == null || _idGet == null ? -1 : ToInt(_idGet.Invoke(netPlayer, null));
        }

        /// <summary>What BaseNetPlayer.IsAlive returns (!playerInfo.dead), without calling it.</summary>
        internal static bool IsAlive(object netPlayer)
        {
            var info = netPlayer == null ? null : PlayerInfo(netPlayer);
            return info != null && !Dead(info);
        }

        internal static int UserIdOf(object playerInfo)
        {
            return playerInfo == null || _fPiUserId == null ? -1 : ToInt(_fPiUserId.GetValue(playerInfo));
        }

        internal static bool IsBotPlayer(object netPlayer)
        {
            var info = PlayerInfo(netPlayer);
            return info != null && UserIdOf(info) == BotUserId;
        }

        internal static void SetProfileIdentity(object userInfo, string nick, string clanTag, string nickColor)
        {
            if (userInfo == null) return;
            if (_fUiNick != null && !string.IsNullOrEmpty(nick)) _fUiNick.SetValue(userInfo, nick);
            if (_fUiClanTag != null && clanTag != null) _fUiClanTag.SetValue(userInfo, clanTag);
            if (_fUiNickColor != null && !string.IsNullOrEmpty(nickColor)) _fUiNickColor.SetValue(userInfo, nickColor);
        }

        internal static void SetPlayerIdentity(object playerInfo, int level, string clanTag, string nickColor)
        {
            if (playerInfo == null) return;
            if (_fPiLevel != null && level > 0) _fPiLevel.SetValue(playerInfo, level);
            if (_fPiClanTag != null && clanTag != null) _fPiClanTag.SetValue(playerInfo, clanTag);
            if (_fPiNickColor != null && !string.IsNullOrEmpty(nickColor)) _fPiNickColor.SetValue(playerInfo, nickColor);
        }

        // ---- chat and radio ----

        internal const int ChatAll = 0;
        internal const int ChatRadio = 1;
        internal const int ChatTeam = 2;
        internal const int ChatRadioAtHit = 7;

        internal static bool ServerChat(object serverPlayer, string msg, int chatInfo)
        {
            var game = ServerGame;
            if (game == null || _serverChat == null || serverPlayer == null || string.IsNullOrEmpty(msg)) return false;
            _serverChat.Invoke(game, new[] { serverPlayer, msg, Enum.ToObject(TChatInfo, chatInfo) });
            return true;
        }

        internal static bool ServerRadio(string radioName, bool isBear)
        {
            var game = ServerGame;
            if (game == null || _serverRadio == null || TRadioEnum == null) return false;
            object value;
            try { value = Enum.Parse(TRadioEnum, radioName); }
            catch (ArgumentException) { return false; }
            _serverRadio.Invoke(game, new[] { value, (object)isBear });
            return true;
        }

        internal static string RadioName(int radio)
        {
            if (TRadioEnum == null) return string.Empty;
            return Enum.GetName(TRadioEnum, radio) ?? string.Empty;
        }

        internal static string Lang(string key)
        {
            if (TLanguage == null) return null;
            var getter = AccessTools.PropertyGetter(TLanguage, key);
            if (getter == null) return null;
            try { return getter.Invoke(null, null) as string; }
            catch (TargetInvocationException) { return null; }
        }

        // ---- leaving ----

        internal static void DisconnectBot(object serverPlayer, object botClient)
        {
            if (serverPlayer != null && _playerDisconnected != null)
            {
                string reason = Lang("UserQuited") ?? "quit";
                _playerDisconnected.Invoke(serverPlayer, new object[] { reason });
            }
            QuitBotClient(botClient);
        }

        /// <summary>Despawns a bot's own client object (BotNetPlayer.QuitFromServer).</summary>
        internal static void QuitBotClient(object botClient)
        {
            if (botClient != null && _quitFromServer != null) _quitFromServer.Invoke(botClient, null);
        }

        /// <summary>A player's eNetworkPlayer (BaseRpcNetPlayer.NetworkPlayer).</summary>
        internal static object NetworkPlayerOf(object netPlayer)
        {
            return netPlayer == null || _netPlayerGet == null ? null : _netPlayerGet.Invoke(netPlayer, null);
        }

        /// <summary>A bot's own client object (BotNetPlayer) by body group, or null.</summary>
        internal static object FindBotClient(int group)
        {
            if (TBotNetPlayer == null) return null;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(TBotNetPlayer))
                if (o != null && Group(o) == group) return o;
            return null;
        }

        /// <summary>
        /// Lets a bot client pick a team again (BotNetPlayer._isTeamChoosen = false); its next LateUpdate asks the
        /// server. True when the flag was set. The game pools bot clients and never clears this flag.
        /// </summary>
        internal static bool ResetTeamChoice(object botClient)
        {
            if (botClient == null || _fTeamChosen == null || !(bool)_fTeamChosen.GetValue(botClient)) return false;
            _fTeamChosen.SetValue(botClient, false);
            return true;
        }

        /// <summary>Round modes spawn everyone at round start; the others answer each spawn request (BaseGame.IsRounedGame).</summary>
        internal static bool IsRoundedGame(object game)
        {
            return game != null && _isRoundedGet != null && (bool)_isRoundedGet.Invoke(game, null);
        }

        /// <summary>
        /// Why the server might not respawn a dead bot, from the fields its spawn check reads
        /// (ServerNetPlayer.BaseServerSpawn: match state, canSpawn, _respawnTime against HtmlLayer.serverUtc)
        /// and from the bot's own client, which asks for a spawn every frame while it sees itself dead.
        /// </summary>
        internal static string SpawnFacts(object game, object serverPlayer, object botClient)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("match state ").Append(MatchState(game));
            if (_fCanSpawn != null) sb.Append(", canSpawn ").Append(_fCanSpawn.GetValue(serverPlayer));
            if (_fRespawnTime != null && _serverUtcGet != null)
                sb.Append(", respawn wait ").Append((int)_fRespawnTime.GetValue(serverPlayer) - (int)_serverUtcGet.Invoke(null, null)).Append(" s");
            var info = PlayerInfo(serverPlayer);
            if (info != null) sb.Append(", type ").Append(PlayerType(info));
            if (botClient == null) return sb.Append(", no bot client").ToString();
            var behaviour = botClient as Behaviour;
            if (behaviour != null && !(behaviour.enabled && behaviour.gameObject.activeInHierarchy)) sb.Append(", bot client switched off");
            var clientInfo = PlayerInfo(botClient);
            sb.Append(", client sees ").Append(clientInfo == null ? "no info" : Dead(clientInfo) ? "dead" : "alive");
            if (_fTeamChosen != null) sb.Append(", team picked ").Append(_fTeamChosen.GetValue(botClient));
            return sb.ToString();
        }

        /// <summary>The game's own bot switch: 'botstop' clears it (bots hold still), 'botstart' sets it. On by default.</summary>
        internal static bool BotsMayMove
        {
            get { return _fBotMove == null || (bool)_fBotMove.GetValue(null); }
        }

        // ---- match ----

        internal const int MatchStopped = 0, MatchAlone = 1, MatchStarted = 2, RoundPreEnded = 3, RoundEnded = 4, RoundGoing = 5, MatchResult = 6;

        internal static int MatchState(object game)
        {
            if (game == null || _matchStateGet == null) return -1;
            return Convert.ToInt32(_matchStateGet.Invoke(game, null));
        }

        internal static Component Placement(object game)
        {
            return game == null || _placementGet == null ? null : _placementGet.Invoke(game, null) as Component;
        }

        internal const int PlacementReady = 2, PlacementPlacing = 3, PlacementPlanted = 4, PlacementDefusing = 5;

        /// <summary>PlacementState: 0 none, 1 preparing, 2 ready, 3 placing, 4 waiting_bomber (planted), 5 deplacing, 6 bombed.</summary>
        internal static int PlacementState(Component placement)
        {
            if (placement == null || _fPlacementState == null) return -1;
            return Convert.ToInt32(_fPlacementState.GetValue(placement));
        }

        internal static Component Beacon(Component placement)
        {
            return placement == null || _beaconGet == null ? null : _beaconGet.Invoke(placement, null) as Component;
        }

        internal static IList TacticalPoints(object game)
        {
            return game == null || _fTacticalPoints == null || !_fTacticalPoints.Field.DeclaringType.IsInstanceOfType(game)
                ? null
                : _fTacticalPoints.GetValue(game) as IList;
        }

        /// <summary>TacticalPointState as int (see enum: 1 neutral, 7 bear_captured, 8 usec_captured, 13/14 home bases...).</summary>
        internal static int PointState(object point)
        {
            return point == null || _fTpState == null ? -1 : Convert.ToInt32(_fTpState.GetValue(point));
        }

        /// <summary>A capture is in progress on this point.</summary>
        internal static bool PointInAction(object point)
        {
            return point != null && _pointInAction != null && (bool)_pointInAction.Invoke(point, null);
        }

        internal static Vector3 Velocity(object netPlayer)
        {
            var mc = netPlayer == null ? null : Controller(netPlayer);
            var cc = mc == null ? null : CharController(mc);
            return cc == null ? Vector3.zero : cc.velocity;
        }

        internal static bool Crouched(object netPlayer)
        {
            var mc = netPlayer == null ? null : Controller(netPlayer);
            var st = mc == null ? null : State(mc);
            return st != null && IsSeat(st);
        }
    
        // ---- weapons, zones, rounds ----

        internal static bool IsAim(object ammo)
        {
            var st = AmmoState(ammo);
            return st != null && _fIsAim != null && (bool)_fIsAim.GetValue(st);
        }

        internal static string WeaponName(object weapon)
        {
            if (weapon == null) return null;
            string n = _fWpShortName == null ? null : _fWpShortName.GetValue(weapon) as string;
            if (string.IsNullOrEmpty(n) && _fWpName != null) n = _fWpName.GetValue(weapon) as string;
            return string.IsNullOrEmpty(n) ? null : n;
        }

        internal static bool IsWalking(object moveState)
        {
            return moveState != null && _fIsWalk != null && (bool)_fIsWalk.GetValue(moveState);
        }

        internal static int Buffs(object playerInfo)
        {
            return playerInfo == null || _fPiBuffs == null ? 0 : Convert.ToInt32(_fPiBuffs.GetValue(playerInfo));
        }

        /// <summary>Inside the active target-designation zone or next to the planted beacon (Buffs.placement).</summary>
        internal static bool InPlacementZone(object netPlayer)
        {
            return (Buffs(PlayerInfo(netPlayer)) & 16) != 0;
        }

        /// <summary>Target designation: true when BEAR attacks (plants) this map.</summary>
        internal static bool AttackersBear
        {
            get
            {
                if (_gameModeInfo == null || _fBearPlacement == null) return true;
                try
                {
                    var info = _gameModeInfo.Invoke(null, null);
                    return info == null || (bool)_fBearPlacement.GetValue(info);
                }
                catch (TargetInvocationException) { return true; }
            }
        }

        internal static int BearWins(object game) { return game == null || _fBearWins == null ? 0 : (int)_fBearWins.GetValue(game); }

        internal static int UsecWins(object game) { return game == null || _fUsecWins == null ? 0 : (int)_fUsecWins.GetValue(game); }
    }
}
