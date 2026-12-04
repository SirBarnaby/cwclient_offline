using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;

namespace CW.Kex.Diagnostics
{
    /// <summary>
    /// For the self-test's recording: sits last on the listener the game hears through, copies the
    /// finished mix (what the player would hear) into memory and hands silence on, so a test run
    /// records the match's sound and plays none of it. <see cref="End"/> writes it as a 16-bit WAV
    /// for <c>test/sound.py</c>, with a cue sheet beside it (<c>&lt;wav&gt;.cues.txt</c>, one line for
    /// each sound the game started: see <see cref="Cue"/>), so a click or a leap is named by the sound
    /// that started just before it. The mix needs the game's master volume up to be recorded, so while
    /// the tap is in the chain <see cref="Silencing"/> tells <c>-kexmute</c> to leave the volume
    /// at full: the tap's own silence keeps the run quiet instead. A run without <c>-kexmute</c> is
    /// recorded at the player's volume and silenced by the tap the same way.
    /// </summary>
    internal sealed class MixTap : MonoBehaviour
    {
        private static MixTap _tap;
        private static AudioListener _listener;
        private static float[] _mix;
        private static int _written, _channels, _rate, _over, _dropped, _blocks, _blocksAtWire, _rewires;
        private static volatile bool _recording;
        private static float _wiredAt, _peak;
        /// <summary>Where in the recording (in sample frames) the tap moved to another listener: a gap or a step there is the tap's, not the game's.</summary>
        private static readonly List<int> Moves = new List<int>();
        private static readonly StringBuilder Cues = new StringBuilder();
        private static int _cues;

        /// <summary>True from <see cref="Begin"/> to <see cref="End"/>.</summary>
        internal static bool Recording { get { return _recording; } }

        /// <summary>
        /// True while the tap silences the listener the game hears through and Unity hands it sound:
        /// then the master volume may stay up, as nothing gets past the tap.
        /// </summary>
        internal static bool Silencing
        {
            get
            {
                return _tap != null && _recording && _listener != null && _listener.enabled
                       && _listener.gameObject.activeInHierarchy && FxListener() == _listener
                       && Thread.VolatileRead(ref _blocks) > _blocksAtWire;
            }
        }

        /// <summary>Starts recording up to <paramref name="seconds"/> of the mix (only its first two channels are kept).</summary>
        internal static void Begin(float seconds)
        {
            _rate = AudioSettings.outputSampleRate;
            _mix = new float[(int)(seconds * _rate) * 2];
            _written = _over = _dropped = _rewires = 0;
            _channels = 0;
            _peak = 0f;
            Moves.Clear();
            Cues.Length = 0;
            _cues = 0;
            _recording = true;
            Follow();
        }

        /// <summary>
        /// Every frame while recording: keeps the tap on the listener the game hears through now (the game
        /// moves its hearing between listeners as the player dies and spawns), and puts it into Unity's
        /// chain again if Unity hands it no sound.
        /// </summary>
        internal static void Follow()
        {
            if (!_recording) return;
            AudioListener now = FxListener();
            if (now != _listener || _tap == null)
            {
                // Nothing taps the new listener yet: a muted run holds the sound down until the tap is in its chain.
                if (KexRunner.Mute) AudioListener.volume = 0f;
                if (_tap != null) Destroy(_tap);
                _tap = null;
                _listener = now;
                Moves.Add(Thread.VolatileRead(ref _written) / 2);
                if (now == null) return;
                _tap = now.gameObject.AddComponent<MixTap>();
                Rewire();
                return;
            }
            if (Thread.VolatileRead(ref _blocks) == _blocksAtWire && Time.realtimeSinceStartup - _wiredAt > 1.5f && _rewires < 3)
            {
                _rewires++;
                Rewire();
            }
        }

        /// <summary>
        /// Unity builds a listener's filter chain when the listener switches on: a filter added to a listener that is
        /// on is handed no sound until the listener is switched off and on again (as <c>Reverb.Rewire</c> does).
        /// </summary>
        private static void Rewire()
        {
            _blocksAtWire = Thread.VolatileRead(ref _blocks);
            _wiredAt = Time.realtimeSinceStartup;
            if (_listener == null || !_listener.enabled) return;
            _listener.enabled = false;
            _listener.enabled = true;
        }

