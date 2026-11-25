using System;
using System.Collections.Generic;

namespace CW.Bots.Ai
{
    internal enum KitRole
    {
        Assault,
        Scout,
        Marksman,
        Breacher,
        Support
    }

    internal sealed class Kit
    {
        internal KitRole Type;
        internal int Primary = 127;
        internal int Secondary = 127;
        /// <summary>Carry the W-task version of the gun (the reward for finishing its weapon task).</summary>
        internal bool PrimaryMod, SecondaryMod;
        internal bool[] Skills;
        internal string Summary = "?";
    }

    internal static class Loadout
    {

        private static int[] NaturesFor(KitRole a)
        {
            switch (a)
            {
                case KitRole.Assault: return new[] { WeaponNatures.Rifle };
                case KitRole.Scout: return new[] { WeaponNatures.Smg, WeaponNatures.AutoPistol };
                case KitRole.Marksman: return new[] { WeaponNatures.Sniper };
                case KitRole.Breacher: return new[] { WeaponNatures.Shotgun };
                default: return new[] { WeaponNatures.Machinegun, WeaponNatures.Rifle };
            }
        }

        /// <summary>The kit a personality reaches for: snipers snipe, rushers bring SMGs and shotguns.</summary>
        internal static KitRole RoleFor(Core.Persona p, Random rng)
        {
            if (p == null) return (KitRole)rng.Next(5);
            float roll = (float)rng.NextDouble();
            switch (p.Type)
            {
                case Core.Archetype.Marksman: return roll < 0.75f ? KitRole.Marksman : KitRole.Assault;
                case Core.Archetype.Rusher: return roll < 0.5f ? KitRole.Scout : (roll < 0.85f ? KitRole.Breacher : KitRole.Assault);
                case Core.Archetype.Rat: return roll < 0.45f ? KitRole.Breacher : (roll < 0.75f ? KitRole.Scout : KitRole.Marksman);
                case Core.Archetype.Lurker: return roll < 0.55f ? KitRole.Scout : KitRole.Assault;
                case Core.Archetype.Tactician: return roll < 0.6f ? KitRole.Assault : KitRole.Support;
                case Core.Archetype.Sweat: return roll < 0.55f ? KitRole.Assault : (roll < 0.8f ? KitRole.Scout : KitRole.Marksman);
                case Core.Archetype.Timmy: return roll < 0.35f ? KitRole.Support : (roll < 0.65f ? KitRole.Marksman : (KitRole)rng.Next(5));
                default: return (KitRole)rng.Next(5);
            }
        }

        private static readonly string[] ArmourLine = { "arm1", "arm2", "arm3", "arm4", "arm5" };
        private static readonly string[][] GrenadeTiers =
        {
            new[] { "efd" },
            new[] { "efd", "efd2", "efd_throw" },
            new[] { "efd", "efd2", "efd_throw", "efd_dam", "efd_radius", "fragarmor" }
        };
        private static readonly string[][] SupportTiers =
        {
            new string[0],
            new[] { "sonar1", "mortar1" },
            new[] { "sonar1", "mortar1", "sonar2", "mortar2" },
            new[] { "sonar1", "mortar1", "sonar2", "mortar2", "sonar3", "mortar3" }
        };
        /// <summary>Careerist skills an old account shows off. The ones that change server rules are left out.</summary>
        private static readonly string[] CareeristPool =
        { "car_health", "car_respawn", "car_streak12", "car_streak2", "car_night", "car_night2", "car_weap", "car_exp2", "car_contr", "car_wtask", "car_ach" };
        /// <summary>Never handed out at random: these come from the account level (armour, grenades, supports, careerist).</summary>
        private static readonly string[] ByLevelOnly =
        {
            "arm1", "arm2", "arm3", "arm4", "arm5", "efd", "efd2", "efd_throw", "efd_dam", "efd_radius", "fragarmor",
            "sonar1", "sonar2", "sonar3", "mortar1", "mortar2", "mortar3",
            "car_hcunlock", "car_block", "car_remove", "car_suicide", "car_streak12", "car_streak2", "car_night2", "car_expbonus1",
            "car_expbonus2", "car_expbonus3", "car_contr", "car_exp2", "car_exp3", "car_wtask", "car_ach", "car_usec", "car_bear",
            "car_sp", "car_health", "car_night", "car_weap", "car_immortal", "car_respawn", "lp_gain", "lp_protect"
        };

