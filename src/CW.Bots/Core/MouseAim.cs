using System;

namespace CW.Bots.Core
{
    /// <summary>
    /// A virtual mouse hand. Angles in degrees; pitch uses Unity's convention (positive looks down).
    ///
    /// Acquiring a target is one ballistic flick whose duration follows Fitts' law
    /// (T = a + b log2(A/W + 1)) with a minimum-jerk speed profile, landing with an error that
    /// grows with the distance moved (humans mostly undershoot), followed by short corrective
    /// flicks after a sensing delay. Once on target the hand pursues it with gain below one and a
    /// lag, so strafing targets slip off-centre and get re-acquired, exactly like a person.
    /// Hand tremor and the flinch when hit ride on top.
    /// Low-sensitivity players split very large turns into two strokes with a mouse lift.
    /// </summary>
    public sealed class MouseAim
    {
        public float Yaw { get; private set; }
        public float Pitch { get; private set; }

        /// <summary>Per-frame multipliers from mood, panic, fatigue (1 = baseline).</summary>
        public float ErrorScale = 1f;
        public float SpeedScale = 1f;

        public bool Busy { get { return _phase == Phase.Primary || _phase == Phase.Correct; } }
        public float SettledFor { get { return _settledFor; } }

        private enum Phase { Free, Primary, Settle, Correct, Track, Dwell }

        private readonly Rng _rng;
        private SkillProfile _s;
        private readonly bool _lowSens;

        private Phase _phase = Phase.Free;
        private float _handYaw, _handPitch;
        private float _segT, _segDur;
        private float _fromYaw, _fromPitch, _toYaw, _toPitch;
        private float _waitUntil;
        private float _clock;
        private int _corrections;
        private bool _secondStroke;
        private float _pendingYaw, _pendingPitch;

        private float _estYawVel, _estPitchVel;
        private float _lastGoalYaw, _lastGoalPitch;
        private bool _haveLastGoal;
        private float _settledFor;

        private float _tremYaw, _tremPitch, _tremGoalYaw, _tremGoalPitch, _nextTremor;
        private float _flinchYaw, _flinchPitch;

        public MouseAim(Rng rng, SkillProfile skill, bool lowSens, float yaw, float pitch)
        {
            _rng = rng;
            _s = skill;
            _lowSens = lowSens;
            Snap(yaw, pitch);
        }


        /// <summary>Teleport the hand (spawn, respawn).</summary>
        public void Snap(float yaw, float pitch)
        {
            _handYaw = yaw;
            _handPitch = ClampPitch(pitch);
            _phase = Phase.Free;
            _flinchYaw = _flinchPitch = 0f;
            _haveLastGoal = false;
            Output();
        }

        /// <summary>Call when the bot switches to a different target, so the next Engage plans a fresh flick.</summary>
        public void NewTarget()
        {
            _phase = Phase.Free;
            _haveLastGoal = false;
            _settledFor = 0f;
            _corrections = 0;
        }

        /// <summary>Angular error between where the crosshair is and the goal.</summary>
        public float ErrorTo(float yaw, float pitch)
        {
            float dy = MathX.DeltaAngle(Yaw, yaw);
            float dp = pitch - Pitch;
            return (float)Math.Sqrt(dy * dy + dp * dp);
        }

        /// <summary>
        /// Aim at a target this frame. width = the target's angular size in degrees (tolerance).
        /// </summary>
        public void Engage(float goalYaw, float goalPitch, float width, float dt)
        {
            _clock += dt;
            goalPitch = ClampPitch(goalPitch);
            UpdateGoalVelocity(goalYaw, goalPitch, dt);

            float tol = Math.Max(0.35f, width * 0.5f);
            float err = HandError(goalYaw, goalPitch);

            switch (_phase)
            {
                case Phase.Free:
                case Phase.Dwell:
                    PlanFlick(goalYaw, goalPitch, width, true);
                    break;

                case Phase.Primary:
                case Phase.Correct:
                    if (!StepSegment(dt))
                    {
                        // Landed close enough: no need to stop and look, keep tracking and shoot.
                        if (!_secondStroke && HandError(goalYaw, goalPitch) <= tol * 1.4f) _phase = Phase.Track;
                        else
                        {
                            _phase = Phase.Settle;
                            _waitUntil = _clock + _s.CorrectionDelay * _rng.Range(0.75f, 1.3f);
                        }
                    }
                    else
                    {
                        // Skilled hands fold a little of the target's motion into the flick in flight.
                        float follow = _s.TrackGain * 0.5f;
                        _toYaw += _estYawVel * dt * follow;
                        _toPitch += _estPitchVel * dt * follow;
                    }
                    break;

                case Phase.Settle:
                    Pursue(goalYaw, goalPitch, dt, 0.35f);
                    if (_clock >= _waitUntil)
                    {
                        if (_secondStroke) { _secondStroke = false; PlanFlick(_pendingYaw, _pendingPitch, width, false); }
                        else if (err > tol * 1.4f && _corrections < 3) { _corrections++; PlanFlick(goalYaw, goalPitch, width, false); }
                        else _phase = Phase.Track;
                    }
                    break;

                case Phase.Track:
                    Pursue(goalYaw, goalPitch, dt, 1f);
                    if (err > tol * 3.2f + 1.5f) { _corrections = 0; PlanFlick(goalYaw, goalPitch, width, false); }
                    break;
            }

            _settledFor = _phase == Phase.Track && HandError(goalYaw, goalPitch) <= tol * 1.6f ? _settledFor + dt : 0f;
            Tremor(dt, 1f);
            Output();
        }

