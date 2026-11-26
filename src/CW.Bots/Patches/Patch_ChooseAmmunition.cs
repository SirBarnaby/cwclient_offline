using System.Reflection;
using HarmonyLib;

namespace CW.Bots.Patches
{
    [HarmonyPatch]
    internal static class Patch_ChooseAmmunition
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(AccessTools.TypeByName("BaseRpcNetPlayer"), "ChooseAmmunitionFromClient");
        }

        private static void Prefix(object __instance, ref int suitIndex, ref int secondaryIndex, ref int primaryIndex,
                                   ref bool secondaryMod, ref bool primaryMod,
                                   ref string secondaryMods, ref string primaryMods, ref int mpExp, ref int weaponKit)
        {
            var dir = BotDirector.Instance;
            if (dir == null || !Refl.Ready) return;

            try
            {
                int group = Refl.Group(__instance);
                if (!dir.IsBotBody(group)) return;

                // A body played by a person in split-screen spawns with what that player picked on
                // their tab of the main menu: the same values their own client would have sent.
                var agent = dir.AgentByGroup(group);
                if (agent != null && agent.Seat != 0)
                {
                    Split.SeatKit mine = Split.SeatLink.KitOf(agent.Seat);
                    if (mine.Has)
                    {
                        suitIndex = weaponKit = mine.WeaponKit;
                        secondaryIndex = mine.Secondary;
                        primaryIndex = mine.Primary;
                        secondaryMod = mine.SecondaryMod;
                        primaryMod = mine.PrimaryMod;
                        secondaryMods = mine.SecondaryMods ?? string.Empty;
                        primaryMods = mine.PrimaryMods ?? string.Empty;
                        mpExp = mine.MpExp;
                        return;
                    }
                }
                if (!Plugin.RandomKits.Value) return;

                var userInfo = Refl.UserInfo(__instance);
                if (userInfo == null) return;

                var kit = dir.KitFor(group, userInfo);
                if (kit == null) return;

                if (kit.Primary != 127)
                {
                    primaryIndex = kit.Primary;
                    primaryMod = kit.PrimaryMod;
                    primaryMods = string.Empty;
                }

                if (kit.Secondary != 127)
                {
                    secondaryIndex = kit.Secondary;
                    secondaryMod = kit.SecondaryMod;
                    secondaryMods = string.Empty;
                }
            }
            catch (System.Exception e)
            {
                Telemetry.Error("bot kit roll", e);
            }
        }
    }
}
