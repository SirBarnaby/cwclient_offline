using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Fx.Audio
{
    /// <summary>
    /// Keeps the game's grenade muffle from sticking. A grenade within 10 m puts a low-pass filter on
    /// the player's camera (which carries the game's ear) and opens it again over the next seconds,
    /// but only from the player's own update. The camera outlives the player: it is one object for
    /// the whole session, while each match makes a new player that adds a filter of its own. A muffle
    /// still closing when a match ended (or when you were killed by the blast) was left on that
    /// camera, closed, for good, and every later match heard the whole game through it. Here every
    /// low-pass on the ear that is not the current player's live grenade muffle is opened and switched
    /// off, and the live one is let go once its time is up, whoever stopped updating it.
    /// </summary>
    internal static class MuffleGuard
    {
        private static readonly AccessTools.FieldRef<ClientNetPlayer, AudioLowPassFilter> Muffle =
            AccessTools.FieldRefAccess<ClientNetPlayer, AudioLowPassFilter>("_lowpassFilter");
        private static readonly AccessTools.FieldRef<ClientNetPlayer, float> Timer =
            AccessTools.FieldRefAccess<ClientNetPlayer, float>("_contusionTimer");
        private static readonly AccessTools.FieldRef<ClientNetPlayer, float> Fade =
            AccessTools.FieldRefAccess<ClientNetPlayer, float>("_contusionFadeTime");

        private static float _next;

        /// <summary>Cleared muffles since the plugin started (for the log line and the self-test).</summary>
        internal static int Cleared { get; private set; }

        internal static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _next) return;
            _next = now + 0.5f;

            // Out of a match there is no player (the game's Peer is not even made yet in the menu, and asking for it throws).
            ClientNetPlayer me = FxHost.InMatch ? LocalPlayer() : null;
            AudioLowPassFilter live = null;
            if (me != null)
            {
                try { live = Muffle(me); }
                catch (System.Exception) { live = null; }
            }

            // The live muffle is over once the game's own ramp would have opened it fully (2200 Hz a
            // second times the fade, from 1000 Hz up to 22000 Hz), with a second to spare.
            if (live != null && live.enabled)
            {
                float fade = Mathf.Max(0.01f, Fade(me));
                float over = Timer(me) + 21000f / (2200f * fade) + 1f;
                if (now > over) Open(live, "its time was up");
            }

            if (FxHost.Ear != null) Sweep(FxHost.Ear.gameObject, live);
            AudioListener game = FxHost.FindListener();
            if (game != null && (FxHost.Ear == null || game.gameObject != FxHost.Ear.gameObject)) Sweep(game.gameObject, live);
        }

        private static ClientNetPlayer LocalPlayer()
        {
            try
            {
                return Peer.ClientGame != null ? Peer.ClientGame.LocalPlayer : null;
            }
            catch (System.NullReferenceException)
            {
                return null;
            }
        }

        /// <summary>Any closed low-pass on an ear's object other than the live grenade muffle is left over from an earlier player.</summary>
        private static void Sweep(GameObject ear, AudioLowPassFilter live)
        {
            var filters = ear.GetComponents<AudioLowPassFilter>();
            for (int i = 0; i < filters.Length; i++)
            {
                AudioLowPassFilter f = filters[i];
                if (f == null || f == live || !f.enabled) continue;
                Open(f, "left over from an earlier match");
            }
        }

        private static void Open(AudioLowPassFilter f, string why)
        {
            Cleared++;
            Plugin.Log.LogInfo("audio: grenade muffle at " + f.cutoffFrequency.ToString("F0") + " Hz on \"" + f.gameObject.name + "\" opened (" + why + ")");
            f.cutoffFrequency = 22000f;
            f.enabled = false;
        }
    }
}
