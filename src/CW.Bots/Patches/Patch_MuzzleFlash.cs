using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CW.Bots.Patches
{
    /// <summary>
    /// Bots are the only players whose third-person (LOD) gun copy fires through input, and some LOD
    /// prefabs have no "muzzleflash" point, so ClientWeapon.SpawnMuzzleFlash threw on every bot shot and
    /// cut the rest of that player's update short. The flash now finds the barrel's hole holder instead,
    /// and a copy with neither just shows no flash. Neither method reads a tamper-checked getter, and no
    /// plugin calls them.
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_MuzzleFlash
    {
        private static readonly string[] HolderNames = { "muzzleflash", "Weapons_holeHolder" };
        private static FieldInfo _fBulletHolder, _fRoot;
        private static int _skipped;
        private static bool _stackLogged, _fallbackSaid;

        private static IEnumerable<MethodBase> TargetMethods()
        {
            var t = AccessTools.TypeByName("ClientWeapon");
            _fBulletHolder = AccessTools.Field(t, "BulletHolder");
            _fRoot = AccessTools.Field(t, "_root");
            yield return AccessTools.Method(t, "SpawnMuzzleFlash");
            yield return AccessTools.Method(t, "AdditionalMuzzleFlash");
        }

        private static bool Prefix(object __instance)
        {
            if (_fBulletHolder == null || _fRoot == null || !Plugin.GuardEntities.Value) return true;
            if (_fBulletHolder.GetValue(__instance) as Transform != null) return true;

            var root = _fRoot.GetValue(__instance) as GameObject;
            Transform holder = null;
            for (int i = 0; root != null && holder == null && i < HolderNames.Length; i++) holder = Find(root.transform, HolderNames[i]);
            if (holder != null)
            {
                _fBulletHolder.SetValue(__instance, holder);
                if (!_fallbackSaid) { _fallbackSaid = true; Plugin.Log.LogInfo("a third-person gun had no muzzle point; its flash now comes from " + holder.name); }
                return true;
            }

            if (_skipped++ == 0) Plugin.Log.LogInfo("a third-person gun has no muzzle point; its flash is skipped");
            return false;
        }

        /// <summary>A flash is only for looks: whatever else is missing, the shot itself goes on.</summary>
        private static Exception Finalizer(Exception __exception)
        {
            if (__exception == null || !Plugin.GuardEntities.Value) return __exception;
            if (!_stackLogged) { _stackLogged = true; Plugin.Log.LogWarning("muzzle flash failed, shot kept: " + __exception); }
            return null;
        }

        private static Transform Find(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                var hit = Find(t.GetChild(i), name);
                if (hit != null) return hit;
            }
            return null;
        }
    }
}
