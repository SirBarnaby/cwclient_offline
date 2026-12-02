using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Movement
{
    /// <summary>
    /// Recoil the way Escape from Tarkov played it around patch 0.12. Each shot kicks the gun up and a
    /// little to one side and shoves it back into the shoulder; the view follows only part of the way
    /// (the camera's share of the recoil), and the gun then settles back toward where you aimed
    /// (convergence). Full auto climbs for the first few rounds and then holds a band, so a whole
    /// magazine stays controllable, and the sight visibly bounces off the point of aim and returns.
    /// The bullets go where the gun points. The game's own recoil is taken out while this is on, so
    /// nothing of it is layered on top: the spread that grew with every shot does not grow at all,
    /// and the kick baked into each gun's fire animation (the whole gun jumping in the hands) is held
    /// still, while the bolt, slide and hands inside that animation still move.
    ///
    /// Built from what is publicly known of 0.12 (forces up and back, recoil angle and dispersion,
    /// convergence, camera share), tuned by feel; nothing is read from Tarkov itself. Each gun's own
    /// recoil stat sets how hard it kicks, so a heavy rifle still kicks harder than a light one.
    /// </summary>
    [HarmonyPatch]
    internal static class TarkovRecoil
    {
        // Spring of the gun's angle back to the point of aim: about 8 rad/s, a touch under critical.
        private const float Stiffness = 64f, Damping = 12.8f;
        // Spring of the shove into the shoulder: fast.
        private const float BackStiffness = 420f, BackDamping = 34f;
        /// <summary>Share of the gun's climb the view itself follows.</summary>
        private const float CameraShare = 0.3f;
        /// <summary>Share of the game's own spread growth kept while this is on: none, as in Tarkov.</summary>
        private const float BloomKept = 0f;
        /// <summary>Degrees a second of climb one shot of a middling rifle starts.</summary>
        private const float Kick = 23.8f;
        /// <summary>Recoil angle: 90 degrees is straight up; each shot wanders this far either side.</summary>
        private const float Dispersion = 17f;

        private static float _pitch, _pitchV, _yaw, _yawV, _back, _backV, _roll, _rollV;
        private static float _appliedPitch, _appliedYaw, _drift;
        private static ClientMoveController _for;

        /// <summary>For the self-test: degrees the gun is above the point of aim right now.</summary>
        internal static float Climb => _pitch;

        internal static bool On => KexConfig.TarkovRecoil != null && KexConfig.TarkovRecoil.Value;

        private static float Strength => KexConfig.TarkovRecoilStrength == null ? 1f : Mathf.Clamp(KexConfig.TarkovRecoilStrength.Value, 0.5f, 1.5f);

        // ------------------------------------------------------------------ the shot

        [HarmonyPatch(typeof(BaseWeapon), "AddAccuracy")]
        [HarmonyPrefix]
        private static void BeforeAddAccuracy(BaseWeapon __instance, out float __state)
        {
            __state = __instance.currentAccuracy;
        }

        /// <summary>
        /// Every shot of every gun passes here, on the playing side and on the hosting side alike: the
        /// local player's spread growth is cut on both, so the hit the host works out matches what the
        /// player saw, and the player's own gun kicks.
        /// </summary>
        [HarmonyPatch(typeof(BaseWeapon), "AddAccuracy")]
        [HarmonyPostfix]
        private static void AfterAddAccuracy(BaseWeapon __instance, float __state)
        {
            if (!On) return;
            BaseNetPlayer p = __instance.player;
            if (p == null) return;
            bool here = IsLocalHere(p);
            if (!here && !IsLocalHosted(p)) return;
            float added = __instance.currentAccuracy - __state;
            if (added > 0f) __instance.currentAccuracy = __state + added * BloomKept;
            if (here) Shot(__instance, p);
        }

        private static bool IsLocalHere(BaseNetPlayer p)
        {
            BaseClientGame game = Peer.ClientGame;
            return game != null && game.LocalPlayer != null && ReferenceEquals(p, game.LocalPlayer) && !(p is BotNetPlayer);
        }

        private static bool IsLocalHosted(BaseNetPlayer p)
        {
            if (!(p is ServerNetPlayer)) return false;
            BaseClientGame game = Peer.ClientGame;
            ClientNetPlayer me = game != null ? game.LocalPlayer : null;
            return me != null && me.playerInfo != null && p.playerInfo != null && (int)p.playerInfo.playerID == (int)me.playerInfo.playerID;
        }

        private static void Shot(BaseWeapon gun, BaseNetPlayer p)
        {
            WeaponNature nature = gun.weaponNature;
            if (nature == WeaponNature.knife || nature == WeaponNature.grenade || nature == WeaponNature.mortar) return;
            float force = Kick * Strength * (0.45f + 1.35f * Mathf.Clamp01(gun.recoil)) * NatureForce(nature, gun.isBolt);
            BaseAmmunitions ammo = p.Ammo;
            if (ammo != null && ammo.IsAim) force *= 0.85f;
            if (p.Controller != null && p.Controller.isSeat) force *= 0.75f;
            force *= Random.Range(0.9f, 1.1f);

            // The way this gun walks: drifts slowly to one side and back over a magazine.
            _drift = Mathf.Clamp(_drift + Random.Range(-4f, 4f), -9f, 9f);
            float angle = (Random.Range(-Dispersion, Dispersion) + _drift) * Mathf.Deg2Rad;
            _pitchV += force;
            _yawV += force * Mathf.Tan(angle) * 0.85f;
            _backV += 0.7f * force / Kick;
            _rollV += Random.Range(-1f, 1f) * force * 0.5f;
        }

        private static float NatureForce(WeaponNature nature, bool bolt)
        {
            if (bolt || nature == WeaponNature.sniper_rifle) return 1.7f;
            switch (nature)
            {
                case WeaponNature.shotgun: return 1.8f;
                case WeaponNature.pistol: return 1.05f;
                case WeaponNature.automatic_pistol: return 0.8f;
                case WeaponNature.machinegun: return 0.9f;
                default: return 1f;
            }
        }

        // ------------------------------------------------------------------ the view and the gun

        /// <summary>Before the game turns the view: the gun's climb goes into the aim itself.</summary>
        [HarmonyPatch(typeof(ClientMoveController), "CallLateUpdate")]
        [HarmonyPrefix]
        private static void BeforeLateUpdate(ClientMoveController __instance)
        {
            if (__instance.state == null || !LocalView.Is(__instance)) return;
            if (!ReferenceEquals(__instance, _for))
            {
                // A new body (spawn, another player's tab): nothing carries over.
                _for = __instance;
                Reset();
            }
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            // Small steps: the shoulder spring is stiff, and a slow frame must not damp it away.
            float h;
            for (int i = LocalView.Steps(dt, out h); i > 0; i--)
            {
                LocalView.Spring(ref _pitch, ref _pitchV, Stiffness, Damping, h);
                LocalView.Spring(ref _yaw, ref _yawV, Stiffness, Damping, h);
                LocalView.Spring(ref _back, ref _backV, BackStiffness, BackDamping, h);
                LocalView.Spring(ref _roll, ref _rollV, BackStiffness * 0.5f, BackDamping * 0.7f, h);
            }
            _drift *= Mathf.Exp(-0.6f * dt);
            // Up is a smaller pitch in the game's angles.
            __instance.state.euler.x -= _pitch - _appliedPitch;
            __instance.state.euler.y += _yaw - _appliedYaw;
            _appliedPitch = _pitch;
            _appliedYaw = _yaw;
        }

        /// <summary>After the game turned the view: the eyes give back what they do not follow; the gun is shoved back.</summary>
        [HarmonyPatch(typeof(ClientMoveController), "CallLateUpdate")]
        [HarmonyPostfix]
        private static void AfterLateUpdate(ClientMoveController __instance)
        {
            if (!ReferenceEquals(__instance, _for) || __instance.camRoot == null || __instance.armsRoot == null) return;
            HoldAnimationKick(__instance.armsRoot);
            if (Mathf.Abs(_appliedPitch) < 0.0005f && Mathf.Abs(_appliedYaw) < 0.0005f && Mathf.Abs(_back) < 0.00005f && Mathf.Abs(_roll) < 0.001f) return;
            Transform eye = LocalView.Eye(__instance);
            Vector3 pivot = eye.position;
            float giveBack = 1f - CameraShare;
            __instance.camRoot.RotateAround(pivot, eye.right, _appliedPitch * giveBack);
            __instance.camRoot.RotateAround(pivot, Vector3.up, -_appliedYaw * giveBack);
            __instance.camRoot.RotateAround(pivot, eye.forward, _roll * 0.25f);
            __instance.armsRoot.position -= eye.forward * Mathf.Clamp(_back, -0.01f, 0.04f);
            __instance.armsRoot.RotateAround(pivot, eye.forward, _roll * 0.6f);
        }

        // ------------------------------------------------------------------ the game's own kick

        private static readonly string[] FireClips = { "fire", "fire1", "fire2", "fire_end" };
        private static GameObject _gunRoot;
        private static Transform _gunBody;
        private static Vector3 _rootPos, _basePos;
        private static Quaternion _rootRot, _baseRot = Quaternion.identity;
        private static bool _haveBase, _rootMoved;
        private static float _hold;

        /// <summary>
        /// Each gun's fire animation throws the whole gun up and back in the hands: the game's own
        /// recoil, which would sit on top of this one. While it plays, the gun body (its
        /// "Weapons_Root") is held where it was just before the shot, relative to the arms; what
        /// moves inside the animation (bolt, slide, hands working the gun) still moves. It lets go
        /// over a tenth of a second once the animation is over, so nothing snaps.
        /// </summary>
        private static void HoldAnimationKick(Transform arms)
        {
            ClientWeapon gun = CurrentGun();
            GameObject root = gun != null ? gun._root : null;
            if (!ReferenceEquals(root, _gunRoot))
            {
                LetGo();
                _gunRoot = root;
                _gunBody = root != null ? root.transform.FindChild("Weapons_Root") : null;
                _haveBase = false;
                if (root != null)
                {
                    _rootPos = root.transform.localPosition;
                    _rootRot = root.transform.localRotation;
                }
            }
            if (_gunBody == null || root == null) return;
            Transform rt = root.transform;
            if (_rootMoved)
            {
                // Back to the gun's own place first: the animation moves the bones under it, not it.
                rt.localPosition = _rootPos;
                rt.localRotation = _rootRot;
                _rootMoved = false;
            }

            bool kicking = On && Kicking(root.animation);
            Quaternion relRot = Quaternion.Inverse(arms.rotation) * _gunBody.rotation;
            Vector3 relPos = arms.InverseTransformPoint(_gunBody.position);
            if (!kicking)
            {
                _hold = Mathf.Max(0f, _hold - Time.deltaTime / 0.1f);
                if (_hold <= 0f)
                {
                    _basePos = relPos;
                    _baseRot = relRot;
                    _haveBase = true;
                    return;
                }
            }
            else
            {
                if (!_haveBase) return;
                _hold = 1f;
            }

            // Turn and move the gun's root so that its body is back where it was, relative to the arms.
            Quaternion fix = Quaternion.Slerp(Quaternion.identity, _baseRot * Quaternion.Inverse(relRot), _hold);
            Quaternion worldFix = arms.rotation * fix * Quaternion.Inverse(arms.rotation);
            Vector3 body = _gunBody.position;
            rt.rotation = worldFix * rt.rotation;
            rt.position = body + worldFix * (rt.position - body);
            Vector3 want = Vector3.Lerp(body, arms.TransformPoint(_basePos), _hold);
            rt.position += want - _gunBody.position;
            _rootMoved = true;
        }

        private static bool Kicking(Animation a)
        {
            if (a == null) return false;
            for (int i = 0; i < FireClips.Length; i++)
                if (a[FireClips[i]] != null && a.IsPlaying(FireClips[i])) return true;
            return false;
        }

        private static ClientWeapon CurrentGun()
        {
            BaseClientGame game = Peer.ClientGame;
            ClientNetPlayer me = game != null ? game.LocalPlayer : null;
            BaseAmmunitions ammo = me != null ? me.Ammo : null;
            return ammo != null ? ammo.CurrentWeapon as ClientWeapon : null;
        }

        private static void LetGo()
        {
            if (_rootMoved && _gunRoot != null)
            {
                _gunRoot.transform.localPosition = _rootPos;
                _gunRoot.transform.localRotation = _rootRot;
            }
            _rootMoved = false;
            _gunRoot = null;
            _gunBody = null;
            _hold = 0f;
        }

        internal static void Reset()
        {
            LetGo();
            _pitch = _pitchV = _yaw = _yawV = _back = _backV = _roll = _rollV = 0f;
            _appliedPitch = _appliedYaw = _drift = 0f;
        }
    }
}
