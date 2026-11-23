using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Movement
{
    /// <summary>
    /// A small Half-Life style view roll when moving sideways (cl_rollangle / cl_rollspeed).
    /// Strafing right dips the view to the right. The camera and the arms roll together
    /// around the line of sight, so aim does not move.
    /// </summary>
    [HarmonyPatch]
    internal static class ViewRoll
    {
        private static float _roll;

        internal static bool Enabled => KexConfig.ViewRoll != null && KexConfig.ViewRoll.Value;

        [HarmonyPatch(typeof(ClientMoveController), "CallLateUpdate")]
        [HarmonyPostfix]
        private static void AfterLateUpdate(ClientMoveController __instance)
        {
            if (__instance.camRoot == null || __instance.armsRoot == null || __instance.controller == null) return;

            float target = 0f;
            if (Enabled)
            {
                Vector3 right = Quaternion.Euler(0f, __instance.state.euler.y, 0f) * Vector3.right;
                Vector3 vel = __instance.controller.velocity;
                vel.y = 0f;
                float side = Vector3.Dot(vel, right);
                float full = Mathf.Max(0.1f, CVars.g_runSpeed * KexConfig.ViewRollSpeed.Value);
                target = Mathf.Clamp(side / full, -1f, 1f) * KexConfig.ViewRollAngle.Value;
            }

            // Ease in and out so steps and stops do not snap the horizon.
            _roll = Mathf.Lerp(_roll, target, 1f - Mathf.Exp(-12f * Time.deltaTime));
            if (Mathf.Abs(_roll) < 0.001f)
            {
                _roll = 0f;
                return;
            }

            Transform eye = EyeOf(__instance);
            Vector3 pivot = eye.position;
            Vector3 axis = eye.forward;
            // Unity's positive angle around the view axis turns the top to the left; negate so
            // moving right dips the right side.
            __instance.camRoot.RotateAround(pivot, axis, -_roll);
            __instance.armsRoot.RotateAround(pivot, axis, -_roll);
        }

        private static Transform EyeOf(ClientMoveController c)
        {
            Camera cam = Camera.main;
            if (cam != null && cam.transform.IsChildOf(c.camRoot)) return cam.transform;
            return c.camRoot;
        }
    }
}
