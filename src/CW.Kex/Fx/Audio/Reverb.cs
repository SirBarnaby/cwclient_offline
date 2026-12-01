using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// Room reverb from Steam Audio. The map's collision geometry becomes Steam Audio's scene, rays
    /// traced from where you stand give how long the place rings, and Steam Audio's reverb is mixed
    /// into everything you hear: a shot in a hangar rings, the same shot in a field is dry.
    ///
    /// How loud the room answers comes from a quick ray probe with the engine's own physics (is
    /// there a roof, how closed in are you); how long it rings comes from Steam Audio's tracing,
    /// or from the same probe when the map's geometry cannot be read.
    /// </summary>
    internal static class Reverb
    {
        private const int ProbeRays = 64;
        private const int ProbePerFrame = 8;
        private const float WallAbsorption = 0.15f;

        private static SteamReverb _core;
        private static ReverbFilter _filter;
        private static AudioListener _listener;
        private static float _nextListenerSearch;
        private static bool _preloaded, _missingSaid;
        private static int _sceneForMatch = -1, _sceneSignature;

        private static readonly float[] Directions = RoomAcoustics.Directions(ProbeRays);
        private static readonly float[] Distances = NewDistances();
        private static int _probeAt;
        private static RoomEstimate _room;

        // Shared with the worker.
        private static readonly object WorkGate = new object();
        private static Thread _worker;
        private static volatile bool _workerRun;
        private static float[] _pendingVertices;
        private static int[] _pendingTriangles;
        private static Vector3 _listenerAt;
        private static volatile bool _simFresh;
        private static float _simLow, _simMid, _simHigh;
        private static float _simAt = -100f;

        // Shared with the sound thread.
        private static volatile float _wetTarget;
        private static volatile float _kick;
        private static volatile int _seenFrames;
        private static float _wet, _kickNow;
        private static volatile bool _perSound = true;
        private static bool _misfitSaid;

        /// <summary>What the reverb is doing, for the settings page and the log.</summary>
        /// <summary>What the reverb is doing, for the settings page. Put together only when asked for.</summary>
        internal static string Status
        {
            get
            {
                if (_statusFixed != null || _core == null) return _statusFixed;
                return (_statusTraced ? "Steam Audio trace, " + _core.Triangles + " triangles" : "room estimate")
                       + ", ring " + _statusRing.ToString("F2") + " s, room " + (_room.Enclosure * 100f).ToString("F0") + "%, level " + (_wetTarget * 100f).ToString("F0") + "%";
            }
            private set { _statusFixed = value; }
        }

        private static string _statusFixed = "off";
        private static bool _statusTraced;
        private static float _statusRing;


        private static float[] NewDistances()
        {
            var d = new float[ProbeRays];
            for (int i = 0; i < d.Length; i++) d[i] = -1f;
            return d;
        }

        internal static void Tick()
        {
            bool on = KexConfig.SteamAudio.Value && FxHost.InMatch;
            if (!on)
            {
                _wetTarget = 0f;
                if (!KexConfig.SteamAudio.Value && _core != null) Shutdown();
                if (!KexConfig.SteamAudio.Value) Status = "off";
                return;
            }

            if (!AttachToListener()) return;
            WatchWiring();
            if (!EnsureCore()) return;

            Vector3 ear = _listener.transform.position;
            ProbeRoom(ear);
            lock (WorkGate) _listenerAt = ear;

            if (_sceneForMatch != FxHost.MatchSerial)
            {
                // A new round on the same map keeps the scene Steam Audio already has.
                _sceneForMatch = FxHost.MatchSerial;
                int signature = SceneGeometry.Signature();
                if (signature != _sceneSignature || !_core.HasScene)
                {
                    _sceneSignature = signature;
                    _simFresh = false;
                    QueueScene();
                }
            }
            EnsureWorker();

            // Length of the ring: Steam Audio's trace while it is fresh, else the probe's estimate.
            float low, mid, high;
            bool traced = _simFresh && Time.realtimeSinceStartup - _simAt < 3f;
            if (traced)
            {
                lock (WorkGate) { low = _simLow; mid = _simMid; high = _simHigh; }
            }
            else
            {
                mid = _room.ReverbTime;
                low = mid * 1.15f;
                high = mid * 0.8f;
            }
            _core.SetReverbTimes(low, mid, high);
            _wetTarget = RoomAcoustics.WetLevel(_room) * Mathf.Clamp(KexConfig.ReverbAmount.Value, 0f, 4f);
            _perSound = KexConfig.ReverbPerSound.Value;
            if (SoundBus.Misfit && !_misfitSaid)
            {
                _misfitSaid = true;
                Plugin.Log.LogWarning("Steam Audio: sounds hand their filters blocks of another size than the listener; the reverb hears the whole mix");
            }
            _statusFixed = null;
            _statusTraced = traced;
            _statusRing = mid;
        }

        /// <summary>A shot nearby drives the room harder for a moment: gunfire is what should ring most.</summary>
        internal static void OnGunshot(Vector3 muzzle, bool own)
        {
            if (_listener == null) return;
            float d = Vector3.Distance(muzzle, _listener.transform.position);
            if (own || d < 25f) Kick(own ? 1f : Mathf.Clamp01(1f - d / 25f));
        }

        internal static void Kick(float amount)
        {
            if (amount > _kick) _kick = amount;
        }

        internal static void Shutdown()
        {
            _wetTarget = 0f;
            _workerRun = false;
            Thread w = _worker;
            _worker = null;
            if (w != null && w.IsAlive) w.Join(1500);
            SteamReverb core = _core;
            _core = null;
            if (core != null) core.Dispose();
            if (_filter != null) UnityEngine.Object.Destroy(_filter);
            _filter = null;
            _sceneForMatch = -1;
            _sceneSignature = 0;
            _simFresh = false;
            Status = "off";
        }

        // ------------------------------------------------------------------ set-up

        private static bool AttachToListener()
        {
            bool current = _listener != null && _filter != null && _listener.enabled && _listener.gameObject.activeInHierarchy;
            // The game moves its hearing between listeners (menu, player, spectator): follow it.
            if (current && (FxHost.Ear == null || FxHost.Ear == _listener || !FxHost.Ear.enabled)) return true;
            if (Time.realtimeSinceStartup < _nextListenerSearch) return current;
            _nextListenerSearch = Time.realtimeSinceStartup + 1f;

            AudioListener found = FxHost.FindListener();
            if (found == _listener && current) return true;
            if (found == null) { Status = "waiting for the game's listener"; return false; }
            if (_filter != null && _filter.gameObject != found.gameObject)
            {
                UnityEngine.Object.Destroy(_filter);
                _filter = null;
            }
            _listener = found;
            if (_filter == null)
            {
                _filter = found.gameObject.AddComponent<ReverbFilter>();
                _rewires = 0;
                Rewire(found);
            }
            return true;
        }

        /// <summary>
        /// Unity builds a listener's filter chain when the listener switches on; a filter added to a
        /// listener that is already on is never handed any sound. Switching the listener off and on
        /// again in the same frame makes Unity rebuild the chain with our filter in it.
        /// </summary>
        private static void Rewire(AudioListener listener)
        {
            _blocksAtWire = Blocks;
            _wiredAt = Time.realtimeSinceStartup;
            _wiredClock = AudioSettings.dspTime;
            if (listener == null || !listener.enabled) return;
            listener.enabled = false;
            listener.enabled = true;
        }

        /// <summary>The sound clock runs but the filter still hears nothing: wire it in again, a few times at most.</summary>
        private static void WatchWiring()
        {
            if (_listener == null || _filter == null || Blocks != _blocksAtWire) { _rewires = 0; return; }
            if (Time.realtimeSinceStartup - _wiredAt < 1.5f || AudioSettings.dspTime - _wiredClock < 0.5) return;
            if (_rewires >= 3)
            {
                if (_rewires == 3) { _rewires++; Plugin.Log.LogWarning("Steam Audio reverb: the game's listener hands its filter no sound (" + Describe() + ")"); }
                return;
            }
            _rewires++;
            UnityEngine.Object.Destroy(_filter);
            _filter = _listener.gameObject.AddComponent<ReverbFilter>();
            Rewire(_listener);
        }

        private static int _blocksAtWire, _rewires;
        private static float _wiredAt;
        private static double _wiredClock;

        private static bool EnsureCore()
        {
            int frames = _seenFrames;
            if (frames <= 0) { Status = "waiting for the first block of sound"; return false; }
            if (_core != null && _core.FrameSize == frames) return _core.Ready;
            if (_core != null) Shutdown();

            if (!_preloaded)
            {
                _preloaded = true;
                string dir = Path.GetDirectoryName(typeof(Reverb).Assembly.Location);
                if (!Phonon.Preload(Path.Combine(dir, "phonon.dll")))
                    Phonon.Preload(Path.Combine(Path.Combine(dir, "CWKex"), "phonon.dll"));
            }
            SteamReverb.Log = delegate(string m) { Plugin.Log.LogInfo(m); };
            int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;
            var core = new SteamReverb(rate, frames);
            if (!core.Ready)
            {
                Status = core.Problem ?? "Steam Audio did not start";
                if (!_missingSaid) { _missingSaid = true; Plugin.Log.LogWarning("Steam Audio reverb is off: " + Status); }
                core.Dispose();
                _seenFrames = 0; // ask again when the next block arrives, in case the file was added
                _nextListenerSearch = Time.realtimeSinceStartup + 5f;
                _listener = null;
                return false;
            }
            _core = core;
            Plugin.Log.LogInfo("Steam Audio reverb ready: " + rate + " Hz, blocks of " + frames);
            return true;
        }

        // ------------------------------------------------------------------ the quick probe

        private static void ProbeRoom(Vector3 ear)
        {
            for (int n = 0; n < ProbePerFrame; n++)
            {
                int i = _probeAt;
                _probeAt = (_probeAt + 1) % ProbeRays;
                var dir = new Vector3(Directions[i * 3], Directions[i * 3 + 1], Directions[i * 3 + 2]);
                RaycastHit hit;
                Distances[i] = FxHost.SoundRay(ear, dir, RoomAcoustics.Reach, out hit) ? hit.distance : -1f;
            }
            if (_probeAt < ProbePerFrame) _room = RoomAcoustics.Estimate(Directions, Distances, WallAbsorption);
        }

        // ------------------------------------------------------------------ the map, for Steam Audio

        /// <summary>Copies the map's collision triangles on the main thread; the worker hands them to Steam Audio.</summary>
        private static void QueueScene()
        {
            if (!KexConfig.ReverbTrace.Value) return;
            float t0 = Time.realtimeSinceStartup;
            var vertices = new List<float>(1 << 18);
            var triangles = new List<int>(1 << 18);
            int unreadable = SceneGeometry.Collect(vertices, triangles, MaxTriangles);
            int count = triangles.Count / 3;
            if (count < 50)
            {
                Plugin.Log.LogInfo("Steam Audio: the map's collision geometry cannot be read (" + count + " triangles, " + unreadable
                                   + " closed meshes); the reverb uses its room estimate here");
                return;
            }
            lock (WorkGate)
            {
                _pendingVertices = vertices.ToArray();
                _pendingTriangles = triangles.ToArray();
            }
            Plugin.Log.LogInfo("Steam Audio: map copied, " + count + " triangles" + (unreadable > 0 ? " (" + unreadable + " meshes closed to reading)" : string.Empty)
                               + " in " + ((Time.realtimeSinceStartup - t0) * 1000f).ToString("F0") + " ms");
        }

        private const int MaxTriangles = 1500000;

        private static void EnsureWorker()
        {
            if (_worker != null && _worker.IsAlive) return;
            _workerRun = true;
            _worker = new Thread(Work) { IsBackground = true, Name = "CW Kex Steam Audio", Priority = System.Threading.ThreadPriority.BelowNormal };
            _worker.Start();
        }

        private static void Work()
        {
            try
            {
                while (_workerRun)
                {
                    SteamReverb core = _core;
                    if (core == null) { Thread.Sleep(200); continue; }

                    float[] v;
                    int[] t;
                    Vector3 at;
                    lock (WorkGate)
                    {
                        v = _pendingVertices;
                        t = _pendingTriangles;
                        _pendingVertices = null;
                        _pendingTriangles = null;
                        at = _listenerAt;
                    }
                    if (v != null)
                    {
                        _simFresh = false;
                        core.SetScene(v, t, 2);
                    }
                    if (!core.HasScene || (_wetTarget <= 0.001f && _simFresh)) { Thread.Sleep(250); continue; }

                    float low, mid, high;
                    int rays = Mathf.Clamp(KexConfig.ReverbRays.Value, 256, SteamReverb.MaxRays);
                    if (core.Simulate(at.x, at.y, at.z, rays, 12, out low, out mid, out high))
                    {
                        lock (WorkGate) { _simLow = low; _simMid = mid; _simHigh = high; }
                        _simAt = RealTime;
                        _simFresh = true;
                    }
                    Thread.Sleep(220);
                }
            }
            catch (Exception e)
            {
                _simFresh = false;
                Plugin.Log.LogError("Steam Audio tracing stopped (the reverb keeps going on its room estimate): " + e);
            }
        }

        /// <summary>The worker cannot ask Unity for the time; the main thread leaves it here each frame.</summary>
        internal static volatile float RealTime;

        // ------------------------------------------------------------------ the sound thread

        /// <summary>How many blocks of sound Unity has handed over so far (for the self-test).</summary>
        internal static int Blocks;

        /// <summary>Where the filter sits and whether it can hear, in one line (for the self-test).</summary>
        internal static string Describe()
        {
            if (_listener == null) return "no listener taken yet";
            return "listener \"" + _listener.name + "\" (" + (_listener.enabled ? "on" : "off") + ", object " + (_listener.gameObject.activeInHierarchy ? "active" : "inactive")
                   + "), filter " + (_filter == null ? "missing" : (_filter.enabled ? "on" : "off")) + ", " + Blocks + " blocks so far";
        }

        internal static void Process(float[] data, int channels)
        {
            int frames = data.Length / Math.Max(1, channels);
            _seenFrames = frames;
            Blocks++;
            SteamReverb core = _core;
            // What the voices sent this block (see SoundVoices); taken every block so the bus stays in step.
            float[] input = SoundBus.Take(data.Length, channels, core != null && _perSound);
            if (core == null) return;

            _wet += (_wetTarget - _wet) * 0.12f;
            float kick = _kick;
            if (kick > 0f) { _kickNow = Math.Max(_kickNow, kick); _kick = 0f; }
            _kickNow *= 0.82f; // about a tenth of a second
            if (_wet < 0.002f) { if (_wetTarget <= 0f && _wet > 0f) { _wet = 0f; core.Reset(); } return; }

            // Everything heard goes into the room at full level (the room's own level is set where it comes back out); gunfire goes in harder.
            float send = 1f + 1.2f * _kickNow * Mathf.Clamp(KexConfig.GunfireRing.Value, 0f, 4f);
            core.Process(data, channels, send, _wet, input);
        }

    }

    /// <summary>Sits on the game's AudioListener: Unity hands it the finished mix, block by block.</summary>
    internal sealed class ReverbFilter : MonoBehaviour
    {
        private void Update() { Reverb.RealTime = Time.realtimeSinceStartup; }

        private void OnAudioFilterRead(float[] data, int channels) { Reverb.Process(data, channels); }
    }
}
