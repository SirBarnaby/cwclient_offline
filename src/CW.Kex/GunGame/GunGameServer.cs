using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.GunGame
{
    /// <summary>
    /// Gun game on top of the game's own deathmatch: every player (bots too) is handed the gun of
    /// their level at spawn; a kill with it swaps in the next gun where they stand; a kill with the
    /// 32nd gun ends the match. Runs only on the PC that hosts.
    /// </summary>
    [HarmonyPatch]
    internal static class GunGameServer
    {
        internal const int KnifeMethod = 124;
        internal const int WorldMethod = 123;
        /// <summary>
        /// The game builds a sidearm for every player and breaks without one, so a level with a
        /// primary gun keeps the PM in the sidearm slot. It can't be drawn while gun game runs.
        /// </summary>
        internal const int SlotSidearm = 0;

        /// <summary>Set by the create game window just before it calls Peer.CreateServer.</summary>
        internal static bool CreatingFromWindow;

        private static bool _armed;
        private static GunPath _armedPath;
        private static int[] _guns = new int[0];
        private static readonly Dictionary<int, int> Levels = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> KillsOnGun = new Dictionary<int, int>();
        private static int _killsPerGun = 1;
        private static readonly Queue<int> PendingSwaps = new Queue<int>();
        private static int _winner = -1;
        private static readonly System.Random Rng = new System.Random();

        internal static bool Armed => _armed;
        internal static bool Active { get; private set; }
        internal static GunPath Path { get; private set; }
        internal static int[] Guns => _guns;
        internal static int WinnerId => _winner;

        /// <summary>Kills each gun asks for in this match (1 or 2); the last gun always asks for one.</summary>
        internal static int KillsPerGun => _killsPerGun;

        /// <summary>Kills the player already has with the gun in hand.</summary>
        internal static int KillsOnCurrentGun(int playerId)
        {
            int n;
            return KillsOnGun.TryGetValue(playerId, out n) ? n : 0;
        }

        private static void ForgetProgress()
        {
            Levels.Clear();
            KillsOnGun.Clear();
            PendingSwaps.Clear();
        }

        internal static void Arm(bool on, GunPath path)
        {
            _armed = on;
            _armedPath = path;
            if (on) _guns = path.Roll(Rng);
        }

        internal static int LevelOf(int playerId)
        {
            if (!Active) return -1;
            int level;
            return Levels.TryGetValue(playerId, out level) ? level : 0;
        }

        internal static int WeaponOf(int playerId)
        {
            int level = LevelOf(playerId);
            return level < 0 ? -1 : _guns[Mathf.Clamp(level, 0, _guns.Length - 1)];
        }

        internal static int GunAt(int level) { return _guns.Length == 0 ? 0 : _guns[Mathf.Clamp(level, 0, _guns.Length - 1)]; }

        private static bool IsSecondary(int weapon)
        {
            try { return Main.UserInfo.weaponsStates[weapon].CurrentWeapon.IsSecondary; }
            catch { return false; }
        }

        internal static string GunName(int weapon)
        {
            try
            {
                var w = Main.UserInfo.weaponsStates[weapon].CurrentWeapon;
                return string.IsNullOrEmpty(w.InterfaceName) ? w.ShortName : w.InterfaceName;
            }
            catch { return EnumNames.Weapons(weapon); }
        }

        // ------------------------------------------------------------ lifecycle

        [HarmonyPatch(typeof(Peer), nameof(Peer.CreateServer))]
        [HarmonyPrefix]
        private static void CreateServerPrefix()
        {
            // Hosting from the console (startserver) is never a gun game.
            if (!CreatingFromWindow) _armed = false;
            CreatingFromWindow = false;
        }

        [HarmonyPatch(typeof(Peer), nameof(Peer.JoinGame), new[] { typeof(HostInfo), typeof(bool) })]
        [HarmonyPrefix]
        private static void JoinPrefix() { _armed = false; }

        [HarmonyPatch(typeof(Peer), nameof(Peer.JoinGame), new[] { typeof(string), typeof(int), typeof(bool) })]
        [HarmonyPrefix]
        private static void JoinIpPrefix() { _armed = false; }

        [HarmonyPatch(typeof(Peer), "OnServerInitialized")]
        [HarmonyPostfix]
        private static void ServerInitializedPostfix()
        {
            Active = _armed && Peer.ServerGame is ServerDeathMatchGame;
            Path = _armedPath;
            ForgetProgress();
            _winner = -1;
            // Fixed for the whole match: flipping the switch mid-game must not move anyone.
            _killsPerGun = KexConfig.GunTwoKills.Value ? 2 : 1;
            if (Active) Plugin.Log.LogInfo("gun game on: " + Path.Id + " (" + GunName(_guns[0]) + " ... " + GunName(_guns[_guns.Length - 1]) + "), "
                                           + _killsPerGun + (_killsPerGun == 1 ? " kill" : " kills") + " per gun");
        }

        [HarmonyPatch(typeof(BaseServerGame), nameof(BaseServerGame.OnPoolDespawn))]
        [HarmonyPostfix]
        private static void ServerGameGonePostfix()
        {
            Active = false;
            ForgetProgress();
        }

        [HarmonyPatch(typeof(BaseServerGame), nameof(BaseServerGame.MatchStart), new Type[0])]
        [HarmonyPostfix]
        private static void MatchStartPostfix()
        {
            if (Active)
            {
                ForgetProgress();
                _winner = -1;
                EquipEveryone();
            }
            KexMatch.RaiseMatchStarted();
        }

        [HarmonyPatch(typeof(ServerDeathMatchGame), nameof(ServerDeathMatchGame.RoundStart))]
        [HarmonyPostfix]
        private static void RoundStartPostfix(ServerDeathMatchGame __instance)
        {
            if (!Active) return;
            __instance.nextEventTime = Time.realtimeSinceStartup + Mathf.Clamp(KexConfig.GunTimeLimitMinutes.Value, 5, 60) * 60f;
        }

        [HarmonyPatch(typeof(ServerDeathMatchGame), "UpdateMatch")]
        [HarmonyPrefix]
        private static bool UpdateMatchPrefix(ServerDeathMatchGame __instance)
        {
            if (!Active || _winner < 0 || __instance.state != MatchState.round_going) return true;
            __instance.RoundEnd();
            __instance.MatchEnd();
            return false;
        }

        /// <summary>The scoreboard's points column shows each player's gun level (1-32).</summary>
        [HarmonyPatch(typeof(BaseServerGame), nameof(BaseServerGame.Serialize))]
        [HarmonyPrefix]
        private static void SerializePrefix(BaseServerGame __instance)
        {
            if (!Active) return;
            foreach (var p in __instance.serverNetPlayers)
            {
                int id = p.ID;
                p.playerInfo.points = id == _winner ? GunPaths.Levels : LevelOf(id) + 1;
            }
        }

        // ------------------------------------------------------------ guns at spawn
        // The game's spawn methods read BaseNetPlayer.IsAlive, which reacts to callers from outside
        // the game's own code (a patched method counts as outside). So the gun is set wherever the
        // loadout changes instead: when a player picks a loadout, when their level changes, and
        // when the server builds the player's body.

        /// <summary>A player (or bot) picked a loadout: gun game replaces it with their level's gun.</summary>
        [HarmonyPatch(typeof(BaseRpcNetPlayer), nameof(BaseRpcNetPlayer.ChooseAmmunitionFromClient))]
        [HarmonyPostfix]
        private static void ChooseAmmunitionPostfix(BaseRpcNetPlayer __instance) { Equip(__instance); }

        /// <summary>The server builds the body with the level's gun, whatever path led here.</summary>
        [HarmonyPatch(typeof(ServerNetPlayer), "SpawnPlayerObject")]
        [HarmonyPrefix]
        private static void ServerBodyPrefix(ServerNetPlayer __instance, ref int secondaryIndex, ref int primaryIndex,
                                             ref bool secondaryMod, ref bool primaryMod,
                                             ref float secondary_repair_info, ref float primary_repair_info,
                                             ref string secondaryMods, ref string primaryMods)
        {
            if (!Active) return;
            Equip(__instance);
            if (secondaryIndex != __instance.SecondaryIndex) secondary_repair_info = Repair(__instance, __instance.SecondaryIndex);
            if (primaryIndex != __instance.PrimaryIndex) primary_repair_info = Repair(__instance, __instance.PrimaryIndex);
            secondaryIndex = __instance.SecondaryIndex;
            primaryIndex = __instance.PrimaryIndex;
            secondaryMod = primaryMod = false;
            secondaryMods = primaryMods = string.Empty;
        }

        private static float Repair(BaseNetPlayer p, int weapon)
        {
            try { return weapon == 127 ? 0f : p.UserInfo.weaponsStates[weapon].repair_info; }
            catch { return 0f; }
        }

        private static void EquipEveryone()
        {
            var game = Peer.ServerGame;
            if (!Active || game == null) return;
            foreach (var p in game.serverNetPlayers) Equip(p);
        }

        /// <summary>No grenades in gun game: kills come from the gun of your level.</summary>
        [HarmonyPatch(typeof(BaseNetPlayer), nameof(BaseNetPlayer.SpawnPlayerObject))]
        [HarmonyPostfix]
        private static void SpawnObjectPostfix(BaseNetPlayer __instance)
        {
            if (!Active || __instance.Ammo == null) return;
            __instance.Ammo.state.grenadeCount = 0;
        }

        private static void Equip(BaseNetPlayer p)
        {
            if (!Active || p == null) return;
            int gun = WeaponOf(p.ID);
            if (IsSecondary(gun))
            {
                p.SecondaryIndex = gun;
                p.PrimaryIndex = 127;
            }
            else
            {
                p.PrimaryIndex = gun;
                p.SecondaryIndex = SlotSidearm;
            }
            p.PrimaryMod = false;
            p.SecondaryMod = false;
            p.PrimaryMods = string.Empty;
            p.SecondaryMods = string.Empty;
        }

        /// <summary>The level's gun stays in hand: the sidearm key and the toggle key do nothing.</summary>
        [HarmonyPatch(typeof(BaseAmmunitions), nameof(BaseAmmunitions.ToggleTo))]
        [HarmonyPrefix]
        private static bool ToggleToPrefix(BaseAmmunitions __instance, WeaponEquipedState newState)
        {
            return !(Active && newState == WeaponEquipedState.Secondary && __instance.cPrimary != null);
        }

        /// <summary>The gun in a player's hands right now, or -1 while nothing is drawn.</summary>
        internal static int HeldGun(BaseNetPlayer p)
        {
            var ammo = p == null ? null : p.Ammo;
            if (ammo == null || ammo.state == null) return -1;
            if (ammo.state.equiped == WeaponEquipedState.Primary) return ammo.cPrimary != null ? ammo.state.primaryIndex : -1;
            if (ammo.state.equiped == WeaponEquipedState.Secondary) return ammo.cSecondary != null ? ammo.state.secondaryIndex : -1;
            return -1;
        }

        // ------------------------------------------------------------ kills

        [HarmonyPatch(typeof(ServerNetPlayer), nameof(ServerNetPlayer.Kill))]
        [HarmonyPostfix]
        private static void KillPostfix(ServerNetPlayer __instance, ServerNetPlayer killer, int method)
        {
            if (!Active || _winner >= 0 || killer == null) return;
            var game = Peer.ServerGame;
            if (game == null || game.MatchState != MatchState.round_going && game.MatchState != MatchState.alone) return;
            int victim = __instance.ID;
            int k = killer.ID;

            if (killer == __instance)
            {
                if (KexConfig.GunSuicideDemotes.Value && method == WorldMethod) SetLevel(__instance, LevelOf(victim) - 1, swap: false);
                return;
            }

            bool knife = method == KnifeMethod;
            if (!knife && method != WeaponOf(k)) return; // mortar, grenades and old guns don't count
            if (knife && KexConfig.GunKnifeSteals.Value) SetLevel(__instance, LevelOf(victim) - 1, swap: false);

            int next = LevelOf(k) + 1;
            // With two kills per gun the first one only counts; a knife kill and the last gun need one.
            if (!knife && next < GunPaths.Levels && _killsPerGun > 1)
            {
                int have = KillsOnCurrentGun(k) + 1;
                if (have < _killsPerGun)
                {
                    KillsOnGun[k] = have;
                    return;
                }
            }
            if (next >= GunPaths.Levels)
            {
                _winner = k;
                Plugin.Log.LogInfo("gun game won by " + killer.playerInfo.Nick);
                try { game.EventMessage(killer.playerInfo.Nick, ChatInfo.gameflow_message, Text.WinsGunGame); }
                catch (Exception e) { Plugin.Log.LogWarning("gun game: win message not sent: " + e.Message); }
                return;
            }
            SetLevel(killer, next, swap: true);
        }

        private static void SetLevel(BaseNetPlayer p, int level, bool swap)
        {
            int id = p.ID;
            int old = LevelOf(id);
            level = Mathf.Clamp(level, 0, GunPaths.Levels - 1);
            if (level == old) return;
            Levels[id] = level;
            KillsOnGun.Remove(id);
            Equip(p); // the next spawn brings this gun
            KexMatch.RaiseGunLevelChanged(id, old, level);
            GunGameHud.OnLevelChanged(id, old, level);
            if (swap) PendingSwaps.Enqueue(id);
        }

        /// <summary>Self-test hook: move a player to a level as if they had earned it.</summary>
        internal static bool ForceLevel(int playerId, int level)
        {
            var game = Peer.ServerGame;
            if (!Active || game == null) return false;
            foreach (var p in game.serverNetPlayers)
            {
                if (p.ID != playerId) continue;
                SetLevel(p, level, swap: true);
                return true;
            }
            return false;
        }

        /// <summary>Swaps run a frame later, never inside the shot that made the kill.</summary>
        internal static void Tick()
        {
            if (!Active) return;
            while (PendingSwaps.Count > 0)
            {
                int id = PendingSwaps.Dequeue();
                var game = Peer.ServerGame;
                if (game == null) return;
                foreach (var p in game.serverNetPlayers)
                {
                    if (p.ID != id) continue;
                    try { SwapInPlace(p); }
                    catch (Exception e) { Plugin.Log.LogError("gun swap: " + e); }
                    break;
                }
            }
        }

        /// <summary>The next gun appears in the player's hands where they stand, nothing else changes.</summary>
        private static void SwapInPlace(ServerNetPlayer p)
        {
            // playerInfo, never IsAlive or Health: see the note above "guns at spawn".
            if (p.playerInfo == null || p.playerInfo.dead || p.PlayerObject == null || p.Controller == null) return;
            var saved = new MoveState();
            saved.Clone(p.Controller.state);
            float health = p.playerInfo._health, armor = p.Armor;
            var buffs = p.playerInfo.buffs;
            bool wasImmortal = p.Immortal;
            Vector3 pos = saved.pos, euler = saved.euler;

            Equip(p);
            float secRepair = p.SecondaryIndex != 127 ? p.UserInfo.weaponsStates[p.SecondaryIndex].repair_info : 0f;
            float priRepair = p.PrimaryIndex != 127 ? p.UserInfo.weaponsStates[p.PrimaryIndex].repair_info : 0f;
            SwapCarry.Remember(p.ID, saved);
            p.SpawnPlayerObject(pos, euler, p.SecondaryIndex, p.PrimaryIndex, false, false, secRepair, priRepair, string.Empty, string.Empty, p.WeaponKit);
            p.ToClient("SpawnFromServer", (int)p.playerInfo.playerType, pos, euler, p.SecondaryIndex, p.PrimaryIndex, false, false, secRepair, priRepair, string.Empty, string.Empty, p.WeaponKit);

            p.Health = health;
            p.Armor = armor;
            p.playerInfo.buffs = buffs;
            if (!wasImmortal) p.ImmortalTimer.Stop();
            p.Controller.state.Clone(saved);
            if (p.Ammo != null) p.Ammo.state.grenadeCount = 0;
        }
    }

    /// <summary>
    /// Carries a player's movement across an in-place gun swap on this PC's client side, so the
    /// swap never stops a run or a jump mid-air.
    /// </summary>
    [HarmonyPatch]
    internal static class SwapCarry
    {
        private static readonly Dictionary<int, MoveState> Carried = new Dictionary<int, MoveState>();
        private static readonly Dictionary<int, float> Expires = new Dictionary<int, float>();

        internal static void Remember(int id, MoveState state)
        {
            var copy = new MoveState();
            copy.Clone(state);
            Carried[id] = copy;
            Expires[id] = Time.realtimeSinceStartup + 2f;
        }

        [HarmonyPatch(typeof(ClientNetPlayer), nameof(ClientNetPlayer.SpawnPlayerObject))]
        [HarmonyPostfix]
        private static void ClientSpawnPostfix(ClientNetPlayer __instance)
        {
            int id = __instance.ID;
            MoveState state;
            if (!Carried.TryGetValue(id, out state)) return;
            Carried.Remove(id);
            float until;
            if (!Expires.TryGetValue(id, out until) || until < Time.realtimeSinceStartup) return;
            if (__instance.Controller == null) return;
            __instance.Controller.state.velocity = state.velocity;
            __instance.Controller.state.moveDir = state.moveDir;
            __instance.Controller.state.isGrounded = state.isGrounded;
            __instance.Controller.state.isFly = state.isFly;
            __instance.Controller.state.isSeat = state.isSeat;
            __instance.Controller.state.isWalk = state.isWalk;
            __instance.Controller.state.jumpState = state.jumpState;
            __instance.Controller.state.jumpReducer = state.jumpReducer;
            __instance.Controller.state.hiPos = state.hiPos;
            __instance.ImmortalTimer.Stop();
        }
    }
}
