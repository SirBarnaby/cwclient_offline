using System.Reflection;
using HarmonyLib;

namespace CW.Bots.Patches
{
    /// <summary>BaseRpcNetPlayer.RadioFromClient: the human's radio commands (follow me, cover me, go, hold...).</summary>
    [HarmonyPatch]
    internal static class Patch_Radio
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(AccessTools.TypeByName("BaseRpcNetPlayer"), "RadioFromClient", new[] { typeof(int) });
        }

        private static void Postfix(object __instance, int radio)
        {
            var dir = BotDirector.Instance;
            if (dir == null || !Refl.Ready || __instance == null || Refl.IsBotPlayer(__instance)) return;
            try { dir.OnHumanRadio(__instance, radio); }
            catch (System.Exception e) { Telemetry.Error("radio hook", e); }
        }
    }
}