        /// <summary>
        /// Free look (walking, holding an angle, checking corners). Moves in glances with short dwells,
        /// the way people steer a view with a mouse, not a constant-rate spin.
        /// </summary>
        public void Look(float goalYaw, float goalPitch, float dt, float urgency)
        {
            _clock += dt;
            goalPitch = ClampPitch(goalPitch);
            _haveLastGoal = false;
            _settledFor = 0f;

            if (_phase == Phase.Primary || _phase == Phase.Correct)
            {
                if (!StepSegment(dt))
                {
                    _phase = Phase.Dwell;
                    _waitUntil = _clock + _rng.Range(0.05f, 0.3f) * MathX.Lerp(1.4f, 0.35f, urgency);
                }
            }
            else
            {
                float err = HandError(goalYaw, goalPitch);
                bool dwelling = _phase == Phase.Dwell && _clock < _waitUntil;
                // Small drifts of where to look (the way ahead bending, a lane edging across) are
                // followed with a steady hand; only a real change of direction is a stroke of the mouse.
                // Re-stroking for every few degrees is what made the view swing in steps.
                float threshold = MathX.Lerp(18f, 1.5f, urgency * urgency);
                if (!dwelling && err > threshold) PlanGlance(goalYaw, goalPitch, urgency);
                else if (err > 0.05f)
                {
                    float k = 1f - (float)Math.Exp(-dt * MathX.Lerp(2f, 7f, urgency));
                    _handYaw += MathX.DeltaAngle(_handYaw, goalYaw) * k;
                    _handPitch += (goalPitch - _handPitch) * k;
                }
            }
            Tremor(dt, 0.6f);
            Output();
        }

        /// <summary>Aim punch when hit: an impulse the hand recovers from.</summary>
        public void Flinch(float magnitude)
        {
            float m = magnitude * _s.FlinchScale;
            _flinchYaw += _rng.Gauss(0f, m);
            _flinchPitch -= Math.Abs(_rng.Gauss(0f, m * 0.8f));
        }

        // ------------------------------------------------------------------

        private void PlanFlick(float goalYaw, float goalPitch, float width, bool primary)
        {
            float dy = MathX.DeltaAngle(_handYaw, goalYaw);
            float dp = goalPitch - _handPitch;
            float amp = (float)Math.Sqrt(dy * dy + dp * dp);
            if (amp < 0.05f) { _phase = Phase.Track; return; }

            // Low-sensitivity arm aimers cannot do 150 degrees in one stroke: lift and re-centre the mouse.
            if (primary && _lowSens && amp > 125f)
            {
                float part = _rng.Range(0.55f, 0.7f);
                _secondStroke = true;
                _pendingYaw = goalYaw;
                _pendingPitch = goalPitch;
                dy *= part;
                dp *= part;
                amp *= part;
            }
            else if (primary)
            {
                _secondStroke = false;
            }

            float w = Math.Max(0.6f, width);
            float dur = (_s.FittsA + _s.FittsB * MathX.Log2(amp / w + 1f)) * _rng.Range(0.85f, 1.2f) / Math.Max(0.4f, SpeedScale);

            float sd = _s.EndpointError * ErrorScale * (primary ? 1f : 0.7f);
            float along = _s.EndpointBias + _rng.Gauss(0f, sd);
            float across = _rng.Gauss(0f, sd * 0.55f);
            float ux = dy / amp, uy = dp / amp;

            _fromYaw = _handYaw;
            _fromPitch = _handPitch;
            _toYaw = _handYaw + dy + (ux * along - uy * across) * amp;
            _toPitch = ClampPitch(_handPitch + dp + (uy * along + ux * across) * amp);
            _segT = 0f;
            _segDur = Math.Max(0.03f, Math.Max(dur, StrokeFloor()));
            _phase = primary ? Phase.Primary : Phase.Correct;
        }

