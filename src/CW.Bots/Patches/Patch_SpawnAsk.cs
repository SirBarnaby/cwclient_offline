using System.Reflection;
using HarmonyLib;

namespace CW.Bots.Patches
{
    /// <summary>
    /// Counts the spawn requests that reach the server from each bot, for the stuck-respawn probe.
    /// SpawnFromClient reads no tamper-checked getter itself and no plugin calls it.
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_SpawnAsk
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(AccessTools.TypeByName("BaseRpcNetPlayer"), "SpawnFromClient", new System.Type[0]);
        }

        private static void Postfix(object __instance)
        {
            var dir = BotDirector.Instance;
            if (dir == null || !Refl.Ready || __instance == null) return;
            try
            {
                int group = Refl.Group(__instance);
                if (dir.IsBotBody(group)) dir.NoteSpawnAsk(group);
            }
            catch (System.Exception e) { Telemetry.Error("spawn ask count", e); }
        }
    }
}
