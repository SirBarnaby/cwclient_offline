using System;
using System.Collections.Generic;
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

        /// <summary>The root of the player's first-person arms and gun; null when they have none (dead, menus).</summary>
        internal static Transform Arms { get; private set; }

        /// <summary>
        /// The listener the game says it hears through (it keeps several and switches between them);
        /// null when the plugin cannot tell.
        /// </summary>
        internal static AudioListener Ear;

        /// <summary>The listener sound is heard through right now: the game's own if known, else the first one switched on.</summary>
        internal static AudioListener FindListener()
        {
            if (Ear != null && Ear.enabled && Ear.gameObject.activeInHierarchy) return Ear;
            foreach (AudioListener l in (AudioListener[])UnityEngine.Object.FindObjectsOfType(typeof(AudioListener)))
                if (l.enabled && l.gameObject.activeInHierarchy) return l;
            return null;
        }

        /// <summary>Counts up once for every match entered, so effects can tell a new map from the old one.</summary>
        internal static int MatchSerial { get; private set; }

        /// <summary>World layers a ray should stop at: everything but triggers and "ignore raycast".</summary>
        internal static int SolidMask { get; private set; }

        /// <summary>
        /// The nearest piece of the map a ray meets, looking through soldiers. Their hit boxes are in the
        /// walls' layer, and the player's own head box sits right at the eye, so a plain ray from the eye
        /// stops there and never reaches a wall, a roof or the sky.
        /// </summary>
        internal static bool MapRay(Vector3 from, Vector3 direction, float reach, out RaycastHit nearest)
        {
            // Most rays meet the map first: one cast, nothing to sort.
            if (!Physics.Raycast(from, direction, out nearest, reach, SolidMask)) return false;
            if (!IsSoldier(nearest.collider)) return true;

            bool found = false;
            RaycastHit[] hits = Physics.RaycastAll(from, direction, reach, SolidMask);
            for (int i = 0; i < hits.Length; i++)
            {
                if (IsSoldier(hits[i].collider)) continue;
                if (found && hits[i].distance >= nearest.distance) continue;
                nearest = hits[i];
                found = true;
            }
            return found;
        }

        /// <summary>The same along the line from one point to another.</summary>
        internal static bool MapLine(Vector3 from, Vector3 to, out RaycastHit nearest)
        {
            Vector3 along = to - from;
            float length = along.magnitude;
            if (length < 0.001f) { nearest = default(RaycastHit); return false; }
            return MapRay(from, along / length, length, out nearest);
        }

        /// <summary>
        /// The nearest surface that stops sound along a ray: like <see cref="MapRay"/>, and also through
        /// invisible map fences, wind volumes and foliage (<see cref="Audio.Acoustics"/>).
        /// </summary>
        internal static bool SoundRay(Vector3 from, Vector3 direction, float reach, out RaycastHit nearest)
        {
            Audio.Acoustics.Surface surface;
            return SurfaceRay(from, direction, reach, Audio.Acoustics.Surface.Hard, out nearest, out surface);
        }

        /// <summary>
        /// The nearest surface that throws an echo back along a ray: walls, rock and ground, and also
        /// trees and bushes (a stand of trees scatters sound back), but not air volumes or soldiers.
        /// </summary>
        internal static bool EchoRay(Vector3 from, Vector3 direction, float reach, out RaycastHit nearest, out Audio.Acoustics.Surface surface)
        {
            return SurfaceRay(from, direction, reach, Audio.Acoustics.Surface.Soft, out nearest, out surface);
        }

        /// <summary>The nearest piece of the map along a ray that is at least <paramref name="stopsAt"/> to sound, through soldiers.</summary>
        private static bool SurfaceRay(Vector3 from, Vector3 direction, float reach, Audio.Acoustics.Surface stopsAt, out RaycastHit nearest, out Audio.Acoustics.Surface surface)
        {
            surface = Audio.Acoustics.Surface.Air;
            if (!MapRay(from, direction, reach, out nearest)) return false;
            surface = Audio.Acoustics.Of(nearest.collider);
            if (surface >= stopsAt) return true;

            bool found = false;
            RaycastHit[] hits = Physics.RaycastAll(from, direction, reach, SolidMask);
            for (int i = 0; i < hits.Length; i++)
            {
                Collider c = hits[i].collider;
                if (IsSoldier(c) || (found && hits[i].distance >= nearest.distance)) continue;
                Audio.Acoustics.Surface s = Audio.Acoustics.Of(c);
                if (s < stopsAt) continue;
                nearest = hits[i];
                surface = s;
                found = true;
            }
            return found;
        }

        /// <summary>The same along the line from one point to another.</summary>
        internal static bool SoundLine(Vector3 from, Vector3 to, out RaycastHit nearest)
        {
            Vector3 along = to - from;
            float length = along.magnitude;
            if (length < 0.001f) { nearest = default(RaycastHit); return false; }
            return SoundRay(from, along / length, length, out nearest);
        }

        // The game names each hit box after its bone: NPC_Head, NPC_Spine1, NPC_L Thigh and so on.
        // Remembered per collider, so a name is read once and not for every ray.
        private static readonly Dictionary<int, bool> SoldierBoxes = new Dictionary<int, bool>();

        private static bool IsSoldier(Collider c)
        {
            if (c == null) return true;
            int id = c.GetInstanceID();
            bool soldier;
            if (SoldierBoxes.TryGetValue(id, out soldier)) return soldier;
            if (SoldierBoxes.Count > 4000) SoldierBoxes.Clear();
            soldier = c.name.StartsWith("NPC_", StringComparison.Ordinal);
            SoldierBoxes[id] = soldier;
            return soldier;
        }

        /// <summary>
        /// The views of split-screen players two to four (null where there is none). Rain, drops on
        /// the lens and HDR are given to each of them as well as to the player's own view.
        /// </summary>
        internal static readonly Camera[] ExtraViews = new Camera[3];

        /// <summary>Split-screen says where player <paramref name="player"/> (2 to 4) looks and listens from; null when they leave.</summary>
        internal static void SetExtraView(int player, Transform at)
        {
            if (player < 2 || player > 4) return;
            ExtraViews[player - 2] = at != null ? at.GetComponent<Camera>() : null;
            Split.PlayerSpeakers.SetListener(player, at);
        }

        private static bool _maskBuilt;

        // One delegate each for the life of the plugin: a method group written at the call would
        // make a new one every frame.
        private static readonly Action ReverbTick = Audio.Reverb.Tick, OcclusionTick = Audio.Occlusion.Tick,
            WeatherTick = Weather.WeatherDirector.Tick, HdrTick = Hdr.HdrPipeline.Tick, DebrisTick = Debris.DebrisField.Tick,
            SunTick = SceneLights.Tick, SpeakersTick = Split.PlayerSpeakers.Tick, LoudnessTick = Audio.Loudness.Tick,
            EchoesTick = Audio.Echoes.Tick, MuffleTick = Audio.MuffleGuard.Tick;

        /// <summary>
        /// Every frame from the plugin's runner; <paramref name="view"/> is the player's camera while a
        /// match is on and <paramref name="arms"/> the root of their first-person arms (null without).
        /// </summary>
        internal static void Tick(bool inMatch, Camera view, Transform arms)
        {
            if (!_maskBuilt) BuildMask();
            bool now = inMatch && view != null;
            if (now && !InMatch) MatchSerial++;
            InMatch = now;
            View = now ? view : null;
            Arms = now ? arms : null;

            Run("reverb", ReverbTick);
            Run("sound behind walls", OcclusionTick);
            Run("weather", WeatherTick);
            Run("HDR", HdrTick);
            Run("debris", DebrisTick);
            Run("sun", SunTick);
            Run("player speakers", SpeakersTick);
            Run("loud moments", LoudnessTick);
            Run("echoes", EchoesTick);
            Run("grenade muffle", MuffleTick);
        }

        /// <summary>
        /// Set when the plugin reports real bullet hits through <see cref="OnImpact"/> (it does when
        /// the game's hit-mark method is found). While it is not, the hit of the player's own shot is
        /// found here with one ray along the line of sight, which ignores the gun's spread.
        /// </summary>
        internal static bool ImpactsFromGame;

        /// <summary>Layers the effects' own objects live on are taken out of <see cref="SolidMask"/>.</summary>
        internal static void ExcludeFromSolid(int layer)
        {
            if (!_maskBuilt) BuildMask();
            SolidMask &= ~(1 << layer);
        }

        /// <summary>A gun fired at <paramref name="muzzle"/>; <paramref name="own"/> for the player's own gun, <paramref name="silenced"/> with a suppressor on.</summary>
        internal static void OnGunshot(Vector3 muzzle, Vector3 forward, bool own, bool silenced)
        {
            if (!InMatch || Off("gunshot")) return;
            try
            {
                Audio.Reverb.OnGunshot(muzzle, own);
                Audio.Loudness.Gunshot(muzzle, own, silenced);
                Weather.RainLights.Gunshot(muzzle + forward * 0.1f, own);
                Hdr.MuzzleGlow.Flash(muzzle, forward, own);
                // Only for the player's own gun: its barrel line is the line of sight, which is known exactly.
                RaycastHit hit;
                if (own && !ImpactsFromGame && Physics.Raycast(muzzle, forward, out hit, 250f, SolidMask)) OnImpact(hit.point, hit.normal);
            }
            catch (Exception e) { Failed("gunshot", e); }
        }

        /// <summary>A bullet struck the world.</summary>
        internal static void OnImpact(Vector3 point, Vector3 normal)
        {
            if (!InMatch || Off("impact")) return;
            try
            {
                Debris.DebrisField.Impact(point, normal);
                Weather.WeatherDirector.Splash(point, normal);
            }
            catch (Exception e) { Failed("impact", e); }
        }

        /// <summary>A grenade or mortar shell went off.</summary>
        internal static void OnExplosion(Vector3 point, float radius)
        {
            if (!InMatch || Off("explosion")) return;
            try
            {
                Debris.DebrisField.Explosion(point, radius);
                Hdr.MuzzleGlow.Blast(point, radius);
                Audio.Reverb.Kick(1f);
                Audio.Loudness.Explosion(point);
                Weather.RainLights.Explosion(point, radius);
            }
            catch (Exception e) { Failed("explosion", e); }
        }

        /// <summary>Everything off and released (the plugin is unloading).</summary>
        internal static void Shutdown()
        {
            InMatch = false;
            View = null;
            Arms = null;
            for (int i = 0; i < ExtraViews.Length; i++) ExtraViews[i] = null;
            Run("reverb", Audio.Reverb.Shutdown);
            Run("weather", Weather.WeatherDirector.Shutdown);
            Run("HDR", Hdr.HdrPipeline.Shutdown);
            Run("debris", Debris.DebrisField.Shutdown);
            Run("sun", SceneLights.Restore);
            Run("player speakers", Split.PlayerSpeakers.Shutdown);
            Run("echoes", Audio.Echoes.Shutdown);
        }

        private static readonly System.Collections.Generic.Dictionary<string, int> Failures = new System.Collections.Generic.Dictionary<string, int>();

        /// <summary>
        /// An effect is only for looks or sound: when one throws, the game goes on, the first few
        /// errors are logged, and after ten the effect is left alone for the rest of the session.
        /// </summary>
        private static void Run(string what, Action step)
        {
            if (Off(what)) return;
            try
            {
                step();
            }
            catch (Exception e)
            {
                Failed(what, e);
            }
        }

        /// <summary>Which effects have thrown and how often ("" when none has): for the self-test's report.</summary>
        internal static string FailureSummary
        {
            get
            {
                var sb = new System.Text.StringBuilder();
                foreach (var pair in Failures) sb.Append(sb.Length > 0 ? ", " : string.Empty).Append(pair.Key).Append(" x").Append(pair.Value);
                return sb.ToString();
            }
        }

        private static bool Off(string what)
        {
            int failed;
            return Failures.Count != 0 && Failures.TryGetValue(what, out failed) && failed >= 10;
        }

        private static void Failed(string what, Exception e)
        {
            int failed;
            Failures.TryGetValue(what, out failed);
            Failures[what] = ++failed;
            if (failed <= 3) Plugin.Log.LogError(what + ": " + e);
            if (failed == 10) Plugin.Log.LogError(what + " switched off after repeated errors");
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
