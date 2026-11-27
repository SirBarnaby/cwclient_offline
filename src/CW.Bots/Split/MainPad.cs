using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CW.Bots.Split
{
    /// <summary>
    /// Player one on anything but the game's own keyboard and mouse reading: a gamepad, a set of
    /// keys on a shared keyboard, the mouse alone, or one keyboard and mouse of several. The game
    /// reads its keys in CWInput.Update and its mouse in ClientMoveController.Update; player one's
    /// buttons and turns are put in at those two places, so everything after them (movement, aiming,
    /// prediction, the network) runs exactly as it does for keys. While player one is set to the
    /// keyboard and mouse and nobody has a keyboard of their own, nothing here does anything.
    /// </summary>
    internal static class MainPad
    {
        private static FieldInfo _fButtons, _fUpdate, _fLast, _fMx, _fMy;
        private static PropertyInfo _pSens, _pLocal, _pAmmo, _pIsAim;
        private static bool _bound, _broken;
        private static int _frame = -1;
        private static PlayerInput _now;
        private static BotAgent.ToggleKey _aimKey;

        /// <summary>The bots' own clients fill an input buffer through the same method; they are left alone.</summary>
        internal static bool BotReading;

        /// <summary>The game runs with player one on its keyboard and mouse, as it always did.</summary>
        internal static bool Stock
        {
            get { return _broken || (Controls.Device(1) == Controls.KeyboardMouse && Controls.KeyboardPlayer == 1 && !Controls.OwnKeyboards); }
        }

        private static PlayerInput Now()
        {
            if (_frame != Time.frameCount)
            {
                _frame = Time.frameCount;
                _now = Controls.Read(1, Mathf.Clamp(Time.deltaTime, 0.001f, 0.1f), IsAiming(), false, 1f);
            }
            return _now;
        }

        /// <summary>Prefix of CWInput.Update; false skips the game's own key reading.</summary>
        internal static bool Keys(object input)
        {
            if (BotReading || Stock || !Bind()) return true;
            bool pad = Controls.IsPad(Controls.Device(1));
            // On a gamepad with the keyboard and the mouse free, the game's own keys (and mouse buttons) work for player one as well.
            bool keysAreMine = pad && !Controls.OwnKeyboards && Controls.MousePlayer == 0 && !Controls.KeysWithOthers(1);
            int bits = 0;
            if (Screen.lockCursor)
            {
                PlayerInput i = Now();
                // Movement and actions are the same bits the keys set. Crouch, aim and walk go through as the
                // keys themselves would, so the game's own hold or toggle settings decide what they do.
                bits = i.Buttons & ~Btn.Sit;
                if (i.CrouchHeld) bits |= Btn.Sit;
                if (pad)
                {
                    GameKeys k = GameKeys.Current;
                    // The swap button is the game's own "next weapon" (what the mouse wheel sends), so it goes both ways.
                    if ((bits & Btn.Secondary) != 0) bits = (bits & ~Btn.Secondary) | Controls.NextWeapon;
                    bits |= k.HoldAim ? (i.WantsAim ? Btn.Aim : 0) : _aimKey.Drive(i.WantsAim, IsAiming(), Btn.Aim, Time.time);
                    if (k.HoldWalk && i.WantsWalk) bits |= Btn.Walk;
                }
                else
                {
                    bits |= i.Extra;
                    if (i.WantsAim) bits |= Btn.Aim;
                    if (i.WantsWalk) bits |= Btn.Walk;
                }
            }
            int update = (int)_fUpdate.GetValue(input) | bits;
            _fUpdate.SetValue(input, update);
            if (keysAreMine) return true;
            // The game's own key reading is left out: player one's buttons are their own device's alone.
            _fLast.SetValue(input, 0);
            _fButtons.SetValue(input, update);
            return false;
        }

        /// <summary>Prefix of ClientMoveController.Update; false skips the game's own mouse reading.</summary>
        internal static bool Look(object controller)
        {
            if (Stock || !Bind()) return true;
            int device = Controls.Device(1), owner = Controls.MousePlayer;
            bool mouse = Controls.IsMouse(device);
            // The game reads the mouse itself while it is player one's (or nobody's, with player one on a gamepad).
            bool gameReads = !Controls.OwnKeyboards && (owner == 1 || (owner == 0 && Controls.IsPad(device)));
            if (!(gameReads && mouse) && Screen.lockCursor)
            {
                PlayerInput i = Now();
                // A mouse's travel goes in as travel: the game's own sensitivity and aiming slowdown then apply to it.
                float sens = mouse ? GameKeys.Current.Sens : Convert.ToSingle(_pSens.GetValue(controller, null));
                if (sens < 0.01f) sens = 0.01f;
                // The game turns sensitivity x 5.4 degrees per unit of mouse travel; hand it the travel for our degrees.
                float perDegree = 1f / (sens * 5.4f);
                float up = GameKeys.Current.InvertMouse ? -i.TurnY : i.TurnY;
                _fMx.SetValue(controller, (float)_fMx.GetValue(controller) + i.TurnX * perDegree);
                _fMy.SetValue(controller, (float)_fMy.GetValue(controller) + up * perDegree);
            }
            return gameReads;
        }

        private static bool IsAiming()
        {
            try
            {
                if (_pLocal == null) return false;
                object game = Refl.ClientGame;
                object me = game == null ? null : _pLocal.GetValue(game, null);
                if (me == null || (me is UnityEngine.Object && !(UnityEngine.Object)me)) return false;
                object ammo = _pAmmo == null ? null : _pAmmo.GetValue(me, null);
                return ammo != null && _pIsAim != null && (bool)_pIsAim.GetValue(ammo, null);
            }
            catch (Exception) { return false; }
        }

        private static bool Bind()
        {
            if (_bound) return !_broken;
            _bound = true;
            try
            {
                Type input = AccessTools.TypeByName("CWInput"), move = AccessTools.TypeByName("ClientMoveController");
                _fButtons = AccessTools.Field(input, "buttons");
                _fUpdate = AccessTools.Field(input, "updateButtons");
                _fLast = AccessTools.Field(input, "lastbuttons");
                _fMx = AccessTools.Field(move, "mx");
                _fMy = AccessTools.Field(move, "my");
                _pSens = AccessTools.Property(move, "MouseSensitivity");
                Type game = AccessTools.TypeByName("BaseClientGame");
                _pLocal = game == null ? null : AccessTools.Property(game, "LocalPlayer");
                _pAmmo = Refl.TBaseNetPlayer == null ? null : AccessTools.Property(Refl.TBaseNetPlayer, "Ammo");
                _pIsAim = Refl.TBaseAmmunitions == null ? null : AccessTools.Property(Refl.TBaseAmmunitions, "IsAim");
                _broken = _fButtons == null || _fUpdate == null || _fLast == null || _fMx == null || _fMy == null || _pSens == null;
            }
            catch (Exception e)
            {
                _broken = true;
                Plugin.Log.LogError("player one's controls: " + e);
            }
            if (_broken) Plugin.Log.LogWarning("player one's controls could not be wired into this build of the game; player one stays on keyboard and mouse");
            return !_broken;
        }

        internal static void Failed(Exception e)
        {
            if (_broken) return;
            _broken = true;
            Plugin.Log.LogError("player one's own controls switched off after an error: " + e);
        }
    }
}
