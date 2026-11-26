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

        private static void Set(Type api, string name, object value)
        {
            var prop = AccessTools.Property(api, name);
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
