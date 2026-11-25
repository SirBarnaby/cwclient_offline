using System;
using UnityEngine;

namespace CW.Kex.Fx
{
    /// <summary>
    /// The one door between the game and the effects in this folder (reverb, weather, HDR, debris).
    /// Nothing under Fx touches a game type: the rest of the plugin tells this class what the game is
    /// doing (in a match or not, a shot, a hit, an explosion) and the effects work from the engine
    /// alone (cameras, physics, sound). That keeps them buildable and testable without the game.
    /// </summary>
    internal static class FxHost
    {
        /// <summary>A match is loaded and the player's camera is live.</summary>
        internal static bool InMatch { get; private set; }

        /// <summary>The camera the player sees the match through; null in menus.</summary>
        internal static Camera View { get; private set; }

        /// <summary>The local player's arms and gun (for rain on the gun); may be null.</summary>
        internal static Transform Arms { get; private set; }

        /// <summary>Counts up once for every match entered, so effects can tell a new map from the old one.</summary>
        internal static int MatchSerial { get; private set; }

        /// <summary>World layers a ray should stop at: everything but triggers and "ignore raycast".</summary>
        internal static int SolidMask { get; private set; }

        /// <summary>
        /// The views of split-screen players two to four (null where there is none). Rain, drops on
        /// the lens and HDR are given to each of them as well as to the player's own view.
        /// </summary>
        internal static readonly Camera[] ExtraViews = new Camera[3];

        internal static bool HasExtraViews
        {
            get { return ExtraViews[0] != null || ExtraViews[1] != null || ExtraViews[2] != null; }
        }

        /// <summary>Split-screen says where player <paramref name="player"/> (2 to 4) looks and listens from; null when they leave.</summary>
        internal static void SetExtraView(int player, Transform at)
        {
            if (player < 2 || player > 4) return;
            ExtraViews[player - 2] = at != null ? at.GetComponent<Camera>() : null;
            Split.PlayerSpeakers.SetListener(player, at);
        }

        internal static event Action<string> Problem;

        private static bool _maskBuilt;

        /// <summary>Every frame from the plugin's runner.</summary>
        internal static void Tick(bool inMatch, Camera view, Transform arms)
        {
            if (!_maskBuilt) BuildMask();
            if (inMatch && view == null) view = Camera.main;
            bool now = inMatch && view != null;
            if (now && !InMatch) MatchSerial++;
            InMatch = now;
            View = now ? view : null;
            Arms = now ? arms : null;

            Run("reverb", Audio.Reverb.Tick);
            Run("sound behind walls", Audio.Occlusion.Tick);
            Run("weather", Weather.WeatherDirector.Tick);
            Run("HDR", Hdr.HdrPipeline.Tick);
            Run("debris", Debris.DebrisField.Tick);
            Run("sun", SceneLights.Tick);
            Run("player speakers", Split.PlayerSpeakers.Tick);
        }

        /// <summary>
        /// Set when the plugin reports real bullet hits through <see cref="OnImpact"/>. While it is
        /// not, the hit of the player's own shot is found here with one ray along the line of sight,
        /// which ignores the gun's spread; other players' shots then leave no chips.
        /// </summary>
        internal static bool ImpactsFromGame;

        /// <summary>Layers the effects' own objects live on are taken out of <see cref="SolidMask"/>.</summary>
        internal static void ExcludeFromSolid(int layer)
        {
            if (!_maskBuilt) BuildMask();
            SolidMask &= ~(1 << layer);
        }

        /// <summary>A gun fired at <paramref name="muzzle"/>; <paramref name="own"/> for the player's own gun.</summary>
        internal static void OnGunshot(Vector3 muzzle, Vector3 forward, bool own)
        {
            if (!InMatch) return;
            Run("gunshot", delegate
            {
                Audio.Reverb.OnGunshot(muzzle, own);
                Hdr.MuzzleGlow.Flash(muzzle, forward, own);
                Debris.DebrisField.Casing(muzzle, forward, own);
                // Only for the player's own gun: its barrel line is the line of sight, which is known exactly.
                RaycastHit hit;
                if (own && !ImpactsFromGame && Physics.Raycast(muzzle, forward, out hit, 250f, SolidMask)) OnImpact(hit.point, hit.normal);
            });
        }

        /// <summary>A bullet struck the world.</summary>
        internal static void OnImpact(Vector3 point, Vector3 normal)
        {
            if (!InMatch) return;
            Run("impact", delegate
            {
                Debris.DebrisField.Impact(point, normal);
                Weather.WeatherDirector.Splash(point, normal);
            });
        }

        /// <summary>A grenade or mortar shell went off.</summary>
        internal static void OnExplosion(Vector3 point, float radius)
        {
            if (!InMatch) return;
            Run("explosion", delegate
            {
                Debris.DebrisField.Explosion(point, radius);
                Hdr.MuzzleGlow.Blast(point, radius);
                Audio.Reverb.Kick(1f);
            });
        }

        /// <summary>Everything off and released (the plugin is unloading).</summary>
        internal static void Shutdown()
        {
            InMatch = false;
            View = null;
            Run("reverb", Audio.Reverb.Shutdown);
            Run("weather", Weather.WeatherDirector.Shutdown);
            Run("HDR", Hdr.HdrPipeline.Shutdown);
            Run("debris", Debris.DebrisField.Shutdown);
            Run("sun", SceneLights.Restore);
            Run("player speakers", Split.PlayerSpeakers.Shutdown);
        }

        private static readonly System.Collections.Generic.Dictionary<string, int> Failures = new System.Collections.Generic.Dictionary<string, int>();

        /// <summary>
        /// An effect is only for looks or sound: when one throws, the game goes on, the first few
        /// errors are logged, and after ten the effect is left alone for the rest of the session.
        /// </summary>
        private static void Run(string what, Action step)
        {
            int failed;
            Failures.TryGetValue(what, out failed);
            if (failed >= 10) return;
            try
            {
                step();
            }
            catch (Exception e)
            {
                Failures[what] = ++failed;
                if (failed <= 3) Plugin.Log.LogError(what + ": " + e);
                if (failed == 10)
                {
                    Plugin.Log.LogError(what + " switched off after repeated errors");
                    var h = Problem;
                    if (h != null) h(what);
                }
            }
        }

        private static void BuildMask()
        {
            _maskBuilt = true;
            int mask = ~0;
            int triggers = LayerMask.NameToLayer("triggers");
            if (triggers >= 0) mask &= ~(1 << triggers);
            mask &= ~(1 << 2); // Unity's own "Ignore Raycast"
            SolidMask = mask;
        }
    }
}
