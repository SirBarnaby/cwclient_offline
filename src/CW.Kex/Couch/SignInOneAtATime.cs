using System;
using System.Threading;
using HarmonyLib;

namespace CW.Kex.Couch
{
    /// <summary>
    /// The last step of signing in writes the game's own check module to the drive's root as
    /// HO_xxxxxxxx.dll, loads it, runs it and deletes it, after first deleting every HO_ file it
    /// finds there. Two copies of the game signing in at once (split screen starts one per player)
    /// meet there: one deletes the other's module while it is loaded, Windows refuses, and the
    /// refused copy's sign-in stops half way, so it stays on its loading screen for good.
    /// Here the step runs in one copy at a time; what it does is unchanged.
    /// </summary>
    [HarmonyPatch(typeof(VBuffer.VBuffer), "Init")]
    internal static class SignInOneAtATime
    {
        private const string Name = "Local\\CW.Kex.SignInStep";
        private const int MostWaitMs = 60000;

        [ThreadStatic] private static Mutex _held;

        private static void Prefix()
        {
            try
            {
                var gate = new Mutex(false, Name);
                bool got;
                try { got = gate.WaitOne(MostWaitMs, false); }
                catch (AbandonedMutexException) { got = true; } // a copy closed in the middle of it: the step is free
                if (got) _held = gate;
                else
                {
                    gate.Close();
                    Plugin.Log.LogWarning("split screen: another copy of the game was still signing in after a minute; signing in anyway");
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("split screen: sign-in step not lined up with the other copies: " + e.Message);
            }
        }

        private static void Finalizer()
        {
            Mutex gate = _held;
            _held = null;
            if (gate == null) return;
            try { gate.ReleaseMutex(); }
            catch (Exception) { /* not ours any more */ }
            gate.Close();
        }
    }
}