        private void PlanGlance(float goalYaw, float goalPitch, float urgency)
        {
            float dy = MathX.DeltaAngle(_handYaw, goalYaw);
            float dp = goalPitch - _handPitch;
            float amp = (float)Math.Sqrt(dy * dy + dp * dp);
            float dur = (_s.FittsA + _s.FittsB * MathX.Log2(amp / 4f + 1f)) * MathX.Lerp(1.7f, 0.9f, urgency) * _rng.Range(0.85f, 1.25f);
            float sd = _s.EndpointError * 0.6f;
            _fromYaw = _handYaw;
            _fromPitch = _handPitch;
            _toYaw = _handYaw + dy + _rng.Gauss(0f, sd) * amp * 0.5f;
            _toPitch = ClampPitch(goalPitch + _rng.Gauss(0f, sd) * amp * 0.25f);
            _segT = 0f;
            _segDur = Math.Max(0.05f, Math.Max(dur, StrokeFloor()));
            _phase = Phase.Primary;
        }

        /// <summary>
        /// Shortest time the planned stroke may take: a minimum-jerk stroke peaks at 1.875 times its
        /// average speed, and that peak must stay under the hand's top speed whatever the mood or the
        /// landing error added to the distance.
        /// </summary>
        private float StrokeFloor()
        {
            float dy = _toYaw - _fromYaw, dp = _toPitch - _fromPitch;
            return (float)Math.Sqrt(dy * dy + dp * dp) / Math.Max(60f, _s.MaxTurnSpeed) * 1.875f;
        }

        /// <summary>Advance a minimum-jerk segment. Returns false when it has finished.</summary>
        private bool StepSegment(float dt)
        {
            _segT += dt;
            float u = MathX.MinJerk(_segT / _segDur);
            _handYaw = _fromYaw + (_toYaw - _fromYaw) * u;
            _handPitch = _fromPitch + (_toPitch - _fromPitch) * u;
            return _segT < _segDur;
        }

        private void Pursue(float goalYaw, float goalPitch, float dt, float strength)
        {
            float gain = _s.TrackGain * strength;
            _handYaw += _estYawVel * gain * dt;
            _handPitch += _estPitchVel * gain * dt;

            float k = 1f - (float)Math.Exp(-dt * MathX.Lerp(3f, 11f, _s.Skill) * strength);
            _handYaw += MathX.DeltaAngle(_handYaw, goalYaw) * k;
            _handPitch = ClampPitch(_handPitch + (goalPitch - _handPitch) * k);
        }

        private void UpdateGoalVelocity(float goalYaw, float goalPitch, float dt)
        {
            if (_haveLastGoal && dt > 1e-4f)
            {
                float vy = MathX.DeltaAngle(_lastGoalYaw, goalYaw) / dt;
                float vp = (goalPitch - _lastGoalPitch) / dt;
                float a = 1f - (float)Math.Exp(-dt / Math.Max(0.02f, _s.TrackLag));
                _estYawVel += (vy - _estYawVel) * a;
                _estPitchVel += (vp - _estPitchVel) * a;
            }
            else
            {
                _estYawVel = _estPitchVel = 0f;
            }
            _lastGoalYaw = goalYaw;
            _lastGoalPitch = goalPitch;
            _haveLastGoal = true;
        }

        private float HandError(float yaw, float pitch)
        {
            float dy = MathX.DeltaAngle(_handYaw, yaw);
            float dp = pitch - _handPitch;
            return (float)Math.Sqrt(dy * dy + dp * dp);
        }

        private void Tremor(float dt, float scale)
        {
            if (_clock >= _nextTremor)
            {
                _nextTremor = _clock + _rng.Range(0.08f, 0.16f);
                float a = _s.Tremor * scale * ErrorScale;
                _tremGoalYaw = _rng.Gauss(0f, a);
                _tremGoalPitch = _rng.Gauss(0f, a * 0.7f);
            }
            float k = 1f - (float)Math.Exp(-dt * 14f);
            _tremYaw += (_tremGoalYaw - _tremYaw) * k;
            _tremPitch += (_tremGoalPitch - _tremPitch) * k;

            float recover = 1f - (float)Math.Exp(-dt * MathX.Lerp(5f, 12f, _s.Skill));
            _flinchYaw -= _flinchYaw * recover;
            _flinchPitch -= _flinchPitch * recover;
        }

        private void Output()
        {
            Yaw = MathX.Repeat(_handYaw + _tremYaw + _flinchYaw, 360f);
            Pitch = ClampPitch(_handPitch + _tremPitch + _flinchPitch);
            _handYaw = MathX.Repeat(_handYaw, 360f);
            if (_phase == Phase.Primary || _phase == Phase.Correct)
            {
                // keep the segment endpoints in the same frame as the wrapped hand
                float shift = _handYaw - (_fromYaw + (_toYaw - _fromYaw) * MathX.MinJerk(_segT / _segDur));
                _fromYaw += shift;
                _toYaw += shift;
            }
        }

        private static float ClampPitch(float p) { return MathX.Clamp(p, -85f, 85f); }
    }
}
