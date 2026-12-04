using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace CW.Kex
{
    /// <summary>
    /// Contract Wars extras: an in-client server creator, gun game, Source-style movement
    /// with view roll, a second speaker, Steam Audio reverb, weather, HDR and PhysX effects.
    /// Every feature has its own switch.
    /// </summary>
    [BepInPlugin(Guid, "CW Kex", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.cw.kex";
        public const string Version = "1.11.0";

        internal static ManualLogSource Log;
        internal static Plugin Instance;

        /// <summary>Patch groups that failed to apply at start; the self-test fails on any.</summary>
        internal static int FailedPatches;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            KexConfig.Bind(Config);

            var harmony = new Harmony(Guid);
            int ok = 0, failed = 0;
            foreach (var type in typeof(Plugin).Assembly.GetTypes())
            {
                if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                try
                {
                    harmony.CreateClassProcessor(type).Patch();
                    ok++;
                }
                catch (Exception e)
                {
                    failed++;
                    Log.LogError("patch " + type.Name + " failed: " + e);
                }
            }
            FailedPatches = failed;
            Log.LogInfo("CW Kex " + Version + " ready: " + ok + " patch groups" + (failed > 0 ? ", " + failed + " FAILED" : string.Empty));

            Fx.Dx11.ShaderPack.Init(harmony);
            Fx.Hdr.HdrOutput.Init();

            if (Diagnostics.HiddenWindow.RequestedByArgument)
            {
                Diagnostics.HiddenWindow.Activate("-kexhidden");
                Fx.Weather.GunRain.Explain = true;
            }
            gameObject.AddComponent<KexRunner>();
            gameObject.AddComponent<Couch.CouchRunner>();
        }

        private void OnDestroy()
        {
            Audio.SecondSpeaker.Shutdown();
            Fx.FxHost.Shutdown();
            Fx.Hdr.HdrOutput.Shutdown();
        }
    }
}
