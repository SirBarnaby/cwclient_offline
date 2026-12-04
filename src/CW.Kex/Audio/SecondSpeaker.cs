using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

namespace CW.Kex.Audio
{
    /// <summary>
    /// Plays chosen game sounds on a second output device, the way NFM:LIT does: kill streaks,
    /// XP, sonar, banners, round-end calls and (optionally) menu sounds leave the main mix and
    /// come out of the second speaker instead.
    ///
    /// The game's own AudioSource still decodes each routed sound; a <see cref="SpeakerTap"/>
    /// on it hands the samples over here and silences the main mix. A small mixer thread
    /// writes them to the device with waveOut, so compressed clips work as well as plain ones.
    /// </summary>
    internal static class SecondSpeaker
    {
        private const int BufferFrames = 512;   // ~11.6 ms at 44.1 kHz
        private const int BufferCount = 3;
        private const int OutChannels = 2;

        private static readonly object Gate = new object();
        private static readonly List<Voice> Voices = new List<Voice>();

        private static IntPtr _device = IntPtr.Zero;
        private static IntPtr[] _headers;
        private static IntPtr[] _data;
        private static bool[] _queued;
        private static AutoResetEvent _wake;
        private static Thread _thread;
        private static volatile bool _running;
        private static volatile float _gain = 1f;
        private static string _openedName;
        private static float _nextDeviceCheck;
        private static string _lastWanted;
        private static int _seenChange;
        private static float _reopenAt = -1f, _reopenAgainAt = -1f;
        private static volatile string _stopped;

        /// <summary>Frames Unity hands a filter per call; voices wait for a little more than this.</summary>
        internal static volatile int BlockFrames = 1024;

        /// <summary>True while a second device is open and sounds should go to it.</summary>
        internal static bool Active => _running;

        internal static string OpenedName => _openedName;

        internal static bool RoutesUi => KexConfig.SecondSpeakerPlays.Value >= 1;

        /// <summary>
        /// Set in a split-screen player's own copy of the game: player one's second speaker belongs
        /// to player one, so the other copies leave it alone.
        /// </summary>
        internal static bool Muted;

        /// <summary>Called every frame: follows the chosen device and the game's volume.</summary>
        internal static void Tick()
        {
            string wanted = Muted ? string.Empty : KexConfig.SecondSpeakerDevice.Value;
            if (wanted != _lastWanted)
            {
                _lastWanted = wanted;
                _nextDeviceCheck = 0f; // a new choice is tried at once
            }
            float now = Time.realtimeSinceStartup;
            if (string.IsNullOrEmpty(wanted))
            {
                if (_device != IntPtr.Zero) Close();
                _reopenAt = _reopenAgainAt = -1f;
            }
            else
            {
                // A change of screen mode restarts a monitor's own speakers (their sound travels in the
                // picture cable). Windows then leaves this output open but silent, and says nothing.
                // So after every such change the output is opened afresh: once the change has settled,
                // and once more a little later for a monitor that takes its time.
                if (_seenChange != DeviceWatch.Serial)
                {
                    _seenChange = DeviceWatch.Serial;
                    _reopenAt = DeviceWatch.At + 1f;
                    _reopenAgainAt = DeviceWatch.At + 4f;
                }
                bool again = false;
                if (_reopenAt >= 0f && now >= _reopenAt) { _reopenAt = -1f; again = true; }
                if (_reopenAgainAt >= 0f && now >= _reopenAgainAt) { _reopenAgainAt = -1f; again = true; }
                string stopped = _stopped;
                if (stopped != null)
                {
                    _stopped = null;
                    Plugin.Log.LogWarning("second speaker: \"" + _openedName + "\" " + stopped + "; opening it again");
                    again = true;
                }
                if (again && _device != IntPtr.Zero && wanted == _openedName)
                {
                    Close(true);
                    _nextDeviceCheck = 0f;
                }
                if ((!_running || wanted != _openedName) && now >= _nextDeviceCheck)
                {
                    // Sounds already playing stay with a device that is only being opened again.
                    bool same = wanted == _lastOpened;
                    _nextDeviceCheck = now + (same ? 1f : 3f);
                    if (_device != IntPtr.Zero) Close(same);
                    Open(wanted);
                }
            }

            if (_running) Watch(now);

            if (_running)
            {
                float gain = 0f;
                try
                {
                    if (!AudioListener.pause)
                        gain = Main.UserInfo.settings.soundLoudness * Main.UserInfo.settings.globalLoudness;
                }
                catch { gain = 1f; }
                _gain = gain * Mathf.Clamp01(KexConfig.SecondSpeakerVolume.Value);
            }
        }

        private static int _routedSeen, _blocksSeen;
        private static float _watchAt;
        private static bool _deafSaid, _workingSaid;

