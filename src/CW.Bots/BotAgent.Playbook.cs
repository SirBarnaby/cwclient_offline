using CW.Bots.Ai;
using CW.Bots.Core;
using CW.Bots.Nav;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// The moves from <see cref="Playbook"/> that happen outside a face-to-face duel: how a corner
    /// is taken (slicing it, swinging wide, a jiggle, jumping out, prefiring), shooting at someone
    /// who went behind cover (through a thin wall, or to pin them), strafe-jumping down a long
    /// straight, and the rare stray shot. Whether a bot does any of them is one roll against the
    /// table; this file is only what the move looks like on the keyboard and mouse.
    /// </summary>
    internal sealed partial class BotAgent
    {
        private enum CornerPlay { None, Slice, Wide }

        internal readonly MoveLog Moves = new MoveLog();

        /// <summary>Firing at a place, not at someone in view (the kill, if it lands, went through cover).</summary>
        internal bool BlindFiring { get { return Time.time < _blindUntil; } }
        /// <summary>The current burst is meant to go through the cover.</summary>
        internal bool Wallbanging { get { return BlindFiring && _blindThroughCover; } }
        /// <summary>Holding the trigger through this fight (spray and pray).</summary>
        internal bool Spraying { get { return _spray; } }

        private CornerPlay _corner;
        private int _cornerForGoal = -1;
        private bool _cornerAim;
        private bool _edgeDone;
        private float _edgeProbeAt;
        private float _jiggleOutUntil, _jiggleBackUntil;

        private float _blindUntil;
        private float _nextBlindRoll;
        private Vector3 _blindAt;
        private bool _blindThroughCover;

        private float _strayAt = -1f;
        private float _strayUntil;

        private float _bhopUntil, _bhopFlipAt, _nextBhopRoll;
        private int _bhopSide = 1;
        private Vector3 _bhopTo;

        private bool _spray;

        /// <summary>The roll for one move, right now, for this person.</summary>
        internal bool TryMove(BotDirector dir, Move m)
        {
            var b = Brain;
            Needs have = Needs.None;
            if (dir.SourceMovement) have |= Needs.SourceMovement;
            if (_weapon.Pierces) have |= Needs.Penetration;
            if (m == Move.Grenade && Grenades.Carrying(this)) have |= Needs.Grenades;

            var ctx = new MoveContext
            {
                Skill = b.Skill.Skill,
                Who = b.P,
                Pressure = Mathf.Max(b.Mood.Tilt, Hearing.Panicking ? 1f : 0f),
                Have = have,
                ModeScale = dir.Mode.MoveScale[(int)m]
            };
            if (!Moves.Try(b.Rng, m, ctx, Time.time)) return false;
            Stats.Used(m);
            return true;
        }

        private void ResetPlays()
        {
            _corner = CornerPlay.None;
            _cornerForGoal = -1;
            _cornerAim = false;
            _edgeDone = false;
            _jiggleOutUntil = _jiggleBackUntil = 0f;
            _blindUntil = 0f;
            _strayAt = -1f;
            _bhopUntil = 0f;
            _spray = false;
        }

        // ------------------------------------------------------------------ corners

        /// <summary>
        /// Walking toward a place where an enemy is expected, with a wall still in between. Picks how
        /// to take the corner once per approach, and acts at the moment the next step would open the view.
        /// </summary>
        private int CornerPlays(BotDirector dir, float now, Vector3 moveDir, int buttons)
        {
            _cornerAim = false;
            bool hunting = _goal == Goal.Investigate || _goal == Goal.Hunt;
            if (!hunting) { _corner = CornerPlay.None; return buttons; }

            Vector3 threat = _goalPos + Vector3.up * 1.3f;
            float dist = new Vector2(_goalPos.x - Position.x, _goalPos.z - Position.z).magnitude;
            if (dist > 20f || dist < 1.5f) return buttons;

            if (_cornerForGoal != _goalSerial)
            {
                _cornerForGoal = _goalSerial;
                _edgeDone = false;
                _corner = TryMove(dir, Move.SlicePie) ? CornerPlay.Slice : (TryMove(dir, Move.WideSwing) ? CornerPlay.Wide : CornerPlay.None);
            }

            if (now < _jiggleBackUntil)
            {
                // The jiggle: out far enough to be seen, then straight back in.
                if (now >= _jiggleOutUntil) buttons = (buttons & ~MoveMask) | MoveKeys(Yaw, -moveDir);
                _cornerAim = true;
                return buttons;
            }

            if (_edgeDone || now < _edgeProbeAt) { _cornerAim = _corner == CornerPlay.Slice && !_edgeDone; return buttons; }
            _edgeProbeAt = now + 0.1f;

            if (!Physics.Linecast(Muzzle, threat, dir.Mask)) { _edgeDone = true; return buttons; }
            _cornerAim = _corner == CornerPlay.Slice;

            // Would one more step show the spot? Then this is the corner.
            if (Physics.Linecast(Muzzle + moveDir * 1.1f, threat, dir.Mask)) return buttons;
            _edgeDone = true;

            if (Eyes.HasMemory(Brain.Skill.SpotMemory) && !_weapon.IsKnife && TryMove(dir, Move.Prefire))
                StartBlindFire(threat, now, Brain.Rng.Range(0.25f, 0.5f), false);

            if (TryMove(dir, Move.JumpPeek)) buttons |= Btn.Jump;
            else if (_corner != CornerPlay.Wide && TryMove(dir, Move.JigglePeek))
            {
                _jiggleOutUntil = now + Brain.Rng.Range(0.22f, 0.32f);
                _jiggleBackUntil = _jiggleOutUntil + Brain.Rng.Range(0.3f, 0.45f);
            }
            return buttons;
        }

        /// <summary>Slicing the pie is done at a walk; a wide swing is done at a run.</summary>
        private bool CornerWalk { get { return _corner == CornerPlay.Slice && !_edgeDone && _cornerForGoal == _goalSerial; } }

        // ------------------------------------------------------------------ shooting at a place

        private void StartBlindFire(Vector3 at, float now, float length, bool throughCover)
        {
            _blindAt = at;
            _blindUntil = now + length;
            _blindThroughCover = throughCover;
        }

        /// <summary>
        /// Someone just went behind cover: a rifle goes through a thin wall, a team player pins the
        /// doorway, and somebody who has lost their temper just empties the magazine at it.
        /// </summary>
        private int BlindFire(BotDirector dir, float now)
        {
            if (now < _blindUntil)
            {
                Brain.Aim.Look(YawTo(Muzzle, _blindAt), PitchTo(Muzzle, _blindAt), _dt, 1f);
                return Gun.Reloading || _weapon.Empty ? 0 : Btn.Fire;
            }

            if (now < _nextBlindRoll) return 0;
            _nextBlindRoll = now + Brain.Rng.Range(1.2f, 2.6f);
            if (Eyes.Visible || !Eyes.HasMemory(5f) || _weapon.IsKnife || _weapon.Empty || Gun.Reloading || MagFraction < 0.35f) return 0;

            Vector3 at = Eyes.LastKnown;
            float dist = Vector3.Distance(Muzzle, at);
            if (dist < 4f || dist > 45f) return 0;

            if (Brain.Mood.Current == Episode.CrashOut)
            {
                if (Brain.Rng.Chance(0.25f)) StartBlindFire(at, now, Brain.Rng.Range(0.5f, 1.4f), false);
            }
            else if (ThinCover(at, dir.Mask) && TryMove(dir, Move.Wallbang)) StartBlindFire(at, now, Brain.Rng.Range(0.4f, 0.9f), true);
            else if (dir.IsTeamGame && TryMove(dir, Move.Suppress)) StartBlindFire(at, now, Brain.Rng.Range(0.25f, 0.55f), false);
            return 0;
        }

        /// <summary>One thin obstacle between the muzzle and the point: something a rifle round goes through.</summary>
        private bool ThinCover(Vector3 at, int mask)
        {
            RaycastHit near, far;
            if (!Physics.Linecast(Muzzle, at, out near, mask)) return false;
            if (!Physics.Linecast(at, Muzzle, out far, mask)) return false;
            return (near.point - far.point).sqrMagnitude < 0.7f * 0.7f;
        }

        // ------------------------------------------------------------------ the stray shot

        /// <summary>A startled moment (a fresh spawn, a hit from nowhere): very rarely a round goes off.</summary>
        internal void Startled(float within)
        {
            var dir = BotDirector.Instance;
            if (dir == null || Brain == null || _strayAt > 0f) return;
            if (TryMove(dir, Move.AccidentalShot)) _strayAt = Time.time + Brain.Rng.Range(0.05f, within);
        }

        private int StrayShot(float now)
        {
            if (_strayAt > 0f && now >= _strayAt)
            {
                _strayAt = -1f;
                if (!Eyes.Noticed && !_weapon.IsKnife && !_planting) _strayUntil = now + 0.07f;
            }
            return now < _strayUntil ? Btn.Fire : 0;
        }

        // ------------------------------------------------------------------ strafe jumping

        /// <summary>
        /// With CW Kex's Source movement on, air strafing gains speed: let go of forward in the air,
        /// hold a strafe key and turn the view the same way, swap sides each hop, jump again on landing.
        /// Only down a long clear stretch with nobody about.
        /// </summary>
        private int StrafeJump(BotDirector dir, float now, Vector3 moveDir, int buttons)
        {
            if (now >= _bhopUntil)
            {
                if (now < _nextBhopRoll) return buttons;
                _nextBhopRoll = now + 2f;
                if (!dir.SourceMovement || WantsWalk || CornerWalk || dir.Grid == null) return buttons;
                if (Eyes.HasMemory(8f) || Hearing.RecentlyHurt(6f) || _goal == Goal.Camp || _interactState != null) return buttons;
                if (!LongStraight(dir, out _bhopTo) || !TryMove(dir, Move.StrafeJump)) return buttons;
                _bhopUntil = now + Brain.Rng.Range(2.5f, 5f);
                _bhopFlipAt = now;
            }
            Vector3 to = new Vector3(_bhopTo.x - Position.x, 0f, _bhopTo.z - Position.z);
            if (to.sqrMagnitude < 16f || Eyes.Noticed || _ladder.Jammed) { _bhopUntil = 0f; return buttons; }
            moveDir = to.normalized;

            bool grounded = _cc != null && _cc.isGrounded;
            if (now >= _bhopFlipAt)
            {
                _bhopSide = -_bhopSide;
                _bhopFlipAt = now + Brain.Rng.Range(0.32f, 0.46f);
            }
            float travelYaw = Mathf.Atan2(moveDir.x, moveDir.z) * Mathf.Rad2Deg;
            Brain.Aim.Look(travelYaw + _bhopSide * 13f, RestPitch, _dt, 1f);
            int keys = grounded ? Btn.Up | Btn.Jump : (_bhopSide > 0 ? Btn.Right : Btn.Left);
            State = "strafe jumping";
            return (buttons & ~(MoveMask | Btn.Walk)) | keys;
        }

        /// <summary>Is there a clear run of ten metres or more along the route? Gives its far end.</summary>
        private bool LongStraight(BotDirector dir, out Vector3 end)
        {
            end = Vector3.zero;
            if (Path.Count == 0 || PathIndex >= Path.Count) return false;
            end = dir.Grid.Pos[Path[Mathf.Min(Path.Count - 1, PathIndex + 18)]];
            if (new Vector2(end.x - Position.x, end.z - Position.z).sqrMagnitude < 100f) return false;
            Vector3 feet = Feet;
            return Mathf.Abs(end.y - feet.y) < 0.6f && NavQuery.DirectWalk(feet, end, dir.Radius, dir.Height, dir.Mask);
        }
    }
}
