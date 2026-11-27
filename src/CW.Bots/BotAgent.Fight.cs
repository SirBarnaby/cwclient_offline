using CW.Bots.Ai;
using CW.Bots.Brain;
using CW.Bots.Core;
using CW.Bots.Nav;
using UnityEngine;

namespace CW.Bots
{
    internal sealed partial class BotAgent
    {
        private object _engaged;
        private bool _aimHead;
        private float _nextAimPartRoll;
        private int _strafeDir = 1;
        private float _strafeFlip;
        private bool _stopToShoot;
        private float _counterUntil;
        private int _counterKeys;
        private float _crouchToggleAt;
        private bool _crouchDown;
        private float _pushUntil;
        private float _nextPushRoll;
        private float _fightHopAt;
        private float _switchAt;
        private bool _onSidearm;
        private bool _knifeRush;
        private readonly Vector3[] _footwork = new Vector3[4];
        private float _funnelCheckAt, _funnelUntil;
        private Vector3 _funnelOut;

        // What this person does in this particular fight, rolled against the playbook as it starts.
        private readonly DuelRhythm _duel = new DuelRhythm();
        private bool _strafes, _counter, _crouchShoot, _crouchSpam, _spamRolled;
        private int _beat;
        private float _retreatUntil;
        private float _retreatRolledFor = -1f;
        private bool _repeek;

        /// <summary>Some people do not fight back: a trolling bot keeps its truce until it is shot.</summary>
        private bool WillFight()
        {
            return Brain.Mood.Current != Episode.Troll || Eyes.TargetIsBot;
        }

        private int Fight(BotDirector dir, float now)
        {
            var b = Brain;
            var aim = b.Aim;
            if (!ReferenceEquals(Eyes.Target, _engaged)) StartEngagement(dir, now);
            if (now >= _nextAimPartRoll) RollAimPart(now);

            float dist = Eyes.Distance;
            Vector3 point = _aimHead ? Eyes.HeadPoint : Eyes.ChestPoint;
            float goalYaw = YawTo(Muzzle, point);
            float goalPitch = PitchTo(Muzzle, point);
            float width = (_aimHead ? 0.26f : 0.5f) / Mathf.Max(0.5f, dist) * Mathf.Rad2Deg;

            bool selfMoving = _cc != null && new Vector2(_cc.velocity.x, _cc.velocity.z).sqrMagnitude > 2f;
            aim.ErrorScale = b.Mood.AimScale * (Hearing.Panicking ? 1.6f : 1f) * (selfMoving ? 1.12f : 1f);
            aim.SpeedScale = b.Mood.Current == Episode.CrashOut ? 1.15f : 1f;
            aim.Engage(goalYaw, goalPitch, width, _dt);
            float err = aim.ErrorTo(goalYaw, goalPitch);

            int buttons = Gun.Trigger(this, _weapon, err, width, dist, aim.SettledFor);
            buttons |= Footwork(dir, now, dist, err, width);

            State = FightState;
            _fightDist = dist;
            _fightErr = err;
            return buttons;
        }

        private void StartEngagement(BotDirector dir, float now)
        {
            var b = Brain;
            _engaged = Eyes.Target;
            b.Aim.NewTarget();
            RollAimPart(now);

            // One roll per fight for each habit: this person, at this skill, under this much pressure.
            _duel.Reset();
            _beat = 0;
            _strafes = TryMove(dir, Move.StrafeDuel);
            _crouchShoot = TryMove(dir, Move.CrouchInFight);
            _counter = _weapon.IsSniper ? b.Skill.Skill > 0.25f : !_weapon.IsShotgun && !_weapon.IsKnife && TryMove(dir, Move.CounterStrafe);
            _spray = !_weapon.IsSniper && !_weapon.SingleShot && !_weapon.IsKnife && TryMove(dir, Move.SprayAndPray);
            _spamRolled = false;
            _crouchSpam = false;
            _stopToShoot = _counter;

            if (dir.IsTeamGame && b.Rng.Chance(0.2f + 0.4f * b.P.Teamwork) && now - dir.LastContactCall(Team) > 8f)
            {
                if (dir.Talk.Radio(this, b.Rng.Chance(0.5f) ? RadioCall.Contact : RadioCall.EyesOn)) dir.NoteContactCall(Team);
            }
        }

        private void EndEngagement()
        {
            _engaged = null;
            _crouchDown = false;
            _spray = false;
            if (Brain != null && Brain.Aim != null) Brain.Aim.ErrorScale = Brain.Mood.AimScale;
        }

