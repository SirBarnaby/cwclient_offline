using BepInEx.Logging;

namespace CW.Kex
{
    /// <summary>Stands in for the plugin class: the effects only ever use its log.</summary>
    internal static class Plugin
    {
        internal static ManualLogSource Log = new ManualLogSource("CW Kex");
    }

    namespace GunGame
    {
        /// <summary>Only the one name the settings file needs.</summary>
        internal static class GunPaths
        {
            internal const string DefaultId = "easy_to_hard";
        }
    }
}
