using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace CW.Bots.Core
{
    /// <summary>
    /// What the bots have learned about a map's routes the hard way: stretches where someone got
    /// stuck. A blamed stretch costs more in route planning, and after <see cref="BlockAt"/> blames
    /// it is not used at all. Saved per map next to the navigation cache, with the navigation's node
    /// and link counts as a signature so a re-baked map starts clean.
    /// </summary>
    public sealed class EdgeMemory
    {
        public const int BlockAt = 3;
        private const string Header = "cwbots-learn 1";

        private readonly Dictionary<long, byte> _blame = new Dictionary<long, byte>();

        public int Count { get { return _blame.Count; } }
        public bool Dirty { get; private set; }

        private static long Key(int from, int to) { return ((long)from << 32) | (uint)to; }

        public int Blames(int from, int to)
        {
            byte b;
            return _blame.TryGetValue(Key(from, to), out b) ? b : 0;
        }

        public bool Blocked(int from, int to) { return Blames(from, to) >= BlockAt; }

        /// <summary>Extra route cost in metres for using this stretch.</summary>
        public float Penalty(int from, int to)
        {
            int n = Blames(from, to);
            return n == 0 ? 0f : n == 1 ? 6f : 18f;
        }

        public void Blame(int from, int to)
        {
            if (from < 0 || to < 0 || from == to) return;
            int n = Blames(from, to);
            if (n >= BlockAt) return;
            _blame[Key(from, to)] = (byte)(n + 1);
            Dirty = true;
        }

        public void Clear() { _blame.Clear(); Dirty = true; }

        public void Save(TextWriter w, int nodes, int links)
        {
            w.WriteLine(Header + " " + nodes.ToString(CultureInfo.InvariantCulture) + " " + links.ToString(CultureInfo.InvariantCulture));
            foreach (var kv in _blame)
            {
                int from = (int)(kv.Key >> 32), to = (int)(kv.Key & 0xFFFFFFFFL);
                w.WriteLine(from.ToString(CultureInfo.InvariantCulture) + " " + to.ToString(CultureInfo.InvariantCulture) + " " + kv.Value.ToString(CultureInfo.InvariantCulture));
            }
            Dirty = false;
        }

        /// <summary>Reads a saved memory; a file for a different bake of the map is ignored.</summary>
        public static EdgeMemory Load(TextReader r, int nodes, int links)
        {
            var m = new EdgeMemory();
            string head = r == null ? null : r.ReadLine();
            if (head == null || head != Header + " " + nodes.ToString(CultureInfo.InvariantCulture) + " " + links.ToString(CultureInfo.InvariantCulture)) return m;

            string row;
            while ((row = r.ReadLine()) != null)
            {
                string[] f = row.Split(' ');
                int from, to, n;
                if (f.Length != 3
                    || !int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out from)
                    || !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out to)
                    || !int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) continue;
                if (from < 0 || to < 0 || from >= nodes || to >= nodes || n <= 0) continue;
                m._blame[Key(from, to)] = (byte)(n > BlockAt ? BlockAt : n);
            }
            m.Dirty = false;
            return m;
        }
    }
}