        private void RollAimPart(float now)
        {
            var s = Brain.Skill;
            _aimHead = Brain.Rng.Chance(s.HeadBias * (Eyes.Distance < 35f ? 1f : 0.5f));
            _nextAimPartRoll = now + Brain.Rng.Range(0.8f, 2.2f);
        }

        private int Footwork(BotDirector dir, float now, float dist, float err, float width)
        {
            var b = Brain;
            bool raging = b.Mood.Current == Episode.CrashOut;
            if (_weapon.IsKnife || (raging && dist < 25f)) return Charge(now, dist);

            // Hit hard: back off behind something, then come out of the other side.
            if (!raging && dir.Grid != null && Hearing.HurtAt > _retreatRolledFor + 1.5f && Hearing.RecentlyHurt(0.5f))
            {
                _retreatRolledFor = Hearing.HurtAt;
                if (Plugin.UseCover.Value && TryMove(dir, Move.RetreatRepeek))
                {
                    _retreatUntil = now + b.Rng.Range(2.2f, 4f);
                    _repeek = true;
                    Cover.Forget();
                }
            }
            bool retreating = now < _retreatUntil;
            if (_repeek && !retreating)
            {
                _repeek = false;
                _strafeDir = -_strafeDir;
                _pushUntil = now + b.Rng.Range(1f, 2f);
            }

            if (Plugin.UseCover.Value && dir.Grid != null && !raging && (retreating || WantsCover()))
            {
                int c = CoverMove(dir);
                if (c >= 0) return c;
            }
            else if (Time.time - Cover.CoverPickedAt > 6f) Cover.Forget();

            // A doorway or a narrow gap is no place to fight from: seen from both ends, nowhere to step
            // aside. Whoever knows better (some regulars, every veteran) goes on through it or backs out
            // of it, shooting as they go, and fights from beside the opening.
            if (dir.Grid != null && b.Skill.Positioning > 0.15f && LeaveFunnel(dir, now, dist))
            {
                State = "out of the doorway";
                return MoveButtons(Yaw, _funnelOut) | CrouchButtons(dir, now, dist);
            }

            // The left-right dance: uneven beats, quick and sometimes faked for the good, long lines
            // or none at all for the new.
            int beat = _strafes ? _duel.Tick(b.Rng, b.Skill.Skill, now) : 0;
            if (beat != _beat)
            {
                _beat = beat;
                if (beat != 0) _strafeDir = beat;
                _stopToShoot = _counter && (_weapon.IsSniper || b.Rng.Chance(0.4f + 0.6f * b.Mood.DisciplineScale));
            }

            int crouch = CrouchButtons(dir, now, dist);
            bool aboutToShoot = Gun.Firing || err < width * 2.5f;

            if (aboutToShoot && _stopToShoot)
            {
                if (now < _counterUntil) return _counterKeys | crouch;
                Vector3 v = _cc != null ? _cc.velocity : Vector3.zero;
                v.y = 0f;
                if (v.sqrMagnitude > 4f)
                {
                    // Counter-strafe: a short tap the other way kills momentum for an accurate shot.
                    _counterKeys = MoveButtons(Yaw, -v.normalized);
                    _counterUntil = now + b.Rng.Range(0.05f, 0.09f);
                    return _counterKeys | crouch;
                }
                return crouch;
            }

            int move = StrafeMove(dir, dist, beat == 0 ? 0f : 1f);
            if (move != 0 && b.P.JumpHabit > 0.3f && now >= _fightHopAt)
            {
                _fightHopAt = now + b.Rng.Range(0.8f, 3f);
                if (b.Rng.Chance(b.P.JumpHabit * 0.6f)) move |= Btn.Jump;
            }
            return move | crouch;
        }

