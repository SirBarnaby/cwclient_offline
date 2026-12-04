using System.Collections.Generic;
using System.Reflection;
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
                    return;
            }
            State = (EffectsOff.Count > 0 ? EffectsOff.Count + " effects off" : "effects on") + ", " + (CamerasOff.Count > 0 ? CamerasOff.Count + " cameras off" : "cameras on");
            CouchPace.Reset();
        }

        private static bool HasImageStep(MonoBehaviour m)
        {
            return m.GetType().GetMethod("OnRenderImage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null;
        }
    }
}
