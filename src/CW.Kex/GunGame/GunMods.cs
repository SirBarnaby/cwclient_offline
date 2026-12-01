using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.GunGame
{
    /// <summary>
    /// The attachments a gun game gun is handed: each slot's basic part (iron sights, bare muzzle,
    /// standard rounds), the same for everyone.
    ///
    /// The game builds a modable gun around its attachments. Handed none, a modable gun has no sight
    /// to aim through (the aim code throws every frame while the sights are up, so the view and the
    /// arms freeze half way), no muzzle point (flashes and tracers start in the wrong place) and, on
    /// W-task guns whose scope is their basic sight, no scope and no reticle.
    /// </summary>
    [HarmonyPatch]
    internal static class GunMods
    {
        private static readonly Dictionary<int, string> Cache = new Dictionary<int, string>();
        private static readonly ModType[] Slots = { ModType.optic, ModType.silencer, ModType.tactical, ModType.ammo };

        /// <summary>The mods text ("12 40 77 ") for <paramref name="weapon"/>; empty for guns that take no attachments.</summary>
        internal static string Basic(int weapon)
        {
            if (weapon < 0 || weapon == 127) return string.Empty;
            string text;
            if (Cache.TryGetValue(weapon, out text)) return text;
            text = Build(weapon);
            // Only remembered once the game's mod list is in: asked too early, try again next time.
            if (ModsStorage.Instance().Mods != null) Cache[weapon] = text;
            return text;
        }

        private static string Build(int weapon)
        {
            ModsStorage storage = ModsStorage.Instance();
            if (storage.Mods == null || !Utility.IsModableWeapon(weapon)) return string.Empty;
            var chosen = new Dictionary<ModType, int>();
            var rank = new Dictionary<ModType, int>();
            foreach (KeyValuePair<int, MasteringMod> pair in storage.Mods)
            {
                MasteringMod mod = pair.Value;
                if (mod == null || mod.IsCamo || mod.WeaponSpecificInfo == null) continue;
                WeaponSpecificModInfo info;
                if (!mod.WeaponSpecificInfo.TryGetValue(weapon, out info) || info == null) continue;
                if (System.Array.IndexOf(Slots, mod.Type) < 0) continue;
                // The basic part of a slot first; failing that, the one unlocked earliest.
                int score = (mod.IsBasic ? 0 : 1000000) + info.Level * 1000 + Mathf.Clamp(info.Mp, 0, 999);
                int best;
                if (rank.TryGetValue(mod.Type, out best) && best <= score) continue;
                rank[mod.Type] = score;
                chosen[mod.Type] = pair.Key;
            }
            // Only basic parts outside the sight slot: gun game gives nobody a silencer or a laser.
            foreach (ModType slot in Slots)
            {
                int id;
                if (slot == ModType.optic || !chosen.TryGetValue(slot, out id)) continue;
                if (!storage.Mods[id].IsBasic) chosen.Remove(slot);
            }
            return Utility.ModsToString(chosen);
        }

        internal static void Forget() { Cache.Clear(); }

        /// <summary>
        /// The game's sight zoom throws when a modable gun's sight is missing or not made for it.
        /// It then answers the gun's own zoom instead of breaking the frame (and the aim with it).
        /// </summary>
        [HarmonyPatch(typeof(BaseWeapon), nameof(BaseWeapon.AimFov), MethodType.Getter)]
        [HarmonyFinalizer]
        private static System.Exception AimFovFinalizer(System.Exception __exception, BaseWeapon __instance, ref float __result)
        {
            if (__exception == null) return null;
            __result = __instance.aimFov > 0f ? __instance.aimFov : 30f;
            return null;
        }

        /// <summary>A gun that lost its muzzle point keeps its flashes at the barrel's hole instead of throwing every frame.</summary>
        [HarmonyPatch(typeof(ClientWeapon), "UpdateMuzzleFlashesPosition")]
        [HarmonyPrefix]
        private static void MuzzlePrefix(ClientWeapon __instance)
        {
            if (__instance.BulletHolder != null || __instance._root == null) return;
            Transform hole = Utility.FindHierarchy(__instance._root.transform, "muzzleflash");
            if (hole == null)
            {
                hole = Utility.FindHierarchy(__instance._root.transform, "Weapons_holeHolder");
                if (hole == null) hole = __instance._root.transform;
            }
            __instance.BulletHolder = hole;
        }
    }
}