        /// <summary>
        /// Standing in a funnel with an enemy in view: picks the way out (on toward the enemy when
        /// pushing or when that end is nearer, else back) and keeps to it until the body is clear.
        /// False when the bot is not in one, or the passage is too long to leave in a few steps.
        /// </summary>
        private bool LeaveFunnel(BotDirector dir, float now, float dist)
        {
            var grid = dir.Grid;
            if (now >= _funnelCheckAt)
            {
                _funnelCheckAt = now + 0.2f;
                int node = grid.Nearest(Position, 1.2f);
                int axis = node < 0 ? -1 : NavPrune.FunnelAxis(grid.CoverHigh[node]);
                if (axis < 0) { _funnelUntil = 0f; return false; }
                if (now >= _funnelUntil)
                {
                    Vector3 along = new Vector3(NavGrid.DX[axis], 0f, NavGrid.DZ[axis]).normalized;
                    Vector3 toTarget = Eyes.ChestPoint - Position;
                    toTarget.y = 0f;
                    if (Vector3.Dot(along, toTarget) < 0f) along = -along;
                    float ahead = FunnelRun(grid, along), behind = FunnelRun(grid, -along);
                    if (ahead > 4f && behind > 4f) { _funnelUntil = 0f; return false; }
                    bool onward = behind > 4f || (ahead <= 4f && (WantsPush(dist) || ahead + 0.6f < behind));
                    _funnelOut = onward ? along : -along;
                    _funnelUntil = now + 1.5f;
                }
            }
            if (now >= _funnelUntil) return false;
            if (NavQuery.DirectWalk(Position, Position + _funnelOut * 1.2f, dir.Radius, dir.Height, dir.Mask)) return true;
            // That way is shut (someone in it, a crate): the other way, once.
            _funnelOut = -_funnelOut;
            return NavQuery.DirectWalk(Position, Position + _funnelOut * 1.2f, dir.Radius, dir.Height, dir.Mask);
        }

        /// <summary>Metres along a direction until the funnel ends in open ground; 99 when it ends in a wall or goes on.</summary>
        private float FunnelRun(NavGrid grid, Vector3 along)
        {
            for (int k = 1; k <= 5; k++)
            {
                int node = grid.Nearest(Position + along * (k * 0.8f), 1f);
                if (node < 0) return 99f;
                if (!grid.Funnel(node)) return k * 0.8f;
            }
            return 99f;
        }

        private int CrouchButtons(BotDirector dir, float now, float dist)
        {
            var b = Brain;
            // Crouch spam is a close-range thing: rolled the first time the fight gets close.
            if (!_spamRolled && dist < 12f)
            {
                _spamRolled = true;
                _crouchSpam = TryMove(dir, Move.CrouchSpam);
            }
            if (_crouchSpam && dist < 15f)
            {
                if (now >= _crouchToggleAt)
                {
                    _crouchDown = !_crouchDown;
                    _crouchToggleAt = now + b.Rng.Range(0.16f, 0.4f);
                }
                if (_crouchDown) return Btn.Sit;
            }
            return _crouchShoot && Gun.Firing && dist > 6f ? Btn.Sit : 0;
        }

        private bool WantsPush(float dist)
        {
            float now = Time.time;
            if (now < _pushUntil || now < PushUntil) return true;
            if (now >= _nextPushRoll)
            {
                _nextPushRoll = now + Brain.Rng.Range(1.5f, 4f);
                float chance = Style.PushChance * (0.4f + Brain.Mood.AggressionNow) * BotDirector.Instance.Mode.Aggression;
                if (Brain.Rng.Chance(chance)) _pushUntil = now + Brain.Rng.Range(1.5f, 4.5f);
            }
            return now < _pushUntil || dist > Style.IdealMax;
        }

        /// <summary>Keys for this stretch of the fight; <paramref name="strafe"/> 0 keeps the feet out of the sideways dance.</summary>
        private int StrafeMove(BotDirector dir, float dist, float strafe)
        {
            Vector3 toTarget = Eyes.ChestPoint - Position;
            toTarget.y = 0f;
            float flat = toTarget.magnitude;
            if (flat < 0.4f) return 0;
            toTarget /= flat;

            float wide = 1f + Brain.P.WideSwing * 0.6f;
            Vector3 side = new Vector3(-toTarget.z, 0f, toTarget.x) * _strafeDir * wide * strafe;
            float aggression = Mathf.Clamp01((Style.Aggression * 0.5f + Brain.Mood.AggressionNow * 0.5f) * dir.Mode.Aggression);

            Vector3 primary;
            if (WantsPush(dist)) primary = (toTarget + side * 0.5f).normalized;
            else if (dist < Style.IdealMin) primary = (-toTarget + side * 0.4f).normalized;
            else if (strafe <= 0f) return 0; // standing its ground at a range it likes
            else primary = (side + toTarget * aggression * 0.6f).normalized;

            if (Hearing.Panicking && strafe > 0f) primary = (primary + side).normalized;

            _footwork[0] = primary;
            _footwork[1] = (primary + side).normalized;
            _footwork[2] = -side.normalized;
            _footwork[3] = dist < Style.IdealMin ? side.normalized : -toTarget;

            for (int i = 0; i < _footwork.Length; i++)
            {
                Vector3 move = _footwork[i];
                if (move.sqrMagnitude < 0.01f) continue;
                if (!NavQuery.DirectWalk(Position, Position + move * 1.6f, dir.Radius, dir.Height, dir.Mask)) continue;
                if (i > 0) _strafeDir = -_strafeDir;
                return MoveButtons(Yaw, move);
            }
            return 0;
        }

