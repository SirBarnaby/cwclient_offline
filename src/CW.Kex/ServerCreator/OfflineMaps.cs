using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;

namespace CW.Kex
{
    /// <summary>
    /// Which maps can load offline. A match loads <c>Cache\&lt;map&gt;.unity3d</c> and
    /// <c>Cache\&lt;map&gt;_add.unity3d</c>; with no content server, a map whose download never
    /// finished keeps an empty stub (0 or 4 bytes) and hangs the loading screen. A map counts as
    /// playable when both bundles start with a Unity bundle signature after the cache's 4-byte
    /// version prefix. Without a Cache folder every map counts as playable.
    /// The CW.Bots self-test reads <see cref="Playable"/> by reflection; keep its name and signature.
    /// </summary>
    public static class OfflineMaps
    {
        private static readonly Dictionary<string, bool> Known = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>True when the map's bundles are complete in the local cache.</summary>
        public static bool Playable(string mapName)
        {
            if (string.IsNullOrEmpty(mapName)) return false;
            if (Known.TryGetValue(mapName, out bool known)) return known;
            string cache = Path.Combine(Paths.GameRootPath, "Cache");
            bool ok = !Directory.Exists(cache) || (Bundle(cache, mapName) && Bundle(cache, mapName + "_add"));
            Known[mapName] = ok;
            if (!ok) Plugin.Log.LogInfo("offline maps: " + mapName + " is missing or incomplete in Cache, not offered");
            return ok;
        }

        /// <summary>Forget earlier answers, for when the cache may have changed.</summary>
        internal static void Refresh() => Known.Clear();

        private static bool Bundle(string dir, string name)
        {
            var file = new FileInfo(Path.Combine(dir, name + ".unity3d"));
            try
            {
                if (!file.Exists || file.Length < 16) return false;
                var head = new byte[12];
                using (var stream = file.OpenRead())
                    if (stream.Read(head, 0, head.Length) < head.Length) return false;
                string signature = Encoding.ASCII.GetString(head, 4, 8);
                return signature == "UnityWeb" || signature == "UnityRaw";
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }
}
