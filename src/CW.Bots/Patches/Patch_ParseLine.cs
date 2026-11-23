using System;
using System.Reflection;
using HarmonyLib;

namespace CW.Bots.Patches
{
    [HarmonyPatch]
    internal static class Patch_ParseLine
    {
        private static readonly char[] Sep = { ' ', '=' };

        private static MethodBase TargetMethod()
        {
            return AccessTools.Method(AccessTools.TypeByName("Console"), "ParseLine", new[] { typeof(string) });
        }

        private static bool Prefix(string line)
        {
            if (string.IsNullOrEmpty(line)) return true;

            var parts = line.Split(Sep, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return true;
            var cmd = parts[0].ToLowerInvariant();
            if (Array.IndexOf(Commands.Names, cmd) < 0) return true;

            var args = new string[parts.Length - 1];
            Array.Copy(parts, 1, args, 0, args.Length);
            for (int i = 0; i < args.Length; i++) args[i] = args[i].ToLowerInvariant();

            try { Commands.Run(cmd, args); }
            catch (Exception e)
            {
                Telemetry.Error(cmd, e);
                Refl.Print(cmd + " failed: " + e.Message);
            }

            return false;
        }
    }
}
