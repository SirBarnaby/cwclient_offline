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
        /// <summary>Places searched a frame, about what one quick search may cost.</summary>
        private const int PerFrame = 3500;

        private readonly NavQuery _query;
        private readonly Queue<Request> _waiting = new Queue<Request>();
        /// <summary>The goal each waiting bot wants a route to now (an older ask for another goal is dropped).</summary>
        private readonly Dictionary<BotAgent, int> _wanted = new Dictionary<BotAgent, int>();
        private readonly Dictionary<BotAgent, Result> _done = new Dictionary<BotAgent, Result>();
        private Request _now;
        private bool _busy;
        private readonly List<int> _path = new List<int>();

        private sealed class Request
        {
            public BotAgent Who;
            public int Start, Goal, Salt;
            public float Variety, Exposure, RimLove;
            public bool HasThreat;
            public UnityEngine.Vector3 ThreatAt;
        }

        private sealed class Result
        {
            public int Goal;
            public bool Found;
            public readonly List<int> Path = new List<int>();
        }

        /// <summary>Routes worked out here since the map loaded, and the most places one took (for botreport).</summary>
        internal int Worked { get; private set; }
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
            int wanted;
            if (_wanted.TryGetValue(who, out wanted) && wanted == goal) return;
            _wanted[who] = goal;
            _done.Remove(who);
            _waiting.Enqueue(new Request
            {
                Who = who, Start = start, Goal = goal, Salt = taste.Salt,
                Variety = taste.Variety, Exposure = taste.Exposure, RimLove = taste.RimLove,
                HasThreat = taste.HasThreat, ThreatAt = taste.ThreatAt
            });
        }

        /// <summary>
        /// The route asked for to <paramref name="goal"/>: <see cref="NavQuery.Found"/> (copied into
        /// <paramref name="path"/>), <see cref="NavQuery.NoWay"/>, <see cref="NavQuery.Searching"/> while
        /// it is being worked out, or <see cref="NotAsked"/>.
        /// </summary>
        internal int Take(BotAgent who, int goal, List<int> path)
        {
            Result r;
            if (_done.TryGetValue(who, out r))
            {
                _done.Remove(who);
                if (r.Goal == goal)
                {
                    if (!r.Found) return NavQuery.NoWay;
                    path.Clear();
                    path.AddRange(r.Path);
                    return NavQuery.Found;
                }
            }
            int wanted;
            return _wanted.TryGetValue(who, out wanted) && wanted == goal ? NavQuery.Searching : NotAsked;
        }

        internal const int NotAsked = -2;

        /// <summary>Forgets what this bot asked for (it died, left, or wants somewhere else).</summary>
        internal void Forget(BotAgent who)
        {
            _wanted.Remove(who);
            _done.Remove(who);
        }

        /// <summary>Once a frame: carries the search at the head of the line on.</summary>
        internal void Step(EdgeMemory learned)
        {
            if (!_busy)
            {
                while (_waiting.Count > 0)
                {
                    Request next = _waiting.Dequeue();
                    int wanted;
                    if (!_wanted.TryGetValue(next.Who, out wanted) || wanted != next.Goal) continue;
                    _query.Salt = next.Salt;
                    _query.Variety = next.Variety;
                    _query.Exposure = next.Exposure;
                    _query.RimLove = next.RimLove;
                    _query.HasThreat = next.HasThreat;
                    _query.ThreatAt = next.ThreatAt;
                    _query.Learned = learned;
                    if (!_query.Begin(next.Start, next.Goal)) { Finish(next, false); continue; }
                    _now = next;
                    _busy = true;
                    break;
                }
                if (!_busy) return;
            }

            int r = _query.Step(PerFrame, _path);
            if (r == NavQuery.Searching)
            {
                // Still wanted? A bot that changed its mind meanwhile frees the line.
                int wanted;
                if (!_wanted.TryGetValue(_now.Who, out wanted) || wanted != _now.Goal) { _busy = false; _query.ClearTaste(); }
                return;
            }
            _busy = false;
            Longest = System.Math.Max(Longest, _query.LastExpanded);
            _query.ClearTaste();
            var result = new Result { Goal = _now.Goal, Found = r == NavQuery.Found };
            if (result.Found)
            {
                Worked++;
                result.Path.AddRange(_path);
            }
            Deliver(_now, result);
        }

        private void Finish(Request ask, bool found)
        {
            Deliver(ask, new Result { Goal = ask.Goal, Found = found });
        }

        private void Deliver(Request ask, Result result)
        {
            int wanted;
            if (!_wanted.TryGetValue(ask.Who, out wanted) || wanted != ask.Goal) return;
            _wanted.Remove(ask.Who);
            _done[ask.Who] = result;
        }
    }
}
