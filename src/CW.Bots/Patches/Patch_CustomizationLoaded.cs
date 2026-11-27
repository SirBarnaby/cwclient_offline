using System.Reflection;
using HarmonyLib;

namespace CW.Bots.Patches
{
    /// <summary>
    /// ServerNetPlayer.OnCustomizationLoaded copies the profile's nick, colour and clan tag into the
    /// scoreboard entry and announces "X connected". The prefix gives a bot its identity before
    /// that happens; the postfix sets its level (after the level-range check) and its loadout.
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_CustomizationLoaded
    {
        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(AccessTools.TypeByName("ServerNetPlayer"), "OnCustomizationLoaded");
        }

        private static void Prefix(object __instance)
        {
            var dir = BotDirector.Instance;
            if (dir == null || !Refl.Ready) return;
            try
            {
                int group = Refl.Group(__instance);
                if (!dir.IsBotBody(group)) return;
                var userInfo = Refl.UserInfo(__instance);
                if (userInfo != null) dir.BindIdentity(group, userInfo);
            }
            catch (System.Exception e)
            {
                Telemetry.Error("bot identity", e);
            }
        }

        private static void Postfix(object __instance)
        {
            var dir = BotDirector.Instance;
            if (dir == null || !Refl.Ready) return;
            try
            {
                int group = Refl.Group(__instance);
                if (!dir.IsBotBody(group)) return;
                var userInfo = Refl.UserInfo(__instance);
                var playerInfo = Refl.PlayerInfo(__instance);
                var brain = dir.BindIdentity(group, userInfo);
                Refl.SetPlayerIdentity(playerInfo, brain.ShownLevel, brain.P.ClanTag, BotDirector.NickColour(brain.P));

                if (!Plugin.RandomKits.Value || userInfo == null) return;
                var kit = dir.KitFor(group, userInfo);
                if (kit == null) return;
                Ai.Loadout.Apply(userInfo, playerInfo, kit);
                Plugin.Log.LogInfo("bot " + brain.Name + " loadout: " + kit.Summary);
            }
            catch (System.Exception e)
            {
                Telemetry.Error("bot profile setup", e);
            }
        }
    }
}
