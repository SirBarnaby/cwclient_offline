using System.Collections;
using CW.Bots.Core;
using UnityEngine;

namespace CW.Bots.Ai
{
    /// <summary>
    /// What the bot can see, and when it actually notices it. Seeing is geometry (field of view,
    /// range, line of sight); noticing takes a human reaction time that depends on skill, how far
    /// out of the centre of view the enemy appeared, distance, movement and whether the bot was
    /// expecting someone there. Until then the bot carries on with whatever it was doing.
    /// </summary>
    internal sealed class Perception
    {
        internal object Target;
        internal Transform TargetEye;
        internal Vector3 HeadPoint;
        internal Vector3 ChestPoint;
        internal bool Visible;
        internal float VisibleSince = -1f;
        internal float NoticedAt = -1f;
        internal float LastSeen = -1f;
        internal Vector3 LastKnown;
        internal float Distance;
        internal bool TargetIsBot;
        internal string TargetName;

        private float _nextScan;
        private object _preferred;
        private float _preferredUntil;
        private float _lostAt = -1f;
        private object _lostTarget;

        /// <summary>Seen and the reaction time has passed: the bot knows and acts.</summary>
        internal bool Noticed { get { return Visible && NoticedAt >= 0f && Time.time >= NoticedAt; } }


        internal bool HasMemory(float within)
        {
            return LastSeen > 0f && Time.time - LastSeen < within;
        }

        private float _recheckAt;

        internal void Forget()
        {
            Target = null;
            _preferred = null;
            _preferredUntil = -1f;
            TargetEye = null;
            Visible = false;
            VisibleSince = -1f;
            NoticedAt = -1f;
            _lostTarget = null;
        }

        /// <summary>Whoever just shot us gets priority and is noticed with a startle, not a search.</summary>
        internal void PreferTarget(object who)
        {
            _preferred = who;
            _preferredUntil = Time.time + 4f;
            _nextScan = 0f;
        }

        internal void Scan(BotDirector dir, BotAgent self)
        {
            var skill = self.Brain.Skill;
            if (Time.time < _nextScan)
            {
                if (Target != null) Refresh(dir, self, skill);
                return;
            }
            _nextScan = Time.time + Mathf.Lerp(0.16f, 0.07f, skill.Skill);

            var game = dir.CachedGame;
            IList list = game == null ? null : Refl.ServerPlayers(game);
            if (list == null) { Forget(); return; }

            bool teamGame = dir.IsTeamGame;
            Vector3 eyePos = self.Muzzle;
            Vector3 look = self.LookDir;
            float halfFov = skill.FovDegrees * 0.5f;
            float sight = skill.SightRange * self.SightScale;
            float bestScore = float.MaxValue;
            object best = null;
            Transform bestEye = null;
            float bestDist = 0f;

            for (int i = 0; i < list.Count; i++)
            {
                var sp = list[i];
                if (sp == null || ReferenceEquals(sp, self.Server)) continue;
                if (!self.IsHostile(sp, teamGame)) continue;

                var mc = Refl.Controller(sp);
                var eye = mc == null ? null : Refl.RootCamera(mc);
                if (eye == null) continue;

                Vector3 chest = eye.position - Vector3.up * 0.45f;
                Vector3 delta = chest - eyePos;
                float dist = delta.magnitude;
                if (dist > sight) continue;

                bool wasHitBy = Time.time < _preferredUntil && ReferenceEquals(sp, _preferred);
                float angle = Vector3.Angle(look, delta);
                if (angle > halfFov && !wasHitBy && dist > 2.2f) continue;

                if (!CanSee(eyePos, eye.position, chest, dir.Mask)) continue;

                float score = dist * (1f + angle / 90f);
                // The most dangerous enemy first: one whose sights are on us beats a nearer one looking
                // away. Seeing that takes game sense; newcomers lock onto whoever they saw first.
                float facing = Vector3.Dot(eye.forward, (eyePos - eye.position) / Mathf.Max(0.01f, dist));
                if (facing > 0.97f) score *= Mathf.Lerp(0.9f, 0.4f, skill.GameSense);
                else if (facing > 0.85f) score *= Mathf.Lerp(0.95f, 0.7f, skill.GameSense);
                if (ReferenceEquals(sp, Target)) score *= Mathf.Lerp(0.4f, 0.75f, skill.GameSense);
                if (wasHitBy) score *= 0.2f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = sp;
                    bestEye = eye;
                    bestDist = dist;
                }
            }

