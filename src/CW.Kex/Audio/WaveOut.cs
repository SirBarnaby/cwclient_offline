using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CW.Kex.Audio
{
    /// <summary>The bits of winmm's waveOut API the second speaker needs.</summary>
    internal static class WaveOut
    {
        internal const int WHDR_DONE = 0x1;
        internal const int CALLBACK_EVENT = 0x50000;
        internal const int WAVE_FORMAT_PCM = 1;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct WaveOutCaps
        {
            public ushort wMid;
            public ushort wPid;
            public uint vDriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
            public uint dwFormats;
            public ushort wChannels;
            public ushort wReserved1;
            public uint dwSupport;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct WaveFormatEx
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct WaveHdr
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")] internal static extern uint waveOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "waveOutGetDevCapsW")]
        internal static extern int waveOutGetDevCaps(UIntPtr uDeviceID, ref WaveOutCaps caps, uint size);
        [DllImport("winmm.dll")]
        internal static extern int waveOutOpen(out IntPtr hwo, uint uDeviceID, ref WaveFormatEx format, IntPtr callback, IntPtr instance, int flags);
        [DllImport("winmm.dll")] internal static extern int waveOutPrepareHeader(IntPtr hwo, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] internal static extern int waveOutUnprepareHeader(IntPtr hwo, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] internal static extern int waveOutWrite(IntPtr hwo, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] internal static extern int waveOutReset(IntPtr hwo);
        [DllImport("winmm.dll")] internal static extern int waveOutClose(IntPtr hwo);

        /// <summary>Output device names in Windows' order; the index is the waveOut device id.</summary>
        internal static List<string> DeviceNames()
        {
            var names = new List<string>();
            try
            {
                uint count = waveOutGetNumDevs();
                for (uint i = 0; i < count; i++)
                {
                    var caps = new WaveOutCaps();
                    if (waveOutGetDevCaps(new UIntPtr(i), ref caps, (uint)Marshal.SizeOf(typeof(WaveOutCaps))) == 0)
                        names.Add(caps.szPname ?? ("Device " + i));
                    else
                        names.Add("Device " + i);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("second speaker: cannot list devices: " + e.Message);
            }
            return names;
        }
    }
}
