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
        private bool _crouchShoot;
        private float _crouchToggleAt;
        private bool _crouchDown;
        private float _pushUntil;
        private float _nextPushRoll;
        private float _fightHopAt;
        private float _switchAt;
        private bool _onSidearm;
        private bool _knifeRush;
        private readonly Vector3[] _footwork = new Vector3[4];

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
            _crouchShoot = b.Rng.Chance(b.Skill.CrouchShoot * (Eyes.Distance > 12f ? 1f : 0.3f));
            _stopToShoot = RollStopToShoot();

            if (dir.IsTeamGame && b.Rng.Chance(0.2f + 0.4f * b.P.Teamwork) && now - dir.LastContactCall(Team) > 8f)
            {
                if (dir.Talk.Radio(this, b.Rng.Chance(0.5f) ? RadioCall.Contact : RadioCall.EyesOn)) dir.NoteContactCall(Team);
            }
        }

        private void EndEngagement()
        {
            _engaged = null;
            _crouchDown = false;
            if (Brain != null && Brain.Aim != null) Brain.Aim.ErrorScale = Brain.Mood.AimScale;
        }

        private void RollAimPart(float now)
        {
            var s = Brain.Skill;
            _aimHead = Brain.Rng.Chance(s.HeadBias * (Eyes.Distance < 35f ? 1f : 0.5f));
            _nextAimPartRoll = now + Brain.Rng.Range(0.8f, 2.2f);
        }

        /// <summary>Does this person stop to shoot (counter-strafe) or run and gun? Rolled per strafe.</summary>
        private bool RollStopToShoot()
        {
            if (_weapon.IsSniper) return Brain.Skill.Skill > 0.25f;
            if (_weapon.IsShotgun || _weapon.IsKnife) return false;
            float p = Brain.Skill.CounterStrafe * Brain.Mood.DisciplineScale + (Eyes.Distance > 25f ? 0.2f : 0f);
            return Brain.Rng.Chance(p);
        }

        private int Footwork(BotDirector dir, float now, float dist, float err, float width)
        {
            var b = Brain;
            bool raging = b.Mood.Current == Episode.CrashOut;
            if (_weapon.IsKnife || (raging && dist < 25f)) return Charge(now, dist);

            if (Plugin.UseCover.Value && dir.Grid != null && !raging && WantsCover())
            {
                int c = CoverMove(dir);
                if (c >= 0) return c;
            }
            else if (Time.time - Cover.CoverPickedAt > 6f) Cover.Forget();

            if (now >= _strafeFlip)
            {
                float rhythm = Mathf.Lerp(0.9f, 0.3f, b.Skill.PeekSkill);
                _strafeFlip = now + rhythm * b.Rng.Range(0.6f, 1.5f);
                _strafeDir = b.Rng.Chance(0.8f) ? -_strafeDir : _strafeDir;
                _stopToShoot = RollStopToShoot();
            }

            int crouch = CrouchButtons(now, dist);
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

            int move = StrafeMove(dir, dist);
            if (move != 0 && b.P.JumpHabit > 0.3f && now >= _fightHopAt)
            {
                _fightHopAt = now + b.Rng.Range(0.8f, 3f);
                if (b.Rng.Chance(b.P.JumpHabit * 0.6f)) move |= Btn.Jump;
            }
            return move | crouch;
        }

        private int CrouchButtons(float now, float dist)
        {
            var b = Brain;
            if (b.P.CrouchSpam > 0.35f)
            {
                if (now >= _crouchToggleAt)
                {
                    _crouchDown = !_crouchDown && b.Rng.Chance(b.P.CrouchSpam);
                    _crouchToggleAt = now + b.Rng.Range(0.18f, 0.45f);
                }
                if (_crouchDown) return Btn.Sit;
            }
            return _crouchShoot && Gun.Firing && dist > 10f ? Btn.Sit : 0;
        }

        private bool WantsPush(float dist)
        {
            float now = Time.time;
            if (now < _pushUntil || now < PushUntil) return true;
            if (now >= _nextPushRoll)
            {
                _nextPushRoll = now + Brain.Rng.Range(1.5f, 4f);
                float chance = Style.PushChance * (0.4f + Brain.Mood.AggressionNow);
                if (Brain.Rng.Chance(chance)) _pushUntil = now + Brain.Rng.Range(1.5f, 4.5f);
            }
            return now < _pushUntil || dist > Style.IdealMax;
        }

        private int StrafeMove(BotDirector dir, float dist)
        {
            Vector3 toTarget = Eyes.ChestPoint - Position;
            toTarget.y = 0f;
            float flat = toTarget.magnitude;
            if (flat < 0.4f) return 0;
            toTarget /= flat;

            float wide = 1f + Brain.P.WideSwing * 0.6f;
            Vector3 side = new Vector3(-toTarget.z, 0f, toTarget.x) * _strafeDir * wide;
            float aggression = Mathf.Clamp01(Style.Aggression * 0.5f + Brain.Mood.AggressionNow * 0.5f);

            Vector3 primary;
            if (WantsPush(dist)) primary = (toTarget + side * 0.5f).normalized;
            else if (dist < Style.IdealMin) primary = (-toTarget + side * 0.4f).normalized;
            else primary = (side + toTarget * aggression * 0.6f).normalized;

            if (Hearing.Panicking) primary = (primary + side).normalized;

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
