using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Diagnostics
{
    /// <summary>
    /// The game's console takes Unity's only log callback, so its errors and exceptions never
    /// reach BepInEx's LogOutput.log. This copies them there; back-to-back repeats are counted
    /// instead of written again.
    /// </summary>
    [HarmonyPatch(typeof(global::Console), "LogCallback")]
    internal static class GameLogMirror
    {
        private static string _last;
        private static float _lastAt;
        private static int _repeats;

        private static void Prefix(string text, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            float now = Time.realtimeSinceStartup;
            if (text == _last && now - _lastAt < 5f)
            {
                _repeats++;
                return;
            }
            if (_repeats > 0) Plugin.Log.LogWarning("game: last message repeated " + _repeats + " more times");
            _last = text;
            _lastAt = now;
            _repeats = 0;
            string trace = string.IsNullOrEmpty(stackTrace) ? string.Empty : "\n" + stackTrace.TrimEnd();
            Plugin.Log.LogError("game " + type + ": " + text + trace);
        }
    }
}
