using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx
{
    /// <summary>
    /// The map's sun (its directional lights), shared by the effects that change it: weather dims
    /// and cools it, HDR makes it stronger than "white". Each effect leaves its factor here and the
    /// lights are set once a frame from what the map had when the match began, so two effects never
    /// fight over a light and everything goes back exactly when they stop.
    /// </summary>
    internal static class SceneLights
    {
        private struct Sun
        {
            public Light Light;
            public float Intensity, Shadow;
            public Color Color;
        }

        private static readonly List<Sun> Suns = new List<Sun>();
        private static int _forMatch = -1;
        private static bool _touched;

        internal static float WeatherScale = 1f;
        internal static Color WeatherTint = Color.white;
        internal static float HdrScale = 1f;

        /// <summary>How dark the sun's shadows stay in the weather: 1 as the map has them, less under cloud.</summary>
        internal static float WeatherShadow = 1f;

        /// <summary>The strongest sun, for effects that need its direction; null on a map without one.</summary>
        internal static Light Main
        {
            get
            {
                Light best = null;
                for (int i = 0; i < Suns.Count; i++)
                    if (Suns[i].Light != null && (best == null || Suns[i].Intensity > best.intensity)) best = Suns[i].Light;
                return best;
            }
        }

        internal static void Tick()
        {
            if (!FxHost.InMatch)
            {
                if (_touched) Restore();
                _forMatch = -1;
                return;
            }
            bool neutral = Mathf.Approximately(WeatherScale, 1f) && Mathf.Approximately(HdrScale, 1f) && Mathf.Approximately(WeatherShadow, 1f) && WeatherTint == Color.white;
            if (neutral && !_touched) return;

            if (_forMatch != FxHost.MatchSerial)
            {
                _forMatch = FxHost.MatchSerial;
                Suns.Clear();
                foreach (Light l in (Light[])Object.FindObjectsOfType(typeof(Light)))
                    if (l.type == LightType.Directional && l.enabled && (l.hideFlags & HideFlags.HideAndDontSave) == 0)
                        Suns.Add(new Sun { Light = l, Intensity = l.intensity, Shadow = l.shadowStrength, Color = l.color });
            }
            if (neutral)
            {
                Restore();
                return;
            }
            _touched = true;
            for (int i = 0; i < Suns.Count; i++)
            {
                Sun s = Suns[i];
                if (s.Light == null) continue;
                s.Light.intensity = Mathf.Min(8f, s.Intensity * WeatherScale * HdrScale);
                s.Light.color = s.Color * WeatherTint;
                s.Light.shadowStrength = s.Shadow * WeatherShadow;
            }
        }

        internal static void Restore()
        {
            for (int i = 0; i < Suns.Count; i++)
            {
                if (Suns[i].Light == null) continue;
                Suns[i].Light.intensity = Suns[i].Intensity;
                Suns[i].Light.color = Suns[i].Color;
                Suns[i].Light.shadowStrength = Suns[i].Shadow;
            }
            _touched = false;
        }
    }
}
