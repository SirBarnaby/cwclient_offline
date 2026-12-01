using System;
using System.Runtime.InteropServices;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// Steam Audio's reverb around the listener, with nothing of Unity in it: give it the map as
    /// triangles and it traces rays from where you stand to find how long sound rings there, then
    /// runs Steam Audio's parametric reverb on the sound passing through <see cref="Process"/>.
    ///
    /// Three threads touch it. The game's main thread creates and disposes it; a worker builds the
    /// scene and runs the ray tracing (<see cref="SetScene"/>, <see cref="Simulate"/>); the sound
    /// thread calls <see cref="Process"/>. The worker's objects and the sound thread's objects are
    /// separate, each behind its own lock, so a slow trace never holds up the sound.
    ///
    /// Positions come in as Unity sees them (left-handed, z forward) and are flipped to Steam Audio's
    /// right-handed space here.
    /// </summary>
    internal sealed class SteamReverb : IDisposable
    {
        /// <summary>Where messages go (the plugin's log in the game, the console in tests).</summary>
        internal static Action<string> Log = delegate { };

        /// <summary>Seconds of tail the reverb can hold; also the longest ring the tracing looks for.</summary>
        internal const float MaxSeconds = 3f;

        /// <summary>Right ear's send is delayed this long so the two reverbs do not collapse to the middle.</summary>
        private const float RightDelaySeconds = 0.011f;

        private readonly object _audioGate = new object();
        private readonly object _simGate = new object();
        private readonly int _sampleRate, _frameSize, _irSize;

        private IntPtr _context;
        private IntPtr _effectLeft, _effectRight;
        private IntPtr _inLeft, _inRight, _outLeft, _outRight;      // float[frameSize], unmanaged
        private IntPtr _inLeftTable, _inRightTable, _outLeftTable, _outRightTable; // one float* each
        private readonly float[] _scratch;
        private readonly float[] _delay;
        private int _delayAt;

        private IntPtr _scene, _mesh, _simulator, _source, _outputs;
        private bool _disposed;

        // Written by the main thread, read by the sound thread.
        private volatile float _targetLow = 0.4f, _targetMid = 0.35f, _targetHigh = 0.25f;
        private float _low = 0.4f, _mid = 0.35f, _high = 0.25f;

        /// <summary>The reverb effect exists and <see cref="Process"/> does something.</summary>
        internal bool Ready { get; private set; }

        /// <summary>The map is loaded into Steam Audio and <see cref="Simulate"/> can run.</summary>
        internal bool HasScene { get { return _source != IntPtr.Zero; } }

        internal int FrameSize { get { return _frameSize; } }
        internal int Triangles { get; private set; }

        /// <summary>Why it is not ready, in plain words; null when it is.</summary>
        internal string Problem { get; private set; }

        internal SteamReverb(int sampleRate, int frameSize)
        {
            _sampleRate = sampleRate;
            _frameSize = frameSize;
            _irSize = (int)(MaxSeconds * sampleRate);
            _scratch = new float[frameSize];
            _delay = new float[Math.Max(1, (int)(RightDelaySeconds * sampleRate))];
            try
            {
                Create();
            }
            catch (DllNotFoundException)
            {
                Problem = "phonon.dll (Steam Audio) was not found beside the plugin";
            }
            catch (EntryPointNotFoundException e)
            {
                Problem = "phonon.dll is not Steam Audio 4.6 (" + e.Message + ")";
            }
            catch (BadImageFormatException)
            {
                Problem = "phonon.dll is the 64-bit build; the game needs the 32-bit one (lib/windows-x86)";
            }
        }

        private void Create()
        {
            var settings = new Phonon.ContextSettings { version = Phonon.Version };
            if (Phonon.iplContextCreate(ref settings, out _context) != Phonon.Success || _context == IntPtr.Zero)
            {
                Problem = "Steam Audio refused to start (iplContextCreate)";
                return;
            }

            var audio = new Phonon.AudioSettings { samplingRate = _sampleRate, frameSize = _frameSize };
            var effect = new Phonon.ReflectionEffectSettings { type = Phonon.ReflectionParametric, irSize = _irSize, numChannels = 1 };
            if (Phonon.iplReflectionEffectCreate(_context, ref audio, ref effect, out _effectLeft) != Phonon.Success
                || Phonon.iplReflectionEffectCreate(_context, ref audio, ref effect, out _effectRight) != Phonon.Success)
            {
                Problem = "Steam Audio could not create its reverb (iplReflectionEffectCreate)";
                return;
            }

            _inLeft = NewChannel(out _inLeftTable);
            _inRight = NewChannel(out _inRightTable);
            _outLeft = NewChannel(out _outLeftTable);
            _outRight = NewChannel(out _outRightTable);
            _outputs = Marshal.AllocHGlobal(4096);
            Ready = true;
        }

        private IntPtr NewChannel(out IntPtr table)
        {
            IntPtr samples = Marshal.AllocHGlobal(_frameSize * sizeof(float));
            Marshal.Copy(new float[_frameSize], 0, samples, _frameSize);
            table = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(table, samples);
            return samples;
        }

        // ------------------------------------------------------------------ the map

        /// <summary>
        /// Loads the map: <paramref name="vertices"/> is x,y,z per corner in Unity space,
        /// <paramref name="triangles"/> three corner numbers per triangle. Replaces any earlier map.
        /// Slow for a big map (it builds a search tree), so call it from a worker thread.
        /// </summary>
        internal bool SetScene(float[] vertices, int[] triangles, int threads)
        {
            if (!Ready || vertices == null || triangles == null || triangles.Length < 3) return false;
            int vertexCount = vertices.Length / 3, triangleCount = triangles.Length / 3;

            // Steam Audio is right-handed: flip z, and swap two corners so each face keeps its front.
            var flipped = new float[vertexCount * 3];
            for (int i = 0; i < vertexCount; i++)
            {
                flipped[i * 3] = vertices[i * 3];
                flipped[i * 3 + 1] = vertices[i * 3 + 1];
                flipped[i * 3 + 2] = -vertices[i * 3 + 2];
            }
            var wound = new int[triangleCount * 3];
            for (int i = 0; i < triangleCount; i++)
            {
                wound[i * 3] = triangles[i * 3];
                wound[i * 3 + 1] = triangles[i * 3 + 2];
                wound[i * 3 + 2] = triangles[i * 3 + 1];
            }
            var materialOf = new int[triangleCount]; // all zero: one material for the whole map
            // Painted concrete and sheet metal, a little rough: rooms ring, but not like a cathedral.
            var material = new Phonon.Material
            {
                absorptionLow = 0.09f, absorptionMid = 0.14f, absorptionHigh = 0.19f,
                scattering = 0.3f,
                transmissionLow = 0.06f, transmissionMid = 0.03f, transmissionHigh = 0.015f
            };

            lock (_simGate)
            {
                if (_disposed) return false;
                ReleaseScene();

                var sceneSettings = new Phonon.SceneSettings { type = Phonon.SceneDefault };
                if (Phonon.iplSceneCreate(_context, ref sceneSettings, out _scene) != Phonon.Success) return Fail("iplSceneCreate");

                GCHandle v = GCHandle.Alloc(flipped, GCHandleType.Pinned);
                GCHandle t = GCHandle.Alloc(wound, GCHandleType.Pinned);
                GCHandle m = GCHandle.Alloc(materialOf, GCHandleType.Pinned);
                IntPtr mat = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Phonon.Material)));
                try
                {
                    Marshal.StructureToPtr(material, mat, false);
                    var meshSettings = new Phonon.StaticMeshSettings
                    {
                        numVertices = vertexCount, numTriangles = triangleCount, numMaterials = 1,
                        vertices = v.AddrOfPinnedObject(), triangles = t.AddrOfPinnedObject(),
                        materialIndices = m.AddrOfPinnedObject(), materials = mat
                    };
                    if (Phonon.iplStaticMeshCreate(_scene, ref meshSettings, out _mesh) != Phonon.Success) return Fail("iplStaticMeshCreate");
                }
                finally
                {
                    v.Free();
                    t.Free();
                    m.Free();
                    Marshal.FreeHGlobal(mat);
                }
                Phonon.iplStaticMeshAdd(_mesh, _scene);
                Phonon.iplSceneCommit(_scene);

                var sim = new Phonon.SimulationSettings
                {
                    flags = Phonon.SimReflections,
                    sceneType = Phonon.SceneDefault,
                    reflectionType = Phonon.ReflectionParametric,
                    maxNumOcclusionSamples = 1,
                    maxNumRays = MaxRays,
                    numDiffuseSamples = 32,
                    maxDuration = MaxSeconds,
                    maxOrder = 0,
                    maxNumSources = 1,
                    numThreads = Math.Max(1, threads),
                    rayBatchSize = 1,
                    numVisSamples = 1,
                    samplingRate = _sampleRate,
                    frameSize = _frameSize
                };
                if (Phonon.iplSimulatorCreate(_context, ref sim, out _simulator) != Phonon.Success) return Fail("iplSimulatorCreate");
                Phonon.iplSimulatorSetScene(_simulator, _scene);
                Phonon.iplSimulatorCommit(_simulator);

                var sourceSettings = new Phonon.SourceSettings { flags = Phonon.SimReflections };
                IntPtr source;
                if (Phonon.iplSourceCreate(_simulator, ref sourceSettings, out source) != Phonon.Success) return Fail("iplSourceCreate");
                Phonon.iplSourceAdd(source, _simulator);
                Phonon.iplSimulatorCommit(_simulator);
                Triangles = triangleCount;
                _source = source; // last: HasScene turns true only when everything exists
                return true;
            }
        }

        internal const int MaxRays = 4096;

        private bool Fail(string call)
        {
            Log("Steam Audio: " + call + " failed; the reverb falls back to its own room estimate");
            ReleaseScene();
            return false;
        }

        private void ReleaseScene()
        {
            IntPtr source = _source;
            _source = IntPtr.Zero;
            if (source != IntPtr.Zero) Phonon.iplSourceRelease(ref source);
            if (_simulator != IntPtr.Zero) Phonon.iplSimulatorRelease(ref _simulator);
            if (_mesh != IntPtr.Zero) Phonon.iplStaticMeshRelease(ref _mesh);
            if (_scene != IntPtr.Zero) Phonon.iplSceneRelease(ref _scene);
            _simulator = _mesh = _scene = IntPtr.Zero;
            Triangles = 0;
        }

        /// <summary>
        /// Traces the room from the listener and gives the time sound takes to die away there, in
        /// seconds, for low, middle and high frequencies. False when no map is loaded or the trace
        /// found nothing to ring (open ground). Call from the worker thread.
        /// </summary>
        internal bool Simulate(float x, float y, float z, int rays, int bounces, out float low, out float mid, out float high)
        {
            low = mid = high = 0f;
            lock (_simGate)
            {
                if (_disposed || _source == IntPtr.Zero) return false;

                // The reverb heard is the one of the place you are in: the "source" stands where you stand.
                var here = new Phonon.CoordinateSpace3
                {
                    right = new Phonon.Vector3(1f, 0f, 0f),
                    up = new Phonon.Vector3(0f, 1f, 0f),
                    ahead = new Phonon.Vector3(0f, 0f, -1f),
                    origin = new Phonon.Vector3(x, y, -z)
                };
                var inputs = new Phonon.SimulationInputs
                {
                    flags = Phonon.SimReflections,
                    source = here,
                    occlusionRadius = 1f,
                    numOcclusionSamples = 1,
                    reverbScaleLow = 1f, reverbScaleMid = 1f, reverbScaleHigh = 1f,
                    hybridReverbTransitionTime = 1f,
                    hybridReverbOverlapPercent = 0.25f
                };
                Phonon.iplSourceSetInputs(_source, Phonon.SimReflections, ref inputs);

                var shared = new Phonon.SimulationSharedInputs
                {
                    listener = here,
                    numRays = Math.Min(MaxRays, Math.Max(64, rays)),
                    numBounces = Math.Max(1, bounces),
                    duration = MaxSeconds,
                    order = 0,
                    irradianceMinDistance = 1f
                };
                Phonon.iplSimulatorSetSharedInputs(_simulator, Phonon.SimReflections, ref shared);
                Phonon.iplSimulatorCommit(_simulator);
                Phonon.iplSimulatorRunReflections(_simulator);
                Phonon.iplSourceGetOutputs(_source, Phonon.SimReflections, _outputs);

                var head = (Phonon.SimulationOutputsHead)Marshal.PtrToStructure(_outputs, typeof(Phonon.SimulationOutputsHead));
                low = head.reflections.reverbTimeLow;
                mid = head.reflections.reverbTimeMid;
                high = head.reflections.reverbTimeHigh;
                return Sane(low) && Sane(mid) && Sane(high);
            }
        }

        private static bool Sane(float seconds)
        {
            return !float.IsNaN(seconds) && !float.IsInfinity(seconds) && seconds > 0.01f && seconds < 30f;
        }

        // ------------------------------------------------------------------ the sound

        /// <summary>How long the room rings, in seconds per band. The sound thread glides to it.</summary>
        internal void SetReverbTimes(float low, float mid, float high)
        {
            _targetLow = RoomAcoustics.Clamp(low, 0.1f, MaxSeconds);
            _targetMid = RoomAcoustics.Clamp(mid, 0.1f, MaxSeconds);
            _targetHigh = RoomAcoustics.Clamp(high, 0.1f, MaxSeconds);
        }

        /// <summary>
        /// How much louder than Steam Audio hands it over the room's answer is played, for a ring of
        /// <paramref name="seconds"/>. Measured against the real library: its reverb comes out at a
        /// fiftieth of the sound's energy for a small room (0.3 s) and a fifth for a hall (2.4 s),
        /// which under gunfire and footsteps is not heard at all. This brings a closed room's answer
        /// to a quarter of the sound's energy, and a hall's to a half: clearly there, still behind
        /// the sound that made it.
        /// </summary>
        internal static float MakeUp(float seconds)
        {
            float s = RoomAcoustics.Clamp(seconds, 0.1f, MaxSeconds);
            float handedOver = 0.066f * (float)Math.Pow(s, 1.4);
            float wanted = 0.25f + 0.25f * RoomAcoustics.Clamp((s - 0.4f) / 1.6f, 0f, 1f);
            return RoomAcoustics.Clamp((float)Math.Sqrt(wanted / handedOver), 1f, 6f);
        }

        /// <summary>Loud sound plus a loud room can pass full scale: the last fifth of the range is bent over so nothing clips hard.</summary>
        private static float Limit(float x)
        {
            float a = x < 0f ? -x : x;
            if (a <= 0.8f) return x;
            a = 0.8f + (a - 0.8f) / (1f + (a - 0.8f) * 5f);
            return x < 0f ? -a : a;
        }

        /// <summary>
        /// Adds the room's reverb to one block of interleaved sound, in place. <paramref name="send"/>
        /// is how much of the sound goes into the room, <paramref name="wet"/> how loud the room
        /// answers. A block of another length than the one it was built for is left untouched.
        /// </summary>
        /// <param name="input">What goes into the room, laid out like <paramref name="data"/>; null sends <paramref name="data"/> itself.</param>
        internal void Process(float[] data, int channels, float send, float wet, float[] input)
        {
            if (!Ready || channels < 1 || data.Length != _frameSize * channels) return;
            float[] src = input != null && input.Length == data.Length ? input : data;
            lock (_audioGate)
            {
                if (_disposed) return;
                _low += (_targetLow - _low) * 0.2f;
                _mid += (_targetMid - _mid) * 0.2f;
                _high += (_targetHigh - _high) * 0.2f;
                wet *= MakeUp(_mid);
                var p = new Phonon.ReflectionEffectParams
                {
                    type = Phonon.ReflectionParametric,
                    reverbTimeLow = _low, reverbTimeMid = _mid, reverbTimeHigh = _high,
                    eqLow = 1f, eqMid = 1f, eqHigh = 1f,
                    numChannels = 1,
                    irSize = _irSize
                };

                int right = channels > 1 ? 1 : 0;
                for (int i = 0; i < _frameSize; i++) _scratch[i] = src[i * channels] * send;
                Marshal.Copy(_scratch, 0, _inLeft, _frameSize);
                for (int i = 0; i < _frameSize; i++)
                {
                    // A short delay line on the right ear's send.
                    float delayed = _delay[_delayAt];
                    _delay[_delayAt] = src[i * channels + right] * send;
                    if (++_delayAt >= _delay.Length) _delayAt = 0;
                    _scratch[i] = delayed;
                }
                Marshal.Copy(_scratch, 0, _inRight, _frameSize);

                var inL = new Phonon.AudioBuffer { numChannels = 1, numSamples = _frameSize, data = _inLeftTable };
                var inR = new Phonon.AudioBuffer { numChannels = 1, numSamples = _frameSize, data = _inRightTable };
                var outL = new Phonon.AudioBuffer { numChannels = 1, numSamples = _frameSize, data = _outLeftTable };
                var outR = new Phonon.AudioBuffer { numChannels = 1, numSamples = _frameSize, data = _outRightTable };
                Phonon.iplReflectionEffectApply(_effectLeft, ref p, ref inL, ref outL, IntPtr.Zero);
                Phonon.iplReflectionEffectApply(_effectRight, ref p, ref inR, ref outR, IntPtr.Zero);

                Marshal.Copy(_outLeft, _scratch, 0, _frameSize);
                if (channels == 1)
                {
                    for (int i = 0; i < _frameSize; i++) data[i] = Limit(data[i] + _scratch[i] * wet);
                    return;
                }
                for (int i = 0; i < _frameSize; i++) data[i * channels] = Limit(data[i * channels] + _scratch[i] * wet);
                Marshal.Copy(_outRight, _scratch, 0, _frameSize);
                for (int i = 0; i < _frameSize; i++) data[i * channels + 1] = Limit(data[i * channels + 1] + _scratch[i] * wet);
            }
        }

        /// <summary>Silences the tail at once (leaving a match, switching the reverb off).</summary>
        internal void Reset()
        {
            lock (_audioGate)
            {
                if (_disposed || !Ready) return;
                Phonon.iplReflectionEffectReset(_effectLeft);
                Phonon.iplReflectionEffectReset(_effectRight);
                Array.Clear(_delay, 0, _delay.Length);
            }
        }

        public void Dispose()
        {
            lock (_simGate)
            {
                lock (_audioGate)
                {
                    if (_disposed) return;
                    _disposed = true;
                    Ready = false;
                }
                ReleaseScene();
                if (_effectLeft != IntPtr.Zero) Phonon.iplReflectionEffectRelease(ref _effectLeft);
                if (_effectRight != IntPtr.Zero) Phonon.iplReflectionEffectRelease(ref _effectRight);
                Free(ref _inLeft, ref _inLeftTable);
                Free(ref _inRight, ref _inRightTable);
                Free(ref _outLeft, ref _outLeftTable);
                Free(ref _outRight, ref _outRightTable);
                if (_outputs != IntPtr.Zero) Marshal.FreeHGlobal(_outputs);
                _outputs = IntPtr.Zero;
                if (_context != IntPtr.Zero) Phonon.iplContextRelease(ref _context);
            }
        }

        private static void Free(ref IntPtr samples, ref IntPtr table)
        {
            if (samples != IntPtr.Zero) Marshal.FreeHGlobal(samples);
            if (table != IntPtr.Zero) Marshal.FreeHGlobal(table);
            samples = table = IntPtr.Zero;
        }
    }
}
