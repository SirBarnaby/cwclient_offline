using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace CW.Bots.Patches
{
    /// <summary>The game's own 'botstart' and 'botstop' say what they did (they are silent in the game).</summary>
    [HarmonyPatch]
    internal static class Patch_BotMoveSwitch
    {
        private static IEnumerable<MethodBase> TargetMethods()
        {
            var t = AccessTools.TypeByName("CVars");
            yield return AccessTools.Method(t, "botstart");
            yield return AccessTools.Method(t, "botstop");
        }

        private static void Postfix()
        {
            Refl.Print(Refl.BotsMayMove ? "bots play" : "bots hold still until 'botstart'");
        }
    }
}