        /// <summary>
        /// The kit an account brings: guns from the armoury blocks its level has reached (W-task
        /// versions on the oldest accounts), and the skills, armour, grenades and supports of that level.
        /// </summary>
        internal static Kit Roll(object userInfo, int seed, Core.Outfit outfit, int skillOverride, bool grenades, Core.Persona who)
        {
            var rng = new Random(seed);
            var kit = new Kit();
            kit.Type = RoleFor(who, rng);
            int maxBlock = Core.WeaponBook.BlockFor(outfit.Level);
            bool premium = outfit.Weapon >= Core.WeaponTier.SomeMods;

            var states = Refl.WeaponsStates(userInfo);
            if (states != null)
            {
                var sidearms = new[] { WeaponNatures.Pistol, WeaponNatures.AutoPistol };
                kit.Primary = FirstFound(states, rng, 0, NaturesFor(kit.Type), maxBlock, premium);
                kit.Secondary = FirstFound(states, rng, 1, sidearms, maxBlock, premium);
            }
            bool wtask = Plugin.WTaskGuns.Value && outfit.Weapon == Core.WeaponTier.WTask;
            kit.PrimaryMod = wtask && kit.Primary != 127;
            kit.SecondaryMod = wtask && kit.Secondary != 127 && rng.NextDouble() < 0.5;

            kit.Skills = RollSkills(userInfo, rng, outfit, skillOverride, grenades);
            kit.Summary = kit.Type + " lvl " + outfit.Level + " p=" + GunName(kit.Primary) + (kit.PrimaryMod ? " (W-task)" : string.Empty)
                          + " s=" + GunName(kit.Secondary) + " armour " + outfit.ArmourTier + " skills " + Count(kit.Skills)
                          + (outfit.CareeristSkills > 0 ? " careerist " + outfit.CareeristSkills : string.Empty);
            return kit;
        }

        private static string GunName(int index)
        {
            var f = Core.WeaponBook.At(index);
            return f == null ? index.ToString() : f.ShortName;
        }

        private static int Count(bool[] flags)
        {
            int n = 0;
            for (int i = 0; flags != null && i < flags.Length; i++) if (flags[i]) n++;
            return n;
        }

        /// <summary>The wanted kind within the account's reach; then any kind within reach; then anything owned.</summary>
        private static int FirstFound(Array states, Random rng, int useType, int[] natures, int maxBlock, bool premium)
        {
            int pick = PickWeapon(states, rng, useType, natures, maxBlock, premium);
            if (pick == 127) pick = PickWeapon(states, rng, useType, null, maxBlock, premium);
            if (pick == 127) pick = PickWeapon(states, rng, useType, natures, Core.WeaponBook.MaxBlock, true);
            if (pick == 127) pick = PickWeapon(states, rng, useType, null, Core.WeaponBook.MaxBlock, true);
            return pick;
        }

        private static int PickWeapon(Array states, Random rng, int useType, int[] natures, int maxBlock, bool premium)
        {
            var pool = new List<int>();
            for (int i = 0; i < states.Length; i++)
            {
                var wi = states.GetValue(i);
                if (wi == null || !Refl.WeaponUnlocked(wi)) continue;

                var weapon = Refl.WeaponOf(wi);
                if (weapon == null) continue;
                if (Refl.WeaponUseType(weapon) != useType) continue;

                int nature = Refl.WeaponNature(weapon);
                if (nature == WeaponNatures.Knife) continue;

                if (natures != null)
                {
                    bool ok = false;
                    for (int n = 0; n < natures.Length; n++) if (natures[n] == nature) { ok = true; break; }
                    if (!ok) continue;
                }

                // People carry the best they own: guns from the newest blocks they reached come up more.
                var facts = Core.WeaponBook.At(i);
                int weight = 1;
                if (facts != null)
                {
                    if (facts.Block > maxBlock || (facts.Premium && !premium)) continue;
                    weight = facts.Block >= maxBlock ? 3 : (facts.Block == maxBlock - 1 ? 2 : 1);
                }
                for (int w = 0; w < weight; w++) pool.Add(i);
            }
            return pool.Count == 0 ? 127 : pool[rng.Next(pool.Count)];
        }

