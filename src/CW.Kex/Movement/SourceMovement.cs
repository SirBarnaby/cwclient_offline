using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Movement
{
    /// <summary>
    /// Source/GoldSource-style ground and air movement. The game sets your speed to the
    /// target instantly; this keeps a real velocity, adds friction and gradual acceleration,
    /// and lets you steer in the air by strafing. Jump, gravity, crouch, wind, fall damage
    /// and every speed modifier stay the game's own.
    ///
    /// The horizontal velocity lives in <c>state.moveDir</c> as a fraction of run speed, so it
    /// is serialized and predicted exactly like the native direction. Client and server both
    /// run this (the host simulates everyone), so prediction stays in step.
    /// </summary>
    [HarmonyPatch]
    internal static class SourceMovement
    {
        internal static bool Enabled => KexConfig.SourceMovement != null && KexConfig.SourceMovement.Value;

        [HarmonyPatch(typeof(BaseMoveController), "Move")]
        [HarmonyPrefix]
        private static bool MovePrefix(BaseMoveController __instance, CWInput UInput, float dt)
        {
            if (!Enabled || __instance.player == null) return true;
            Move(__instance, UInput, dt);
            return false;
        }

        /// <summary>Third-person run animation speed reads moveDir; ours already holds the real speed.</summary>
        [HarmonyPatch(typeof(BaseMoveController), "SpeedMult", MethodType.Getter)]
        [HarmonyPrefix]
        private static bool SpeedMultPrefix(BaseMoveController __instance, ref float __result)
        {
            if (!Enabled || __instance.player == null) return true;
            MoveState s = __instance.state;
            float mult = 1.4f;
            if (s.isSeat) mult = CVars.g_seatMult * 1.9f * __instance.seatBonusMult;
            else if (s.isWalk) mult = CVars.g_walkMult * 2.5f;
            __result = new Vector3(s.moveDir.x, 0f, s.moveDir.z).magnitude * mult;
            return false;
        }

        private static void Move(BaseMoveController c, CWInput input, float dt)
        {
            MoveState state = c.state;
            BaseNetPlayer player = c.player;
            float run = CVars.g_runSpeed;

            // Input is always read: air strafing needs it.
            int forward = 0, side = 0;
            if (input.GetKey(UKeyCode.up)) forward++;
            if (input.GetKey(UKeyCode.down)) forward--;
            if (input.GetKey(UKeyCode.right)) side++;
            if (input.GetKey(UKeyCode.left)) side--;
            bool rayGround = c.RayCastGroundCheck();
            Jumps.Tick(c, state.isGrounded || c.IsGrounded || rayGround);

            var axes = new Vector2(side, forward);
            axes.Normalize();
            Vector3 wishDir = Quaternion.Euler(270f, state.euler.y, 0f) * new Vector3(axes.x, -axes.y, 0f);
            wishDir.y = 0f;

            c.SitCheck(input, dt);
            // A crouched player who presses jump stands up and jumps, as in Half-Life 2 and Counter-Strike.
            if (state.isSeat && Jumps.Lenient && input.GetKeyDown(UKeyCode.jump) && OnGroundBefore(c, state, rayGround) && Jumps.Headroom(c))
            {
                state.isSeat = false;
                c.OnStand();
            }
            if (Main.UserInfo.settings.binds.holdWalk) state.isWalk = input.GetKey(UKeyCode.walk);
            else if (input.GetKeyDown(UKeyCode.walk)) state.isWalk = !state.isWalk;

            bool grounded = c.IsGrounded;
            if (grounded) state.velocity.y = 0f;

            bool onGroundNow = state.isGrounded || grounded || rayGround;
            bool jumped = false;
            if (!state.isSeat && Jumps.Wants(c, input.GetKeyDown(UKeyCode.jump), onGroundNow, dt))
            {
                Jumps.Done(c);
                if (grounded)
                {
                    c.OnJumpUp();
                    state.jumpState = JumpState._Jump_Up;
                }
                state.velocity.y = Utility.CalculateJumpVerticalSpeed() * player.frog;
                c._timeSinceLastJump = Time.fixedTime;
                jumped = true;
            }
            else if (state.isSeat) Jumps.Forget(c);

            c.PrepareVelocity();
            float wishSpeed = WishSpeed(c, forward, side);
            if (axes.sqrMagnitude < 0.0001f) wishSpeed = 0f;

            // Velocity in m/s, horizontal only.
            Vector3 vel = new Vector3(state.moveDir.x, 0f, state.moveDir.z) * run;
            bool onGround = state.isGrounded && !jumped;
            if (onGround)
            {
                ApplyFriction(ref vel, dt, run);
                Accelerate(ref vel, wishDir, wishSpeed, KexConfig.Accelerate.Value, dt);
            }
            else
            {
                float cap = Mathf.Min(wishSpeed, KexConfig.AirSpeedCap.Value * run);
                AirAccelerate(ref vel, wishDir, wishSpeed, cap, KexConfig.AirAccelerate.Value, dt);
                float maxAir = KexConfig.MaxAirSpeedMultiplier.Value * run * state.speedReducer * player.boots;
                float speedNow = vel.magnitude;
                if (speedNow > maxAir && speedNow > 0f) vel *= maxAir / speedNow;
            }
            state.moveDir = vel / run;

            Vector3 speed = vel;
            c.PostVelocity(ref speed);

            // From here on, the game's own vertical motion, wind and bookkeeping.
            if (state.velocity.y < -10f) state.velocity.y = -10f;
            state.velocity.y -= 9.81f * dt;
            speed.y = state.velocity.y;

            bool inWind = false;
            Collider[] triggers = Physics.OverlapSphere(c.DownCap, CVars.px_capsuleradius, 1 << LayerMask.NameToLayer("triggers"));
            for (int i = 0; i < triggers.Length; i++)
            {
                if (triggers[i].transform.name == "wind")
                {
                    inWind = true;
                    state.wind += triggers[i].transform.forward * dt * CVars.px_windpower;
                }
            }
            state.wind *= 0.95f;
            if (inWind)
            {
                state.wind.y = 0f;
                speed += state.wind;
            }
            else if (state.wind.magnitude < dt)
            {
                state.wind = Vector3.zero;
            }

            c.controller.Move(speed * dt);
            if (onGround && KexConfig.GroundStick.Value) StayOnGround(c, state, vel.magnitude * dt);
            state.pos = c.controllerTransform.position;
            state.isGrounded = c.IsGrounded;
            state.isFly = !state.isGrounded;
            c.prevPosition = state.pos;
            c.proxy.position = state.pos;
            c.OnGrounded(speed, dt);
        }

        /// <summary>
        /// Source's StayOnGround. Gravity alone pulls a walker down 16 cm a second from rest, far less
        /// than a slope or a step drops away under a run, so every tick left the ground and the next
        /// one flew: no friction, air control, a bobbing view. If the walker was on the ground, did
        /// not jump and is now just above it, they are put back down; a real drop is left alone.
        /// </summary>
        private static void StayOnGround(BaseMoveController c, MoveState state, float travelled)
        {
            if (c.IsGrounded || state.velocity.y > 0.01f) return;
            // Reach: a step's height, or what a 45 degree slope drops over this tick, whichever is more.
            float reach = Mathf.Max(KexConfig.StickHeight.Value, travelled * 1.05f);
            if (reach <= 0.001f) return;

            Vector3 before = c.controllerTransform.position;
            c.controller.Move(Vector3.down * reach);
            if ((c.controller.collisionFlags & CollisionFlags.Below) != 0)
            {
                state.velocity.y = 0f;
                return;
            }
            // Nothing within reach: this is a ledge. Undo the probe and let them fall.
            c.controllerTransform.position = before;
        }

        private static bool OnGroundBefore(BaseMoveController c, MoveState state, bool rayGround)
        {
            return state.isGrounded || c.IsGrounded || rayGround;
        }

        /// <summary>The speed the game would have given you, with a softer landing penalty.</summary>
        private static float WishSpeed(BaseMoveController c, int forward, int side)
        {
            MoveState state = c.state;
            BaseNetPlayer player = c.player;
            float speed = CVars.g_runSpeed * state.speedReducer * player.boots * Mathf.Max(state.jumpReducer, Jumps.Lenient ? 0.85f : 0.6f);
            if (state.isSeat) speed *= CVars.g_seatMult * c.seatBonusMult;
            else if (state.isWalk) speed *= CVars.g_walkMult;
            else if (forward < 0 || (forward == 0 && side != 0)) speed *= 0.85f;

            int buffs = (int)player.playerInfo.buffs;
            if ((BIT.AND(buffs, 524288) || BIT.AND(buffs, 2097152)) && Peer.Info.Hardcore) speed *= CVars.g_walkMult / 2f;
            if (BIT.AND(buffs, 32768)) speed *= CVars.g_walkMult * 0.7f;
            return speed;
        }

        private static void ApplyFriction(ref Vector3 vel, float dt, float run)
        {
            float speed = vel.magnitude;
            if (speed < 0.01f)
            {
                vel = Vector3.zero;
                return;
            }
            float control = Mathf.Max(speed, KexConfig.StopSpeed.Value * run);
            float newSpeed = Mathf.Max(speed - control * KexConfig.Friction.Value * dt, 0f);
            vel *= newSpeed / speed;
        }

        private static void Accelerate(ref Vector3 vel, Vector3 wishDir, float wishSpeed, float accel, float dt)
        {
            float add = wishSpeed - Vector3.Dot(vel, wishDir);
            if (add <= 0f) return;
            vel += wishDir * Mathf.Min(accel * dt * wishSpeed, add);
        }

        private static void AirAccelerate(ref Vector3 vel, Vector3 wishDir, float wishSpeed, float cap, float accel, float dt)
        {
            float add = cap - Vector3.Dot(vel, wishDir);
            if (add <= 0f) return;
            vel += wishDir * Mathf.Min(accel * wishSpeed * dt, add);
        }
    }
}
