using UnityEngine;

namespace CW.Bots.Ai
{
    internal sealed class Doctrine
    {
        internal string Name = "default";
        internal float IdealMin = 8f;
        internal float IdealMax = 35f;
        internal float Aggression = 0.5f;
        internal float PushChance = 0.35f;


        internal static Doctrine For(int nature, float weaponRange, int seed)
        {
            switch (nature)
            {
                case WeaponNatures.Shotgun:
                    return new Doctrine
                    {
                        Name = "shotgun",
                        IdealMin = 0f, IdealMax = 7f,
                        Aggression = 1f, PushChance = 0.95f
                    };

                case WeaponNatures.Knife:
                    return new Doctrine
                    {
                        Name = "knife",
                        IdealMin = 0f, IdealMax = 2f,
                        Aggression = 1f, PushChance = 1f
                    };

                case WeaponNatures.Sniper:
                    return new Doctrine
                    {
                        Name = "sniper",
                        IdealMin = 35f, IdealMax = Mathf.Max(70f, weaponRange * 1.4f),
                        Aggression = 0.1f, PushChance = 0.05f
                    };

                case WeaponNatures.Smg:
                case WeaponNatures.AutoPistol:
                    return new Doctrine
                    {
                        Name = "smg",
                        IdealMin = 4f, IdealMax = 18f,
                        Aggression = 0.8f, PushChance = 0.7f
                    };

                case WeaponNatures.Rifle:
                    return new Doctrine
                    {
                        Name = "rifle",
                        IdealMin = 9f, IdealMax = 42f,
                        Aggression = 0.55f, PushChance = 0.45f
                    };

                case WeaponNatures.Machinegun:
                    return new Doctrine
                    {
                        Name = "mg",
                        IdealMin = 14f, IdealMax = 48f,
                        Aggression = 0.35f, PushChance = 0.25f
                    };

                case WeaponNatures.Pistol:
                    return Wild(seed);

                default:
                    return new Doctrine();
            }
        }

        private static Doctrine Wild(int seed)
        {
            var rng = new Core.Rng((ulong)(uint)seed ^ 0x5EEDUL);
            float aggro = rng.Range(0.15f, 1f);
            float near = rng.Range(2f, 12f);
            float far = near + rng.Range(8f, 38f);

            return new Doctrine
            {
                Name = "wildcard",
                IdealMin = near,
                IdealMax = far,
                Aggression = aggro,
                PushChance = aggro
            };
        }
    }
}
