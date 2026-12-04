using System;
using System.Reflection;
using HarmonyLib;

namespace CW.Kex.ServerCreator
{
    /// <summary>
    /// Hands the create game window's bot choices to CW.Bots once the hosted match is loaded.
    /// Talks to CW.Bots.BotsApi by name, so either plugin works without the other;
    /// falls back to the console commands an older CW.Bots understands.
    /// </summary>
    internal static class BotsLink
    {
        private static bool _pending;
        private static int _count, _difficulty;
        private static bool _mixed, _chat, _antics;
        private static string _accounts = "mixed";
        private static Type _api;
        private static bool _apiResolved;

        internal static void Queue(int count, int difficulty, bool mixed, bool chat, bool antics, string accounts)
        {
            _accounts = string.IsNullOrEmpty(accounts) ? "mixed" : accounts;
            _count = count;
            _difficulty = difficulty;
            _mixed = mixed;
            _chat = chat;
            _antics = antics;
            _pending = true;
        }

        internal static void Cancel() { _pending = false; }

        internal static void Tick()
        {
            if (!_pending) return;
            try
            {
                if (!Main.IsGameLoaded || !Peer.IsHost || Peer.ServerGame == null) return;
                if (Peer.ClientGame == null || Peer.ClientGame.LocalPlayer == null) return;
            }
            catch { return; }
            _pending = false;
            Apply();
        }

        private static Type Api
        {
            get
            {
                if (!_apiResolved)
                {
                    _apiResolved = true;
                    _api = AccessTools.TypeByName("CW.Bots.BotsApi");
                }
                return _api;
            }
        }

        /// <summary>The CW.Bots plugin is installed.</summary>
        internal static bool Available { get { return Api != null; } }

        private static void Apply()
        {
            var api = Api;
            if (api != null)
            {
                try
                {
                    Set(api, "Count", _count);
                    Set(api, "Difficulty", _difficulty);
                    Set(api, "Mixed", _mixed);
                    Set(api, "Chat", _chat);
                    Set(api, "Antics", _antics);
                    Set(api, "GameLevel", _accounts); // CW.Bots 3.0; older builds have no such setting and skip it
                    var apply = AccessTools.Method(api, "Apply");
                    if (apply != null) apply.Invoke(null, null);
                    Plugin.Log.LogInfo("bots: " + _count + " x " + Text.DifficultyName(_difficulty) + (_mixed ? " mixed" : string.Empty) + " via BotsApi");
                    return;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning("BotsApi failed, using console: " + e.Message);
                }
            }
            Console("botskill " + _difficulty);
            Console(_count > 0 ? "bots " + _count : "bots off");
            Plugin.Log.LogInfo("bots: " + _count + " x skill " + _difficulty + " via console");
        }

        // Split screen sets a couple of these every frame: the lookups are kept.
        private static readonly System.Collections.Generic.Dictionary<string, System.Reflection.PropertyInfo> Props =
            new System.Collections.Generic.Dictionary<string, System.Reflection.PropertyInfo>();

        private static void Set(Type api, string name, object value)
        {
            System.Reflection.PropertyInfo prop;
            if (!Props.TryGetValue(name, out prop)) Props[name] = prop = AccessTools.Property(api, name);
            if (prop != null && prop.CanWrite)
            {
                prop.SetValue(null, value, null);
                return;
            }
            var field = AccessTools.Field(api, name);
            if (field != null) field.SetValue(null, value);
        }

        /// <summary>CW.Bots is installed.</summary>
        internal static bool HasBots { get { return Api != null; } }

        /// <summary>A CW.Bots setting read by name; <paramref name="fallback"/> without CW.Bots or the setting.</summary>
        internal static T Get<T>(string name, T fallback)
        {
            try
            {
                Type api = Api;
                if (api == null) return fallback;
                var prop = AccessTools.Property(api, name);
                object v = prop != null && prop.CanRead ? prop.GetValue(null, null) : null;
                return v is T ? (T)v : fallback;
            }
            catch (Exception) { return fallback; }
        }

        /// <summary>Sets a CW.Bots setting that applies at once (split-screen and the like).</summary>
        internal static void SetNow(string name, object value)
        {
            try
            {
                Type api = Api;
                if (api != null) Set(api, name, value);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("CW.Bots setting " + name + ": " + e.Message);
            }
        }

        /// <summary>Calls a CW.Bots method by name; false without CW.Bots or the method (an older CW.Bots).</summary>
        internal static bool Call(string name, params object[] args)
        {
            try
            {
                Type api = Api;
                var method = api == null ? null : AccessTools.Method(api, name);
                if (method == null) return false;
                method.Invoke(null, args);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("CW.Bots " + name + ": " + (e.InnerException ?? e).Message);
                return false;
            }
        }

        /// <summary>A number CW.Bots answers by name, such as one player's control setting.</summary>
        internal static float Ask(string name, float fallback, params object[] args)
        {
            try
            {
                Type api = Api;
                var method = api == null ? null : AccessTools.Method(api, name);
                object v = method == null ? null : method.Invoke(null, args);
                return v is float ? (float)v : fallback;
            }
            catch (Exception) { return fallback; }
        }

        /// <summary>A text CW.Bots answers by name, such as a set of keys.</summary>
        internal static string AskText(string name, string fallback, params object[] args)
        {
            try
            {
                Type api = Api;
                var method = api == null ? null : AccessTools.Method(api, name);
                return (method == null ? null : method.Invoke(null, args) as string) ?? fallback;
            }
            catch (Exception) { return fallback; }
        }

        internal static void Console(string line)
        {
            try
            {
                var console = SingletoneForm<global::Console>.Instance;
                if (console != null) console.ParseLine(line);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("console '" + line + "': " + e.Message);
            }
        }
    }
}
