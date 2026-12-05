using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// While the screen is split, every copy of the game draws on the same graphics chip, so each
    /// player's picture is drawn a little lighter, the way a console game's split screen is: the
    /// heaviest picture effects off, fewer lights drawn per pixel, and grass, trees, small detail
    /// and shadows drawn nearer (the PLAYERS page can keep the full picture). The game also queues at most one frame ahead, so a busy chip never adds frames
    /// of delay between a player's mouse and the screen. All of it goes through the game's own
    /// video settings step, so the player's saved settings are never changed and come back as they
    /// were when split screen ends.
    /// </summary>
    internal static class CouchDetail
    {
        /// <summary>Detail distance (models' levels of detail) and shadow distance while split, against the player's own.</summary>
        private const float NearLod = 0.5f, NearShadows = 0.5f;

        /// <summary>Lights drawn per pixel while split (the game's "very low" has 2; its highest 8).</summary>
        private const int SplitPixelLights = 2;

        /// <summary>The picture effects left off while split: each is several passes over the whole picture.</summary>
        private static readonly string[] Heavy = { "SunShafts", "BloomAndLensFlares", "AntialiasingAsPostEffect" };

        /// <summary>0 not split, 1 split with the full picture, 2 split with the lighter picture, 3 lighter without the near-detail part (tests).</summary>
        private static int _state;
        private static float _lodWas = -1f;
        private static Terrain _nearOn;

        /// <summary>The lighter picture is on in this copy now.</summary>
        internal static bool Lighter { get { return Couch.Running && KexConfig.CouchLighter.Value; } }

        /// <summary>
        /// Part of the lighter picture: grass, trees and small detail drawn nearer, and shadows half
        /// as far, the way console split screens do. Off only for the live test's comparisons.
        /// </summary>
        internal static bool NearDetail = true;

        private static bool Near { get { return Lighter && NearDetail; } }

        /// <summary>Every frame: split screen starting or ending, or the setting changing, puts the game's video settings into effect again.</summary>
        internal static void Tick()
        {
            int state = !Couch.Running ? 0 : !KexConfig.CouchLighter.Value ? 1 : NearDetail ? 2 : 3;
            if (state != _state)
            {
                _state = state;
                try
                {
                    UserInfo user = Main.UserInfo;
                    if (user != null && user.settings != null && user.settings.graphics != null) user.settings.graphics.OnProfileChanged(false);
                }
                catch (Exception e) { Plugin.Log.LogWarning("split screen: video settings not put into effect again: " + e.Message); }
            }
            // A map's terrain comes with the map: drawn nearer once it is there, back as it was when that ends.
            Terrain terrain = Near ? Terrain.activeTerrain : null;
            if (terrain == _nearOn) return;
            try
            {
                Terrains(terrain != null);
                _nearOn = terrain;
            }
            catch (Exception e)
            {
                _nearOn = terrain;
                Plugin.Log.LogWarning("split screen: grass and trees: " + e.Message);
            }
        }

        private sealed class TerrainWas
        {
            internal Terrain Terrain;
            internal float Detail, Density, Trees, Billboards, Basemap, Error;
        }

        private static readonly List<TerrainWas> TerrainsWere = new List<TerrainWas>();

        /// <summary>
        /// Grass drawn half as far and half as thick, trees in full only near by, the ground's far
        /// texture closer (<paramref name="near"/>), or each terrain back as the map has it.
        /// </summary>
        internal static void Terrains(bool near)
        {
            for (int i = TerrainsWere.Count - 1; i >= 0; i--)
            {
                TerrainWas w = TerrainsWere[i];
                if (w.Terrain != null)
                {
                    w.Terrain.detailObjectDistance = w.Detail;
                    w.Terrain.detailObjectDensity = w.Density;
                    w.Terrain.treeDistance = w.Trees;
                    w.Terrain.treeBillboardDistance = w.Billboards;
                    w.Terrain.basemapDistance = w.Basemap;
                    w.Terrain.heightmapPixelError = w.Error;
                }
                TerrainsWere.RemoveAt(i);
            }
            if (!near) return;
            foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(typeof(Terrain)))
            {
                var t = o as Terrain;
                if (t == null) continue;
                TerrainsWere.Add(new TerrainWas { Terrain = t, Detail = t.detailObjectDistance, Density = t.detailObjectDensity, Trees = t.treeDistance,
                                          Billboards = t.treeBillboardDistance, Basemap = t.basemapDistance, Error = t.heightmapPixelError });
                t.detailObjectDistance *= 0.5f;
                t.detailObjectDensity *= 0.5f;
                t.treeDistance *= 0.6f;
                t.treeBillboardDistance *= 0.4f;
                t.basemapDistance *= 0.5f;
                t.heightmapPixelError = Mathf.Max(t.heightmapPixelError, 8f);
            }
        }

        [HarmonyPatch(typeof(UserGraphics), "OnProfileChanged")]
        internal static class Settings
        {
            private static void Postfix()
            {
                if (Near)
                {
                    if (_lodWas < 0f) _lodWas = QualitySettings.lodBias;
                    QualitySettings.lodBias = _lodWas * NearLod;
                    // The game sets the shadow distance afresh in this same step, so halving it here never compounds.
                    QualitySettings.shadowDistance *= NearShadows;
                }
                else if (_lodWas >= 0f)
                {
                    QualitySettings.lodBias = _lodWas;
                    _lodWas = -1f;
                }
                if (!Couch.Running) return;
                if (QualitySettings.maxQueuedFrames != 1) QualitySettings.maxQueuedFrames = 1;
                if (Lighter && QualitySettings.pixelLightCount > SplitPixelLights) QualitySettings.pixelLightCount = SplitPixelLights;
            }
        }

        /// <summary>The game switches a camera's picture effects on by its settings; the heaviest stay off while split.</summary>
        [HarmonyPatch(typeof(CameraListener), "Enable")]
        internal static class Effects
        {
            private static void Postfix(GameObject obj)
            {
                if (!Lighter || obj == null) return;
                foreach (MonoBehaviour m in obj.GetComponentsInChildren<MonoBehaviour>())
                    if (m != null && m.enabled && Array.IndexOf(Heavy, m.GetType().Name) >= 0) m.enabled = false;
            }
        }
    }
}
