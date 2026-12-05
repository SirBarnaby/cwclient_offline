using System.Collections.Generic;
using System.Reflection;
using CW.Kex.ServerCreator;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// Tests only: switches parts of this copy's drawing off and on again, so the live self-test can
    /// tell where the time of a split-screen frame goes (the picture's effects, or drawing at all).
    /// </summary>
    internal static class CouchPerfProbe
    {
        private static readonly List<Behaviour> EffectsOff = new List<Behaviour>();
        private static readonly List<Camera> CamerasOff = new List<Camera>();

        internal static string State = "all on";

        /// <summary>"effects=0", "effects=1", "cameras=0", "cameras=1".</summary>
        internal static void Apply(string command)
        {
            switch (command)
            {
                case "effects=0":
                    foreach (Camera c in Camera.allCameras)
                        foreach (MonoBehaviour m in c.GetComponents<MonoBehaviour>())
                            if (m != null && m.enabled && HasImageStep(m)) { m.enabled = false; EffectsOff.Add(m); }
                    break;
                case "effects=1":
                    foreach (Behaviour b in EffectsOff) if (b != null) b.enabled = true;
                    EffectsOff.Clear();
                    break;
                case "cameras=0":
                    foreach (Camera c in Camera.allCameras) if (c.enabled) { c.enabled = false; CamerasOff.Add(c); }
                    break;
                case "cameras=1":
                    foreach (Camera c in CamerasOff) if (c != null) c.enabled = true;
                    CamerasOff.Clear();
                    break;
                case "reset":
                    break;
                default:
                    if (!Special(command)) return;
                    break;
            }
            State = (_special.Length > 0 ? _special + ", " : string.Empty) + (EffectsOff.Count > 0 ? EffectsOff.Count + " effects off" : "effects on") + ", " + (CamerasOff.Count > 0 ? CamerasOff.Count + " cameras off" : "cameras on");
            CouchPace.Reset();
        }

        private static readonly List<Behaviour> OneOff = new List<Behaviour>();
        private static int _lights = -1;
        private static float _shadows = -1f, _lod = -1f;
        private static string _special = string.Empty;

        /// <summary>"fx:Name=0|1" one kind of picture effect; "lights=N|-1" pixel lights; "shadows=0|1"; "cap=N" frame cap (-1 none).</summary>
        private static bool Special(string command)
        {
            int eq = command.IndexOf('=');
            if (eq < 0) return false;
            string key = command.Substring(0, eq), value = command.Substring(eq + 1);
            int n;
            if (key.StartsWith("fx:"))
            {
                string type = key.Substring(3);
                if (value == "0")
                {
                    foreach (Camera c in Camera.allCameras)
                        foreach (MonoBehaviour m in c.GetComponents<MonoBehaviour>())
                            if (m != null && m.enabled && m.GetType().Name == type) { m.enabled = false; OneOff.Add(m); }
                    _special = type + " off (" + OneOff.Count + ")";
                }
                else
                {
                    foreach (Behaviour b in OneOff) if (b != null) b.enabled = true;
                    OneOff.Clear();
                    _special = string.Empty;
                }
                return true;
            }
            if (key == "lights" && int.TryParse(value, out n))
            {
                if (_lights < 0) _lights = QualitySettings.pixelLightCount;
                QualitySettings.pixelLightCount = n < 0 ? _lights : n;
                _special = "pixel lights " + QualitySettings.pixelLightCount;
                return true;
            }
            if (key == "shadows")
            {
                if (_shadows < 0f) _shadows = QualitySettings.shadowDistance;
                QualitySettings.shadowDistance = value == "0" ? 0f : _shadows;
                _special = "shadow distance " + QualitySettings.shadowDistance;
                return true;
            }
            if (key == "lighter")
            {
                // Split screen's lighter picture (CouchDetail) on or off; put into effect next frame.
                KexConfig.CouchLighter.Value = value == "1";
                _special = KexConfig.CouchLighter.Value ? string.Empty : "full picture";
                return true;
            }
            if (key == "bots")
            {
                BotsLink.Console(value == "0" ? "botstop" : "botstart");
                _special = value == "0" ? "bots held still" : string.Empty;
                return true;
            }
            if (key == "near")
            {
                CouchDetail.NearDetail = value == "1";
                _special = CouchDetail.NearDetail ? string.Empty : "lighter picture without nearer detail";
                return true;
            }
            if (key == "terrain")
            {
                CouchDetail.Terrains(value == "0");
                _special = value == "0" ? "near grass and trees" : string.Empty;
                return true;
            }
            if (key == "lod" && float.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float bias))
            {
                if (_lod < 0f) _lod = QualitySettings.lodBias;
                QualitySettings.lodBias = bias < 0f ? _lod : bias;
                _special = "detail distance " + QualitySettings.lodBias.ToString("F2");
                return true;
            }
            if (key == "models")
            {
                foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(typeof(AutoCustomLod)))
                {
                    var lod = o as AutoCustomLod;
                    if (lod == null) continue;
                    if (value == "lq") lod.ShowLQ(); else lod.Show();
                }
                _special = value == "lq" ? "simple models" : string.Empty;
                return true;
            }
            if (key == "uncapped")
            {
                Couch.Uncapped = value == "1";
                _special = Couch.Uncapped ? "uncapped" : string.Empty;
                return true;
            }
            return false;
        }

        private static bool HasImageStep(MonoBehaviour m)
        {
            return m.GetType().GetMethod("OnRenderImage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null;
        }
    }
}
