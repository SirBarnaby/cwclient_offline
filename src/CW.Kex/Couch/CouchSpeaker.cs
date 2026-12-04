using System;
using System.Collections.Generic;
using System.Reflection;
using CW.Kex.Fx.Split;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// In a split-screen player's own copy of the game: when that player has picked a speaker or
    /// headset of their own, the copy's whole mix plays there instead of on the PC's default
    /// output. A filter that sits last on the game's listener takes each finished block, hands it
    /// to the player's output and leaves silence behind. With no speaker picked the copy plays
    /// on the default output, together with player one.
    /// </summary>
    internal static class CouchSpeaker
    {
        private static int _seat;
        private static AudioListener _listener;
        private static CouchSpeakerTap _tap;
        private static SpeakerOut _out;
        private static string _opened;
        private static float _nextCheck, _nextOpen;

        private static readonly Dictionary<Type, bool> Filters = new Dictionary<Type, bool>();

        /// <summary>The copy plays for player <paramref name="seat"/> (2 to 4).</summary>
        internal static void Use(int seat)
        {
            _seat = seat;
        }

        private static string Wanted()
        {
            switch (_seat)
            {
                case 2: return KexConfig.SplitSpeaker2.Value;
                case 3: return KexConfig.SplitSpeaker3.Value;
                case 4: return KexConfig.SplitSpeaker4.Value;
                default: return string.Empty;
            }
        }

        /// <summary>Every frame in a seat: follows the chosen output and the game's listener.</summary>
        internal static void Tick()
        {
            if (_seat < 2) return;
            float now = Time.realtimeSinceStartup;
            if (now < _nextCheck) return;
            _nextCheck = now + 0.5f;

            string wanted = Wanted();
            if (string.IsNullOrEmpty(wanted))
            {
                Release();
                return;
            }
            if (_out != null && _opened != wanted) { CloseOut(); _failures = 0; }
            if (_out != null && !_out.Running)
            {
                // The speaker took the sound and then refused it (switched off, unplugged, asleep).
                CloseOut();
                Failed(now, wanted);
            }
            if (_out != null && _failures > 0 && now - _openedAt > 30f) _failures = 0;
            if (_out == null && now >= _nextOpen)
            {
                int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;
                _out = SpeakerOut.Open(wanted, rate);
                _opened = wanted;
                _openedAt = now;
                if (_out == null) Failed(now, wanted);
                else if (_failures == 0) Plugin.Log.LogInfo("split screen: player " + _seat + " hears the match on \"" + wanted + "\"");
            }
            Attach();
        }

        private static int _failures;
        private static float _openedAt;

        /// <summary>
        /// The player's speaker cannot play: the default output plays meanwhile, and the speaker is
        /// tried again after 3 s, then less and less often (up to once a minute), said once in the log.
        /// </summary>
        private static void Failed(float now, string wanted)
        {
            _out = null;
            _failures++;
            _nextOpen = now + Mathf.Min(60f, 3f * Mathf.Pow(2f, Mathf.Min(5, _failures - 1)));
            if (_failures == 1)
                Plugin.Log.LogWarning("split screen: player " + _seat + "'s speaker \"" + wanted + "\" cannot play now; the match plays on the default output until it can");
        }

        /// <summary>Keeps the tap on the listener the game uses now, and last in its chain of filters.</summary>
        private static void Attach()
        {
            AudioListener found = Fx.FxHost.FindListener();
            if (found == null) return;
            if (found != _listener || _tap == null || !IsLast(found.gameObject))
            {
                if (_tap != null) UnityEngine.Object.Destroy(_tap);
                _listener = found;
                _tap = found.gameObject.AddComponent<CouchSpeakerTap>();
                if (_tap == null)
                {
                    Plugin.Log.LogWarning("split screen: player " + _seat + "'s sound cannot be moved to its own speaker; it plays on the default output");
                    _seat = 0;
                    CloseOut();
                    return;
                }
                // Unity builds the listener's chain when it switches on; switching it off and on
                // again puts the new filter in.
                if (found.enabled)
                {
                    found.enabled = false;
                    found.enabled = true;
                }
            }
            if (_tap != null) _tap.Out = _out;
        }

        /// <summary>True when no other sound filter on <paramref name="go"/> comes after the tap.</summary>
        private static bool IsLast(GameObject go)
        {
            bool afterTap = false;
            foreach (MonoBehaviour m in go.GetComponents<MonoBehaviour>())
            {
                if (m == null) continue;
                if (m == _tap) { afterTap = true; continue; }
                if (afterTap && IsFilter(m.GetType())) return false;
            }
            return afterTap;
        }

        private static bool IsFilter(Type t)
        {
            bool yes;
            if (Filters.TryGetValue(t, out yes)) return yes;
            yes = t.GetMethod("OnAudioFilterRead", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null;
            Filters[t] = yes;
            return yes;
        }

        private static void CloseOut()
        {
            if (_tap != null) _tap.Out = null;
            if (_out != null) _out.Dispose();
            _out = null;
            _opened = null;
        }

        private static void Release()
        {
            CloseOut();
            if (_tap != null) UnityEngine.Object.Destroy(_tap);
            _tap = null;
            _listener = null;
        }

        internal static void Stop()
        {
            Release();
            _seat = 0;
        }
    }

    /// <summary>
    /// The filter on a split-screen player's listener: takes the finished mix away to the player's own output.
    /// At namespace level because the game's Unity cannot add a nested script type.
    /// </summary>
    internal sealed class CouchSpeakerTap : MonoBehaviour
    {
        internal volatile SpeakerOut Out;
        private float[] _stereo = new float[0];

        private void OnAudioFilterRead(float[] data, int channels)
        {
            SpeakerOut o = Out;
            if (o == null || !o.Running || channels <= 0) return;
            int frames = data.Length / channels;
            if (_stereo.Length < frames * 2) _stereo = new float[frames * 2];
            for (int f = 0; f < frames; f++)
            {
                int i = f * channels;
                _stereo[f * 2] = data[i];
                _stereo[f * 2 + 1] = channels > 1 ? data[i + 1] : data[i];
            }
            // A cushion of a few blocks: more than that means the output fell behind, so drop.
            if (o.Buffered < o.Rate / 8) o.Write(_stereo, frames);
            Array.Clear(data, 0, data.Length);
        }
    }
}
