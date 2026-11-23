using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CW.Bots.Patches
{
    /// <summary>
    /// Bots are the only players whose third-person (LOD) gun copy fires through input, and some LOD
    /// prefabs have no "muzzleflash" point, so the copy's BulletHolder stays null. The muzzle flash and
    /// then the tracer (ClientAmmunitions.SingleAttack) threw on every bot shot and cut the rest of that
    /// player's update short. The first flash of a copy now gives it a BulletHolder: a muzzle or hole
    /// holder point when the model has one under another name, else the gun's root, a few centimetres off
    /// the barrel on a third-person model. The flash runs before the tracer on every shot (BaseAmmunitions.Fire),
    /// so the tracer finds it too. Neither method reads a tamper-checked getter, and no plugin calls them.
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_MuzzleFlash
    {
        private static readonly string[] HolderNames = { "muzzleflash", "Weapons_holeHolder" };
        private static readonly string[] HolderHints = { "muzzle", "holeholder" };
        private static FieldInfo _fBulletHolder, _fRoot;
        private static int _skipped;
        private static bool _stackLogged;
        private static readonly HashSet<string> _fallbackSaid = new HashSet<string>();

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
            if (root == null)
            {
                if (_skipped++ == 0) Plugin.Log.LogInfo("a third-person gun has no model yet; its flash is skipped");
                return false;
            }
            Transform holder = null;
            for (int i = 0; holder == null && i < HolderNames.Length; i++) holder = Find(root.transform, HolderNames[i], false);
            for (int i = 0; holder == null && i < HolderHints.Length; i++) holder = Find(root.transform, HolderHints[i], true);
            if (holder == null) holder = root.transform;
            _fBulletHolder.SetValue(__instance, holder);
            if (_fallbackSaid.Add(root.name)) Plugin.Log.LogInfo("third-person " + root.name + " has no muzzle point; its flash and tracer start at " + holder.name);
            return true;
        }

        /// <summary>A flash is only for looks: whatever else is missing, the shot itself goes on.</summary>
        private static Exception Finalizer(Exception __exception)
        {
            if (__exception == null || !Plugin.GuardEntities.Value) return __exception;
            if (!_stackLogged) { _stackLogged = true; Plugin.Log.LogWarning("muzzle flash failed, shot kept: " + __exception); }
            return null;
        }

        /// <summary>The first transform under t named name, or whose name contains it (any case) when partial.</summary>
        private static Transform Find(Transform t, string name, bool partial)
        {
            if (partial ? t.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0 : t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                var hit = Find(t.GetChild(i), name, partial);
                if (hit != null) return hit;
            }
            return null;
        }
    }
}