        /// <summary>
        /// Once a second: sounds were sent here, did their taps hear them? Says so in the log once
        /// either way, so a play session shows whether the second speaker got anything at all.
        /// </summary>
        private static void Watch(float now)
        {
            if (now < _watchAt) return;
            _watchAt = now + 1f;
            int routed = SpeakerTap.Routed, blocks = SpeakerTap.Blocks;
            if (routed >= _routedSeen + 2 && blocks == _blocksSeen && !_deafSaid)
            {
                _deafSaid = true;
                Plugin.Log.LogWarning("second speaker: " + (routed - _routedSeen) + " sound(s) sent to \"" + _openedName + "\" but their taps heard nothing");
            }
            else if (blocks > _blocksSeen && !_workingSaid)
            {
                _workingSaid = true;
                Plugin.Log.LogInfo("second speaker: sounds reach \"" + _openedName + "\" (" + routed + " sent so far)");
            }
            _routedSeen = routed;
            _blocksSeen = blocks;
        }

        /// <summary>A new routed sound; samples arrive through <see cref="Voice.Push"/>.</summary>
        internal static Voice StartVoice()
        {
            var v = new Voice();
            lock (Gate) Voices.Add(v);
            return v;
        }

        internal static void Shutdown()
        {
            Close();
        }

        private static void Open(string name)
        {
            List<string> names = WaveOut.DeviceNames();
            int id = names.IndexOf(name);
            if (id < 0) return;

            try
            {
                int sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;
                var fmt = new WaveOut.WaveFormatEx
                {
                    wFormatTag = WaveOut.WAVE_FORMAT_PCM,
                    nChannels = OutChannels,
                    nSamplesPerSec = (uint)sampleRate,
                    wBitsPerSample = 16,
                    nBlockAlign = OutChannels * 2,
                    nAvgBytesPerSec = (uint)(sampleRate * OutChannels * 2),
                    cbSize = 0
                };
                _wake = new AutoResetEvent(false);
                // waveOut signals this event when a buffer finishes; we own it until Close().
                IntPtr handle = _wake.SafeWaitHandle.DangerousGetHandle();
                int rc = WaveOut.waveOutOpen(out _device, (uint)id, ref fmt, handle, IntPtr.Zero, WaveOut.CALLBACK_EVENT);
                if (rc != 0)
                {
                    Plugin.Log.LogWarning("second speaker: cannot open \"" + name + "\" (waveOut error " + rc + ")");
                    _device = IntPtr.Zero;
                    _wake.Close();
                    _wake = null;
                    return;
                }

                int hdrSize = Marshal.SizeOf(typeof(WaveOut.WaveHdr));
                int bytes = BufferFrames * OutChannels * 2;
                _headers = new IntPtr[BufferCount];
                _data = new IntPtr[BufferCount];
                _queued = new bool[BufferCount];
                for (int i = 0; i < BufferCount; i++)
                {
                    _data[i] = Marshal.AllocHGlobal(bytes);
                    _headers[i] = Marshal.AllocHGlobal(hdrSize);
                    var hdr = new WaveOut.WaveHdr { lpData = _data[i], dwBufferLength = (uint)bytes };
                    Marshal.StructureToPtr(hdr, _headers[i], false);
                    WaveOut.waveOutPrepareHeader(_device, _headers[i], (uint)hdrSize);
                }

                _openedName = name;
                bool again = name == _lastOpened;
                _lastOpened = name;
                _stopped = null;
                _running = true;
                _thread = new Thread(MixLoop) { IsBackground = true, Name = "CW Kex second speaker", Priority = System.Threading.ThreadPriority.AboveNormal };
                _thread.Start();
                Plugin.Log.LogInfo(again ? "second speaker: \"" + name + "\" opened afresh" : "second speaker: playing on \"" + name + "\" (" + sampleRate + " Hz)");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("second speaker: " + e);
                Close();
            }
        }

        private static string _lastOpened;

        /// <summary>Closes the output. <paramref name="keepSounds"/>: it is about to be opened again, and what is playing goes on there.</summary>
        private static void Close(bool keepSounds = false)
        {
            _running = false;
            if (_wake != null) _wake.Set();
            if (_thread != null)
            {
                _thread.Join(500);
                _thread = null;
            }
            if (_device != IntPtr.Zero)
            {
                WaveOut.waveOutReset(_device);
                int hdrSize = Marshal.SizeOf(typeof(WaveOut.WaveHdr));
                for (int i = 0; _headers != null && i < _headers.Length; i++)
                {
                    WaveOut.waveOutUnprepareHeader(_device, _headers[i], (uint)hdrSize);
                    Marshal.FreeHGlobal(_headers[i]);
                    Marshal.FreeHGlobal(_data[i]);
                }
                WaveOut.waveOutClose(_device);
                _device = IntPtr.Zero;
                if (!keepSounds) Plugin.Log.LogInfo("second speaker: closed \"" + _openedName + "\"");
            }
            _headers = null;
            _data = null;
            if (_wake != null)
            {
                _wake.Close();
                _wake = null;
            }
            if (!keepSounds)
            {
                lock (Gate)
                {
                    foreach (var v in Voices) v.Ended = true;
                    Voices.Clear();
                }
                _lastOpened = null;
            }
            _openedName = null;
        }