        /// <summary>Knife fights and crash-outs: straight at them, weaving and jumping.</summary>
        private int Charge(float now, float dist)
        {
            Vector3 to = Eyes.ChestPoint - Position;
            to.y = 0f;
            if (to.sqrMagnitude < 0.3f) return 0;
            to.Normalize();
            if (now >= _strafeFlip)
            {
                _strafeFlip = now + Brain.Rng.Range(0.25f, 0.6f);
                _strafeDir = -_strafeDir;
            }
            Vector3 weave = new Vector3(-to.z, 0f, to.x) * (_strafeDir * 0.45f);
            int buttons = MoveButtons(Yaw, (to + weave).normalized);
            if (dist > 4f && now >= _fightHopAt)
            {
                _fightHopAt = now + Brain.Rng.Range(0.6f, 1.6f);
                if (Brain.Rng.Chance(0.35f + Brain.P.JumpHabit * 0.4f)) buttons |= Btn.Jump;
            }
            return buttons;
        }

        private bool WantsCover()
        {
            var p = Brain.P;
            if (Gun.Reloading && Eyes.Distance > 6f) return p.Caution > 0.25f || Brain.Skill.Skill > 0.5f;
            if (Hearing.Panicking) return p.Caution > 0.45f;
            return Hearing.RecentlyHurt(2.5f) && Hearing.DamageBurst > 40f && Style.Aggression * Brain.Mood.AggressionNow < 0.45f;
        }

        /// <summary>Break to cover: returns buttons, or -1 when there is no cover worth taking.</summary>
        private int CoverMove(BotDirector dir)
        {
            var grid = dir.Grid;
            if (Cover.CoverNode < 0 || Time.time - Cover.CoverPickedAt > 5f)
                Cover.Take(grid, Position, Eyes.ChestPoint, Style, 16f, dir.Mask);

            Vector3 at;
            if (!Cover.Holding(grid, out at)) return -1;

            if (!Cover.AtCover(grid, Position))
            {
                Vector3 toCover = at - Position;
                toCover.y = 0f;
                float dc = toCover.magnitude;
                State = "to cover";
                return dc > 0.2f ? MoveButtons(Yaw, toCover / dc) : 0;
            }

            State = Cover.CoverKindHeld == CoverKind.Crouch ? "in cover (low)" : "in cover";
            return Cover.CoverKindHeld == CoverKind.Crouch && !Gun.Firing ? Btn.Sit : 0;
        }

        /// <summary>Weapon keys: pistol instead of a reload mid-fight, knife for a rage rush, back to the main gun after.</summary>
        private int WeaponSwitch(float now)
        {
            if (BotDirector.Instance.IsGunGame || now < _switchAt) return 0;

            bool engaged = Eyes.Noticed;
            if (_knifeRush && Brain.Mood.Current == Episode.CrashOut && !_weapon.IsKnife)
            {
                _switchAt = now + 1.2f;
                return Btn.Knife;
            }
            if (Gun.WantsPistol && !_weapon.IsPistol)
            {
                _switchAt = now + 1.2f;
                _onSidearm = true;
                return Btn.Secondary;
            }

            bool knifeOver = _weapon.IsKnife && Brain.Mood.Current != Episode.CrashOut && Brain.Mood.Current != Episode.Troll;
            if ((_onSidearm || knifeOver) && !engaged && !Eyes.HasMemory(2.5f))
            {
                _switchAt = now + 1.5f;
                _onSidearm = false;
                _knifeRush = false;
                return Btn.Primary;
            }
            return 0;
        }

        /// <summary>Team players shout the native "Grenade!" call when they throw.</summary>
        internal void OnGrenadeThrown()
        {
            var dir = BotDirector.Instance;
            if (dir != null && dir.IsTeamGame && Brain.Rng.Chance(0.3f + 0.6f * Brain.P.Teamwork)) dir.Talk.Radio(this, RadioCall.Grenade);
        }

        private static int MoveButtons(float yaw, Vector3 worldDir)
        {
            float rad = yaw * Mathf.Deg2Rad;
            Vector3 fwd = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
            Vector3 rgt = new Vector3(Mathf.Cos(rad), 0f, -Mathf.Sin(rad));
            return Btn.Move(Vector3.Dot(worldDir, fwd), Vector3.Dot(worldDir, rgt));
        }
    }
}
