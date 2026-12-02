using System;
using System.Collections.Generic;
using System.Reflection;
using CW.Kex.Fx;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Effects
{
    /// <summary>
    /// Tells the effects under Fx what the game is doing: whether a match is on screen, which arms
    /// are the player's, when a gun fires and when a positioned sound starts. The effects themselves
    /// never touch a game type; everything that does is here. Nothing in this file reads a
    /// tamper-checked getter or patches a method that does.
    /// </summary>
    internal static class EffectsLink
    {
        private static Transform _arms;
        private static int _armsFrame = -1000;

        /// <summary>Every frame from the runner.</summary>
        internal static void Tick()
        {
            bool inMatch = false;
            bool hosting = false;
            try
            {
                inMatch = Main.IsGameLoaded && Peer.ClientGame != null && SingletoneForm<Loader>.Instance.IsGameLoadedAndClicked;
                hosting = inMatch && Peer.IsHost;
            }
            catch (Exception) { inMatch = false; }

            // Weather is the host's choice, made in the create game window.
            Fx.Weather.WeatherDirector.Wanted = hosting ? KexConfig.Weather.Value : "clear";
            try { FxHost.Ear = global::Audio.Listener; }
            catch (Exception) { FxHost.Ear = null; }
            FxHost.Tick(inMatch, inMatch ? Camera.main : null, Time.frameCount - _armsFrame < 30 ? _arms : null);
        }

        /// <summary>The local player's arms, seen every frame the first-person rig updates.</summary>
        [HarmonyPatch(typeof(ClientMoveController), "CallLateUpdate")]
        internal static class ArmsPatch
        {
            [HarmonyPostfix]
            private static void Postfix(ClientMoveController __instance)
            {
                if (__instance.armsRoot == null) return;
                _arms = __instance.armsRoot;
                _armsFrame = Time.frameCount;
            }
        }

        /// <summary>
        /// Every shot any gun on screen fires shows a muzzle flash, so that is the one place to hear
        /// about gunfire: the player's own first-person gun and everyone else's third-person copy.
        /// </summary>
        [HarmonyPatch]
        internal static class GunshotPatch
        {
            private static FieldInfo _holder;

            private static MethodInfo _flash;

            /// <summary>Without the method there is nothing to patch, and that is not an error for the rest of the plugin.</summary>
            private static bool Prepare()
            {
                Type weapon = AccessTools.TypeByName("ClientWeapon");
                _holder = weapon != null ? AccessTools.Field(weapon, "BulletHolder") : null;
                _flash = weapon != null ? AccessTools.Method(weapon, "SpawnMuzzleFlash") : null;
                if (_flash != null && _holder != null) return true;
                Plugin.Log.LogWarning("effects: the muzzle flash method was not found; gunfire effects are off");
                return false;
            }

            private static IEnumerable<MethodBase> TargetMethods()
            {
                yield return _flash;
            }

            private static void Postfix(object __instance)
            {
                if (!FxHost.InMatch) return;
                try
                {
                    // A rifle's own sound object plays its automatic fire loop: it gets a voice once, and
                    // Unity wires it in from the next burst.
                    var gun = __instance as BaseWeapon;
                    bool silenced = SoundLink.Silenced(gun);
                    if (gun != null && gun.GetComponent<AudioSource>() != null)
                    {
                        Fx.Audio.KexVoice voice = gun.GetComponent<Fx.Audio.KexVoice>() ?? Fx.Audio.KexVoice.On(gun.gameObject, Fx.Audio.SoundKind.Gunshot);
                        voice.Silenced = silenced;
                    }
                    var muzzle = _holder.GetValue(__instance) as Transform;
                    if (muzzle == null) return;
                    Camera view = FxHost.View;
                    bool own = _arms != null && Time.frameCount - _armsFrame < 30 && muzzle.IsChildOf(_arms);
                    // The player's own bullets leave along the line of sight; other guns along their barrel.
                    Vector3 forward = own && view != null ? view.transform.forward : muzzle.forward;
                    FxHost.OnGunshot(muzzle.position, forward, own, silenced);
                }
                catch (Exception e)
                {
                    if (!_said) { _said = true; Plugin.Log.LogWarning("effects: gunshot hook: " + e.Message); }
                }
            }

            private static bool _said;
        }

        /// <summary>
        /// A bullet marks the world: the game draws its hole and dust here for every gun on screen,
        /// so chips fly where the bullet really landed (spread included), for bots' shots too.
        /// </summary>
        [HarmonyPatch(typeof(DecalsAndTracersData), "Create", new[] { typeof(RaycastHit), typeof(bool) })]
        internal static class ImpactPatch
        {
            private static bool Prepare()
            {
                FxHost.ImpactsFromGame = true;
                return true;
            }

            [HarmonyPostfix]
            private static void Postfix(RaycastHit hit, bool isKnife)
            {
                if (isKnife || !FxHost.InMatch) return;
                FxHost.OnImpact(hit.point, hit.normal);
            }
        }

        /// <summary>A grenade or a mortar shell goes off: the game starts its blast effect here.</summary>
        [HarmonyPatch(typeof(DecalsAndTracersData), "CreateGrenade")]
        internal static class ExplosionPatch
        {
            private const float BlastRadius = 5f;

            [HarmonyPostfix]
            private static void Postfix(Vector3 position)
            {
                if (FxHost.InMatch) FxHost.OnExplosion(position, BlastRadius);
            }
        }

        /// <summary>A sound placed in the world starts: judge at once whether a wall is in the way.</summary>
        [HarmonyPatch(typeof(global::Audio), "Play", new[] { typeof(Vector3), typeof(AudioClip), typeof(float), typeof(float) })]
        internal static class PlacedSoundPatch
        {
            [HarmonyPostfix]
            private static void Postfix(Vector3 pos, AudioSource __result)
            {
                if (__result == null || pos == Vector3.zero || !FxHost.InMatch) return;
                Fx.Audio.Occlusion.OnPlayed(__result);
                Fx.Split.PlayerSpeakers.OnPlayed(__result);
            }
        }
    }
}
