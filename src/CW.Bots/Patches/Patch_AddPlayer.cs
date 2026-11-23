using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CW.Bots.Patches
{
    [HarmonyPatch]
    internal static class Patch_AddPlayer
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(AccessTools.TypeByName("BaseServerGame"), "AddPlayer",
                new[] { typeof(int), typeof(NetworkViewID), typeof(string), typeof(string) });
        }

        private static void Postfix(object __instance, int userID)
        {
            if (userID != Refl.BotUserId) return;

            var dir = BotDirector.Instance;
            if (dir == null || !Refl.Ready) return;

            try
            {
                var loading = Refl.LoadingPlayers(__instance);
                if (loading == null || loading.Count == 0) return;

                var added = loading[loading.Count - 1];
                if (added == null) return;

                int group = Refl.Group(added);
                dir.RegisterBotBody(group);
                HostGuard.Link(Refl.NetworkPlayerOf(added), group);
            }
            catch (System.Exception e)
            {
                Telemetry.Error("AddPlayer hook", e);
            }
        }
    }
}
