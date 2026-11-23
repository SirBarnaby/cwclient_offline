using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace CW.Bots.Patches
{
    /// <summary>Marks the server dropping a bot (any reason: kick, failed load, leaving), see <see cref="HostGuard"/>.</summary>
    [HarmonyPatch]
    internal static class Patch_DroppingBot
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            var t = AccessTools.TypeByName("ServerNetPlayer");
            yield return AccessTools.Method(t, "PlayerDisconnected", new[] { typeof(string) });
            yield return AccessTools.Method(t, "DisconnectPlayer", new[] { typeof(string), typeof(string) });
        }

        // __state carries "this call is about a bot" from the prefix to its own finalizer (the two can nest).
        private static void Prefix(object __instance, object[] __args, out bool __state)
        {
            __state = false;
            try { __state = Refl.Ready && Refl.IsBotPlayer(__instance); }
            catch (Exception) { /* not a player we can read: treat it as a person */ }
            if (!__state) return;
            HostGuard.DroppingBot++;
            var dir = BotDirector.Instance;
            if (dir != null) dir.NoteServerDrop(__instance, __args.Length > 0 ? __args[0] as string : null);
        }

        private static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state) HostGuard.DroppingBot--;
            return __exception;
        }
    }

    /// <summary>Marks Peer.AddBot: a refusal inside it is about the bot, not about this PC.</summary>
    [HarmonyPatch]
    internal static class Patch_AddingBot
    {
        private static MethodBase TargetMethod() { return AccessTools.Method(AccessTools.TypeByName("Peer"), "AddBot"); }

        private static void Prefix() { HostGuard.AddingBot++; }

        private static Exception Finalizer(Exception __exception)
        {
            HostGuard.AddingBot--;
            return __exception;
        }
    }

    /// <summary>
    /// Peer.OpenConnectionFailed disconnects this PC. While the server is dropping or refusing a bot,
    /// the failure belongs to the bot: skip it, and tell the lobby so it can try again later.
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_OpenConnectionFailed
    {
        private static MethodBase TargetMethod() { return AccessTools.Method(AccessTools.TypeByName("Peer"), "OpenConnectionFailed", new[] { typeof(string) }); }

        private static bool Prefix(object[] __args)
        {
            if (!HostGuard.FailureIsABot) return true;
            string reason = __args.Length > 0 ? __args[0] as string : null;
            var dir = BotDirector.Instance;
            if (HostGuard.AddingBot > 0 && dir != null) dir.JoinRefused(reason);
            return false;
        }
    }

    /// <summary>
    /// eNetwork.CloseConnection of a virtual player disconnects this PC. When that player is a bot,
    /// only the bot goes: its body is already being removed by the server, its client is despawned here.
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_CloseConnection
    {
        private static MethodBase TargetMethod()
        {
            var net = AccessTools.TypeByName("eNetwork");
            var player = AccessTools.TypeByName("eNetworkPlayer");
            return AccessTools.Method(net, "CloseConnection", new[] { player, typeof(string), typeof(string) });
        }

        private static bool Prefix(object[] __args)
        {
            int group;
            if (__args.Length == 0 || !HostGuard.IsBotLink(__args[0], out group)) return true;
            HostGuard.Unlink(__args[0]);
            var dir = BotDirector.Instance;
            if (dir != null) dir.BotConnectionClosed(group, __args.Length > 2 ? __args[2] as string : null);
            return false;
        }
    }

    /// <summary>One log line naming who closed a hosted match, so the next surprise is a one-read fix.</summary>
    [HarmonyPatch]
    internal static class Patch_HostLeaves
    {
        private static MethodBase TargetMethod() { return AccessTools.Method(AccessTools.TypeByName("Peer"), "Disconnect", new[] { typeof(bool) }); }

        private static void Prefix()
        {
            var dir = BotDirector.Instance;
            if (dir == null || dir.CachedGame == null) return;
            try { Plugin.Log.LogInfo("leaving the hosted match (" + Callers(new StackTrace(2, false), 6) + ")"); }
            catch (Exception) { /* a log line must never stop the game leaving */ }
        }

        internal static string Callers(StackTrace trace, int max)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < trace.FrameCount && i < max; i++)
            {
                var m = trace.GetFrame(i).GetMethod();
                if (m == null) continue;
                if (sb.Length > 0) sb.Append(" <- ");
                sb.Append(m.DeclaringType == null ? "?" : m.DeclaringType.Name).Append('.').Append(m.Name);
            }
            return sb.ToString();
        }
    }
}
