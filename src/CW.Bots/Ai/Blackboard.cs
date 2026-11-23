using UnityEngine;

namespace CW.Bots.Ai
{
    /// <summary>
    /// Shared knowledge: the latest enemy sighting per team (what a callout would tell you) and a
    /// short history of where fights happened, which bots use to pre-aim the angles that matter.
    /// </summary>
    internal sealed class Blackboard
    {
        private const int HistorySize = 32;

        private readonly Vector3[] _pos = new Vector3[2];
        private readonly float[] _at = new float[2];
        private readonly Vector3[] _history = new Vector3[HistorySize];
        private readonly float[] _historyAt = new float[HistorySize];
        private int _next;
        private float _lastLogged;

        internal void Report(int team, Vector3 enemyAt)
        {
            if (team >= 0 && team <= 1)
            {
                _pos[team] = enemyAt;
                _at[team] = Time.time;
            }
            LogContact(enemyAt);
        }

        internal bool Contact(int team, float within, out Vector3 enemyAt)
        {
            enemyAt = Vector3.zero;
            if (team < 0 || team > 1) return false;
            if (_at[team] <= 0f || Time.time - _at[team] > within) return false;
            enemyAt = _pos[team];
            return true;
        }

        /// <summary>Remember where someone was seen; one entry per few metres per second at most.</summary>
        internal void LogContact(Vector3 at)
        {
            if (Time.time - _lastLogged < 0.5f)
            {
                int last = (_next + HistorySize - 1) % HistorySize;
                if ((_history[last] - at).sqrMagnitude < 16f) return;
            }
            _history[_next] = at;
            _historyAt[_next] = Time.time;
            _next = (_next + 1) % HistorySize;
            _lastLogged = Time.time;
        }

        /// <summary>The recent contact closest to the given line of view, if any is in front and in range.</summary>
        internal bool HotAngle(Vector3 from, Vector3 forward, float maxDist, float within, out Vector3 at)
        {
            at = Vector3.zero;
            float best = 0f;
            for (int i = 0; i < HistorySize; i++)
            {
                if (_historyAt[i] <= 0f || Time.time - _historyAt[i] > within) continue;
                Vector3 d = _history[i] - from;
                float dist = d.magnitude;
                if (dist < 4f || dist > maxDist) continue;
                float facing = Vector3.Dot(forward, d / dist);
                if (facing < 0.35f) continue;
                float score = facing * (1f - (Time.time - _historyAt[i]) / within);
                if (score > best) { best = score; at = _history[i]; }
            }
            return best > 0f;
        }

        internal void Clear()
        {
            _at[0] = 0f;
            _at[1] = 0f;
            for (int i = 0; i < HistorySize; i++) _historyAt[i] = 0f;
        }
    }
}
