using UnityEngine;

namespace CW.Kex.Audio
{
    /// <summary>After picking a device in Settings, play the XP sound on it once so you hear where it went.</summary>
    internal static class SecondSpeakerPreview
    {
        private static float _until;

        internal static void Queue()
        {
            _until = Time.realtimeSinceStartup + 4f;
        }

        internal static void Tick()
        {
            if (_until <= 0f) return;
            if (Time.realtimeSinceStartup > _until)
            {
                _until = 0f;
                return;
            }
            if (!SecondSpeaker.Active || SecondSpeaker.OpenedName != KexConfig.SecondSpeakerDevice.Value) return;
            _until = 0f;
            BannerGUI banner = BannerGUI.I;
            if (banner != null && banner.exp_clip != null) global::Audio.Play(banner.exp_clip);
        }
    }
}
