using System.Reflection;
using HarmonyLib;

namespace CW.Bots.Patches
{
    /// <summary>ServerNetPlayer.Kill runs on the victim when anyone dies: moods, grudges, kill chat.</summary>
    [HarmonyPatch]
    internal static class Patch_Kill
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(AccessTools.TypeByName("ServerNetPlayer"), "Kill");
        }

        private static void Postfix(object __instance, object killer, int method, bool headShot)
        {
            var dir = BotDirector.Instance;
            if (dir == null || !Refl.Ready) return;
            try { dir.OnKill(__instance, killer, method, headShot); }
            catch (System.Exception e) { Telemetry.Error("kill hook", e); }
        }
    }
}
