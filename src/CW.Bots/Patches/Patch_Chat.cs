using System.Reflection;
using HarmonyLib;

namespace CW.Bots.Patches
{
    /// <summary>
    /// A human's chat line reaches the host through BaseRpcNetPlayer.ChatFromClient; bots answer what humans say.
    /// <para>
    /// Not BaseServerGame.Chat: bots speak by calling that method, and it reads BaseNetPlayer.Nick and IsAlive,
    /// which treat a caller outside the game's assembly as tampering and close the match. Patching Chat made the
    /// bots' own calls look like such a caller. ChatFromClient only forwards to Chat and reads neither.
    /// </para>
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_Chat
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(AccessTools.TypeByName("BaseRpcNetPlayer"), "ChatFromClient", new[] { typeof(string), typeof(int) });
        }

        private static void Postfix(object __instance, object[] __args)
        {
            var dir = BotDirector.Instance;
            if (dir == null || !Refl.Ready || __instance == null || __args == null || __args.Length < 2) return;
            if (Refl.IsBotPlayer(__instance)) return;
            try { dir.OnHumanChat(__instance, __args[0] as string, System.Convert.ToInt32(__args[1])); }
            catch (System.Exception e) { Telemetry.Error("chat hook", e); }
        }
    }
}
