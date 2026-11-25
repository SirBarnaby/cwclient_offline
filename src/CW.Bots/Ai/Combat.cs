using CW.Bots.Core;
using UnityEngine;

namespace CW.Bots.Ai
{
    /// <summary>A snapshot of the gun in hand, read once per frame.</summary>
    internal struct WeaponView
    {
        internal int Nature;
        internal float Spread;
        internal float Range;
        internal bool SingleShot;
        internal bool Empty;
        internal bool NeedReload;
        internal int Clips;
        internal int Bag;
        internal bool IsAim;
        internal string Name;
        internal object Weapon;
        /// <summary>Goes through thin cover (from the game's own pierce value for this gun).</summary>
        internal bool Pierces;

        internal bool IsSniper { get { return Nature == WeaponNatures.Sniper; } }
        internal bool IsShotgun { get { return Nature == WeaponNatures.Shotgun; } }
        internal bool IsKnife { get { return Nature == WeaponNatures.Knife; } }
        internal bool IsPistol { get { return Nature == WeaponNatures.Pistol || Nature == WeaponNatures.AutoPistol; } }
        internal bool IsLong { get { return Nature == WeaponNatures.Rifle || Nature == WeaponNatures.Machinegun || Nature == WeaponNatures.Sniper; } }

        private static bool CanPierce(string name)
        {
            var facts = WeaponBook.Find(name);
            return facts != null && facts.Pierce >= WeaponBook.WallbangPierce;
        }

        /// <summary>Reads the gun in hand; what belongs to the gun itself is carried over from last frame's view until the gun changes.</summary>
        internal static WeaponView Read(object server, WeaponView last)
        {
            var ammo = Refl.Ammo(server);
            var weapon = Refl.CurrentWeapon(ammo);
            var ws = Refl.WeaponState(weapon);
            bool same = weapon != null && ReferenceEquals(weapon, last.Weapon);
            string name = same ? last.Name : Refl.WeaponName(weapon);
            return new WeaponView
            {
                Weapon = weapon,
                Pierces = same ? last.Pierces : CanPierce(name),
                Nature = same ? last.Nature : Refl.WeaponNature(weapon),
                Range = same ? last.Range : Refl.RangeMax(weapon),
                Name = name,
                Spread = Refl.Accuracy(weapon),
                SingleShot = Refl.SingleShot(ws),
                Empty = Refl.WeaponEmpty(weapon),
                NeedReload = Refl.NeedReload(ws),
                Clips = Refl.Clips(ws),
                Bag = Refl.BagSize(ws),
                IsAim = Refl.IsAim(ammo)
            };
        }
    }

    internal static class WeaponNatures
    {
        internal const int Knife = 2;
        internal const int Pistol = 8;
        internal const int AutoPistol = 16;
        internal const int Smg = 32;
        internal const int Rifle = 64;
        internal const int Sniper = 128;
        internal const int Shotgun = 256;
        internal const int Machinegun = 512;
    }

    /// <summary>
    /// Trigger finger and gun handling. Recoil in this game is spread that blooms with every shot,
    /// so good players fire short bursts and taps at range and let the spread recover, while
    /// newcomers hold the trigger and pray. Nobody fires before the crosshair is near the target,
    /// but how near is near enough depends on the person.
    /// </summary>
    internal sealed class Gunplay
    {
        internal bool Firing;
        internal bool Reloading;
        internal bool WantsAds;
        internal bool WantsPistol;

        private float _burstUntil;
        private float _gapUntil;
        private bool _fireHeld;
        private float _reloadHeldUntil;
        private float _nextReloadPress;
        private float _nextTap;

        internal void Reset()
        {
            Firing = false;
            _fireHeld = false;
            _burstUntil = 0f;
            _gapUntil = 0f;
            WantsPistol = false;
        }