        private static bool[] RollSkills(object userInfo, Random rng, Core.Outfit outfit, int skillOverride, bool grenades)
        {
            var infos = Refl.SkillsInfos(userInfo);
            if (infos == null) return null;

            var chosen = new bool[infos.Length];
            var byLevel = new HashSet<int>();
            for (int i = 0; i < ByLevelOnly.Length; i++) byLevel.Add(Refl.SkillIndex(ByLevelOnly[i]));

            for (int t = 0; t < outfit.ArmourTier && t < ArmourLine.Length; t++) UnlockNamed(infos, chosen, ArmourLine[t]);
            if (grenades) UnlockAll(infos, chosen, GrenadeTiers[Math.Min(outfit.GrenadeTier, GrenadeTiers.Length - 1)]);
            UnlockAll(infos, chosen, SupportTiers[Math.Min(outfit.SupportTier, SupportTiers.Length - 1)]);

            // Careerist skills: a few, different ones per account.
            var career = new List<string>(CareeristPool);
            for (int i = 0; i < outfit.CareeristSkills && career.Count > 0; i++)
            {
                int at = rng.Next(career.Count);
                UnlockNamed(infos, chosen, career[at]);
                career.RemoveAt(at);
            }

            int count = skillOverride >= 0 ? skillOverride : outfit.SkillCount;
            int guard = 0;
            int picked = 0;
            while (picked < count && guard++ < count * 12 + 40)
            {
                int idx = rng.Next(chosen.Length);
                if (chosen[idx] || byLevel.Contains(idx)) continue;
                if (!Unlock(infos, chosen, byLevel, idx, 0)) continue;
                picked++;
            }

            return chosen;
        }

        private static void UnlockAll(Array infos, bool[] chosen, string[] names)
        {
            for (int i = 0; i < names.Length; i++) UnlockNamed(infos, chosen, names[i]);
        }

        private static void UnlockNamed(Array infos, bool[] chosen, string name)
        {
            int idx = Refl.SkillIndex(name);
            if (idx >= 0 && idx < chosen.Length) Unlock(infos, chosen, null, idx, 0);
        }

        /// <summary>
        /// Unlocks a skill and what it requires. With <paramref name="barred"/>, a skill whose chain
        /// needs one of those (armour above the account's level, say) is not unlocked at all.
        /// </summary>
        private static bool Unlock(Array infos, bool[] chosen, HashSet<int> barred, int index, int depth)
        {
            if (index < 0 || index >= chosen.Length || depth > 8) return false;
            if (chosen[index]) return true;
            if (barred != null && barred.Contains(index)) return false;

            var reqs = Refl.SkillRequirements(infos.GetValue(index));
            for (int i = 0; reqs != null && i < reqs.Length; i++)
                if (!Unlock(infos, chosen, barred, reqs[i], depth + 1)) return false;
            chosen[index] = true;
            return true;
        }

        internal static void Apply(object userInfo, object playerInfo, Kit kit)
        {
            if (kit.Skills == null) return;

            var infos = Refl.SkillsInfos(userInfo);
            if (infos == null) return;

            for (int i = 0; i < infos.Length && i < kit.Skills.Length; i++)
                Refl.SetSkillUnlocked(infos.GetValue(i), kit.Skills[i]);

            if (playerInfo != null) Refl.SetPlayerSkills(playerInfo, (bool[])kit.Skills.Clone());
        }
    }
}