        private static void MixLoop()
        {
            var mix = new float[BufferFrames * OutChannels];
            var pcm = new short[BufferFrames * OutChannels];
            int hdrSize = Marshal.SizeOf(typeof(WaveOut.WaveHdr));
            int flagsOffset = Marshal.OffsetOf(typeof(WaveOut.WaveHdr), "dwFlags").ToInt32();
            var health = new WaveOut.Health(AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100, BufferFrames);
            try
            {
                while (_running)
                {
                    bool wrote = false;
                    for (int i = 0; i < BufferCount && _running; i++)
                    {
                        if (_queued[i] && (Marshal.ReadInt32(_headers[i], flagsOffset) & WaveOut.WHDR_DONE) == 0) continue;
                        Mix(mix);
                        float g = _gain;
                        for (int s = 0; s < mix.Length; s++)
                        {
                            float x = mix[s] * g;
                            if (x > 1f) x = 1f;
                            else if (x < -1f) x = -1f;
                            pcm[s] = (short)(x * 32767f);
                        }
                        Marshal.Copy(pcm, 0, _data[i], pcm.Length);
                        int rc = WaveOut.waveOutWrite(_device, _headers[i], (uint)hdrSize);
                        _queued[i] = true;
                        wrote = true;
                        health.Wrote(rc);
                    }
                    if (!wrote && _wake != null) _wake.WaitOne(20);
                    string wrong = health.Check(wrote);
                    if (wrong != null)
                    {
                        _stopped = wrong;
                        _running = false;
                    }
                }
            }
            catch (Exception e)
            {
                _running = false;
                Plugin.Log.LogError("second speaker mixer stopped: " + e);
            }
        }

        private static void Mix(float[] mix)
        {
            Array.Clear(mix, 0, mix.Length);
            int frames = mix.Length / OutChannels;
            int preroll = Math.Max(256, BlockFrames + BlockFrames / 4);
            lock (Gate)
            {
                for (int i = Voices.Count - 1; i >= 0; i--)
                {
                    Voice v = Voices[i];
                    if (!v.Pull(mix, frames, preroll) && v.Ended) Voices.RemoveAt(i);
                }
            }
        }

        /// <summary>One routed sound: a stereo sample queue filled by Unity's audio thread.</summary>
        internal sealed class Voice
        {
            private readonly object _lock = new object();
            private float[] _ring = new float[48000 * OutChannels]; // one second; grows if needed
            private int _read, _count;
            private bool _started;
            internal volatile bool Ended;

            /// <summary>Called from Unity's audio thread with interleaved samples.</summary>
            internal void Push(float[] data, int channels)
            {
                if (Ended || channels <= 0) return;
                int frames = data.Length / channels;
                lock (_lock)
                {
                    int need = (_count + frames) * OutChannels;
                    if (need > _ring.Length) Grow(need);
                    int write = (_read + _count * OutChannels) % _ring.Length;
                    for (int f = 0; f < frames; f++)
                    {
                        float l = data[f * channels];
                        float r = channels > 1 ? data[f * channels + 1] : l;
                        _ring[write] = l;
                        _ring[write + 1] = r;
                        write += 2;
                        if (write >= _ring.Length) write = 0;
                    }
                    _count += frames;
                }
            }

            /// <summary>Adds up to <paramref name="frames"/> frames into the mix; false when it had nothing.</summary>
            internal bool Pull(float[] mix, int frames, int preroll)
            {
                lock (_lock)
                {
                    if (!_started)
                    {
                        if (_count < preroll && !Ended) return true;
                        _started = true;
                    }
                    if (_count == 0)
                    {
                        // Ran dry before the sound ended: wait for a fresh cushion, no crackle.
                        _started = false;
                        return false;
                    }
                    int n = Math.Min(frames, _count);
                    for (int f = 0; f < n; f++)
                    {
                        mix[f * 2] += _ring[_read];
                        mix[f * 2 + 1] += _ring[_read + 1];
                        _read += 2;
                        if (_read >= _ring.Length) _read = 0;
                    }
                    _count -= n;
                    return true;
                }
            }

            private void Grow(int need)
            {
                int size = _ring.Length;
                while (size < need) size *= 2;
                var bigger = new float[size];
                for (int i = 0; i < _count * OutChannels; i++) bigger[i] = _ring[(_read + i) % _ring.Length];
                _ring = bigger;
                _read = 0;
            }
        }
    }
}
