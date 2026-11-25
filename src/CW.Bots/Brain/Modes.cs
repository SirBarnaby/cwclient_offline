using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace CW.Bots.Brain
{
    /// <summary>
    /// Which game is being played, read from the game itself and, when the CW.Kex plugin is
    /// installed, from its KexMatch (gun game and the mode selector). The link is soft: no
    /// compile-time reference, so CW.Bots works with or without CW.Kex.
    /// </summary>
    internal static class Modes
    {
        internal const int Deathmatch = 0, TeamElimination = 1, TargetDesignation = 2, TacticalConquest = 3, GunGame = 100;

        private static bool _bound;
        private static MemberInfo _isGunGame, _mode, _levels, _sourceMovement, _weather;
        private static MethodInfo _gunLevel, _splitListener;

        /// <summary>Fired with (playerId, oldLevel, newLevel) when CW.Kex reports a gun game level change.</summary>
        internal static event Action<int, int, int> GunLevelChanged;


        internal static int Current
        {
            get
            {
                Bind();
                if (_isGunGame != null && Read<bool>(_isGunGame)) return GunGame;
                if (_mode != null)
                {
                    int m = Read<int>(_mode);
                    if (m >= 0) return m;
                }
                return Refl.GameMode;
            }
        }

        internal static bool IsGunGame { get { return Current == GunGame; } }

        /// <summary>CW Kex's Source movement is switched on (false without CW Kex).</summary>
        internal static bool SourceMovement
        {
            get
            {
                Bind();
                return _sourceMovement != null && Read<bool>(_sourceMovement);
            }
        }

        /// <summary>The hosted match's weather as CW Kex names it: "clear", "rain" or "storm" ("clear" without CW Kex).</summary>
        internal static string Weather
        {
            get
            {
                Bind();
                string w = _weather == null ? null : Read<string>(_weather);
                return string.IsNullOrEmpty(w) ? "clear" : w;
            }
        }

        /// <summary>Number of gun game levels (CW.Kex default 32).</summary>
        internal static int GunLevels
        {
            get
            {
                Bind();
                int n = _levels == null ? 0 : Read<int>(_levels);
                return n > 0 ? n : 32;
            }
        }

        /// <summary>Gun game level 0..N-1, or -1 when not in gun game.</summary>
        internal static int GunLevel(int playerId)
        {
            Bind();
            if (_gunLevel == null || playerId < 0) return -1;
            try { return (int)_gunLevel.Invoke(null, new object[] { playerId }); }
            catch (TargetInvocationException) { return -1; }
        }

        /// <summary>Tells CW Kex where a split-screen player listens from (for a speaker of their own); null when they leave.</summary>
        internal static void SplitListener(int player, Transform ear)
        {
            Bind();
            if (_splitListener == null) return;
            try { _splitListener.Invoke(null, new object[] { player, ear }); }
            catch (TargetInvocationException) { }
        }

        /// <summary>Reads a static property or field (the sibling may expose either).</summary>
        private static T Read<T>(MemberInfo m)
        {
            try
            {
                var prop = m as PropertyInfo;
                object v = prop != null ? prop.GetValue(null, null) : ((FieldInfo)m).GetValue(null);
                return (T)Convert.ChangeType(v, typeof(T));
            }
            catch (TargetInvocationException) { return default(T); }
            catch (InvalidCastException) { return default(T); }
            catch (FormatException) { return default(T); }
        }

        private static MemberInfo Member(Type t, string name)
        {
            const BindingFlags F = BindingFlags.Public | BindingFlags.Static;
            return (MemberInfo)t.GetProperty(name, F) ?? t.GetField(name, F);
        }

        private static void Bind()
        {
            if (_bound) return;
            Type t = null;
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                t = asm.GetType("CW.Kex.KexMatch", false);
                if (t != null) break;
            }
            // Retry later if CW.Kex has not loaded yet; stop once the game is running without it.
            if (t == null) { _bound = Time.time > 30f; return; }
            _bound = true;

            const BindingFlags F = BindingFlags.Public | BindingFlags.Static;
            _isGunGame = Member(t, "IsGunGame");
            _mode = Member(t, "Mode");
            _levels = Member(t, "GunGameLevels");
            _sourceMovement = Member(t, "SourceMovement");
            _weather = Member(t, "Weather");
            _gunLevel = t.GetMethod("GunLevel", F, null, new[] { typeof(int) }, null);
            _splitListener = t.GetMethod("SplitListener", F, null, new[] { typeof(int), typeof(Transform) }, null);

            var ev = t.GetEvent("GunLevelChanged", F);
            if (ev != null && ev.EventHandlerType == typeof(Action<int, int, int>))
            {
                ev.AddEventHandler(null, new Action<int, int, int>(OnLevel));
            }
            Plugin.Log.LogInfo("CW.Kex found: bots follow its game modes" + (_gunLevel != null ? " and gun game" : string.Empty));
        }

        private static void OnLevel(int playerId, int oldLevel, int newLevel)
        {
            var h = GunLevelChanged;
            if (h != null) h(playerId, oldLevel, newLevel);
        }
    }

    internal struct CapturePoint
    {
        internal Vector3 Pos;
        internal float Radius;
        internal int Owner;       // -1 neutral, 0 bear, 1 usec
        internal bool IsBase;
        internal bool UnderAttack; // someone other than the owner is capturing it
    }

    /// <summary>Objective state for the current round, refreshed by the director twice a second.</summary>
    internal sealed class Objectives
    {
        internal int Mode = -1;
        internal bool HasSite;
        internal Vector3 SitePos;
        internal int SiteState = -1;
        internal bool AttackersBear = true;
        internal bool BeaconUp;
        internal Vector3 BeaconPos;
        internal readonly List<CapturePoint> Points = new List<CapturePoint>();


        internal bool Attacking(int team) { return (team == 0) == AttackersBear; }

        internal void Refresh(object game)
        {
            Mode = Modes.Current;
            HasSite = false;
            BeaconUp = false;
            Points.Clear();
            if (game == null) return;

            if (Mode == Modes.TargetDesignation)
            {
                AttackersBear = Refl.AttackersBear;
                var site = Refl.Placement(game);
                if (site != null)
                {
                    HasSite = true;
                    SitePos = site.transform.position;
                    SiteState = Refl.PlacementState(site);
                    var beacon = Refl.Beacon(site);
                    if (beacon != null) { BeaconUp = true; BeaconPos = beacon.transform.position; }
                }
            }
            else if (Mode == Modes.TacticalConquest)
            {
                IList list = Refl.TacticalPoints(game);
                if (list == null) return;
                for (int i = 0; i < list.Count; i++)
                {
                    var c = list[i] as Component;
                    if (c == null) continue;
                    var col = c.GetComponent<Collider>();
                    int st = Refl.PointState(c);
                    Points.Add(new CapturePoint
                    {
                        Pos = col != null ? col.bounds.center : c.transform.position,
                        Radius = col != null ? Mathf.Max(1.2f, Mathf.Min(col.bounds.extents.x, col.bounds.extents.z) * 0.7f) : 3f,
                        Owner = OwnerOf(st),
                        IsBase = st == 13 || st == 14,
                        UnderAttack = Refl.PointInAction(c)
                    });
                }
            }
        }

        /// <summary>TacticalPointState in use: 1 neutral, 7 bear_captured, 8 usec_captured, 13 bear_homeBase, 14 usec_homeBase.</summary>
        private static int OwnerOf(int state)
        {
            if (state == 7 || state == 13) return 0;
            if (state == 8 || state == 14) return 1;
            return -1;
        }
    }
}
