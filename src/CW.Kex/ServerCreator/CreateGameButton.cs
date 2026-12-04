using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.ServerCreator
{
    /// <summary>
    /// Puts CREATE GAME in the main menu's own button column, right under SEARCH GAMES,
    /// drawn by the menu's own button code so it moves, hovers and clicks like its neighbours.
    /// </summary>
    [HarmonyPatch(typeof(MainGUI), "MainGUIMainButtons")]
    internal static class CreateGameButton
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var draw = AccessTools.Method(typeof(CreateGameButton), nameof(Draw));
            for (int i = 0; i < code.Count - 2; i++)
            {
                if (code[i].opcode != OpCodes.Ldstr || (code[i].operand as string) != "ShowSearchGames") continue;
                int call = i + 1;
                while (call < code.Count && code[call].opcode != OpCodes.Call) call++;
                int next = call + 1;
                if (next >= code.Count) break;

                // The instruction after the click block is a jump target for both menu states, and
                // our button takes its labels, so it runs whether SEARCH GAMES was clicked or not
                var first = new CodeInstruction(OpCodes.Ldarg_0);
                first.labels.AddRange(code[next].labels);
                code[next].labels.Clear();
                code.InsertRange(next, new[]
                {
                    first,
                    PosAddress(code),
                    new CodeInstruction(OpCodes.Call, draw),
                });
                Plugin.Log.LogInfo("main menu: CREATE GAME placed under SEARCH GAMES");
                return code;
            }
            Plugin.Log.LogWarning("main menu: SEARCH GAMES not found, CREATE GAME not added");
            return code;
        }

        /// <summary>A copy of the method's own "address of local 0" (the button position).</summary>
        private static CodeInstruction PosAddress(List<CodeInstruction> code)
        {
            foreach (var ci in code)
            {
                if (ci.opcode != OpCodes.Ldloca_S && ci.opcode != OpCodes.Ldloca) continue;
                var lb = ci.operand as LocalBuilder;
                if (lb != null && lb.LocalIndex == 0) return new CodeInstruction(ci.opcode, ci.operand);
                if (ci.operand is byte && (byte)ci.operand == 0) return new CodeInstruction(ci.opcode, ci.operand);
            }
            return new CodeInstruction(OpCodes.Ldloca_S, (byte)0);
        }

        /// <summary>
        /// Called with the menu's running button position (local 0 of MainGUIMainButtons). Player one
        /// gets CREATE GAME and SPLIT SCREEN; another player's copy of the game gets JOIN PLAYER 1
        /// instead, for when they have left player one's match and want back in.
        /// </summary>
        public static void Draw(MainGUI gui, ref Vector2 pos)
        {
            if (Main.IsGameLoaded) return;
            if (Couch.Couch.IsSeat)
            {
                if (!Couch.SeatSide.CanJoin) return;
                if (gui.IncrementedHeightButton(ref pos, gui.mainMenuButtons[0], gui.mainMenuButtons[1], null, Text.CouchJoinButton, 15, "#FFFFFF").Clicked)
                    Couch.SeatSide.JoinNow("JOIN PLAYER 1 pressed");
                return;
            }
            if (gui.IncrementedHeightButton(ref pos, gui.mainMenuButtons[0], gui.mainMenuButtons[1], null, Text.CreateGame, 15, "#FFFFFF").Clicked)
            {
                gui._alreadyQuit = false;
                CreateGameWindow.Open();
            }
            if (gui.IncrementedHeightButton(ref pos, gui.mainMenuButtons[0], gui.mainMenuButtons[1], null, Couch.Host.Running ? Text.CouchEnd : Text.CouchMenuButton, 15, "#FFFFFF").Clicked)
            {
                if (Couch.Host.Running)
                {
                    Couch.Host.End("ended from the main menu");
                    return;
                }
                EventFactory.Call("ShowSettings", null);
                Settings.KexSettingsPage.ShowGroup(Settings.KexSettingsPage.PlayersTab);
            }
        }
    }
}
