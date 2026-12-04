using CW.Kex.ServerCreator;
using UnityEngine;

namespace CW.Kex
{
    /// <summary>Per-frame chores that are not tied to a game method.</summary>
    internal class KexRunner : MonoBehaviour
    {
        private void Start()
        {
            SelfTest.SelfTest.StartIfRequested(this);
        }

        private void OnLevelWasLoaded(int level)
        {
            Fx.Dx11.ShaderPack.LevelLoaded();
        }

        // -kexmute on the command line: unattended test runs at night stay silent.
        internal static readonly bool Mute = System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-kexmute") >= 0;

        private void LateUpdate()
        {
            if (Mute)
            {
                // While the self-test records the match's sound, its tap on the listener keeps the run silent
                // instead: the mix is only there to record with the game's volume up.
                float want = Diagnostics.MixTap.Silencing ? 1f : 0f;
                if (AudioListener.volume != want) AudioListener.volume = want;
            }
            try { Fx.Weather.WeatherDirector.LateTick(); }
            catch (System.Exception e)
            {
                if (!_gunRainFailed) Plugin.Log.LogError("rain on the gun failed: " + e);
                _gunRainFailed = true;
            }
            try { Fx.Dx11.ShaderPack.Fog(); }
            catch (System.Exception e)
            {
                if (_fogFailed) return;
                _fogFailed = true;
                Plugin.Log.LogError("ShaderPack.Fog failed: " + e);
            }
        }

        private static bool _fogFailed, _gunRainFailed;

        /// <summary>
        /// The chores, in order. Each runs on its own: one that fails is reported (once per kind of
        /// failure) and the rest still run. In the first 1.3 test build a failing first chore kept
        /// every later one from running until a match had loaded, and the match then had no HUD.
        /// </summary>
        private static readonly System.Action[] Chores =
        {
            Diagnostics.FrameClock.Tick,
            Fx.Dx11.ShaderPack.Tick,
            Fx.Hdr.HdrOutput.Tick,
            BotsLink.Tick,
            CreateGameWindow.Tick,
            Players.PlayerTabs.Tick,
            Players.PlayerStore.Tick,
            GunGame.GunGameServer.Tick,
            Audio.DeviceWatch.Tick,
            Audio.SecondSpeaker.Tick,
            Audio.SecondSpeakerPreview.Tick,
            Effects.EffectsLink.Tick,
            Effects.SoundLink.Tick,
            Net.HostNet.Tick,
            GunGame.SwapCarry.Tick,
            Movement.HoldToAim.Tick,
            SelfTest.SelfTest.Tick,
            Diagnostics.HiddenWindow.Tick,
            Diagnostics.WindowGuard.Tick,
        };

        private static readonly string[] LastFailure = new string[Chores.Length];

        /// <summary>How many times a chore has failed since the game started (the self-test reports it).</summary>
        internal static int Failures { get; private set; }

        /// <summary>Coming back to the game from another window can switch the screen mode, like a change of resolution.</summary>
        private void OnApplicationFocus(bool focus)
        {
            if (focus) Audio.DeviceWatch.Note();
        }

        private void Update()
        {
            for (int i = 0; i < Chores.Length; i++)
            {
                try { Chores[i](); }
                catch (System.Exception e)
                {
                    Failures++;
                    string what = e.GetType().Name + ": " + e.Message;
                    if (LastFailure[i] == what) continue;
                    LastFailure[i] = what;
                    Plugin.Log.LogError(Chores[i].Method.DeclaringType.Name + "." + Chores[i].Method.Name + " failed: " + e);
                }
            }
        }
    }
}