            if (best == null) { LoseSight(); return; }

            if (!ReferenceEquals(best, Target) || !Visible) Acquire(self, best, bestEye, bestDist, halfFov);
            Target = best;
            TargetEye = bestEye;
            UpdatePoints(bestEye);
            Distance = bestDist;
            Visible = true;
            LastSeen = Time.time;
            LastKnown = ChestPoint;
            dir.Blackboard.Report(self.Team, ChestPoint);
        }

        private void Acquire(BotAgent self, object who, Transform eye, float dist, float halfFov)
        {
            VisibleSince = Time.time;
            TargetIsBot = Refl.IsBotPlayer(who);
            TargetName = Refl.Nick(who);

            // Lost behind cover a moment ago and back again: still in mind, no fresh reaction needed.
            if (ReferenceEquals(who, _lostTarget) && _lostAt > 0f && Time.time - _lostAt < 0.8f && NoticedAt >= 0f)
            {
                NoticedAt = Time.time + 0.04f;
                return;
            }

            Vector3 chest = eye.position - Vector3.up * 0.45f;
            Vector3 vel = Refl.Velocity(who);
            float ecc = Vector3.Angle(self.LookDir, chest - self.Muzzle);
            var w = new Sighting
            {
                Distance = dist,
                Eccentricity = ecc,
                HalfFov = halfFov,
                TargetMoving = new Vector2(vel.x, vel.z).sqrMagnitude > 1.5f,
                TargetFiring = self.Hearing.HeardFrom(chest, 1.2f, 25f),
                TargetCrouchedStill = Refl.Crouched(who) && vel.sqrMagnitude < 0.3f,
                Expected = self.ExpectsContactAt(chest) || (Time.time < _preferredUntil && ReferenceEquals(who, _preferred)),
                SelfBusy = self.Distracted
            };

            var b = self.Brain;
            float reaction = Reaction.Roll(b.Rng, b.Skill, w, b.Mood.ReactionScale);
            if (Time.time < _preferredUntil && ReferenceEquals(who, _preferred)) reaction *= 0.75f;
            NoticedAt = Time.time + reaction;
        }

        private void LoseSight()
        {
            if (Visible)
            {
                LastSeen = Time.time;
                _lostAt = Time.time;
                _lostTarget = Target;
            }
            Visible = false;
        }

        private void UpdatePoints(Transform eye)
        {
            HeadPoint = eye.position - Vector3.up * 0.06f;
            ChestPoint = eye.position - Vector3.up * 0.45f;
        }

        private void Refresh(BotDirector dir, BotAgent self, SkillProfile skill)
        {
            if (TargetEye == null) { Forget(); return; }

            // Where the target is: every frame (a Transform read), so the aim tracks it smoothly.
            UpdatePoints(TargetEye);
            Vector3 delta = ChestPoint - self.Muzzle;
            Distance = delta.magnitude;

            // Whether it is still an enemy in sight: reflection and linecasts, so about 20 times a second.
            if (Time.time < _recheckAt) return;
            _recheckAt = Time.time + 0.05f;
            if (!self.IsHostile(Target, dir.IsTeamGame)) { Forget(); return; }

            bool inRange = Distance <= skill.SightRange * self.SightScale;
            // Once engaged, a person keeps the target in mind even as it slips out of the view cone.
            bool inFov = Noticed || Vector3.Angle(self.LookDir, delta) <= skill.FovDegrees * 0.5f;
            bool seen = inRange && inFov && CanSee(self.Muzzle, TargetEye.position, ChestPoint, dir.Mask);

            if (seen)
            {
                if (!Visible) Acquire(self, Target, TargetEye, Distance, skill.FovDegrees * 0.5f);
                Visible = true;
                LastSeen = Time.time;
                LastKnown = ChestPoint;
            }
            else LoseSight();
        }

        /// <summary>Head or chest in line of sight (a head over a wall is a visible target).</summary>
        private static bool CanSee(Vector3 from, Vector3 head, Vector3 chest, int mask)
        {
            return !Physics.Linecast(from, chest, mask) || !Physics.Linecast(from, head, mask);
        }
    }
}
