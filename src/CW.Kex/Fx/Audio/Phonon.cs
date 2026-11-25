using System;
using System.Runtime.InteropServices;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// The part of Steam Audio 4.6's C API (phonon.dll) the reverb uses: a context, a scene made of
    /// one static mesh, the reflection simulator with one source, and the parametric reverb effect.
    /// Layouts follow phonon.h field for field; pointers are IntPtr so the same code is right for the
    /// game's 32-bit process and for the 64-bit test run.
    /// </summary>
    internal static class Phonon
    {
        internal const string Lib = "phonon";

        /// <summary>STEAMAUDIO_VERSION for 4.6.1: major, minor and patch in one number.</summary>
        internal const uint Version = (4u << 16) | (6u << 8) | 1u;

        internal const int Success = 0;
        internal const int SceneDefault = 0;
        internal const int ReflectionParametric = 1;
        internal const int SimReflections = 1 << 1;
        internal const int TailComplete = 1;

        [StructLayout(LayoutKind.Sequential)]
        internal struct ContextSettings
        {
            public uint version;
            public IntPtr logCallback;
            public IntPtr allocateCallback;
            public IntPtr freeCallback;
            public int simdLevel;
            public int flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Vector3
        {
            public float x, y, z;
            public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct CoordinateSpace3
        {
            public Vector3 right, up, ahead, origin;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SceneSettings
        {
            public int type;
            public IntPtr closestHitCallback, anyHitCallback, batchedClosestHitCallback, batchedAnyHitCallback;
            public IntPtr userData;
            public IntPtr embreeDevice, radeonRaysDevice;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Material
        {
            public float absorptionLow, absorptionMid, absorptionHigh;
            public float scattering;
            public float transmissionLow, transmissionMid, transmissionHigh;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct StaticMeshSettings
        {
            public int numVertices, numTriangles, numMaterials;
            public IntPtr vertices;         // IPLVector3[numVertices]
            public IntPtr triangles;        // IPLTriangle[numTriangles], three ints each
            public IntPtr materialIndices;  // int[numTriangles]
            public IntPtr materials;        // IPLMaterial[numMaterials]
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct AudioSettings
        {
            public int samplingRate, frameSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct AudioBuffer
        {
            public int numChannels, numSamples;
            public IntPtr data;             // float*[numChannels]
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct ReflectionEffectSettings
        {
            public int type, irSize, numChannels;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct ReflectionEffectParams
        {
            public int type;
            public IntPtr ir;
            public float reverbTimeLow, reverbTimeMid, reverbTimeHigh;
            public float eqLow, eqMid, eqHigh;
            public int delay, numChannels, irSize;
            public IntPtr tanDevice;
            public int tanSlot;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DirectEffectParams
        {
            public int flags, transmissionType;
            public float distanceAttenuation;
            public float airAbsorptionLow, airAbsorptionMid, airAbsorptionHigh;
            public float directivity, occlusion;
            public float transmissionLow, transmissionMid, transmissionHigh;
        }

        /// <summary>The start of IPLSimulationOutputs; the pathing block after it is never read.</summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct SimulationOutputsHead
        {
            public DirectEffectParams direct;
            public ReflectionEffectParams reflections;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SimulationSettings
        {
            public int flags, sceneType, reflectionType;
            public int maxNumOcclusionSamples, maxNumRays, numDiffuseSamples;
            public float maxDuration;
            public int maxOrder, maxNumSources, numThreads, rayBatchSize, numVisSamples, samplingRate, frameSize;
            public IntPtr openCLDevice, radeonRaysDevice, tanDevice;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SourceSettings
        {
            public int flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct DistanceAttenuationModel
        {
            public int type;
            public float minDistance;
            public IntPtr callback, userData;
            public int dirty;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct AirAbsorptionModel
        {
            public int type;
            public float coefficientLow, coefficientMid, coefficientHigh;
            public IntPtr callback, userData;
            public int dirty;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Directivity
        {
            public float dipoleWeight, dipolePower;
            public IntPtr callback, userData;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BakedDataIdentifier
        {
            public int type, variation;
            public Vector3 influenceCenter;
            public float influenceRadius;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SimulationInputs
        {
            public int flags, directFlags;
            public CoordinateSpace3 source;
            public DistanceAttenuationModel distanceAttenuationModel;
            public AirAbsorptionModel airAbsorptionModel;
            public Directivity directivity;
            public int occlusionType;
            public float occlusionRadius;
            public int numOcclusionSamples;
            public float reverbScaleLow, reverbScaleMid, reverbScaleHigh;
            public float hybridReverbTransitionTime, hybridReverbOverlapPercent;
            public int baked;
            public BakedDataIdentifier bakedDataIdentifier;
            public IntPtr pathingProbes;
            public float visRadius, visThreshold, visRange;
            public int pathingOrder, enableValidation, findAlternatePaths, numTransmissionRays;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SimulationSharedInputs
        {
            public CoordinateSpace3 listener;
            public int numRays, numBounces;
            public float duration;
            public int order;
            public float irradianceMinDistance;
            public IntPtr pathingVisCallback, pathingUserData;
        }

        [DllImport(Lib)] internal static extern int iplContextCreate(ref ContextSettings settings, out IntPtr context);
        [DllImport(Lib)] internal static extern void iplContextRelease(ref IntPtr context);

        [DllImport(Lib)] internal static extern int iplSceneCreate(IntPtr context, ref SceneSettings settings, out IntPtr scene);
        [DllImport(Lib)] internal static extern void iplSceneRelease(ref IntPtr scene);
        [DllImport(Lib)] internal static extern void iplSceneCommit(IntPtr scene);
        [DllImport(Lib)] internal static extern int iplStaticMeshCreate(IntPtr scene, ref StaticMeshSettings settings, out IntPtr staticMesh);
        [DllImport(Lib)] internal static extern void iplStaticMeshRelease(ref IntPtr staticMesh);
        [DllImport(Lib)] internal static extern void iplStaticMeshAdd(IntPtr staticMesh, IntPtr scene);

        [DllImport(Lib)] internal static extern int iplSimulatorCreate(IntPtr context, ref SimulationSettings settings, out IntPtr simulator);
        [DllImport(Lib)] internal static extern void iplSimulatorRelease(ref IntPtr simulator);
        [DllImport(Lib)] internal static extern void iplSimulatorSetScene(IntPtr simulator, IntPtr scene);
        [DllImport(Lib)] internal static extern void iplSimulatorSetSharedInputs(IntPtr simulator, int flags, ref SimulationSharedInputs sharedInputs);
        [DllImport(Lib)] internal static extern void iplSimulatorCommit(IntPtr simulator);
        [DllImport(Lib)] internal static extern void iplSimulatorRunReflections(IntPtr simulator);
        [DllImport(Lib)] internal static extern int iplSourceCreate(IntPtr simulator, ref SourceSettings settings, out IntPtr source);
        [DllImport(Lib)] internal static extern void iplSourceRelease(ref IntPtr source);
        [DllImport(Lib)] internal static extern void iplSourceAdd(IntPtr source, IntPtr simulator);
        [DllImport(Lib)] internal static extern void iplSourceSetInputs(IntPtr source, int flags, ref SimulationInputs inputs);
        [DllImport(Lib)] internal static extern void iplSourceGetOutputs(IntPtr source, int flags, IntPtr outputs);

        [DllImport(Lib)] internal static extern int iplReflectionEffectCreate(IntPtr context, ref AudioSettings audioSettings, ref ReflectionEffectSettings effectSettings, out IntPtr effect);
        [DllImport(Lib)] internal static extern void iplReflectionEffectRelease(ref IntPtr effect);
        [DllImport(Lib)] internal static extern void iplReflectionEffectReset(IntPtr effect);
        [DllImport(Lib)] internal static extern int iplReflectionEffectApply(IntPtr effect, ref ReflectionEffectParams parameters, ref AudioBuffer input, ref AudioBuffer output, IntPtr mixer);

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibraryW(string path);

        /// <summary>
        /// Windows only: loads phonon.dll from a full path, so the DllImports above find it although
        /// it sits in the plugin folder and not beside the game's exe. False when it is not there.
        /// </summary>
        internal static bool Preload(string fullPath)
        {
            try { return LoadLibraryW(fullPath) != IntPtr.Zero; }
            catch (Exception) { return false; }
        }
    }
}
