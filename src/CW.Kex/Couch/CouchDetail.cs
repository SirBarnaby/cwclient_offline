using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// While the screen is split, every copy of the game draws on the same graphics chip, so each
    /// player's picture is drawn a little lighter, the way a console game's split screen is: the
    /// heaviest picture effects off and fewer lights drawn per pixel (the PLAYERS page can keep the
    /// full picture). The game also queues at most one frame ahead, so a busy chip never adds frames
    /// of delay between a player's mouse and the screen. All of it goes through the game's own
    /// video settings step, so the player's saved settings are never changed and come back as they
    /// were when split screen ends.
    /// </summary>
    internal static class CouchDetail
    {
        /// <summary>Lights drawn per pixel while split (the game's "very low" has 2; its highest 8).</summary>
        private const int SplitPixelLights = 2;

        /// <summary>The picture effects left off while split: each is several passes over the whole picture.</summary>
        private static readonly string[] Heavy = { "SunShafts", "BloomAndLensFlares", "AntialiasingAsPostEffect" };

        /// <summary>0 not split, 1 split with the full picture, 2 split with the lighter picture.</summary>
        private static int _state;

        /// <summary>The lighter picture is on in this copy now.</summary>
        internal static bool Lighter { get { return Couch.Running && KexConfig.CouchLighter.Value; } }

        /// <summary>Every frame: split screen starting or ending, or the setting changing, puts the game's video settings into effect again.</summary>
        internal static void Tick()
        {
            int state = !Couch.Running ? 0 : KexConfig.CouchLighter.Value ? 2 : 1;
            if (state == _state) return;
            _state = state;
            try
            {
                UserInfo user = Main.UserInfo;
                if (user != null && user.settings != null && user.settings.graphics != null) user.settings.graphics.OnProfileChanged(false);
            }
            catch (Exception e) { Plugin.Log.LogWarning("split screen: video settings not put into effect again: " + e.Message); }
        }

        private sealed class TerrainWas
        {
            internal Terrain Terrain;
            internal float Detail, Density, Trees, Billboards, Basemap, Error;
        }

        private static readonly List<TerrainWas> Near = new List<TerrainWas>();

        /// <summary>
        /// Grass drawn half as far and half as thick, trees in full only near by, the ground's far
        /// texture closer (<paramref name="near"/>), or each terrain back as the map has it.
        /// </summary>
        internal static void Terrains(bool near)
        {
            for (int i = Near.Count - 1; i >= 0; i--)
            {
                TerrainWas w = Near[i];
                if (w.Terrain != null)
                {
                    w.Terrain.detailObjectDistance = w.Detail;
                    w.Terrain.detailObjectDensity = w.Density;
                    w.Terrain.treeDistance = w.Trees;
                    w.Terrain.treeBillboardDistance = w.Billboards;
                    w.Terrain.basemapDistance = w.Basemap;
                    w.Terrain.heightmapPixelError = w.Error;
                }
                Near.RemoveAt(i);
            }
            if (!near) return;
            foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(typeof(Terrain)))
            {
                var t = o as Terrain;
                if (t == null) continue;
                Near.Add(new TerrainWas { Terrain = t, Detail = t.detailObjectDistance, Density = t.detailObjectDensity, Trees = t.treeDistance,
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
