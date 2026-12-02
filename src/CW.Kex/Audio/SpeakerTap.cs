using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Audio
{
    /// <summary>
    /// Sits on one of the game's pooled "sound" objects. While routing, it passes everything
    /// the AudioSource plays to the second speaker and leaves silence in the main mix.
    /// </summary>
    internal class SpeakerTap : MonoBehaviour
    {
        private static readonly HashSet<PoolItem> Tapped = new HashSet<PoolItem>();

        private volatile SecondSpeaker.Voice _voice;
        private AudioSource _source;
        private AudioClip _clip;
        private float _volume;
        private float _started;

        internal static void Route(AudioSource source, AudioClip clip)
        {
            if (source == null || clip == null) return;
            // The sound was started a moment ago without the tap in its chain, and its first block
            // would still come out of the main speakers (heard as a short blip of the kill and XP
            // sounds). Start it again with the tap in place so all of it goes to the second speaker.
            source.Stop();
            var tap = source.GetComponent<SpeakerTap>();
            if (tap == null)
            {
                // Not put on when the object left the pool: switching the sound off and on makes
                // Unity build its filter chain again with the tap in it.
                tap = source.gameObject.AddComponent<SpeakerTap>();
                source.enabled = false;
                source.enabled = true;
            }
            tap.Begin(source, clip);
            source.Play();
            Routed++;
        }

        private void Begin(AudioSource source, AudioClip clip)
        {
            var item = GetComponent<PoolItem>();
            if (item != null) Tapped.Add(item);
            _source = source;
            _clip = clip;
            _volume = source.volume;
            _started = Time.realtimeSinceStartup;
            source.volume = 1f; // the speaker applies the game's volume itself
            _voice = SecondSpeaker.StartVoice();
        }

        internal void Cancel()
        {
            var v = _voice;
            _voice = null;
            if (v != null) v.Ended = true;
            if (_source != null && _clip != null) _source.volume = _volume;
            _clip = null;
        }

        private void Update()
        {
            if (_voice == null) return;
            // The sound finished, or the object went back to the pool and plays something else.
            if (!SecondSpeaker.Active || _source == null || _source.clip != _clip
                || (!_source.isPlaying && Time.realtimeSinceStartup - _started > 0.2f))
                Cancel();
        }

        private void OnDisable()
        {
            Cancel();
        }

        private static int _blocks;

        /// <summary>Sounds sent to the second speaker (for the log).</summary>
        internal static int Routed { get; private set; }

        /// <summary>Blocks of routed sound the taps were handed (for the log); counted on the sound thread.</summary>
        internal static int Blocks => System.Threading.Thread.VolatileRead(ref _blocks);

        private void OnAudioFilterRead(float[] data, int channels)
        {
            var v = _voice;
            if (v == null) return;
            System.Threading.Interlocked.Increment(ref _blocks);
            SecondSpeaker.BlockFrames = data.Length / Math.Max(1, channels);
            v.Push(data, channels);
            Array.Clear(data, 0, data.Length);
        }

        /// <summary>A pooled object is reused: stop routing before it plays its next sound.</summary>
        [HarmonyPatch(typeof(PoolItem), "OnPoolSpawn")]
        internal static class PoolSpawnPatch
        {
            [HarmonyPostfix]
            private static void Postfix(PoolItem __instance)
            {
                if (Tapped.Count == 0 || !Tapped.Contains(__instance)) return;
                var tap = __instance.GetComponent<SpeakerTap>();
                if (tap != null) tap.Cancel();
            }
        }
    }
}
