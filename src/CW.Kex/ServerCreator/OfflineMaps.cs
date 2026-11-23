using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;

namespace CW.Kex
{
    /// <summary>
    /// Which maps can load. A match loads <c>Cache\&lt;map&gt;.unity3d</c> and
    /// <c>Cache\&lt;map&gt;_add.unity3d</c>, downloading what is missing. A download that failed
    /// leaves an empty stub (0 or 4 bytes) that hangs the loading screen on every later try, so a
    /// map is left out when either bundle is in the cache without a Unity bundle signature after
    /// the cache's 4-byte version prefix. Bundles not in the cache yet still count: the content
    /// server can supply them, and a failed try turns into a stub that this check then catches.
    /// A bundle copied in without the prefix (signature at byte 0) counts the same way, because
    /// the game sees no matching version in it and downloads the map again.
    /// The CW.Bots self-test reads <see cref="Playable"/> by reflection; keep its name and signature.
    /// </summary>
    public static class OfflineMaps
    {
        private static readonly Dictionary<string, bool> Known = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Logged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>False when one of the map's bundles is an empty stub in the local cache.</summary>
        public static bool Playable(string mapName)
        {
            if (string.IsNullOrEmpty(mapName)) return false;
            if (Known.TryGetValue(mapName, out bool known)) return known;
            string cache = Path.Combine(Paths.GameRootPath, "Cache");
            bool ok = !Directory.Exists(cache) || (Bundle(cache, mapName) && Bundle(cache, mapName + "_add"));
            Known[mapName] = ok;
            if (!ok && Logged.Add(mapName)) Plugin.Log.LogInfo("offline maps: " + mapName + " has an empty bundle in Cache, not offered");
            return ok;
        }

        /// <summary>Forget earlier answers, for when the cache may have changed.</summary>
        internal static void Refresh() => Known.Clear();

        private static bool Bundle(string dir, string name)
        {
            var file = new FileInfo(Path.Combine(dir, name + ".unity3d"));
            try
            {
                if (!file.Exists) return true; // not downloaded yet
                if (file.Length < 16) return false;
                var head = new byte[12];
                using (var stream = file.OpenRead())
                    if (stream.Read(head, 0, head.Length) < head.Length) return false;
                return Signed(head, 4) || Signed(head, 0);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private static bool Signed(byte[] head, int at)
        {
            string signature = Encoding.ASCII.GetString(head, at, 8);
            return signature == "UnityWeb" || signature == "UnityRaw";
        }
    }
}
