using System;
using CW.Kex.Fx;
using CW.Kex.Fx.Audio;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Effects
{
    /// <summary>
    /// Names every sound the game starts, so the room and the loudness of the moment can treat each
    /// kind its own way. The game plays nearly everything through <c>Audio.Play</c>, which takes an
    /// object from its "sound" pool; the object gets a <see cref="KexVoice"/> as it leaves the pool
    /// (before it starts playing, so Unity wires the voice in) and its kind once the call shows what
    /// the clip was and who played it.
    /// </summary>
    [HarmonyPatch]
    internal static class SoundLink
    {
        private static bool _inPlay;
        private static GameObject _spawned;
        private static float _nextSweep;

        /// <summary>
        /// Every frame from the runner: sounds of the place that never pass through <c>Audio.Play</c>
        /// (the map's own loops and placed sounds, the weather) are handed to the loudness mixer.
        /// </summary>
        internal static void Tick()
        {
            if (!FxHost.InMatch || Time.realtimeSinceStartup < _nextSweep) return;
            _nextSweep = Time.realtimeSinceStartup + 2f;
            foreach (AudioSource s in (AudioSource[])UnityEngine.Object.FindObjectsOfType(typeof(AudioSource)))
            {
                if (!s.isPlaying || Loudness.Knows(s) || (!s.loop && !KexVoice.Positioned(s)) || s.GetComponent<KexVoice>() != null) continue;
                var auto = s.GetComponent<AutoSound>();
                if (auto != null && (auto.type == SoundType.music || auto.type == SoundType.radio)) continue;
                if (s.GetComponent<BaseWeapon>() == null) Loudness.Ambient(s);
            }
        }

        [HarmonyPatch(typeof(Pool), nameof(Pool.Spawn))]
        [HarmonyPostfix]
        private static void SpawnPostfix(GameObject __result)
        {
            if (!_inPlay || _spawned != null || __result == null) return;
            _spawned = __result;
            KexVoice.On(__result, SoundKind.Unknown);
        }

        private static void Begin()
        {
            _inPlay = true;
            _spawned = null;
        }

        /// <summary>Ends the call: the spawned object (if any) gets <paramref name="kind"/>; <paramref name="silenced"/> for a suppressed shot.</summary>
        private static void End(SoundKind kind, bool silenced = false)
        {
            _inPlay = false;
            GameObject go = _spawned;
            _spawned = null;
            if (go == null) return;
            var v = go.GetComponent<KexVoice>();
            if (v == null) return;
            v.Kind = kind;
            v.Silenced = silenced;
            // The sound is playing now: its echoes are planned before its first block is mixed.
            v.Begin();
            if (Diagnostics.MixTap.Recording) Cue(go, kind);
        }

        /// <summary>The self-test's recording names each sound the game starts on its cue sheet.</summary>
        private static void Cue(GameObject go, SoundKind kind)
        {
            AudioSource s = go.GetComponent<AudioSource>();
            Diagnostics.MixTap.Cue(s != null && s.clip != null ? s.clip.name : null, kind.ToString(), s != null ? s.volume : 0f, s != null ? s.pitch : 1f);
        }

        // ------------------------------------------------------------------ the four ways in

        /// <summary>Flat sounds: banners, menus, the radar beep, broken bones.</summary>
        [HarmonyPatch(typeof(global::Audio), nameof(global::Audio.Play), new[] { typeof(AudioClip) })]
        [HarmonyPrefix]
        private static void FlatPrefix() { Begin(); }

        [HarmonyPatch(typeof(global::Audio), nameof(global::Audio.Play), new[] { typeof(AudioClip) })]
        [HarmonyFinalizer]
        private static void FlatFinalizer() { End(SoundKind.Plain); }

        [HarmonyPatch(typeof(global::Audio), nameof(global::Audio.Play), new[] { typeof(Vector3), typeof(AudioClip), typeof(float), typeof(float) })]
        [HarmonyPrefix]
        private static void PlacedPrefix() { Begin(); }

        [HarmonyPatch(typeof(global::Audio), nameof(global::Audio.Play), new[] { typeof(Vector3), typeof(AudioClip), typeof(float), typeof(float) })]
        [HarmonyFinalizer]
        private static void PlacedFinalizer(Vector3 pos, AudioClip clip, float minDistance, float maxDistance)
        {
            End(pos == Vector3.zero ? SoundKind.Plain : Placed(clip, minDistance, maxDistance));
        }

        [HarmonyPatch(typeof(global::Audio), nameof(global::Audio.Play), new[] { typeof(PoolItem), typeof(AudioClip), typeof(bool), typeof(float), typeof(float) })]
        [HarmonyPrefix]
        private static void HeldPrefix() { Begin(); }

        [HarmonyPatch(typeof(global::Audio), nameof(global::Audio.Play), new[] { typeof(PoolItem), typeof(AudioClip), typeof(bool), typeof(float), typeof(float) })]
        [HarmonyFinalizer]
        private static void HeldFinalizer(PoolItem poolItem, AudioClip clip, float minDistance, float maxDistance)
        {
            SoundKind kind = _spawned == null ? SoundKind.Unknown : Held(poolItem, clip, minDistance, maxDistance);
            End(kind, kind == SoundKind.Gunshot && poolItem != null && Silenced(poolItem.GetComponent<BaseWeapon>()));
            // A footstep in the rain splashes where the foot came down.
            if (kind == SoundKind.Movement && poolItem != null && Fx.Weather.WeatherDirector.Splashy)
            {
                try { Fx.Weather.WeatherDirector.Step(Feet(poolItem.transform)); }
                catch (Exception) { }
            }
        }

        /// <summary>Where the feet of whoever owns <paramref name="t"/> are: the player object's own place (the camera's for the local player).</summary>
        private static Vector3 Feet(Transform t)
        {
            for (Transform up = t; up != null; up = up.parent)
            {
                var player = up.GetComponent<BaseNetPlayer>();
                if (player != null && player.Controller != null) return player.Controller.transform.position;
            }
            return t.position;
        }

        [HarmonyPatch(typeof(global::Audio), nameof(global::Audio.PlayTyped))]
        [HarmonyPrefix]
        private static void TypedPrefix() { Begin(); }

        [HarmonyPatch(typeof(global::Audio), nameof(global::Audio.PlayTyped))]
        [HarmonyFinalizer]
        private static void TypedFinalizer(PoolItem poolItem, SoundType type, AudioClip clip, float minDistance, float maxDistance)
        {
            if (_spawned == null) { End(SoundKind.Unknown); return; }
            End(type == SoundType.music || type == SoundType.radio ? SoundKind.Plain : Held(poolItem, clip, minDistance, maxDistance));
        }

        // ------------------------------------------------------------------ what a clip is

        private static SoundKind Placed(AudioClip clip, float min, float max)
        {
            if (clip == null) return SoundKind.Unknown;
            try
            {
                SoundFactory f = SingletoneForm<SoundFactory>.Instance;
                if (f != null)
                {
                    if (In(f.explosionClips, clip) || In(f.mortarClips, clip) || PlacementBlast(f, clip)) return SoundKind.Explosion;
                    if (In(f.whizClips, clip)) return SoundKind.Whiz;
                    if (In(f.dieSounds, clip)) return SoundKind.Voice;
                    if (In(f.knifeSounds, clip) || In(f.changeClips, clip) || ShellHit(f, clip)) return SoundKind.Handling;
                }
            }
            catch (Exception) { }
            // Bullet marks and blood play at 5 to 20 metres.
            if (Mathf.Approximately(min, 5f) && Mathf.Approximately(max, 20f)) return SoundKind.Impact;
            return SoundKind.Unknown;
        }

        private static SoundKind Held(PoolItem holder, AudioClip clip, float min, float max)
        {
            if (clip == null) return SoundKind.Unknown;
            try
            {
                SoundFactory f = SingletoneForm<SoundFactory>.Instance;
                if (f != null)
                {
                    // Being hit, falling hard, an empty magazine: things that happen to you.
                    if (In(f.hitSounds, clip) || In(f.armorHitSounds, clip) || In(f.fallPain, clip) || clip == f.noAmmo || clip == f.brokenLimb) return SoundKind.Plain;
                    if (In(f.ReloadSound, clip) || clip == f.ChangeWeaponSound || In(f.AimSound, clip) || In(f.changeClips, clip) || In(f.knifeSounds, clip)
                        || clip == f.SwitchOpticSound || clip == f.AdditionalAmmunitionSound) return SoundKind.Handling;
                    if (In(f.CrouchSound, clip)) return SoundKind.Movement;
                }
                BaseWeapon gun = holder != null ? holder.GetComponent<BaseWeapon>() : null;
                if (gun != null)
                    return In(gun.fireSounds, clip) || In(gun.modFireSounds, clip) || clip == gun.tailFire || clip == gun.modTailFire || clip == gun.loopFire || clip == gun.modLoopFire
                        ? SoundKind.Gunshot
                        : SoundKind.Handling;
            }
            catch (Exception) { }
            // Footsteps (yours and everyone's) are played at the step distances.
            if (Mathf.Approximately(min, CVars.pl_minStepDistance) && Mathf.Approximately(max, CVars.pl_maxStepDistance)) return SoundKind.Movement;
            return SoundKind.Unknown;
        }

        /// <summary>True when <paramref name="gun"/> has a suppressor on (the game's own test, which also picks its quieter sounds).</summary>
        internal static bool Silenced(BaseWeapon gun)
        {
            try { return gun != null && gun.SS; }
            catch (Exception) { return false; }
        }

        private static bool PlacementBlast(SoundFactory f, AudioClip clip)
        {
            if (f.placementSounds == null) return false;
            for (int i = 0; i < f.placementSounds.Length; i++)
                if (f.placementSounds[i] != null && f.placementSounds[i].explosion == clip) return true;
            return false;
        }

        private static bool ShellHit(SoundFactory f, AudioClip clip)
        {
            if (f.groundShellHit == null) return false;
            for (int i = 0; i < f.groundShellHit.Length; i++)
                if (f.groundShellHit[i] != null && In(f.groundShellHit[i].clips, clip)) return true;
            return false;
        }

        private static bool In(AudioClip[] clips, AudioClip clip)
        {
            if (clips == null) return false;
            for (int i = 0; i < clips.Length; i++)
                if (clips[i] == clip) return true;
            return false;
        }

        private static bool In(System.Collections.Generic.List<AudioClip> clips, AudioClip clip)
        {
            return clips != null && clips.Contains(clip);
        }
    }
}
