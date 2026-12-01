using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace CW.Shared
{
    /// <summary>
    /// A short silent clip of what the game draws, for the unattended self-tests: frames are read
    /// back from the finished picture at a set rate, halved in size and kept in memory while
    /// recording (so recording costs a few milliseconds a frame), then written as one raw file
    /// (24-bit RGB, rows bottom-up) with a note of its size and rate beside it. Turned into a video
    /// afterwards: <c>ffmpeg -f rawvideo -pix_fmt rgb24 -s WxH -r FPS -i x.rgb -vf vflip x.mp4</c>.
    /// </summary>
    internal static class FrameClip
    {
        /// <summary>Most frames one clip keeps (about 70 MB at 1280x720 halved).</summary>
        private const int MostFrames = 160;

        /// <summary>One line on the last clip written, or why it was not.</summary>
        internal static string Last = "no clip yet";

        /// <summary>
        /// Records <paramref name="seconds"/> at <paramref name="fps"/> into <paramref name="path"/> (".rgb"),
        /// calling <paramref name="during"/> every frame with the seconds since the start, so a test can act while it films.
        /// </summary>
        internal static IEnumerator Record(string path, float seconds, float fps, Action<float> during)
        {
            int w = Screen.width & ~1, h = Screen.height & ~1;
            int cw = w / 2, ch = h / 2;
            var frames = new byte[Mathf.Min(MostFrames, Mathf.CeilToInt(seconds * fps) + 1)][];
            int count = 0;
            Texture2D picture = null;
            string problem = null;
            float start = Time.realtimeSinceStartup, next = start;
            while (problem == null)
            {
                yield return new WaitForEndOfFrame();
                float t = Time.realtimeSinceStartup - start;
                if (during != null)
                {
                    try { during(t); }
                    catch (Exception e) { problem = "the test's step failed: " + e.GetType().Name + ": " + e.Message; break; }
                }
                if (t > seconds || count >= frames.Length) break;
                if (Time.realtimeSinceStartup < next) continue;
                next += 1f / fps;
                try
                {
                    if (picture == null) picture = new Texture2D(w, h, TextureFormat.RGB24, false);
                    picture.ReadPixels(new Rect(0f, 0f, w, h), 0, 0);
                    frames[count++] = Halve(picture.GetPixels32(), w, cw, ch);
                }
                catch (Exception e) { problem = e.GetType().Name + ": " + e.Message; }
            }
            if (picture != null) UnityEngine.Object.Destroy(picture);
            if (problem == null && count > 0)
            {
                try
                {
                    using (var f = new FileStream(path, FileMode.Create, FileAccess.Write))
                        for (int i = 0; i < count; i++) f.Write(frames[i], 0, frames[i].Length);
                    float took = Time.realtimeSinceStartup - start;
                    float rate = count / Mathf.Max(0.01f, Mathf.Min(took, seconds));
                    File.WriteAllText(Path.ChangeExtension(path, ".txt"), cw + "x" + ch + " " + rate.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)
                                                                     + " fps " + count + " frames rgb24 bottom-up\r\n");
                    Last = "clip " + Path.GetFileName(path) + ": " + count + " frames, " + cw + "x" + ch + ", " + rate.ToString("F1") + " a second";
                }
                catch (IOException e) { problem = e.Message; }
            }
            if (problem != null || count == 0) Last = "clip " + Path.GetFileName(path) + " not saved (" + (problem ?? "no frames") + ")";
        }

        /// <summary>Every 2x2 block averaged into one pixel.</summary>
        private static byte[] Halve(Color32[] px, int w, int cw, int ch)
        {
            var o = new byte[cw * ch * 3];
            int k = 0;
            for (int y = 0; y < ch; y++)
            {
                int row = y * 2 * w;
                for (int x = 0; x < cw; x++)
                {
                    int a = row + x * 2, b = a + w;
                    Color32 p = px[a], q = px[a + 1], r = px[b], s = px[b + 1];
                    o[k++] = (byte)((p.r + q.r + r.r + s.r) >> 2);
                    o[k++] = (byte)((p.g + q.g + r.g + s.g) >> 2);
                    o[k++] = (byte)((p.b + q.b + r.b + s.b) >> 2);
                }
            }
            return o;
        }
    }
}
