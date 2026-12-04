using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CW.Kex.Couch
{
    /// <summary>
    /// What the copies of the game on one screen tell each other, as small text files in
    /// BepInEx\config\couch: player one's game writes host.txt (who plays with what, where on the
    /// screen, the match to join, when to close), each other copy writes seat&lt;N&gt;.txt (how far
    /// it is). A file is written whole to a side file and then copied over, and ends with a line
    /// "end=1", so a reader never acts on half a file.
    /// </summary>
    internal sealed class CouchLink
    {
        internal static string Folder
        {
            get { return Path.Combine(BepInEx.Paths.ConfigPath, "couch"); }
        }

        internal static string HostFile { get { return Path.Combine(Folder, "host.txt"); } }

        internal static string SeatFile(int seat) { return Path.Combine(Folder, "seat" + seat + ".txt"); }

        private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);

        internal string this[string key]
        {
            get { string v; return _values.TryGetValue(key, out v) ? v : string.Empty; }
            set { _values[key] = value ?? string.Empty; }
        }

        internal int Int(string key, int fallback)
        {
            int v;
            return int.TryParse(this[key], out v) ? v : fallback;
        }

        internal long Long(string key, long fallback)
        {
            long v;
            return long.TryParse(this[key], out v) ? v : fallback;
        }

        internal float Float(string key, float fallback)
        {
            float v;
            return float.TryParse(this[key], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        internal void Set(string key, int value) { this[key] = value.ToString(System.Globalization.CultureInfo.InvariantCulture); }

        internal void Set(string key, long value) { this[key] = value.ToString(System.Globalization.CultureInfo.InvariantCulture); }

        internal void Set(string key, float value) { this[key] = value.ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture); }

        internal static CouchLink Read(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                string text;
                using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(s, Encoding.UTF8))
                    text = r.ReadToEnd();
                var link = new CouchLink();
                bool ended = false;
                foreach (string raw in text.Split('\n'))
                {
                    string line = raw.TrimEnd('\r');
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq), value = line.Substring(eq + 1);
                    if (key == "end") { ended = true; continue; }
                    link._values[key] = value;
                }
                return ended ? link : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        internal bool Write(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var sb = new StringBuilder();
                foreach (KeyValuePair<string, string> kv in _values)
                    sb.Append(kv.Key).Append('=').Append(kv.Value.Replace('\n', ' ').Replace('\r', ' ')).Append('\n');
                sb.Append("end=1\n");
                string side = path + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";
                File.WriteAllText(side, sb.ToString(), new UTF8Encoding(false));
                File.Copy(side, path, true);
                File.Delete(side);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static void Delete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (IOException) { /* in use: the next start overwrites it */ }
            catch (UnauthorizedAccessException) { }
        }
    }
}
