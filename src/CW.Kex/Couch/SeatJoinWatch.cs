using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// Why a player's copy did not get into player one's match, in that copy's log: the game's own
    /// reasons (the host's refusal, a failed or timed-out connection, its own cheat flags) are only
    /// ever shown in a popup the other player may never see. Only notes; changes nothing.
    /// </summary>
    internal static class SeatJoinWatch
    {
        /// <summary>The game's own cheat-check flags (1 = clean; the game will not join a match otherwise).</summary>
        internal static int Flags
        {
            get
            {
                try { return Main.UserInfo == null ? 1 : Main.UserInfo.Violation.Value; }
                catch (Exception) { return 1; }
            }
        }

        private static bool Split { get { return Couch.Running; } }

        private static void Note(string text)
        {
            if (Split) Plugin.Log.LogWarning("split screen: " + text);
        }

        /// <summary>Host side: the reason player one's match turned a copy away.</summary>
        [HarmonyPatch]
        internal static class HostRefused
        {
            private static MethodBase TargetMethod() { return AccessTools.Method(typeof(Peer), "SendReason"); }
            private static void Prefix(string reason) { Note("the match turned a player away: " + reason); }
        }

        /// <summary>Copy side: the host's reason, as the copy hears it.</summary>
        [HarmonyPatch(typeof(Peer), "OpenConnectionFailed")]
        internal static class Refused
        {
            private static void Prefix(string reason) { Note("player one's match said no: " + reason); }
        }

        [HarmonyPatch]
        internal static class ConnectFailed
        {
            private static MethodBase TargetMethod() { return AccessTools.Method(typeof(Peer), "OnFailedToConnect"); }
            private static void Prefix(NetworkConnectionError error) { Note("could not connect to player one's match: " + error); }
        }

        [HarmonyPatch]
        internal static class ConnectTimedOut
        {
            private static MethodBase TargetMethod() { return AccessTools.Method(typeof(Peer), "OnDelayedDisconnect"); }
            private static void Prefix() { Note("the connection to player one's match timed out after 10 s"); }
        }

        [HarmonyPatch]
        internal static class Flagged
        {
            private static MethodBase TargetMethod() { return AccessTools.Method(AccessTools.TypeByName("HoneyPot"), "Initialize"); }
            private static void Prefix(object[] args)
            {
                Note("the game's cheat check flagged this copy: " + (args != null && args.Length > 0 ? args[0] : "?") + " (flags " + Flags + ")");
            }
        }

        [HarmonyPatch]
        internal static class OutsideCaller
        {
            private static MethodBase TargetMethod() { return AccessTools.Method(typeof(Main), "OnEmuFailure"); }
            private static void Prefix(string method) { Note("the game's tamper check saw an outside caller (" + method + ")"); }
        }
    }
}
