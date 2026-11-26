using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Movement
{
    /// <summary>
    /// Crouching and standing move the view over a short time instead of in one frame, as in
    /// Source. The game drops the first-person rig to its crouch height the moment the key goes
    /// down; this eases the rig between the two heights after the game has placed it, before the
    /// frame is drawn. Only the view glides: the body, its speed and its hit shape change when
    /// the game says so, as they do for everyone else in the match.
    /// </summary>
    [HarmonyPatch]
    internal static class CrouchGlide
    {
        private static Transform _hands;
        private static float _height;

        [HarmonyPatch(typeof(ClientMoveController), "CallLateUpdate")]
        [HarmonyPostfix]
        private static void AfterLateUpdate(ClientMoveController __instance)
        {
            Transform hands = __instance.hands;
            if (hands == null || KexConfig.SmoothCrouch == null || !KexConfig.SmoothCrouch.Value)
            {
                _hands = null;
                return;
            }
            float target = __instance.state.isSeat ? CVars.pl_seat_height : CVars.pl_stand_height;
            if (hands != _hands)
            {
                // A new body starts where the game put it.
                _hands = hands;
                _height = target;
                return;
            }
            float span = Mathf.Abs(CVars.pl_stand_height - CVars.pl_seat_height);
            float time = Mathf.Clamp(KexConfig.CrouchTime.Value, 0.02f, 1f);
            _height = Mathf.MoveTowards(_height, target, span / time * Time.deltaTime);
            hands.localPosition = new Vector3(0f, _height, 0f);
        }
    }
}
