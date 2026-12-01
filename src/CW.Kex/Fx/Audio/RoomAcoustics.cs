using System;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// What a handful of rays from the listener say about the place: how closed in it is and how long
    /// it should ring. The reverb's loudness always comes from here; its length comes from here only
    /// when Steam Audio's own ray tracing has no map to work with.
    /// </summary>
    internal struct RoomEstimate
    {
        /// <summary>0 open field, 1 a closed room.</summary>
        public float Enclosure;
        /// <summary>Share of the rays going up that hit a ceiling within reach: 0 under the sky.</summary>
        public float Roof;
        /// <summary>Seconds for sound to die away (RT60), middle frequencies.</summary>
        public float ReverbTime;
        /// <summary>Average distance to the walls that were hit, metres.</summary>
        public float MeanDistance;
    }

    internal static class RoomAcoustics
    {
        /// <summary>Rays that find nothing within this many metres count as open air.</summary>
        internal const float Reach = 60f;

        /// <summary>
        /// Directions spread evenly over a sphere (a golden-angle spiral), x,y,z per ray, y up.
        /// The same set every time, so the estimate does not flicker while you stand still.
        /// </summary>
        internal static float[] Directions(int count)
        {
            var d = new float[count * 3];
            double golden = Math.PI * (3.0 - Math.Sqrt(5.0));
            for (int i = 0; i < count; i++)
            {
                double y = 1.0 - 2.0 * (i + 0.5) / count;
                double r = Math.Sqrt(Math.Max(0.0, 1.0 - y * y));
                double a = golden * i;
                d[i * 3] = (float)(Math.Cos(a) * r);
                d[i * 3 + 1] = (float)y;
                d[i * 3 + 2] = (float)(Math.Sin(a) * r);
            }
            return d;
        }

        /// <summary>
        /// <paramref name="distances"/>: metres to the first hit along each of <paramref name="directions"/>,
        /// or a negative number where the ray found nothing within <see cref="Reach"/>.
        /// </summary>
        internal static RoomEstimate Estimate(float[] directions, float[] distances, float wallAbsorption)
        {
            int n = distances.Length;
            var e = new RoomEstimate();
            if (n == 0) return e;

            int hits = 0, up = 0, upHits = 0;
            double sum = 0.0, weight = 0.0, closed = 0.0;
            for (int i = 0; i < n; i++)
            {
                float y = directions[i * 3 + 1];
                // The sky matters most: a yard with four walls and no roof is still outdoors.
                double w = y > 0.35f ? 2.0 : (y < -0.5f ? 0.5 : 1.0);
                weight += w;
                bool hit = distances[i] >= 0f;
                if (y > 0.5f) { up++; if (hit) upHits++; }
                if (!hit) continue;
                hits++;
                sum += distances[i];
                closed += w;
            }
            e.Enclosure = (float)(closed / weight);
            e.Roof = up == 0 ? 0f : upHits / (float)up;
            e.MeanDistance = hits == 0 ? Reach : (float)(sum / hits);

            // Sabine with the mean free path: RT60 = 0.161 V / (S a), and V / S = (mean free path) / 4.
            // Rays that escaped count as a fully absorbing surface (an open window).
            float hitShare = hits / (float)n;
            float absorption = wallAbsorption * hitShare + (1f - hitShare);
            float meanFreePath = Math.Min(e.MeanDistance * 1.3f, 40f);
            e.ReverbTime = Clamp(0.161f * meanFreePath / (4f * Math.Max(0.02f, absorption)), 0.15f, 3f);
            return e;
        }

        /// <summary>
        /// How loud the room answers, 0 to 1, from how closed in the listener is. Open ground still
        /// gives a little back (the land itself echoes a shot), walls around you under the sky give a
        /// clear slap, and under a roof the room takes over quickly.
        /// </summary>
        internal static float WetLevel(RoomEstimate e)
        {
            float indoors = Clamp((e.Roof - 0.25f) / 0.5f, 0f, 1f);
            float walls = Clamp((e.Enclosure - 0.3f) / 0.3f, 0f, 1f);
            // Walls under open sky slap back but do not make a room: their share grows with the roof.
            return Clamp(0.1f + walls * (0.28f + 0.12f * indoors) + 0.5f * indoors * (0.4f + 0.6f * walls), 0f, 1f);
        }

        internal static float Clamp(float v, float lo, float hi) { return v < lo ? lo : (v > hi ? hi : v); }
    }
}
