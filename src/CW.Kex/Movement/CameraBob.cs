using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Movement
{
    /// <summary>
    /// How much the view bobs with each step. The game dips the camera up to 5 cm a stride; the
    /// setting scales that dip (0 holds the view still, 100% is the game's own). The gun in your
    /// hands keeps its own sway, so walking still looks like walking.
    /// </summary>
    [HarmonyPatch]
    internal static class CameraBob
    {
        private static System.Reflection.MethodBase TargetMethod()
        {
            return AccessTools.Method(AccessTools.TypeByName("Bober"), "Position1");
        }

        private static void Postfix(ref Vector3 __result)
        {
            if (KexConfig.CameraBob == null) return;
            __result *= Mathf.Clamp01(KexConfig.CameraBob.Value);
        }
    }
}
