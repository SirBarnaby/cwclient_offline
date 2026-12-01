using System.Collections.Generic;
using CW.Bots.Core;
using UnityEngine;

namespace CW.Bots.Nav
{
    internal sealed class NavQuery
    {
        internal int MaxExpansions = 6000;
        internal float HeuristicWeight = 1.15f;

        private readonly NavGrid _g;
        private readonly float[] _gScore;
        private readonly int[] _came;
        private readonly int[] _stamp;
        private readonly bool[] _closed;
        private readonly Heap _open;
        private readonly float[] _edgeCost;
        private int _run;

        /// <summary>Stretches bots got stuck on (see <see cref="EdgeMemory"/>); null until the director loads it.</summary>
        internal EdgeMemory Learned;

        /// <summary>Extra cost per step, in metres, for each missing neighbour: routes keep a cell off walls and ledges.</summary>
        private const float WallHug = 0.14f;

        internal int LastExpanded { get; private set; }

        /// <summary>
        /// Set by the caller just before <see cref="FindPath"/> and cleared after. <see cref="Salt"/>
        /// and <see cref="Variety"/> give each bot its own taste in routes: the map is cut into
        /// squares a few metres wide and each bot finds some of them a little longer to cross than
        /// others, so where two ways are about as long, different bots take different ones (a person
        /// has their favourite routes too). <see cref="Exposure"/> makes open ground with nothing to
        /// hide behind dearer; with <see cref="HasThreat"/> only cover against <see cref="ThreatAt"/> counts.
        /// </summary>
        internal int Salt;
        internal float Variety, Exposure;
        /// <summary>
        /// How much this route likes the outside of the map: the middle of a region costs up to
        /// 1 + RimLove times as much to cross as its edge, so the route goes round the side.
        /// </summary>
        internal float RimLove;
        internal bool HasThreat;
        internal Vector3 ThreatAt;
        private const float TasteCell = 7f;

        internal NavQuery(NavGrid grid)
        {
            _g = grid;
            int n = grid.Count;
            _gScore = new float[n];
            _came = new int[n];
            _stamp = new int[n];
            _closed = new bool[n];
            _open = new Heap(n);

            // A node with all eight neighbours is open floor; fewer means a wall, a ledge or clutter
            // next to it. People do not walk with a shoulder on the wall, and that is where bots snag.
            _edgeCost = new float[n];
            for (int i = 0; i < n; i++)
            {
                int walk = 0;
                for (int l = grid.LinkStart[i]; l < grid.LinkStart[i + 1]; l++) if (grid.LinkFlags[l] == LinkFlag.Walk) walk++;
                _edgeCost[i] = Mathf.Max(0, 8 - walk) * WallHug;
            }
        }

        /// <summary>The kind of link from one node to a neighbour, or -1 when they are not linked.</summary>
        internal int LinkKind(int from, int to)
        {
            if (from < 0 || from >= _g.Count) return -1;
            for (int l = _g.LinkStart[from]; l < _g.LinkStart[from + 1]; l++) if (_g.LinkTo[l] == to) return _g.LinkFlags[l];
            return -1;
        }

        /// <summary>True when the last <see cref="FindPath"/> gave up for its budget, not for want of a way.</summary>
        internal bool RanOut { get; private set; }

        internal bool FindPath(int start, int goal, List<int> outPath)
        {
            outPath.Clear();
            RanOut = false;
            if (!Begin(start, goal)) return false;
            if (start == goal) { outPath.Add(start); return true; }
            int r = Step(MaxExpansions, outPath);
            RanOut = r == Searching;
            return r == Found;
        }

        internal const int Searching = 0, Found = 1, NoWay = -1;
        private int _goal = -1;
        private int _spent;

        /// <summary>Starts a search that <see cref="Step"/> carries on, a slice at a time if need be.</summary>
        internal bool Begin(int start, int goal)
        {
            _goal = -1;
            if (start < 0 || goal < 0 || start >= _g.Count || goal >= _g.Count) return false;
            _goal = goal;
            _spent = 0;
            _run++;
            _open.Clear();
            LastExpanded = 0;
            Touch(start);
            _gScore[start] = 0f;
            _came[start] = -1;
            _open.Push(start, Heuristic(start, goal));
            return true;
        }