        /// <summary>
        /// Buttons for the trigger and reload this frame. aimError and width are in degrees: how far the
        /// crosshair is from the chosen point and how big the target looks.
        /// </summary>
        internal int Trigger(BotAgent self, WeaponView w, float aimError, float width, float dist, float settledFor)
        {
            var b = self.Brain;
            var s = b.Skill;
            var p = b.P;
            float now = Time.time;
            Firing = false;
            WantsAds = false;

            Reloading = w.Clips <= 0 && w.Bag > 0;
            WantsPistol = Reloading && dist < 18f && !w.IsPistol && !w.IsKnife
                          && s.Skill > 0.45f && b.Rng.Chance(0.5f + 0.5f * s.Skill);
            if (Reloading) return WantsPistol ? 0 : ReloadPulse();
            if (w.Empty) return 0;

            WantsAds = WantsScope(w, dist, s.Skill);

            if (dist > MaxShootRange(w, s.Skill)) return 0;

            // Spray and pray: the trigger goes down when the crosshair is anywhere near and stays down.
            if (self.Spraying && !w.SingleShot && !w.IsSniper && !w.IsKnife && w.Nature != WeaponNatures.Pistol)
            {
                if (aimError > Mathf.Max(width * 3f, 7f)) { _fireHeld = false; return 0; }
                _fireHeld = true;
                Firing = true;
                return Btn.Fire;
            }

            float discipline = s.BurstDiscipline * b.Mood.DisciplineScale;
            float k = Mathf.Lerp(2.6f, 1.05f, s.Skill) * (1f + p.SprayHappy * 0.5f) * (1f + b.Mood.Tilt * 0.6f);
            float allowed = width * 0.5f * k + Mathf.Min(w.Spread, 6f) * 0.2f;
            if (aimError > allowed) { _fireHeld = false; return 0; }

            // A sniper with a steady hand waits for the scope to settle.
            if (w.IsSniper && settledFor < Mathf.Lerp(0f, 0.14f, s.Skill)) return 0;

            if (now < _gapUntil) { _fireHeld = false; return 0; }

            if (w.SingleShot || w.IsSniper || w.Nature == WeaponNatures.Pistol)
            {
                if (_fireHeld) { _fireHeld = false; return 0; }
                if (now < _nextTap) return 0;
                _fireHeld = true;
                Firing = true;
                float cadence = w.IsSniper ? 0.25f : Mathf.Lerp(0.12f, 0.24f, discipline) * Mathf.Lerp(0.8f, 1.6f, Mathf.Clamp01(dist / 40f));
                _nextTap = now + cadence * b.Rng.Range(0.8f, 1.25f);
                return Btn.Fire;
            }

            // Disciplined players stop when the bloom is bigger than the target at range.
            if (_fireHeld && dist > 12f && discipline > 0.35f && w.Spread > Mathf.Max(width * 0.9f, 1.1f) && b.Rng.Chance(discipline))
            {
                EndBurst(b.Rng, dist, discipline);
                return 0;
            }

            if (now >= _burstUntil)
            {
                if (_fireHeld) { EndBurst(b.Rng, dist, discipline); return 0; }
                _fireHeld = true;
                float close = Mathf.Clamp01(1f - dist / 25f);
                float len = Mathf.Lerp(Mathf.Lerp(1.1f, 0.16f, discipline), 1.4f, close * close);
                _burstUntil = now + len * b.Rng.Range(0.7f, 1.3f);
            }

            Firing = true;
            return Btn.Fire;
        }

        /// <summary>Out of a fight: let go of the trigger and reload when it makes sense.</summary>
        internal int Idle(BotAgent self, WeaponView w)
        {
            Firing = false;
            WantsAds = false;
            WantsPistol = false;
            _fireHeld = false;
            Reloading = w.Clips <= 0 && w.Bag > 0;
            return Reloading || TidyReload(self, w) ? ReloadPulse() : 0;
        }

        private void EndBurst(Rng rng, float dist, float discipline)
        {
            _fireHeld = false;
            float gap = Mathf.Lerp(0.05f, 0.32f, discipline) * Mathf.Lerp(0.5f, 1.5f, Mathf.Clamp01(dist / 45f));
            _gapUntil = Time.time + gap * rng.Range(0.7f, 1.4f);
        }

        private static bool WantsScope(WeaponView w, float dist, float skill)
        {
            if (w.IsKnife || w.IsShotgun) return false;
            if (w.IsSniper) return dist > 7f;
            if (w.IsLong) return dist > Mathf.Lerp(30f, 15f, skill);
            if (w.Nature == WeaponNatures.Smg) return dist > Mathf.Lerp(45f, 24f, skill);
            return false;
        }

        private static float MaxShootRange(WeaponView w, float skill)
        {
            if (w.IsKnife) return 2.6f;
            float r = Mathf.Max(20f, w.Range);
            if (w.IsSniper) r = Mathf.Max(r, 140f);
            // Newcomers shoot at anything they can see; good players don't waste ammo on hopeless range.
            return r * Mathf.Lerp(2.4f, 1.5f, skill);
        }

        /// <summary>Reload after a fight. Newcomers reload after every kill, even with a near-full mag.</summary>
        private static bool TidyReload(BotAgent self, WeaponView w)
        {
            if (!w.NeedReload || w.Bag <= 0) return false;
            if (self.Eyes.HasMemory(2.5f) || self.Hearing.RecentlyHurt(2f)) return false;
            return self.MagFraction < Mathf.Lerp(0.95f, 0.55f, self.Brain.Skill.Skill);
        }

        private int ReloadPulse()
        {
            if (Time.time < _reloadHeldUntil) return Btn.Reload;
            if (Time.time < _nextReloadPress) return 0;
            _reloadHeldUntil = Time.time + 0.05f;
            _nextReloadPress = Time.time + 2.5f;
            return Btn.Reload;
        }
    }
}
