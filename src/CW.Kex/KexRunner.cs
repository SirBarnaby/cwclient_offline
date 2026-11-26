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
            Fx.Dx11.ShaderPack.Scan();
        }

        private void Update()
        {
            Diagnostics.FrameClock.Tick();
            Fx.Dx11.ShaderPack.Tick();
            Fx.Hdr.HdrOutput.Tick();
            BotsLink.Tick();
            CreateGameWindow.Tick();
            Players.PlayerTabs.Tick();
            Players.PlayerStore.Tick();
            GunGame.GunGameServer.Tick();
            Audio.SecondSpeaker.Tick();
            Audio.SecondSpeakerPreview.Tick();
            Effects.EffectsLink.Tick();
            Net.HostNet.Tick();
            GunGame.SwapCarry.Tick();
            SelfTest.SelfTest.Tick();
            Diagnostics.HiddenWindow.Tick();
        }
    }
}
