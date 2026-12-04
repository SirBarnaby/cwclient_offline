using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CW.Kex.GunGame
{
    /// <summary>
    /// The gun game as this copy shows it. Player one's copy hosts the match and keeps the real
    /// state; a split-screen player's copy only joins it, so player one's copy shares levels and
    /// kills through the split-screen link and the HUD here draws from that.
    /// </summary>
    internal static class GunGameView
    {
        private static string _shared = string.Empty;
        private static bool _following;
        private static int[] _guns = new int[0];
        private static int _killsPerGun = 1;
        private static readonly Dictionary<int, int> Levels = new Dictionary<int, int>();
        private static readonly Dictionary<int, int> Kills = new Dictionary<int, int>();

        /// <summary>Bumped whenever a level or a kill count changes, so player one's copy shares it at once.</summary>
        internal static int Changes;

        private static bool Hosting => GunGameServer.Active;

        internal static bool Active => Hosting || _following;
        internal static int KillsPerGun => Hosting ? GunGameServer.KillsPerGun : _killsPerGun;

        internal static int LevelOf(int playerId)
        {
            if (Hosting) return GunGameServer.LevelOf(playerId);
            if (!_following) return -1;
            int level;
            return Levels.TryGetValue(playerId, out level) ? level : 0;
        }

        internal static int KillsOnCurrentGun(int playerId)
        {
            if (Hosting) return GunGameServer.KillsOnCurrentGun(playerId);
            int n;
            return Kills.TryGetValue(playerId, out n) ? n : 0;
        }

        internal static int GunAt(int level)
        {
            if (Hosting) return GunGameServer.GunAt(level);
            if (_guns.Length == 0) return 0;
            return _guns[UnityEngine.Mathf.Clamp(level, 0, _guns.Length - 1)];
        }

        /// <summary>Player one's side: "killsPerGun;id:level:kills,..." while a gun game runs, else empty.</summary>
        internal static string Share(IEnumerable<KeyValuePair<int, int>> levels)
        {
            if (!Hosting) return string.Empty;
            var sb = new StringBuilder();
            sb.Append(GunGameServer.KillsPerGun.ToString(CultureInfo.InvariantCulture)).Append(';');
            bool first = true;
            foreach (var pair in levels)
            {
                if (!first) sb.Append(',');
                first = false;
                sb.Append(pair.Key.ToString(CultureInfo.InvariantCulture)).Append(':')
                  .Append(pair.Value.ToString(CultureInfo.InvariantCulture)).Append(':')
                  .Append(GunGameServer.KillsOnCurrentGun(pair.Key).ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        /// <summary>A split-screen player's side: takes what player one's copy shared.</summary>
        internal static void Follow(string shared, int[] guns)
        {
            shared = shared ?? string.Empty;
            if (shared == _shared) return;
            _shared = shared;
            _guns = guns ?? new int[0];
            if (shared.Length == 0 || _guns.Length == 0)
            {
                _following = false;
                Levels.Clear();
                Kills.Clear();
                return;
            }
            int semi = shared.IndexOf(';');
            if (semi < 0 || !int.TryParse(shared.Substring(0, semi), NumberStyles.Integer, CultureInfo.InvariantCulture, out _killsPerGun)) _killsPerGun = 1;
            var seen = new HashSet<int>();
            foreach (string entry in shared.Substring(semi + 1).Split(','))
            {
                string[] f = entry.Split(':');
                int id, level, kills;
                if (f.Length != 3
                    || !int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out id)
                    || !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out level)
                    || !int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out kills)) continue;
                seen.Add(id);
                Kills[id] = kills;
                int old;
                if (!Levels.TryGetValue(id, out old)) old = 0;
                Levels[id] = level;
                if (_following && level != old) GunGameHud.OnLevelChanged(id, old, level);
            }
            foreach (int id in new List<int>(Levels.Keys))
                if (!seen.Contains(id)) { Levels.Remove(id); Kills.Remove(id); }
            _following = true;
        }
    }
}
