using HarmonyLib;
using UnityEngine;

namespace CW.Kex.SelfTest
{
    /// <summary>
    /// Keys the self-test holds down for the local player while it records a match, as nobody is at
    /// the keyboard of a hidden run. The game reads its keys into the local player's PlayerInput once a
    /// frame and sends them on from there at every tick; the held ones are added right after that
    /// reading, so the soldier moves exactly as if they were pressed. The bots' clients read into
    /// buffers of their own and are left alone. A hold runs out by itself, so a stage that ends early
    /// never leaves the soldier running; nothing is held outside the self-test.
    /// </summary>
    [HarmonyPatch(typeof(global::PlayerInput), nameof(global::PlayerInput.Update))]
    internal static class ScriptedKeys
    {
        private static int _held;
        private static float _until;

        /// <summary>Holds the game's key bits <paramref name="keys"/> (UKeyCode) down for <paramref name="seconds"/>; 0 lets go.</summary>
        internal static void Hold(int keys, float seconds)
        {
            _held = keys;
            _until = Time.realtimeSinceStartup + seconds;
        }

        [HarmonyPostfix]
        private static void Postfix(global::PlayerInput __instance)
        {
            if (_held == 0 || Time.realtimeSinceStartup > _until) return;
            ClientNetPlayer me = Peer.ClientGame != null ? Peer.ClientGame.LocalPlayer : null;
            if (me == null || !ReferenceEquals(__instance, me.PlayerInput)) return;
            CWInput now = __instance.Current;
            if (now != null) now.buttons |= _held;
        }
    }
}
