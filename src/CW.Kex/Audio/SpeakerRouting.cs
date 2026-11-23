using System;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Audio
{
    /// <summary>
    /// Decides which game sounds go to the second speaker.
    /// Events: every flat (non-positional) game sound - kill streaks, XP, sonar beeps, level and
    /// contract banners, mortar/sonar ready, achievements, purchases, round-end calls.
    /// Menu sounds: button hover and click, equip clicks (when "menu sounds too" is on).
    /// Footsteps, guns, voices and everything placed in the world stay on the main mix.
    /// </summary>
    [HarmonyPatch]
    internal static class SpeakerRouting
    {
        [ThreadStatic] private static bool _roundEnd;

        [HarmonyPatch(typeof(global::Audio), "Play", new[] { typeof(AudioClip) })]
        [HarmonyPostfix]
        private static void AfterPlayFlat(AudioClip clip, AudioSource __result)
        {
            if (!SecondSpeaker.Active || !Playing(__result, clip) || IsBodySound(clip)) return;
            SpeakerTap.Route(__result, clip);
        }

        [HarmonyPatch(typeof(global::Audio), "Play", new[] { typeof(Vector3), typeof(AudioClip), typeof(float), typeof(float) })]
        [HarmonyPostfix]
        private static void AfterPlayAt(Vector3 pos, AudioClip clip, float minDistance, float maxDistance, AudioSource __result)
        {
            if (!SecondSpeaker.Active || !Playing(__result, clip)) return;
            // The interface plays its sounds at the origin with default distances.
            if (pos != Vector3.zero || !Mathf.Approximately(minDistance, -1f) || !Mathf.Approximately(maxDistance, -1f)) return;
            if (_roundEnd || SecondSpeaker.RoutesUi) SpeakerTap.Route(__result, clip);
        }

        /// <summary>The round-end announcer counts as an event, not a menu sound.</summary>
        [HarmonyPatch(typeof(MatchGUI), "ShowRoundEnd")]
        [HarmonyPrefix]
        private static void BeforeRoundEnd() { _roundEnd = true; }

        [HarmonyPatch(typeof(MatchGUI), "ShowRoundEnd")]
        [HarmonyFinalizer]
        private static Exception AfterRoundEnd(Exception __exception)
        {
            _roundEnd = false;
            return __exception;
        }

        private static bool Playing(AudioSource source, AudioClip clip)
        {
            return clip != null && source != null && source.clip == clip;
        }

        /// <summary>Broken bones are a body sound of the player, not an event.</summary>
        private static bool IsBodySound(AudioClip clip)
        {
            SoundFactory sounds = SingletoneForm<SoundFactory>.instance;
            return sounds != null && clip == sounds.brokenLimb;
        }
    }
}
