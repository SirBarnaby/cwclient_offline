using System.Collections.Generic;
using CW.Bots.Core;

namespace CW.Bots.Nav
{
    /// <summary>
    /// Routes too long to work out in one go. Across a big map (lighthouse, interchange, evac2) a
    /// route can take a search of twenty thousand places, which would stall the frame, so the quick
    /// search gives up after a few thousand; on lighthouse that was one far route in four, and a bot
    /// sent to a far capture point stood "repathing" until it was put back at spawn. Those routes
    /// come here instead and are worked out a slice a frame, one at a time, with the bot's own taste
    /// in routes; the bot waits a fraction of a second for it.
    /// </summary>
    internal sealed class LongRoutes
    {
        /// <summary>Places searched a frame at 60 frames a second, about what one quick search may cost.</summary>
        private const int PerFrame = 3500;
        /// <summary>
        /// Places searched a second, whatever the frame rate: at 15 frames a second (a slow GPU) a slice
        /// a frame took four times as long, and a team sent to far points stood half the time waiting.
        /// </summary>
        private const float PerSecond = PerFrame * 60f;

        internal const int NotAsked = -2;

        private readonly NavQuery _query;
        private readonly Queue<Request> _waiting = new Queue<Request>();
        /// <summary>Each bot's latest ask, being worked out or done (an older ask for another goal is dropped).</summary>
        private readonly Dictionary<BotAgent, Request> _asks = new Dictionary<BotAgent, Request>();
        /// <summary>The ask being worked out now, or null.</summary>
        private Request _now;
        private readonly List<int> _path = new List<int>();

        private sealed class Request
        {
            public BotAgent Who;
            public int Start, Goal, Salt;
            public float Variety, Exposure, RimLove;
            public bool HasThreat;
            public UnityEngine.Vector3 ThreatAt;
            /// <summary><see cref="NavQuery.Searching"/> until worked out, then <see cref="NavQuery.Found"/> or <see cref="NavQuery.NoWay"/>.</summary>
            public int State = NavQuery.Searching;
            public readonly List<int> Path = new List<int>();
        }

        /// <summary>Routes worked out here since the map loaded, searches that found no way, and the most places one took (for botreport).</summary>
        internal int Worked { get; private set; }
        internal int Failed { get; private set; }
        internal int Longest { get; private set; }

        internal LongRoutes(NavGrid grid)
        {
            _query = new NavQuery(grid);
        }

        /// <summary>
        /// Asks for a route from <paramref name="start"/> to <paramref name="goal"/>, with the taste
        /// <paramref name="taste"/> has set for this bot right now.
        /// </summary>
        internal void Ask(BotAgent who, int start, int goal, NavQuery taste)
        {
            Request asked;
            if (_asks.TryGetValue(who, out asked) && asked.Goal == goal) return;
            var ask = new Request
            {
                Who = who, Start = start, Goal = goal, Salt = taste.Salt,
                Variety = taste.Variety, Exposure = taste.Exposure, RimLove = taste.RimLove,
                HasThreat = taste.HasThreat, ThreatAt = taste.ThreatAt
            };
            _asks[who] = ask;
            _waiting.Enqueue(ask);
        }

        /// <summary>
        /// The route asked for to <paramref name="goal"/>: <see cref="NavQuery.Found"/> (copied into
        /// <paramref name="path"/>), <see cref="NavQuery.NoWay"/>, <see cref="NavQuery.Searching"/> while
        /// it is being worked out, or <see cref="NotAsked"/>.
        /// </summary>
        internal int Take(BotAgent who, int goal, List<int> path)
        {
            Request ask;
            if (!_asks.TryGetValue(who, out ask) || ask.Goal != goal) return NotAsked;
            if (ask.State == NavQuery.Searching) return NavQuery.Searching;
            _asks.Remove(who);
            if (ask.State == NavQuery.Found)
            {
                path.Clear();
                path.AddRange(ask.Path);
            }
            return ask.State;
        }

        /// <summary>Forgets what this bot asked for (it died, left, or wants somewhere else).</summary>
        internal void Forget(BotAgent who)
        {
            _asks.Remove(who);
        }

        /// <summary>Is <paramref name="ask"/> still what its bot wants?</summary>
        private bool Wanted(Request ask)
        {
            Request now;
            return _asks.TryGetValue(ask.Who, out now) && ReferenceEquals(now, ask);
        }

        /// <summary>Once a frame: carries the search at the head of the line on.</summary>
        internal void Step(EdgeMemory learned, float dt)
        {
            while (_now == null && _waiting.Count > 0)
            {
                Request next = _waiting.Dequeue();
                if (!Wanted(next)) continue;
                _query.Salt = next.Salt;
                _query.Variety = next.Variety;
                _query.Exposure = next.Exposure;
                _query.RimLove = next.RimLove;
                _query.HasThreat = next.HasThreat;
                _query.ThreatAt = next.ThreatAt;
                _query.Learned = learned;
                if (_query.Begin(next.Start, next.Goal)) _now = next;
                else next.State = NavQuery.NoWay;
            }
            if (_now == null) return;

            int budget = UnityEngine.Mathf.Clamp(UnityEngine.Mathf.RoundToInt(PerSecond * dt), PerFrame, PerFrame * 4);
            int r = _query.Step(budget, _path);
            if (r == NavQuery.Searching)
            {
                // A bot that changed its mind meanwhile frees the line.
                if (Wanted(_now)) return;
            }
            else
            {
                Longest = System.Math.Max(Longest, _query.LastExpanded);
                _now.State = r;
                if (r == NavQuery.Found) { Worked++; _now.Path.AddRange(_path); }
                else Failed++;
            }
            _query.ClearTaste();
            _now = null;
        }
    }
}
