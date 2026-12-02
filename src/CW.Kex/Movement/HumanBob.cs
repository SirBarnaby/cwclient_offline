using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Movement
{
    /// <summary>
    /// A walking bob that moves like a person carrying a rifle, in the manner of Squad and Arma's
    /// head-mounted cameras, in place of the game's own (a steady sideways sway and a 5 cm dip that
    /// rocks like a boat). It follows the gait: the body is lowest as a heel strikes and highest over
    /// the standing leg, so the view sinks a little and catches itself twice a stride, sways toward
    /// the standing leg once a stride and leans with it a touch. Each heel strike lands with a small
    /// jolt that the neck soaks up. The eyes hold their target (the head turns against the bob), so
    /// the view stays readable while the gun, which hangs from the arms, swings in a loose figure of
    /// eight and lags behind the head. Walking is gentle, running bigger, a sprint heavier still;
    /// crouching and aiming steady it, and it fades in and out with the pace instead of switching.
    /// The game's own bob is the "Game's own" choice of the setting.
    /// </summary>
    [HarmonyPatch]
    internal static class HumanBob
    {
        // Run speed the amounts below are tuned for (m/s); slower is gentler, a sprint heavier.
        private const float RunSpeed = 5.5f;

        private static float _stride;                     // strides walked, its fraction is the phase
        private static float _pace;                       // 0 standing, 1 at run speed (smoothed)
        private static float _jolt, _joltV;               // heel strike, soaked up by the neck
        private static float _lagX, _lagXV, _lagZ, _lagZV; // the gun hanging behind the head
        private static int _lastStep;
        private static float _lastSide, _lastUp;
        private static Vector2 _lastHeadVel;
        private static ClientMoveController _for;

        /// <summary>For the self-test: metres the view sits above or below its rest height from the bob.</summary>
        internal static float Height { get; private set; }

        internal static bool On => KexConfig.ViewBobStyle != null && KexConfig.ViewBobStyle.Value == 1;

        private static float Amount => KexConfig.ViewBobAmount == null ? 1f : Mathf.Clamp(KexConfig.ViewBobAmount.Value, 0f, 2f);

        [HarmonyPatch(typeof(ClientMoveController), "CallLateUpdate")]
        [HarmonyPostfix]
        [HarmonyPriority(Priority.First)]
        private static void AfterLateUpdate(ClientMoveController __instance)
        {
            if (!On || !LocalView.Is(__instance) || __instance.camRoot == null || __instance.armsRoot == null || __instance.state == null) return;
            if (!ReferenceEquals(__instance, _for))
            {
                _for = __instance;
                _stride = _pace = _jolt = _joltV = _lagX = _lagXV = _lagZ = _lagZV = 0f;
                _lastStep = 0;
                _lastSide = _lastUp = 0f;
                _lastHeadVel = Vector2.zero;
            }
            BaseNetPlayer player = __instance.player;
            BaseAmmunitions ammo = player != null ? player.Ammo : null;
            float aimSpeed = ammo != null ? ammo.AimSpeed : 1f;

            // Take the game's own walking bob back out (it was set this frame from the same numbers).
            Bober bober = __instance.bober;
            if (bober != null)
            {
                __instance.camRoot.localPosition -= bober.Position1(aimSpeed);
                __instance.armsRoot.localPosition -= bober.Position2(aimSpeed);
                __instance.armsRoot.localRotation *= Quaternion.Inverse(bober.rotation);
            }

            MoveState s = __instance.state;
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            Vector3 v = s.velocity;
            float speed = new Vector2(v.x, v.z).magnitude;
            bool walking = s.isGrounded && speed > 0.4f;
            float targetPace = walking ? Mathf.Clamp(speed / RunSpeed, 0f, 1.4f) : 0f;
            if (s.isSprint && walking) targetPace = Mathf.Max(targetPace, 1.25f);

            // The pace eases toward the gait, so the bob fades in and out instead of switching.
            _pace = Mathf.Lerp(_pace, targetPace, 1f - Mathf.Exp(-6f * dt));
            float h;
            for (int i = LocalView.Steps(dt, out h); i > 0; i--) LocalView.Spring(ref _jolt, ref _joltV, 520f, 34f, h);

            // Strides: a step is about 0.7 m walking and 1.15 m at a sprint.
            float stepLength = Mathf.Lerp(0.7f, 1.15f, Mathf.Clamp01(_pace / 1.25f));
            if (walking) _stride += speed * dt / (2f * stepLength);
            if (_stride > 1000f) _stride -= 1000f;
            int step = Mathf.FloorToInt(_stride * 2f);
            if (step != _lastStep)
            {
                _lastStep = step;
                // A heel strike: harder when running, little when creeping.
                if (walking) _joltV -= 0.06f + 0.22f * _pace * _pace;
            }

            float a = Amount * Mathf.Min(_pace, 1.4f);
            if (s.isSeat) a *= 0.55f;
            // Aiming down the sights steadies the head a lot and the gun more.
            float aim = Mathf.InverseLerp(0.1f, 1f, aimSpeed);
            float headA = a * Mathf.Lerp(0.3f, 1f, aim);
            float gunA = a * Mathf.Lerp(0.15f, 1f, aim);

            float phase = (_stride - Mathf.Floor(_stride)) * Mathf.PI * 2f;
            float stepWave = Mathf.Cos(phase * 2f);        // 1 at each heel strike, -1 over the standing leg
            float sway = Mathf.Sin(phase);                 // toward the standing leg, once a stride

            // The head: lowest at the heel strike, a little sideways, a slight lean with the standing leg.
            float up = (-0.011f * (stepWave + 1f) * 0.5f - 0.006f * Mathf.Max(0f, _pace - 1f) * (stepWave + 1f) + _jolt) * headA;
            float side = 0.0055f * sway * headA;
            float lean = 0.45f * sway * headA;
            Height = up;

            Transform eye = LocalView.Eye(__instance);
            Vector3 headMove = new Vector3(side, 0f, up);           // the hands' space has z up
            __instance.camRoot.localPosition += headMove;
            __instance.camRoot.RotateAround(eye.position, eye.forward, lean);
            // The eyes hold their target: the head pitches a hair against the vertical bob.
            __instance.camRoot.RotateAround(eye.position, eye.right, -up * 9f);

            // The gun: hangs from the arms, so it lags the head (pushed the other way as the head
            // speeds up or slows down) and swings in a loose figure of eight.
            Vector2 headVel = dt > 0.0001f ? new Vector2(side - _lastSide, up - _lastUp) / dt : Vector2.zero;
            Vector2 headAcc = dt > 0.0001f ? (headVel - _lastHeadVel) / dt : Vector2.zero;
            _lastSide = side;
            _lastUp = up;
            _lastHeadVel = headVel;
            headAcc = Vector2.ClampMagnitude(headAcc, 20f);
            for (int i = LocalView.Steps(dt, out h); i > 0; i--)
            {
                _lagXV -= headAcc.x * 0.5f * h;
                _lagZV -= headAcc.y * 0.5f * h;
                LocalView.Spring(ref _lagX, ref _lagXV, 90f, 13f, h);
                LocalView.Spring(ref _lagZ, ref _lagZV, 110f, 14f, h);
            }
            float eightX = 0.009f * sway * gunA;
            float eightZ = 0.0045f * Mathf.Sin(phase * 2f + 0.6f) * gunA;
            Vector3 gunMove = headMove + new Vector3(eightX + _lagX, 0f, eightZ + _lagZ + _jolt * 0.6f * gunA);
            __instance.armsRoot.localPosition += gunMove;
            __instance.armsRoot.RotateAround(eye.position, eye.forward, lean * 1.6f + sway * 0.6f * gunA);
            __instance.armsRoot.RotateAround(eye.position, eye.up, -sway * 0.7f * gunA);
            __instance.armsRoot.RotateAround(eye.position, eye.right, (_jolt * 110f - stepWave * 0.25f) * gunA);
        }
    }
}
