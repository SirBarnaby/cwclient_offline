using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Audio
{
    /// <summary>
    /// Notes the moments a sound output may have been restarted under an open handle: the screen
    /// mode changed (a monitor's speakers get their sound through the picture cable and restart
    /// with it), the game got the screen back, or Windows' list of outputs changed. The second
    /// speaker and the players' speakers open their devices afresh after each.
    /// </summary>
    internal static class DeviceWatch
    {
        /// <summary>Counts up with every such moment.</summary>
        internal static int Serial { get; private set; }

        /// <summary>When the last one was (Time.realtimeSinceStartup).</summary>
        internal static float At { get; private set; }

        private static float _nextList = 3f;
        private static string _list;

        internal static void Note()
        {
            Serial++;
            At = Time.realtimeSinceStartup;
        }

        /// <summary>Every frame: looks at the list of outputs every two seconds while an extra speaker is in use.</summary>
        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _nextList) return;
            _nextList = now + 2f;
            if (!SecondSpeaker.Active && !Fx.Split.PlayerSpeakers.Active) { _list = null; return; }
            string list = string.Join("|", WaveOut.DeviceNames().ToArray());
            if (_list != null && list != _list) Note();
            _list = list;
        }
    }

    /// <summary>Every change of screen size or mode ends in this call (the game's own, and the plugins').</summary>
    [HarmonyPatch(typeof(Screen), "SetResolution", new[] { typeof(int), typeof(int), typeof(bool) })]
    internal static class ScreenModePatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            DeviceWatch.Note();
        }
    }
}
