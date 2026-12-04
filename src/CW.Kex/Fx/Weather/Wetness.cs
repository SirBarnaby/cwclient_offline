using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Fx.Weather
{
    /// <summary>
    /// The world in the rain: a low grey sky, mist in the distance, weaker sun, and surfaces that
    /// go darker and shinier as they get wet. Every value it touches is written down first and put
    /// back when the weather clears or the match ends, so nothing of it leaks into the next map.
    /// </summary>
    internal sealed class Wetness
    {
        private struct SavedMaterial
        {
            public Material Material;
            public bool HasColor, HasSpec, HasShine, HasReflect;
            public Color Color, Spec, Reflect;
            public float Shine;
        }

        private readonly List<SavedMaterial> _materials = new List<SavedMaterial>();
        private readonly HashSet<int> _seen = new HashSet<int>();
        private bool _saved;
        private bool _fog;
        private Color _fogColor, _ambient, _skyTint;
        private float _fogDensity;
        private FogMode _fogMode;
        private Material _sky;
        private bool _skyHasTint;
        private float _nextScan, _scanGap = 6f;
        private float _applied = -1f;
        private int _level;

        /// <summary>
        /// <paramref name="amount"/> 0..1 how wet the world is by now; <paramref name="storm"/> 0..1
        /// how heavy the sky; <paramref name="flash"/> lightning. Cheap when nothing changed.
        /// </summary>
        internal void Apply(float amount, float storm, float flash, bool surfaces)
        {
            if (!_saved) Save();

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            Color mist = Overcast.Mist(storm, flash);
            float baseDensity = _fog && _fogMode != FogMode.Linear ? _fogDensity : 0f;
            RenderSettings.fogColor = Color.Lerp(_fog ? _fogColor : mist, mist, amount);
            RenderSettings.fogDensity = Mathf.Max(baseDensity, Mathf.Lerp(baseDensity, Mathf.Lerp(0.017f, 0.027f, storm), amount));

            float dim = Mathf.Lerp(1f, Mathf.Lerp(0.78f, 0.55f, storm), amount);
            Color cool = Color.Lerp(Color.white, new Color(0.86f, 0.92f, 1f), amount);
            RenderSettings.ambientLight = _ambient * dim * cool + new Color(0.5f, 0.55f, 0.65f) * flash;
            SceneLights.WeatherScale = Mathf.Lerp(1f, Mathf.Lerp(0.65f, 0.4f, storm), amount);
            SceneLights.WeatherTint = cool;
            // Under cloud the light comes from the whole sky: shadows go soft, and nearly away in a storm.
            SceneLights.WeatherShadow = Mathf.Lerp(1f, Mathf.Lerp(0.5f, 0.28f, storm), amount);
            if (RenderSettings.skybox != _sky)
            {
                // The map changed its sky after we looked (it does so once the match is set up): take the new one.
                if (_sky != null && _skyHasTint) _sky.SetColor("_Tint", _skyTint);
                _sky = RenderSettings.skybox;
                _skyHasTint = _sky != null && _sky.HasProperty("_Tint");
                if (_skyHasTint) _skyTint = _sky.GetColor("_Tint");
            }
            if (_sky != null && _skyHasTint) _sky.SetColor("_Tint", _skyTint * Mathf.Lerp(1f, Mathf.Lerp(0.62f, 0.4f, storm), amount) + new Color(0.3f, 0.3f, 0.35f, 0f) * flash);

            if (!surfaces) amount = 0f;
            if (Time.realtimeSinceStartup >= _nextScan)
            {
                // The map's surfaces rarely change after the first look: each look that finds nothing new waits longer.
                bool found = surfaces && Scan();
                if (found) _applied = -1f;
                _scanGap = found ? 6f : Mathf.Min(_scanGap * 2f, 48f);
                _nextScan = Time.realtimeSinceStartup + _scanGap;
            }
            if (Mathf.Abs(amount - _applied) < 0.02f) return;
            _applied = amount;
            for (int i = 0; i < _materials.Count; i++)
            {
                SavedMaterial s = _materials[i];
                if (s.Material == null) continue;
                // Wet stone and metal: darker, with a tighter and brighter highlight.
                if (s.HasColor) s.Material.SetColor("_Color", Color.Lerp(s.Color, new Color(s.Color.r * 0.74f, s.Color.g * 0.76f, s.Color.b * 0.8f, s.Color.a), amount));
                if (s.HasSpec) s.Material.SetColor("_SpecColor", Color.Lerp(s.Spec, s.Spec + new Color(0.3f, 0.32f, 0.36f, 0f), amount));
                if (s.HasShine) s.Material.SetFloat("_Shininess", Mathf.Lerp(s.Shine, Mathf.Max(s.Shine, 0.55f), amount));
                // Surfaces that mirror their surroundings (the guns, polished metal) get a film of water over them that mirrors more.
                if (s.HasReflect) s.Material.SetColor("_ReflectColor", Color.Lerp(s.Reflect, WetReflect(s.Reflect), amount));
            }
        }

        /// <summary>How much a wet surface mirrors: half again as much, and at least a dull grey sky's worth.</summary>
        private static Color WetReflect(Color dry)
        {
            return new Color(Mathf.Min(1f, dry.r * 1.6f + 0.14f), Mathf.Min(1f, dry.g * 1.6f + 0.15f), Mathf.Min(1f, dry.b * 1.6f + 0.17f), dry.a);
        }

        private void Save()
        {
            _saved = true;
            _fog = RenderSettings.fog;
            _fogColor = RenderSettings.fogColor;
            _fogDensity = RenderSettings.fogDensity;
            _fogMode = RenderSettings.fogMode;
            _ambient = RenderSettings.ambientLight;
            _sky = RenderSettings.skybox;
            _skyHasTint = _sky != null && _sky.HasProperty("_Tint");
            if (_skyHasTint) _skyTint = _sky.GetColor("_Tint");
            _level = Application.loadedLevel;
        }

        /// <summary>Finds materials on the map's (and guns') mesh renderers not seen before; true when it found any.</summary>
        private bool Scan()
        {
            bool found = false;
            foreach (MeshRenderer r in (MeshRenderer[])Object.FindObjectsOfType(typeof(MeshRenderer)))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null || !_seen.Add(m.GetInstanceID())) continue;
                    if ((m.hideFlags & HideFlags.HideAndDontSave) != 0) continue; // our own
                    var s = new SavedMaterial
                    {
                        Material = m,
                        HasColor = m.HasProperty("_Color"),
                        HasSpec = m.HasProperty("_SpecColor"),
                        HasShine = m.HasProperty("_Shininess"),
                        HasReflect = m.HasProperty("_ReflectColor")
                    };
                    // Only surfaces that are lit: leave particles, glass and screens as they are.
                    if (!s.HasColor || m.renderQueue >= 2500) continue;
                    s.Color = m.GetColor("_Color");
                    if (s.HasSpec) s.Spec = m.GetColor("_SpecColor");
                    if (s.HasShine) s.Shine = m.GetFloat("_Shininess");
                    if (s.HasReflect) s.Reflect = m.GetColor("_ReflectColor");
                    _materials.Add(s);
                    found = true;
                }
            }
            return found;
        }

        /// <summary>Everything back as it was found.</summary>
        internal void Restore()
        {
            if (!_saved) return;
            _saved = false;
            SceneLights.WeatherScale = 1f;
            SceneLights.WeatherTint = Color.white;
            SceneLights.WeatherShadow = 1f;
            // Fog and ambient light belong to the scene they were read from; in another scene they are not ours to set.
            if (Application.loadedLevel == _level)
            {
                RenderSettings.fog = _fog;
                RenderSettings.fogColor = _fogColor;
                RenderSettings.fogDensity = _fogDensity;
                RenderSettings.fogMode = _fogMode;
                RenderSettings.ambientLight = _ambient;
            }
            if (_sky != null && _skyHasTint) _sky.SetColor("_Tint", _skyTint);
            for (int i = 0; i < _materials.Count; i++)
            {
                SavedMaterial s = _materials[i];
                if (s.Material == null) continue;
                if (s.HasColor) s.Material.SetColor("_Color", s.Color);
                if (s.HasSpec) s.Material.SetColor("_SpecColor", s.Spec);
                if (s.HasShine) s.Material.SetFloat("_Shininess", s.Shine);
                if (s.HasReflect) s.Material.SetColor("_ReflectColor", s.Reflect);
            }
            _materials.Clear();
            _seen.Clear();
            _applied = -1f;
            _nextScan = 0f;
        }
    }
}
