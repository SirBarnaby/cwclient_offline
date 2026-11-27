using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Fx.Dx11
{
    /// <summary>
    /// The game's own shaders were built for Direct3D 9 only. Started on Direct3D 11 the engine
    /// finds no program for them and draws with its plain fallbacks instead: no bump or shine on the
    /// world, white patches on soldiers and weapons, bloom, anti-aliasing and colour correction off.
    ///
    /// CW Kex ships a Direct3D 11 version of every one of those shaders (tools/d3d11 translates the
    /// Direct3D 9 programs the game already has, instruction for instruction). On Direct3D 11 this
    /// class loads them and hands them to whatever uses the originals: materials from the game's
    /// bundles, materials made in code, and the post effects. On Direct3D 9 it does nothing at all.
    /// </summary>
    internal static class ShaderPack
    {
        private sealed class Variant
        {
            internal string Name, File;
            internal bool HasFallback, Forced;
            internal int Bundles;
            internal string[] Props;
            internal string[] Needs;
            internal Shader Made;
            internal bool Tried;
        }

        /// <summary>The game runs on Direct3D 11 and the pack is in place.</summary>
        internal static bool Active { get; private set; }

        internal static int VariantsMade { get; private set; }
        internal static int MaterialsSwapped { get; private set; }
        internal static int ShadersSwapped { get; private set; }
        internal static float WorstScanMs { get; private set; }

        /// <summary>The slowest pass that found nothing to hand over (the steady cost while playing), and how many passes ran.</summary>
        internal static float WorstIdleScanMs { get; private set; }
        internal static int Scans { get; private set; }
        private static float _scanMsTotal;

        /// <summary>Pack shaders the engine refused; empty when all is well.</summary>
        internal static readonly List<string> Refused = new List<string>();

        internal static bool OnDirect3D11
        {
            get
            {
                string v = SystemInfo.graphicsDeviceVersion;
                return v != null && v.StartsWith("Direct3D 11", StringComparison.Ordinal);
            }
        }

        private static readonly Dictionary<string, List<Variant>> Pack = new Dictionary<string, List<Variant>>();
        private static readonly Dictionary<string, List<Variant>> Native = new Dictionary<string, List<Variant>>();

        /// <summary>The game's own Direct3D 11 shaders that a pack shader names as a dependency (terrain layers five and up).</summary>
        private static readonly Dictionary<string, Variant> Helpers = new Dictionary<string, Variant>();
        private static readonly Dictionary<int, Shader> Map = new Dictionary<int, Shader>();
        private static readonly HashSet<int> Ours = new HashSet<int>();
        private static readonly List<Material> Keep = new List<Material>();
        private static readonly Dictionary<Type, FieldInfo[]> ShaderFields = new Dictionary<Type, FieldInfo[]>();
        private static readonly List<Variant> WarmQueue = new List<Variant>();
        private static string _dir;
        private static bool _busy;
        private static float _nextScan;
        private static float _busyUntil;
        private static int _warmAt;

        /// <summary>
        /// Test switches on the command line: -kexpack=off, nohooks (no script hooks), noctor (no material hook)
        /// or noscan; -kexfog=off leaves fog out of the pack's programs.
        /// </summary>
        private static string _switch = string.Empty;

        internal static void Init(Harmony harmony)
        {
            if (!OnDirect3D11) return;
            foreach (string a in Environment.GetCommandLineArgs())
            {
                if (a.StartsWith("-kexpack=", StringComparison.OrdinalIgnoreCase)) _switch = a.Substring(9).ToLowerInvariant();
                if (a.Equals("-kexfog=off", StringComparison.OrdinalIgnoreCase)) _fogOff = true;
            }
            if (_switch == "off")
            {
                Plugin.Log.LogInfo("Direct3D 11: shader pack switched off on the command line");
                return;
            }
            _dir = Path.Combine(Path.Combine(Path.GetDirectoryName(typeof(ShaderPack).Assembly.Location), "CWKex"), "d3d11");
            string index = Path.Combine(_dir, "index.tsv");
            if (!File.Exists(index))
            {
                Plugin.Log.LogWarning("Direct3D 11: the shader pack is missing (" + index + "); the game's own shaders stay on their fallbacks");
                return;
            }
            foreach (string line in File.ReadAllLines(index))
            {
                string[] f = line.Split('\t');
                if (f.Length < 6) continue;
                var v = new Variant { Name = f[0], File = f[1], HasFallback = f[2] == "1" };
                int.TryParse(f[3], out v.Bundles);
                v.Props = f[5].Length == 0 ? new string[0] : f[5].Split(',');
                v.Needs = f.Length > 6 && f[6].Length > 0 ? f[6].Split('|') : new string[0];
                if (v.File.StartsWith("+", StringComparison.Ordinal))
                {
                    v.File = v.File.Substring(1);
                    Helpers[v.Name] = v;
                    continue;
                }
                if (v.File.StartsWith("!", StringComparison.Ordinal))
                {
                    v.File = v.File.Substring(1);
                    v.Forced = true;
                }
                Dictionary<string, List<Variant>> into = v.File == "-" ? Native : Pack;
                List<Variant> list;
                if (!into.TryGetValue(v.Name, out list)) into[v.Name] = list = new List<Variant>();
                list.Add(v);
                if (v.File != "-") WarmQueue.Add(v);
            }
            WarmQueue.Sort(delegate(Variant a, Variant b) { return b.Bundles.CompareTo(a.Bundles); });
            Active = true;
            Patch(harmony);
            Plugin.Log.LogInfo("Direct3D 11: shader pack with " + WarmQueue.Count + " shaders");
        }

        // ---------------------------------------------------------------- hooks

        private static void Patch(Harmony harmony)
        {
            var ctorFix = new HarmonyMethod(typeof(ShaderPack).GetMethod("FirstArgument", BindingFlags.Static | BindingFlags.NonPublic));
            var fieldFix = new HarmonyMethod(typeof(ShaderPack).GetMethod("FixFields", BindingFlags.Static | BindingFlags.NonPublic));
            if (_switch != string.Empty) Plugin.Log.LogInfo("Direct3D 11: test switch -kexpack=" + _switch);
            if (_switch != "noctor")
                Try("materials made in code", delegate
                {
                    harmony.Patch(typeof(Material).GetConstructor(new[] { typeof(Shader) }), ctorFix);
                });
            if (_switch == "nohooks") return;
            Type effects = AccessTools.TypeByName("PostEffectsBase");
            if (effects != null)
            {
                foreach (string name in new[] { "CheckShaderAndCreateMaterial", "CreateMaterial" })
                {
                    MethodInfo m = effects.GetMethod(name, new[] { typeof(Shader), typeof(Material) });
                    if (m == null) continue;
                    Try("post effects (" + name + ")", delegate { harmony.Patch(m, ctorFix); });
                }
            }

            // Scripts that keep a shader in a field and ask it "are you supported?" when they start.
            int hooked = 0;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                string an = a.GetName().Name;
                if (!an.StartsWith("Assembly-", StringComparison.Ordinal)) continue;
                Type[] types;
                try { types = a.GetTypes(); }
                catch (ReflectionTypeLoadException e) { types = e.Types; }
                foreach (Type t in types)
                {
                    if (t == null || t.IsAbstract && t.IsSealed || !typeof(MonoBehaviour).IsAssignableFrom(t) || t.ContainsGenericParameters) continue;
                    if (FieldsOf(t).Length == 0) continue;
                    foreach (string name in new[] { "Awake", "Start", "OnEnable" })
                    {
                        MethodInfo m = t.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                        if (m == null || m.IsAbstract) continue;
                        try
                        {
                            harmony.Patch(m, fieldFix);
                            hooked++;
                        }
                        catch (Exception e)
                        {
                            Plugin.Log.LogWarning("Direct3D 11: " + t.Name + "." + name + " not hooked: " + e.Message);
                        }
                    }
                }
            }
            Plugin.Log.LogInfo("Direct3D 11: " + hooked + " script start methods hand over their shaders");
        }

        private static void Try(string what, Action patch)
        {
            try { patch(); }
            catch (Exception e)
            {
                Plugin.FailedPatches++;
                Plugin.Log.LogError("Direct3D 11: hook for " + what + " failed: " + e);
            }
        }

        private static void FirstArgument(ref Shader __0)
        {
            if (!Active || _busy || __0 == null) return;
            Shader r = For(__0);
            if (r != null) __0 = r;
        }

        private static void FixFields(object __instance)
        {
            if (!Active || __instance == null) return;
            try
            {
                foreach (FieldInfo f in FieldsOf(__instance.GetType()))
                {
                    if (f.FieldType == typeof(Shader))
                    {
                        var s = f.GetValue(__instance) as Shader;
                        if (s == null) continue;
                        Shader r = For(s);
                        if (r != null) f.SetValue(__instance, r);
                    }
                    else
                    {
                        var list = f.GetValue(__instance) as Shader[];
                        if (list == null) continue;
                        for (int i = 0; i < list.Length; i++)
                        {
                            if (list[i] == null) continue;
                            Shader r = For(list[i]);
                            if (r != null) list[i] = r;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Direct3D 11: shaders of " + __instance.GetType().Name + " not handed over: " + e.Message);
            }
        }

        private static FieldInfo[] FieldsOf(Type type)
        {
            FieldInfo[] found;
            if (ShaderFields.TryGetValue(type, out found)) return found;
            var list = new List<FieldInfo>();
            for (Type t = type; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
                foreach (FieldInfo f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (f.FieldType == typeof(Shader) || f.FieldType == typeof(Shader[])) list.Add(f);
            return ShaderFields[type] = list.ToArray();
        }

        // ---------------------------------------------------------------- the swap

        /// <summary>For the self-test: the shader is one the pack made.</summary>
        internal static bool IsOurs(Shader s) { return s != null && Ours.Contains(s.GetInstanceID()); }

        /// <summary>For the self-test: how many materials draw with the pack's build of the named shader, and how many with the game's own.</summary>
        internal static void InUse(string name, out int pack, out int game)
        {
            pack = 0;
            game = 0;
            foreach (UnityEngine.Object o in Resources.FindObjectsOfTypeAll(typeof(Material)))
            {
                var m = o as Material;
                if (m == null || m.shader == null || m.shader.name != name) continue;
                if (Ours.Contains(m.shader.GetInstanceID())) pack++; else game++;
            }
        }

        /// <summary>The Direct3D 11 shader to use in place of <paramref name="original"/>, or null to leave it.</summary>
        internal static Shader For(Shader original)
        {
            int id = original.GetInstanceID();
            Shader made;
            if (Map.TryGetValue(id, out made)) return made;
            if (Ours.Contains(id)) return Map[id] = null;
            made = null;
            List<Variant> pack;
            if (Pack.TryGetValue(original.name, out pack))
            {
                Variant v = Choose(original, pack);
                if (v != null) made = Make(v);
                if (made != null) ShadersSwapped++;
            }
            return Map[id] = made;
        }

        private static Variant Choose(Shader original, List<Variant> pack)
        {
            // The pack's build is wanted even though the game's own runs on Direct3D 11.
            foreach (Variant v in pack) if (v.Forced) return v;
            List<Variant> native;
            Native.TryGetValue(original.name, out native);
            bool supported = original.isSupported;
            if (supported)
            {
                // A shader without a fallback only says "supported" when it has Direct3D 11 programs
                // of its own: the engine's built-in one of the same name, or a newer build from
                // another bundle. Those are left alone.
                bool anyFallback = false;
                foreach (Variant v in pack) anyFallback |= v.HasFallback;
                if (!anyFallback) return null;
            }
            if (pack.Count == 1 && (native == null || !supported)) return pack[0];

            Material probe = null;
            _busy = true;
            try { probe = new Material(original); }
            catch (Exception) { /* chosen by spread below */ }
            finally { _busy = false; }
            Variant best = null;
            int bestScore = -1;
            bool bestNative = false;
            for (int pass = 0; pass < 2; pass++)
            {
                List<Variant> list = pass == 0 ? pack : native;
                if (list == null || pass == 1 && !supported) continue;
                foreach (Variant v in list)
                {
                    int score = Mathf.Min(v.Bundles, 900);
                    if (probe != null)
                    {
                        bool all = true;
                        foreach (string p in v.Props) if (!probe.HasProperty(p)) { all = false; break; }
                        if (!all) continue;
                        score += v.Props.Length * 1000;
                    }
                    if (score > bestScore || score == bestScore && bestNative && pass == 0)
                    {
                        best = v;
                        bestScore = score;
                        bestNative = pass == 1;
                    }
                }
            }
            if (probe != null) UnityEngine.Object.Destroy(probe);
            if (best == null) return pack[0];
            return bestNative ? null : best;
        }

        private static Shader Make(Variant v)
        {
            if (v.Tried) return v.Made;
            v.Tried = true;
            // A shader this one names as a dependency has to exist before it is made.
            foreach (string need in v.Needs)
            {
                List<Variant> list;
                Variant helper;
                if (Pack.TryGetValue(need, out list)) Make(list[0]);
                else if (Helpers.TryGetValue(need, out helper)) Make(helper);
            }
            try
            {
                string text = File.ReadAllText(Path.Combine(_dir, v.File));
#pragma warning disable 618 // a material from shader text is how Unity 4 takes a shader at run time
                var holder = new Material(text);
#pragma warning restore 618
                holder.hideFlags = HideFlags.HideAndDontSave;
                Shader s = holder.shader;
                if (s == null) throw new InvalidOperationException("the engine made no shader from it");
                s.hideFlags = HideFlags.HideAndDontSave;
                Keep.Add(holder);
                Ours.Add(s.GetInstanceID());
                if (!s.isSupported)
                {
                    Refused.Add(v.Name);
                    Plugin.Log.LogWarning("Direct3D 11: the engine does not accept the pack's \"" + v.Name + "\" (" + v.File + ")");
                    return null;
                }
                v.Made = s;
                VariantsMade++;
            }
            catch (Exception e)
            {
                Refused.Add(v.Name);
                Plugin.Log.LogWarning("Direct3D 11: \"" + v.Name + "\" (" + v.File + ") did not load: " + e.Message);
            }
            return v.Made;
        }

        /// <summary>Every material in memory that still draws with an original gets the Direct3D 11 shader.</summary>
        internal static void Scan()
        {
            if (!Active || _switch == "noscan") return;
            float start = Time.realtimeSinceStartup;
            int before = MaterialsSwapped + VariantsMade;
            try
            {
                UnityEngine.Object[] all = Resources.FindObjectsOfTypeAll(typeof(Material));
                for (int i = 0; i < all.Length; i++)
                {
                    var m = all[i] as Material;
                    if (m == null) continue;
                    Shader s = m.shader;
                    if (s == null) continue;
                    Shader r = For(s);
                    if (r == null) continue;
                    int queue = m.renderQueue;
                    m.shader = r;
                    if (m.renderQueue != queue) m.renderQueue = queue;
                    MaterialsSwapped++;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Direct3D 11: material pass failed: " + e.Message);
            }
            float ms = (Time.realtimeSinceStartup - start) * 1000f;
            if (ms > WorstScanMs) WorstScanMs = ms;
            if (MaterialsSwapped + VariantsMade == before)
            {
                if (ms > WorstIdleScanMs) WorstIdleScanMs = ms;
            }
            else _busyUntil = Time.realtimeSinceStartup + 15f;
            Scans++;
            _scanMsTotal += ms;
        }

        /// <summary>
        /// A level has just loaded and the loading screen is still up: the rest of the pack is made
        /// now, so that no shader is built while playing, and the level's materials are handed over.
        /// </summary>
        internal static void LevelLoaded()
        {
            if (!Active) return;
            if (MatchComing()) FinishWarm();
            _busyUntil = Time.realtimeSinceStartup + 15f;
            Scan();
        }

        /// <summary>A match is being hosted or joined: the loading screen is up or about to be.</summary>
        private static bool MatchComing()
        {
            try { return Peer.Info != null; }
            catch (Exception) { return false; }
        }

        private static void FinishWarm()
        {
            if (_warmAt >= WarmQueue.Count) return;
            float start = Time.realtimeSinceStartup;
            int had = VariantsMade;
            while (_warmAt < WarmQueue.Count) Make(WarmQueue[_warmAt++]);
            Plugin.Log.LogInfo("Direct3D 11: " + (VariantsMade - had) + " pack shaders finished behind the loading screen in "
                               + ((Time.realtimeSinceStartup - start) * 1000f).ToString("F0") + " ms; " + VariantsMade + " of " + WarmQueue.Count + " loaded"
                               + (Refused.Count > 0 ? ", " + Refused.Count + " refused" : string.Empty));
        }

        /// <summary>True when a shader the engine made from text can afterwards be found by its name (decides how dependencies resolve).</summary>
        internal static string NameLookup()
        {
            foreach (Variant v in WarmQueue)
            {
                if (v.Made == null || Native.ContainsKey(v.Name)) continue;
                Shader found = Shader.Find(v.Name);
                return "\"" + v.Name + "\" by name: " + (found == null ? "not found" : found == v.Made ? "the pack's" : "another one");
            }
            return "no pack shader to look up";
        }

        /// <summary>Loads the pack a shader a frame while the menu is up, then keeps new materials in step.</summary>
        internal static void Tick()
        {
            if (!Active) return;
            if (_warmAt < WarmQueue.Count)
            {
                if (MatchComing()) FinishWarm();
                float until = Time.realtimeSinceStartup + 0.012f;
                bool any = _warmAt < WarmQueue.Count;
                while (_warmAt < WarmQueue.Count && Time.realtimeSinceStartup < until) Make(WarmQueue[_warmAt++]);
                if (any && _warmAt == WarmQueue.Count)
                    Plugin.Log.LogInfo("Direct3D 11: " + VariantsMade + " of " + WarmQueue.Count + " pack shaders loaded" + (Refused.Count > 0 ? ", " + Refused.Count + " refused" : string.Empty));
            }
            if (Time.realtimeSinceStartup < _nextScan) return;
            // Often while things are still arriving (a level, a new gun, a joining player), seldom otherwise.
            _nextScan = Time.realtimeSinceStartup + (Time.realtimeSinceStartup < _busyUntil ? 0.5f : 2f);
            Scan();
        }

        private static bool _fogOff;

        /// <summary>For the self-test's cost probe: the pack's programs draw without fog while this is set.</summary>
        internal static bool FogOffForTest;
        private static Vector4 _fogParams = new Vector4(-1f, 0f, 0f, 0f);
        private static Color _fogColor;

        /// <summary>
        /// The scene's fog for the pack's programs, which work fog out themselves (their passes say
        /// "Fog { Mode Off }"): colour in _KexFogColor and, in _KexFogParams, x and y the exponential
        /// and squared-exponential densities in powers of two, z and w the linear slope and offset.
        /// All zeros is no fog. Runs after every Update, so it sees the weather's values for this frame.
        /// </summary>
        internal static void Fog()
        {
            if (!Active) return;
            Vector4 p = Vector4.zero;
            if (RenderSettings.fog && !_fogOff && !FogOffForTest)
            {
                switch (RenderSettings.fogMode)
                {
                    case FogMode.Exponential: p.x = RenderSettings.fogDensity / 0.6931472f; break;
                    case FogMode.ExponentialSquared: p.y = RenderSettings.fogDensity / 0.8325546f; break;
                    default:
                        float range = RenderSettings.fogEndDistance - RenderSettings.fogStartDistance;
                        if (Mathf.Abs(range) > 0.0001f)
                        {
                            p.z = -1f / range;
                            p.w = RenderSettings.fogEndDistance / range - 1f;
                        }
                        break;
                }
            }
            Color c = RenderSettings.fogColor;
            if (p == _fogParams && c == _fogColor) return;
            _fogParams = p;
            _fogColor = c;
            Shader.SetGlobalVector("_KexFogParams", p);
            Shader.SetGlobalColor("_KexFogColor", c);
        }

        internal static string Describe()
        {
            return VariantsMade + " pack shaders loaded, " + ShadersSwapped + " game shaders and " + MaterialsSwapped + " materials handed over, " + Scans + " material passes averaging "
                 + (Scans > 0 ? _scanMsTotal / Scans : 0f).ToString("F2") + " ms (slowest " + WorstScanMs.ToString("F1") + " ms, slowest with nothing to do "
                 + WorstIdleScanMs.ToString("F1") + " ms), " + NameLookup() + (Refused.Count > 0 ? ", refused: " + string.Join(", ", Refused.ToArray()) : string.Empty);
        }
    }
}
