using System.Collections.Generic;

namespace CW.Bots
{
    /// <summary>
    /// Notices bots that stay dead in modes that respawn on request, and says once per death what the
    /// server's spawn check and the bot's own client see, so a stuck respawn can be traced from the log.
    /// </summary>
    internal sealed partial class BotDirector
    {
        /// <summary>The game waits 3 s before a respawn; 12 s dead means something refused it.</summary>
        private const float StuckDeadAfter = 12f;
        private const int MaxDeadReports = 8;

        private readonly Dictionary<int, float> _deadSince = new Dictionary<int, float>();
        private readonly Dictionary<int, int> _spawnAsks = new Dictionary<int, int>();
        private readonly HashSet<int> _deadReported = new HashSet<int>();
        private float _nextDeadCheck;
        private int _deadReports;

        /// <summary>A bot's client asked the server for a spawn (BaseRpcNetPlayer.SpawnFromClient).</summary>
        internal void NoteSpawnAsk(int group)
        {
            int n;
            _spawnAsks.TryGetValue(group, out n);
            _spawnAsks[group] = n + 1;
        }

        private void ProbeRespawns(float now)
        {
            if (now < _nextDeadCheck || _deadReports >= MaxDeadReports) return;
            _nextDeadCheck = now + 1f;
            var game = CachedGame;
            bool rounds = Refl.IsRoundedGame(game);
            foreach (var a in _agents.Values)
            {
                if (rounds || a.Alive || a.Server == null || a.QuitScheduled || a.Team == 2)
                {
                    _deadSince.Remove(a.Group);
                    _deadReported.Remove(a.Group);
                    continue;
                }
                float since;
                if (!_deadSince.TryGetValue(a.Group, out since)) { _deadSince[a.Group] = now; _spawnAsks[a.Group] = 0; continue; }
                if (now - since < StuckDeadAfter || !_deadReported.Add(a.Group)) continue;

                _deadReports++;
                int asks;
                _spawnAsks.TryGetValue(a.Group, out asks);
                string facts;
                try { facts = Refl.SpawnFacts(game, a.Server, a.Bot); }
                catch (System.Exception e) { facts = "facts unreadable: " + e.Message; }
                Plugin.Log.LogWarning("bot " + (a.Brain != null ? a.Brain.Name : "g" + a.Group) + " has been dead "
                                      + (now - since).ToString("F0") + " s without a respawn: " + asks + " spawn requests reached the server; "
                                      + facts);
            }
        }

        private void ForgetRespawnProbe()
        {
            _deadSince.Clear();
            _spawnAsks.Clear();
            _deadReported.Clear();
            _deadReports = 0;
        }
    }
}
