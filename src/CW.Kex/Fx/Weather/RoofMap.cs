using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// What the sky sees around the player: for each square of a grid that follows the camera, the
    /// height of the highest solid surface, found with one ray straight down. Rain stops there, so
    /// it never falls through a roof, and splashes land on roofs, awnings and the ground alike.
    /// A few squares are measured each frame; squares not measured yet count as open ground. Once
    /// the grid is known it costs a handful of rays a frame to keep it fresh.
    /// </summary>
    internal sealed class RoofMap
    {
        internal const int Size = 40;
        internal const float Cell = 1.5f;
        private const float SkyAbove = 70f;

        private readonly float[] _top = new float[Size * Size];
        private readonly int[] _cellX = new int[Size * Size];
        private readonly int[] _cellZ = new int[Size * Size];
        private readonly bool[] _known = new bool[Size * Size];
        private int _cursor;

        internal void Clear()
        {
            for (int i = 0; i < _known.Length; i++) _known[i] = false;
        }

        private static int Slot(int cx, int cz)
        {
            int x = ((cx % Size) + Size) % Size, z = ((cz % Size) + Size) % Size;
            return z * Size + x;
        }

        // Squares looked at in one frame. Not a divisor of the grid, so each frame starts somewhere
        // new and the squares measured again are different ones every time round.
        private const int Scan = 397;

        /// <summary>
        /// Measures up to <paramref name="budget"/> squares near the camera that are not known yet,
        /// and a few known ones again (doors open, things move).
        /// </summary>
        internal void Update(Vector3 camera, int budget)
        {
            int cx0 = Mathf.FloorToInt(camera.x / Cell) - Size / 2, cz0 = Mathf.FloorToInt(camera.z / Cell) - Size / 2;
            int again = Mathf.Max(1, budget / 7);
            for (int n = 0; n < Scan && budget > 0; n++)
            {
                _cursor = (_cursor + 1) % (Size * Size);
                int cx = cx0 + _cursor % Size, cz = cz0 + _cursor / Size;
                int slot = Slot(cx, cz);
                bool stale = !_known[slot] || _cellX[slot] != cx || _cellZ[slot] != cz;
                if (!stale && again-- <= 0) continue;

                var from = new Vector3((cx + 0.5f) * Cell, camera.y + SkyAbove, (cz + 0.5f) * Cell);
                RaycastHit hit;
                _top[slot] = Physics.Raycast(from, Vector3.down, out hit, SkyAbove + 60f, FxHost.SolidMask) ? hit.point.y : camera.y - 40f;
                _cellX[slot] = cx;
                _cellZ[slot] = cz;
                _known[slot] = true;
                budget--;
            }
        }

        /// <summary>Height of the highest surface at a point; false while that square is still unmeasured.</summary>
        internal bool TopAt(float x, float z, out float top)
        {
            int cx = Mathf.FloorToInt(x / Cell), cz = Mathf.FloorToInt(z / Cell);
            int slot = Slot(cx, cz);
            top = _top[slot];
            return _known[slot] && _cellX[slot] == cx && _cellZ[slot] == cz;
        }
    }
}
