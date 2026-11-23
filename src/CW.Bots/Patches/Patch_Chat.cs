using System.Reflection;
using HarmonyLib;

namespace CW.Bots.Patches
{
    /// <summary>BaseServerGame.Chat carries every chat line on the host; bots answer what humans say.</summary>
    [HarmonyPatch]
    internal static class Patch_Chat
    {
        private static MethodBase TargetMethod()
        {
            var chatInfo = AccessTools.TypeByName("ChatInfo");
            return AccessTools.Method(AccessTools.TypeByName("BaseServerGame"), "Chat",
                new[] { AccessTools.TypeByName("BaseNetPlayer"), typeof(string), chatInfo });
        }

        private static void Postfix(object[] __args)
        {
            var dir = BotDirector.Instance;
            if (dir == null || !Refl.Ready || __args == null || __args.Length < 3) return;
            var speaker = __args[0];
            if (speaker == null || Refl.IsBotPlayer(speaker)) return;
            try { dir.OnHumanChat(speaker, __args[1] as string, System.Convert.ToInt32(__args[2])); }
            catch (System.Exception e) { Telemetry.Error("chat hook", e); }
        }
    }
}