        /// <summary>
        /// Carries the search on for at most <paramref name="budget"/> more places: <see cref="Found"/>
        /// (the route is in <paramref name="outPath"/>), <see cref="NoWay"/>, or <see cref="Searching"/>
        /// when the budget ran out first. Nothing else may use this query between the slices.
        /// </summary>
        internal int Step(int budget, List<int> outPath)
        {
            int goal = _goal;
            if (goal < 0) return NoWay;
            int stop = _spent + budget;
            while (_open.Count > 0)
            {
                int cur = _open.Pop();
                if (_closed[cur]) continue;
                _closed[cur] = true;

                if (cur == goal) { outPath.Clear(); Rebuild(goal, outPath); _goal = -1; return Found; }

                if (++_spent > stop)
                {
                    // Not finished: back on the heap, to be taken first next time.
                    _closed[cur] = false;
                    _open.Push(cur, _gScore[cur] + Heuristic(cur, goal));
                    _spent--;
                    LastExpanded = _spent;
                    return Searching;
                }

                int s = _g.LinkStart[cur], e = _g.LinkStart[cur + 1];
                for (int i = s; i < e; i++)
                {
                    int nb = _g.LinkTo[i];
                    Touch(nb);
                    if (_closed[nb]) continue;

                    float step = Vector3.Distance(_g.Pos[cur], _g.Pos[nb]);
                    if (Variety > 0f) step *= 1f + Variety * Taste(nb);
                    if (Exposure > 0f)
                    {
                        if (Exposed(nb)) step *= 1f + Exposure;
                        // Wide open ground costs more the further it is from anything to hide behind.
                        if (_g.Shelter != null) step *= 1f + Exposure * 0.6f * Mathf.Clamp01((_g.Shelter[nb] - 1.5f) / 6f);
                    }
                    if (RimLove > 0f && _g.Rim != null)
                    {
                        float inside = 1f - _g.Rim[nb];
                        step *= 1f + RimLove * inside * inside;
                    }
                    step += _edgeCost[nb];
                    byte f = _g.LinkFlags[i];
                    if (f == LinkFlag.Jump) step += 1.5f;
                    else if (f == LinkFlag.Drop) step += 0.75f;
                    if (Learned != null && Learned.Count > 0)
                    {
                        if (Learned.Blocked(cur, nb)) continue;
                        step += Learned.Penalty(cur, nb);
                    }

                    float tentative = _gScore[cur] + step;
                    if (tentative >= _gScore[nb]) continue;

                    _gScore[nb] = tentative;
                    _came[nb] = cur;
                    _open.Push(nb, tentative + Heuristic(nb, goal));
                }
            }
            LastExpanded = _spent;
            _goal = -1;
            return NoWay;
        }

        /// <summary>Takes the route taste of <paramref name="other"/> (and its learned stretches) for a search of this one.</summary>
        internal void TasteOf(NavQuery other)
        {
            Salt = other.Salt;
            Variety = other.Variety;
            Exposure = other.Exposure;
            RimLove = other.RimLove;
            HasThreat = other.HasThreat;
            ThreatAt = other.ThreatAt;
            Learned = other.Learned;
        }

        /// <summary>This bot's taste for the square <paramref name="n"/> lies in, 0 to 1.</summary>
        private float Taste(int n)
        {
            Vector3 p = _g.Pos[n];
            unchecked
            {
                uint h = (uint)Mathf.FloorToInt(p.x / TasteCell) * 73856093u ^ (uint)Mathf.FloorToInt(p.z / TasteCell) * 19349663u ^ (uint)Salt * 83492791u;
                h ^= h >> 13;
                h *= 0x5bd1e995u;
                h ^= h >> 15;
                return (h & 0xffff) / 65535f;
            }
        }

        private bool Exposed(int n)
        {
            if (HasThreat) return _g.CoverAgainst(n, ThreatAt) == CoverKind.None;
            return (_g.CoverHigh[n] | _g.CoverLow[n]) == 0;
        }

