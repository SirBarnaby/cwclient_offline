using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using CW.Kex.Audio;

namespace CW.Kex.Fx.Split
{
    /// <summary>
    /// One Windows sound output held open for one split-screen player. The game's thread writes
    /// finished stereo blocks in; a small thread of its own feeds them to the device and plays
    /// silence when there is nothing, so a slow frame can thin the sound but never stall it.
    /// </summary>
    internal sealed class SpeakerOut : IDisposable
    {
        private const int BufferFrames = 512, BufferCount = 3, Channels = 2;

        internal readonly string Name;
        internal readonly int Rate;

        private readonly object _gate = new object();
        private readonly float[] _ring;
        private int _read, _count;
        private IntPtr _device;
        private IntPtr[] _headers, _data;
        private bool[] _queued;
        private AutoResetEvent _wake;
        private Thread _thread;
        private volatile bool _running;

        internal bool Running { get { return _running; } }

        /// <summary>Frames written and not yet played.</summary>
        internal int Buffered { get { lock (_gate) return _count; } }

        private SpeakerOut(string name, int rate)
        {
            Name = name;
            Rate = rate;
            _ring = new float[rate * Channels]; // one second
        }

        /// <summary>Opens the output called <paramref name="name"/>; null when it is not there or will not open.</summary>
        internal static SpeakerOut Open(string name, int rate)
        {
            List<string> names = WaveOut.DeviceNames();
            int id = names.IndexOf(name);
            if (id < 0) return null;
            var o = new SpeakerOut(name, rate);
            return o.Start((uint)id) ? o : null;
        }

        private bool Start(uint id)
        {
            var fmt = new WaveOut.WaveFormatEx
            {
                wFormatTag = WaveOut.WAVE_FORMAT_PCM,
                nChannels = Channels,
                nSamplesPerSec = (uint)Rate,
                wBitsPerSample = 16,
                nBlockAlign = Channels * 2,
                nAvgBytesPerSec = (uint)(Rate * Channels * 2),
                cbSize = 0
            };
            _wake = new AutoResetEvent(false);
            // waveOut signals this event whenever a buffer has played; it is ours until Dispose.
            if (WaveOut.waveOutOpen(out _device, id, ref fmt, _wake.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, WaveOut.CALLBACK_EVENT) != 0)
            {
                _device = IntPtr.Zero;
                _wake.Close();
                _wake = null;
                return false;
            }
            int hdrSize = Marshal.SizeOf(typeof(WaveOut.WaveHdr));
            int bytes = BufferFrames * Channels * 2;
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
            _running = true;
            _thread = new Thread(Feed) { IsBackground = true, Name = "CW Kex player speaker", Priority = ThreadPriority.AboveNormal };
            _thread.Start();
            return true;
        }

        /// <summary>Adds interleaved stereo frames; what does not fit in the one-second store is dropped.</summary>
        internal void Write(float[] stereo, int frames)
        {
            lock (_gate)
            {
                int room = _ring.Length / Channels - _count;
                if (frames > room) frames = room;
                int write = (_read + _count * Channels) % _ring.Length;
                for (int i = 0; i < frames * Channels; i++)
                {
                    _ring[write++] = stereo[i];
                    if (write >= _ring.Length) write = 0;
                }
                _count += frames;
            }
        }

        private void Feed()
        {
            var pcm = new short[BufferFrames * Channels];
            int hdrSize = Marshal.SizeOf(typeof(WaveOut.WaveHdr));
            int flagsOffset = Marshal.OffsetOf(typeof(WaveOut.WaveHdr), "dwFlags").ToInt32();
            var health = new WaveOut.Health(Rate, BufferFrames);
            try
            {
                while (_running)
                {
                    bool wrote = false;
                    for (int i = 0; i < BufferCount && _running; i++)
                    {
                        if (_queued[i] && (Marshal.ReadInt32(_headers[i], flagsOffset) & WaveOut.WHDR_DONE) == 0) continue;
                        Fill(pcm);
                        Marshal.Copy(pcm, 0, _data[i], pcm.Length);
                        int rc = WaveOut.waveOutWrite(_device, _headers[i], (uint)hdrSize);
                        _queued[i] = true;
                        wrote = true;
                        health.Wrote(rc);
                    }
                    if (!wrote) _wake.WaitOne(20);
                    string wrong = health.Check(wrote);
                    if (wrong != null)
                    {
                        // The owner sees it is no longer running and opens the device again.
                        _running = false;
                        Plugin.Log.LogWarning("player speaker \"" + Name + "\" " + wrong + "; it will be opened again");
                    }
                }
            }
            catch (Exception e)
            {
                _running = false;
                Plugin.Log.LogError("player speaker \"" + Name + "\" stopped: " + e);
            }
        }

        private void Fill(short[] pcm)
        {
            lock (_gate)
            {
                int have = Math.Min(BufferFrames, _count) * Channels;
                for (int i = 0; i < have; i++)
                {
                    float x = _ring[_read++];
                    if (_read >= _ring.Length) _read = 0;
                    pcm[i] = (short)((x > 1f ? 1f : (x < -1f ? -1f : x)) * 32767f);
                }
                _count -= have / Channels;
                for (int i = have; i < pcm.Length; i++) pcm[i] = 0;
            }
        }

        public void Dispose()
        {
            _running = false;
            if (_wake != null) _wake.Set();
            if (_thread != null) { _thread.Join(500); _thread = null; }
            if (_device != IntPtr.Zero)
            {
                WaveOut.waveOutReset(_device);
                int hdrSize = Marshal.SizeOf(typeof(WaveOut.WaveHdr));
                for (int i = 0; i < _headers.Length; i++)
                {
                    WaveOut.waveOutUnprepareHeader(_device, _headers[i], (uint)hdrSize);
                    Marshal.FreeHGlobal(_headers[i]);
                    Marshal.FreeHGlobal(_data[i]);
                }
                WaveOut.waveOutClose(_device);
                _device = IntPtr.Zero;
            }
            if (_wake != null) { _wake.Close(); _wake = null; }
        }
    }
}
