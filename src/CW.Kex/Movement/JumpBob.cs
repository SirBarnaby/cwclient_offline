using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Movement
{
    /// <summary>
    /// The view moving with a jump: legs push off (a small dip, then the game's own jump curve),
    /// and a landing sinks the view by how fast you came down, then springs back. A hop off a crate
    /// barely nods, a two-storey drop thumps. The game's own landing curve only played for falls of
    /// 3 m or more, so ordinary jumps landed dead still. The setting scales all of it, the game's
    /// own jump and fall curves included; the walking bob is the game's own and is left alone.
    /// </summary>
    [HarmonyPatch]
    internal static class JumpBob
    {
        // A spring on the camera's height, critically damped a little under so a hard landing
        // overshoots once, the way knees catch a body.
        private const float Stiffness = 140f, Damping = 17f;
        // Metres of dip per m/s of landing speed, and the most a landing may sink the view.
        private const float DipPerSpeed = 0.009f, MostDip = 0.11f;

        private static float _dip, _dipSpeed, _nod;
        private static bool _wasAir;
        private static float _landedAt = -10f, _airSince;

        /// <summary>For the self-test: metres the view sits below its rest height (negative is down).</summary>
        internal static float Dip => _dip;

        internal static float Amount => KexConfig.JumpBob == null ? 1f : Mathf.Clamp(KexConfig.JumpBob.Value, 0f, 2f);

        /// <summary>Called each move tick with the speed the body moved at; catches the tick it lands.</summary>
        [HarmonyPatch(typeof(ClientMoveController), "OnGrounded")]
        [HarmonyPrefix]
        private static void OnGrounded(ClientMoveController __instance, Vector3 speed)
        {
            MoveState s = __instance.state;
            if (s == null || !LocalView.Is(__instance)) return;
            if (!s.isGrounded)
            {
                if (!_wasAir) _airSince = Time.time;
                _wasAir = true;
                return;
            }
            if (!_wasAir) return;
            _wasAir = false;
            // Prediction may run the same landing again; one thump per landing.
            if (Time.time - _landedAt < 0.25f || Time.time - _airSince < 0.12f) return;
            _landedAt = Time.time;
            float down = Mathf.Max(-speed.y, 0f);
            float fell = s.hiPos - s.pos.y;
            if (fell > 0f) down = Mathf.Max(down, Mathf.Sqrt(2f * 9.81f * fell));
            Land(down);
        }

        /// <summary>A landing at <paramref name="down"/> m/s: kick the spring downward.</summary>
        internal static void Land(float down)
        {
            if (down < 1.5f) return;
            float a = Amount;
            if (a <= 0f) return;
            float depth = Mathf.Min((down - 1f) * DipPerSpeed, MostDip) * a;
            // A kick that sinks the view to about three quarters of this depth before it springs back
            // (a little under critical, a kick of v peaks at about 0.45 v / sqrt(k)).
            _dipSpeed -= depth * Mathf.Sqrt(Stiffness) * 1.6f;
            _nod += Mathf.Min(down * 0.18f, 2.2f) * a;
        }

        /// <summary>Legs pushing off: a slight dip before the rise.</summary>
        internal static void TakeOff()
        {
            float a = Amount;
            if (a <= 0f) return;
            _dipSpeed -= 0.012f * Mathf.Sqrt(Stiffness) * a;
        }

        [HarmonyPatch(typeof(ClientMoveController), "OnJumpUp")]
        [HarmonyPostfix]
        private static void AfterJumpUp(ClientMoveController __instance)
        {
            if (LocalView.Is(__instance)) TakeOff();
        }

        [HarmonyPatch(typeof(ClientMoveController), "CallLateUpdate")]
        [HarmonyPostfix]
        private static void AfterLateUpdate(ClientMoveController __instance)
        {
            if (__instance.camRoot == null || __instance.armsRoot == null || !LocalView.Is(__instance)) return;
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            // Semi-implicit spring steps of at most 4 ms, so a slow frame moves the same as a fast
            // one (big steps damp far too much: at 15 frames a second a landing sank half as far).
            int steps = Mathf.Clamp(Mathf.CeilToInt(dt / 0.004f), 1, 25);
            float h = dt / steps;
            for (int i = 0; i < steps; i++)
            {
                _dipSpeed += (-Stiffness * _dip - Damping * _dipSpeed) * h;
                _dip += _dipSpeed * h;
            }
            _nod *= Mathf.Exp(-9f * dt);
            if (Mathf.Abs(_dip) < 0.0002f && Mathf.Abs(_dipSpeed) < 0.002f && _nod < 0.01f)
            {
                _dip = _dipSpeed = _nod = 0f;
                return;
            }
            // The hands' space has its z up (the game's own bob dips the camera along -z).
            var down = new Vector3(0f, 0f, _dip);
            __instance.camRoot.localPosition += down;
            // The arms lag a touch behind the eyes, so the gun visibly settles after the body.
            __instance.armsRoot.localPosition += down * 0.82f;
            if (_nod > 0.01f)
            {
                Transform eye = Camera.main != null && Camera.main.transform.IsChildOf(__instance.camRoot) ? Camera.main.transform : __instance.camRoot;
                __instance.armsRoot.RotateAround(eye.position, eye.right, _nod * 0.6f);
                __instance.camRoot.RotateAround(eye.position, eye.right, _nod * 0.35f);
            }
        }

        private static readonly Dictionary<int, CameraAnimation> Scaled = new Dictionary<int, CameraAnimation>();
        private static float _scaledFor = -1f;

        /// <summary>The game's own jump and fall curves, scaled by the setting (skipped at 0).</summary>
        [HarmonyPatch(typeof(CameraAnimations), "Play")]
        [HarmonyPrefix]
        private static bool BeforePlay(CameraAnimations __instance, AnimationType type)
        {
            if (type != AnimationType.jump && type != AnimationType.fall && type != AnimationType.jump_isAim && type != AnimationType.fall_isAim) return true;
            float a = Amount;
            if (Mathf.Abs(a - 1f) < 0.01f) return true;
            if (a <= 0.01f) return false;
            if (__instance.animations == null || (int)type >= __instance.animations.Length) return true;
            CameraAnimation track = __instance.animations[(int)type];
            if (track == null || !track.Initialized) return true;
            if (!Mathf.Approximately(_scaledFor, a)) { Scaled.Clear(); _scaledFor = a; }
            int key = (__instance.GetInstanceID() * 31) ^ (int)type;
            if (!Scaled.TryGetValue(key, out CameraAnimation copy) || copy == null)
            {
                copy = Scale(track, a);
                Scaled[key] = copy;
            }
            var playing = new PlayingCameraAnimation(copy);
            playing.Start();
            __instance.playing.Add(playing);
            return false;
        }

        private static CameraAnimation Scale(CameraAnimation track, float a)
        {
            var copy = new CameraAnimation { events = track.events ?? new AnimatedEvent[0] };
            var parts = new AnimatedTransform[track.animations.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                AnimatedTransform t = track.animations[i];
                parts[i] = new AnimatedTransform
                {
                    transformName = t.transformName,
                    x = Times(t.x, a), y = Times(t.y, a), z = Times(t.z, a),
                    ex = Times(t.ex, a), ey = Times(t.ey, a), ez = Times(t.ez, a),
                };
            }
            copy.animations = parts;
            copy.Initialize(track.root);
            return copy;
        }

        private static AnimationCurve Times(AnimationCurve c, float a)
        {
            if (c == null) return new AnimationCurve();
            Keyframe[] keys = c.keys;
            for (int i = 0; i < keys.Length; i++)
            {
                keys[i].value *= a;
                keys[i].inTangent *= a;
                keys[i].outTangent *= a;
            }
            return new AnimationCurve(keys) { preWrapMode = c.preWrapMode, postWrapMode = c.postWrapMode };
        }

        /// <summary>Forget the spring between lives and matches.</summary>
        internal static void Reset()
        {
            _dip = _dipSpeed = _nod = 0f;
            _wasAir = false;
        }
    }
}
