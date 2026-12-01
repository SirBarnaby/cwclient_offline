using System.Collections.Generic;
using UnityEngine;

namespace CW.Kex.Movement
{
    /// <summary>
    /// Forgiving jumps, the way Half-Life 2 and Counter-Strike: Source feel. A jump pressed a moment
    /// before landing still happens on landing, a jump pressed a moment after running off an edge
    /// still leaves from it, and pressing jump while crouched stands you up and jumps. Holding the
    /// key does not hop again on landing: each jump is its own press.
    ///
    /// Kept per move controller, counted in the game's own movement ticks, so the host (which runs
    /// everyone) and this PC's prediction count the same way from the same key presses.
    /// </summary>
    internal static class Jumps
    {
        private const float EarlySeconds = 0.15f, LateSeconds = 0.12f;

        private sealed class Memory
        {
            internal int Tick, PressedAt = -1000, GroundAt = -1000;
            internal bool JumpedSinceGround;
        }

        private static readonly Dictionary<int, Memory> Memories = new Dictionary<int, Memory>();

        internal static bool Lenient => KexConfig.LenientJump != null && KexConfig.LenientJump.Value;

        private static Memory Of(BaseMoveController c)
        {
            int id = c.GetInstanceID();
            Memory m;
            if (Memories.TryGetValue(id, out m)) return m;
            if (Memories.Count > 256) Memories.Clear();
            m = new Memory();
            Memories[id] = m;
            return m;
        }

        /// <summary>Once per movement tick, before anything else: counts the tick and notes standing on ground.</summary>
        internal static void Tick(BaseMoveController c, bool onGround)
        {
            Memory m = Of(c);
            m.Tick++;
            // Rising from a jump is not standing on ground, whatever the ground check says this tick.
            if (onGround && c.state.velocity.y <= 0.01f)
            {
                m.GroundAt = m.Tick;
                m.JumpedSinceGround = false;
            }
        }

        /// <summary>Should this tick jump? <paramref name="pressed"/>: jump went down this tick.</summary>
        internal static bool Wants(BaseMoveController c, bool pressed, bool onGround, float dt)
        {
            if (!Lenient) return pressed && onGround;
            Memory m = Of(c);
            if (pressed) m.PressedAt = m.Tick;
            int early = Mathf.CeilToInt(EarlySeconds / Mathf.Max(dt, 0.001f));
            int late = Mathf.CeilToInt(LateSeconds / Mathf.Max(dt, 0.001f));
            bool asked = m.Tick - m.PressedAt <= early;
            bool canLeave = onGround || (!m.JumpedSinceGround && m.Tick - m.GroundAt <= late);
            return asked && canLeave;
        }

        internal static void Done(BaseMoveController c)
        {
            Memory m = Of(c);
            m.PressedAt = -1000;
            m.JumpedSinceGround = true;
        }

        /// <summary>A press that could not be used now (crouched with a ceiling above) is not kept for later.</summary>
        internal static void Forget(BaseMoveController c)
        {
            Of(c).PressedAt = -1000;
        }

        /// <summary>Room above a crouched player to stand up in.</summary>
        internal static bool Headroom(BaseMoveController c)
        {
            Vector3 from = c.controllerTransform.position;
            int mask = Fx.FxHost.SolidMask != 0 ? Fx.FxHost.SolidMask : ~(1 << 2);
            return !Physics.Raycast(from, Vector3.up, 1.2f, mask);
        }
    }
}
