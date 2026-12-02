using System;

namespace CW.Kex.Fx.Audio
{
    /// <summary>One echo of a sound: how much later than the sound itself it arrives, and how loud on each side.</summary>
    internal struct EchoTap
    {
        /// <summary>Frames after the sound itself.</summary>
        public int Delay;
        public float Left, Right;
    }

    /// <summary>
    /// The echoes still on their way to the ear, as a stereo delay line on the sound thread. A sound
    /// that echoes scatters each block of itself into the line at each of its echoes' delays, and
    /// the echo output reads the line out a block at a time, so an echo keeps coming after the
    /// sound that made it has stopped. No Unity here, so it can be tested alone.
    /// </summary>
    internal sealed class EchoLine
    {
        private readonly object _gate = new object();
        private readonly float[] _ring;
        private readonly int _mask;
        private int _read;
        // Blocks scattered since the output last read the line: with no one reading, nothing is let in.
        private int _unread;
        private const int MostUnread = 400;

        /// <param name="frames">Length of the line in frames, rounded up to a power of two: the longest echo it can hold.</param>
        internal EchoLine(int frames)
        {
            int n = 1;
            while (n < frames) n <<= 1;
            _ring = new float[n * 2];
            _mask = n - 1;
        }

        /// <summary>The longest delay the line holds, in frames.</summary>
        internal int Frames => _mask + 1;

        /// <summary>
        /// Adds the <paramref name="frames"/> mono samples in <paramref name="mono"/> at each of the
        /// first <paramref name="count"/> taps. Echoes longer than the line, less a block, are left out.
        /// </summary>
        internal void Scatter(float[] mono, int frames, EchoTap[] taps, int count)
        {
            if (mono == null || taps == null || frames <= 0) return;
            int longest = Frames - frames;
            lock (_gate)
            {
                if (_unread >= MostUnread) return;
                _unread++;
                for (int t = 0; t < count && t < taps.Length; t++)
                {
                    EchoTap tap = taps[t];
                    if (tap.Delay < 0 || tap.Delay > longest) continue;
                    int at = _read + tap.Delay;
                    float l = tap.Left, r = tap.Right;
                    for (int f = 0; f < frames; f++)
                    {
                        int i = ((at + f) & _mask) << 1;
                        float s = mono[f];
                        _ring[i] += s * l;
                        _ring[i + 1] += s * r;
                    }
                }
            }
        }

        /// <summary>
        /// Adds the next block of echoes to <paramref name="data"/> (interleaved, <paramref name="channels"/>
        /// wide) and moves the line on. Returns the loudest sample added.
        /// </summary>
        internal float MixInto(float[] data, int channels, float gain)
        {
            int ch = Math.Max(1, channels);
            int frames = data.Length / ch;
            float peak = 0f;
            lock (_gate)
            {
                for (int f = 0; f < frames; f++)
                {
                    int i = ((_read + f) & _mask) << 1;
                    float l = _ring[i] * gain, r = _ring[i + 1] * gain;
                    _ring[i] = 0f;
                    _ring[i + 1] = 0f;
                    int o = f * ch;
                    if (ch == 1)
                    {
                        data[o] += 0.5f * (l + r);
                    }
                    else
                    {
                        data[o] += l;
                        data[o + 1] += r;
                    }
                    float a = Math.Max(Math.Abs(l), Math.Abs(r));
                    if (a > peak) peak = a;
                }
                _read = (_read + frames) & _mask;
                _unread = 0;
            }
            return peak;
        }

        /// <summary>Silences everything still on its way (a new match, or echoes switched off).</summary>
        internal void Clear()
        {
            lock (_gate)
            {
                Array.Clear(_ring, 0, _ring.Length);
                _unread = 0;
            }
        }

        /// <summary>Left and right gains for a sound <paramref name="side"/> of the way to the right (-1 left, 1 right): equal power.</summary>
        internal static void Pan(float side, float gain, out float left, out float right)
        {
            float x = Math.Max(-1f, Math.Min(1f, side));
            left = gain * (float)Math.Sqrt(0.5f * (1f - x));
            right = gain * (float)Math.Sqrt(0.5f * (1f + x));
        }
    }
}
