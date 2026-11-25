using CW.Bots.Ai;
using CW.Bots.Split;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// A body played by a person in split-screen. The gamepad's buttons and the view's angles go
    /// into the same input command the bot's brain would fill; the brain itself sits out.
    /// </summary>
    internal sealed partial class BotAgent
    {
        /// <summary>0 while the bot plays this body; 2, 3 or 4 when that split-screen player does.</summary>
        internal int Seat;

        /// <summary>Where the body is this instant (Position is from the last think).</summary>
        internal Vector3 LivePosition { get { return _ccTransform != null ? _ccTransform.position : Position; } }

        private int Piloted(BotDirector dir, float now)
        {
            Seat seat = SplitScreen.SeatOf(this);
            if (seat == null)
            {
                Seat = 0;
                return 0;
            }
            State = "player";
            _weapon = WeaponView.Read(Server, _weapon);
            WeaponName = _weapon.Name;

            int buttons = seat.Drive(this, dir, _dt, _weapon);
            object cmd = Refl.BotCmd(Bot);
            if (cmd != null) Refl.SetCmdEuler(cmd, new Vector3(Mathf.Repeat(seat.AimPitch - 90f, 360f), seat.AimYaw, 0f));
            LookDir = Quaternion.Euler(seat.AimPitch, seat.AimYaw, 0f) * Vector3.forward;
            // The bot's own hand follows along, so it carries on from here if the player leaves.
            if (Brain.Aim != null) Brain.Aim.Snap(seat.AimYaw, seat.AimPitch);

            buttons |= _aimKey.Drive(seat.WantsAim, _weapon.IsAim, Btn.Aim, now);
            buttons |= _walkKey.Drive(seat.WantsWalk && (buttons & MoveMask) != 0, Refl.IsWalking(_moveState), Btn.Walk, now);
            return buttons;
        }
    }
}