        /// <summary>
        /// Notes a sound the game has just started (from <c>SoundLink</c>), at the end of what the tap has
        /// heard so far: the sound's first samples are in the next block or so. One line in the format of
        /// NFM:LIT's render, <c>seconds clip#kind -1 gain pitch</c>, which <c>test/sound.py</c> reads.
        /// </summary>
        internal static void Cue(string clip, string kind, float gain, float pitch)
        {
            if (!_recording || _rate <= 0) return;
            var c = System.Globalization.CultureInfo.InvariantCulture;
            double at = Thread.VolatileRead(ref _written) / 2 / (double)_rate;
            string name = string.IsNullOrEmpty(clip) ? "?" : clip.Replace(' ', '_');
            Cues.Append(at.ToString("F4", c)).Append(' ').Append(name).Append('#').Append(kind).Append(" -1 ")
                .Append(gain.ToString("F3", c)).Append(' ').Append(pitch.ToString("F3", c)).Append('\n');
            _cues++;
        }

        private static AudioListener FxListener()
        {
            return Fx.FxHost.FindListener();
        }

        /// <summary>Stops recording, takes the tap off and writes the mix to <paramref name="path"/>; one line on what was heard.</summary>
        internal static string End(string path)
        {
            _recording = false;
            Thread.Sleep(60); // the sound thread finishes the block it is in
            if (_tap != null) Destroy(_tap);
            _tap = null;
            _listener = null;
            int frames = Thread.VolatileRead(ref _written) / 2;
            string about = "mix: " + (frames / (float)Math.Max(1, _rate)).ToString("F1") + " s at " + _rate + " Hz from "
                           + _channels + " channels, " + Thread.VolatileRead(ref _blocks) + " blocks, peak "
                           + (20.0 * Math.Log10(Math.Max(_peak, 1e-6f))).ToString("F1") + " dBFS, " + _over
                           + " samples over full scale" + (_dropped > 0 ? ", " + _dropped + " blocks past the end" : "");
            about += ", the tap moved " + Moves.Count + " times, " + _cues + " sounds on the cue sheet";
            if (frames == 0) return about + " (nothing heard: no file)";
            try
            {
                var moves = new StringBuilder();
                foreach (int at in Moves) moves.Append((at / (double)_rate).ToString("F4", System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
                File.WriteAllText(path + ".moves.txt", moves.ToString());
                File.WriteAllText(path + ".cues.txt", Cues.ToString());
            }
            catch (IOException) { /* the counts are in the line */ }
            try
            {
                using (var f = new FileStream(path, FileMode.Create, FileAccess.Write))
                using (var w = new BinaryWriter(f))
                {
                    int bytes = frames * 4;
                    w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
                    w.Write(36 + bytes);
                    w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                    w.Write(16);
                    w.Write((short)1);
                    w.Write((short)2);
                    w.Write(_rate);
                    w.Write(_rate * 4);
                    w.Write((short)4);
                    w.Write((short)16);
                    w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
                    w.Write(bytes);
                    for (int i = 0; i < frames * 2; i++)
                    {
                        float v = _mix[i];
                        w.Write((short)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 32767f / 32768f) * 32768f));
                    }
                }
            }
            catch (IOException e) { return about + " (not saved: " + e.Message + ")"; }
            _mix = null;
            return about + ", saved " + Path.GetFileName(path);
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            // A tap the main thread has replaced plays on until Unity destroys it: only the current one records.
            if (!_recording || _mix == null || !ReferenceEquals(this, _tap))
            {
                Array.Clear(data, 0, data.Length);
                return;
            }
            Interlocked.Increment(ref _blocks);
            _channels = channels;
            int frames = data.Length / Math.Max(1, channels);
            int at = _written;
            if (at + frames * 2 > _mix.Length) _dropped++;
            else
            {
                for (int i = 0; i < frames; i++)
                {
                    float l = data[i * channels];
                    float r = channels > 1 ? data[i * channels + 1] : l;
                    _mix[at++] = l;
                    _mix[at++] = r;
                    float m = Math.Max(Math.Abs(l), Math.Abs(r));
                    if (m > _peak) _peak = m;
                    if (m > 1f) _over++;
                }
                Thread.VolatileWrite(ref _written, at);
            }
            Array.Clear(data, 0, data.Length); // heard by nobody
        }
    }
}
