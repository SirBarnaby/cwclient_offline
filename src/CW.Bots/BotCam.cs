using System.Collections;
using System.IO;
using System.Text;
using BepInEx;
using CW.Shared;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// 'botcam [seconds]': films a bot from behind and above for a few seconds, for checking how the
    /// bots move without anyone at the keyboard. The bot most worth watching is taken (one in a fight,
    /// else one on the move), and the next one when it dies. A camera of its own draws over the
    /// player's view meanwhile; the clip goes to BepInEx\kex-selftest\clip-bots-N.rgb (see
    /// <see cref="FrameClip"/>), with a line a second of what the bot was doing in clip-bots-N.captions.txt.
    /// </summary>
    internal static class BotCam
    {
        private static int _clips;
        private static bool _busy;

        internal static void Start(BotDirector dir, string[] args)
        {
            if (_busy) { Refl.Print("botcam: already filming"); return; }
            float seconds = 8f;
            if (args.Length > 0) float.TryParse(args[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out seconds);
            seconds = Mathf.Clamp(seconds, 1f, 12f);
            string folder = Path.Combine(Paths.BepInExRootPath, "kex-selftest");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "clip-bots-" + (++_clips) + ".rgb");
            dir.StartCoroutine(Film(dir, path, seconds));
        }

        private static IEnumerator Film(BotDirector dir, string path, float seconds)
        {
            _busy = true;
            bool debug = dir.ShowDebug;
            dir.ShowDebug = false;
            Camera main = Camera.main;
            var rig = new GameObject("CW.Bots bot camera");
            var cam = rig.AddComponent<Camera>();
            cam.depth = (main != null ? main.depth : 0f) + 50f;
            cam.fieldOfView = 72f;
            cam.nearClipPlane = 0.08f;
            cam.farClipPlane = main != null ? main.farClipPlane : 1500f;
            cam.cullingMask = main != null ? main.cullingMask : ~0;
            cam.clearFlags = CameraClearFlags.Skybox;
            var captions = new StringBuilder();
            BotAgent who = null;
            float nextCaption = 0f;
            bool placed = false;
            System.Action follow = () =>
            {
                if (who == null || !who.Alive || !who.Spawned) { who = Pick(dir); placed = false; }
                if (who == null) return;
                Vector3 ahead = Quaternion.Euler(0f, who.Yaw, 0f) * Vector3.forward;
                Vector3 head = who.Position + Vector3.up * 1.6f;
                Vector3 want = head - ahead * 4.2f + Vector3.up * 1.4f;
                RaycastHit hit;
                Vector3 back = want - head;
                if (Physics.Raycast(head, back.normalized, out hit, back.magnitude, dir.Mask)) want = hit.point - back.normalized * 0.3f;
                rig.transform.position = placed ? Vector3.Lerp(rig.transform.position, want, 0.2f) : want;
                rig.transform.rotation = Quaternion.LookRotation(head + ahead * 6f - Vector3.up * 0.6f - rig.transform.position, Vector3.up);
                placed = true;
            };
            // Placed a frame before the first picture, so the clip does not open on wherever the camera was made.
            follow();
            yield return null;
            // Unity 4 does not run an IEnumerator yielded straight from a coroutine (it waits a frame and
            // moves on): the recording must be a coroutine of its own.
            yield return dir.StartCoroutine(FrameClip.Record(path, seconds, 20f, t =>
            {
                follow();
                if (who == null) return;
                if (t >= nextCaption)
                {
                    nextCaption += 1f;
                    captions.Append(t.ToString("F0")).Append(" s  ").Append(who.Brain != null ? who.Brain.Name : "?").Append(": ").Append(who.StateDetail())
                            .Append(who.OpenNow ? " [open ground]" : string.Empty).Append("\r\n");
                }
            }));
            Object.Destroy(rig);
            dir.ShowDebug = debug;
            try { File.WriteAllText(Path.ChangeExtension(path, ".captions.txt"), captions.ToString()); }
            catch (IOException) { /* the clip itself is what matters */ }
            Refl.Print("botcam: " + FrameClip.Last);
            _busy = false;
        }

        /// <summary>A bot in a fight if there is one, else one on the move; never a split-screen seat.</summary>
        private static BotAgent Pick(BotDirector dir)
        {
            BotAgent best = null;
            float bestScore = -1f;
            foreach (var a in dir.Agents)
            {
                if (!a.Alive || !a.Spawned || a.Seat != 0 || a.Brain == null) continue;
                float score = (a.Eyes.Noticed ? 3f : 0f) + (a.Eyes.HasMemory(5f) ? 1f : 0f) + Random.value;
                if (score > bestScore) { bestScore = score; best = a; }
            }
            return best;
        }
    }
}