        /// <summary>Back to plain shortest routes.</summary>
        internal void ClearTaste()
        {
            Variety = Exposure = RimLove = 0f;
            HasThreat = false;
        }

        private void Touch(int n)
        {
            if (_stamp[n] == _run) return;
            _stamp[n] = _run;
            _gScore[n] = float.MaxValue;
            _came[n] = -1;
            _closed[n] = false;
        }

        private float Heuristic(int a, int b)
        {
            return Vector3.Distance(_g.Pos[a], _g.Pos[b]) * HeuristicWeight;
        }

        private void Rebuild(int goal, List<int> outPath)
        {
            int cur = goal;
            while (cur >= 0) { outPath.Add(cur); cur = _came[cur]; }
            outPath.Reverse();
        }

        /// <summary>The furthest of the next <paramref name="reach"/> waypoints the body can walk to in a straight line.</summary>
        internal int StringPull(List<int> path, int from, Vector3 pos, float radius, float height, int mask, int reach)
        {
            int best = from;
            int limit = Mathf.Min(path.Count - 1, from + reach);
            for (int i = limit; i > from; i--)
            {
                if (DirectWalk(pos, _g.Pos[path[i]], radius, height, mask)) { best = i; break; }
            }
            return best;
        }

        /// <summary>Solid floor (not a trigger volume) within a little of <paramref name="feet"/>.</summary>
        internal static bool HasFloor(Vector3 feet, int mask)
        {
            RaycastHit[] hits = Physics.RaycastAll(feet + Vector3.up * 1.2f, Vector3.down, 2.6f, mask);
            for (int i = 0; i < hits.Length; i++)
                if (hits[i].collider != null && !hits[i].collider.isTrigger) return true;
            return false;
        }

        internal static bool DirectWalk(Vector3 a, Vector3 b, float radius, float height, int mask)
        {
            Vector3 flat = new Vector3(b.x - a.x, 0f, b.z - a.z);
            float dist = flat.magnitude;
            if (dist < 0.05f) return true;
            if (b.y - a.y > 0.45f) return false;

            float r = radius - 0.06f;
            Vector3 feet = new Vector3(a.x, a.y + 0.4f, a.z);
            Vector3 p1 = feet + Vector3.up * r;
            Vector3 p2 = feet + Vector3.up * (height - r);
            return !Physics.CapsuleCast(p1, p2, r, flat / dist, dist, mask);
        }

        private sealed class Heap
        {
            private int[] _item;
            private float[] _key;
            private int _n;

            internal Heap(int cap) { cap = Mathf.Max(16, cap / 4); _item = new int[cap]; _key = new float[cap]; }
            internal int Count { get { return _n; } }
            internal void Clear() { _n = 0; }

            internal void Push(int item, float key)
            {
                if (_n == _item.Length) Grow();
                int i = _n++;
                _item[i] = item; _key[i] = key;
                while (i > 0)
                {
                    int p = (i - 1) >> 1;
                    if (_key[p] <= _key[i]) break;
                    Swap(p, i); i = p;
                }
            }

            internal int Pop()
            {
                int top = _item[0];
                _n--;
                if (_n > 0)
                {
                    _item[0] = _item[_n]; _key[0] = _key[_n];
                    int i = 0;
                    while (true)
                    {
                        int l = 2 * i + 1, r = l + 1, m = i;
                        if (l < _n && _key[l] < _key[m]) m = l;
                        if (r < _n && _key[r] < _key[m]) m = r;
                        if (m == i) break;
                        Swap(m, i); i = m;
                    }
                }
                return top;
            }

            private void Grow()
            {
                var ni = new int[_item.Length * 2];
                var nk = new float[_key.Length * 2];
                System.Array.Copy(_item, ni, _n);
                System.Array.Copy(_key, nk, _n);
                _item = ni; _key = nk;
            }

            private void Swap(int a, int b)
            {
                int ti = _item[a]; _item[a] = _item[b]; _item[b] = ti;
                float tk = _key[a]; _key[a] = _key[b]; _key[b] = tk;
            }
        }
    }
}
