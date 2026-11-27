using System;
using System.Reflection;
using HarmonyLib;

namespace CW.Bots.Patches
{
    /// <summary>
    /// Where the game reads player one's keys. With player one on a gamepad its buttons are added
    /// here; when another player has the keyboard, the key reading is skipped for player one.
    /// CWInput.Update only polls Unity's Input; it reads none of the game's guarded properties.
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_MainKeys
    {
        private static MethodBase TargetMethod()
        {
            Type t = AccessTools.TypeByName("CWInput");
            return t == null ? null : AccessTools.Method(t, "Update");
        }

        private static bool Prepare() { return TargetMethod() != null; }

        private static bool Prefix(object __instance)
        {
            try { return Split.MainPad.Keys(__instance); }
            catch (Exception e) { Split.MainPad.Failed(e); return true; }
        }
    }

    /// <summary>Where the game reads player one's mouse (two lines that add the mouse travel).</summary>
    [HarmonyPatch]
    internal static class Patch_MainLook
    {
        private static MethodBase TargetMethod()
        {
            Type t = AccessTools.TypeByName("ClientMoveController");
            return t == null ? null : AccessTools.Method(t, "Update");
        }

        private static bool Prepare() { return TargetMethod() != null; }

        private static bool Prefix(object __instance)
        {
            try { return Split.MainPad.Look(__instance); }
            catch (Exception e) { Split.MainPad.Failed(e); return true; }
        }
    }

    /// <summary>
    /// The game's menu shortcuts (chat on Y and T) ask MainGUI.GetKeyDown, three comparisons on the
    /// current key event. A key that belongs to a player on a set of keys answers "not pressed"
    /// during play, so looking up with Y does not open the chat.
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_TakenKeys
    {
        private static bool _failed;

        private static MethodBase TargetMethod()
        {
            Type t = AccessTools.TypeByName("MainGUI");
            return t == null ? null : AccessTools.Method(t, "GetKeyDown", new[] { typeof(UnityEngine.KeyCode) });
        }

        private static bool Prepare() { return TargetMethod() != null; }

        private static void Postfix(UnityEngine.KeyCode code, ref bool __result)
        {
            if (!__result || _failed) return;
            try { if (Split.Controls.KeyTaken(code)) __result = false; }
            catch (Exception) { _failed = true; }
        }
    }

    /// <summary>
    /// A bot's own client fills its input buffer through the same CWInput.Update (the result is
    /// never used: the bot is driven on the server). Marked, so player one's gamepad is not read for it.
    /// BotNetPlayer.Update is a single call to PlayerInput.Update.
    /// </summary>
    [HarmonyPatch]
    internal static class Patch_BotKeys
    {
        private static MethodBase TargetMethod()
        {
            return Refl.TBotNetPlayer == null ? AccessTools.Method(AccessTools.TypeByName("BotNetPlayer"), "Update") : AccessTools.Method(Refl.TBotNetPlayer, "Update");
        }

        private static bool Prepare() { return AccessTools.TypeByName("BotNetPlayer") != null && TargetMethod() != null; }

        private static void Prefix() { Split.MainPad.BotReading = true; }

        private static Exception Finalizer(Exception __exception)
        {
            Split.MainPad.BotReading = false;
            return __exception;
        }
    }
}
