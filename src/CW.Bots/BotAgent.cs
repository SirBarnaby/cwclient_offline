using System.Collections.Generic;
using CW.Bots.Ai;
using CW.Bots.Brain;
using CW.Bots.Core;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// One bot body, driven every frame through the bot's input command: the same buttons and view
    /// angles a person's keyboard and mouse produce. The person behind it (name, skill, temper,
    /// habits, hand on the mouse) lives in <see cref="Brain"/>; this class turns that person's
    /// intentions into input. Split over BotAgent*.cs: frame loop here, fighting, moving and antics.
    /// </summary>
    internal sealed partial class BotAgent
    {
        internal int Group;
        internal object Bot;
        internal object Server;
        internal BotBrain Brain;

        /// <summary>The middle of the body's capsule, about a metre above the floor (the game's controller position).</summary>
        internal Vector3 Position;

        /// <summary>
        /// The floor the body stands on, where the walk map's places lie. Floor queries were made from
        /// <see cref="Position"/>, a metre up, and a nearest place counts height double: within a metre
        /// or two nothing was ever found, so open ground and funnels went unnoticed, a ledge's jump came
        /// late and a long straight never counted as one.
        /// </summary>
        internal Vector3 Feet { get { return Position - Vector3.up * BodyLift; } }

        /// <summary>Middle of the body above the floor: half the capsule, less its offset, plus the controller's skin (0.08 by default).</summary>
        private float BodyLift { get { return _cc != null ? _cc.height * 0.5f - _cc.center.y + 0.08f : 0.95f; } }

        internal Vector3 Muzzle;
        internal Vector3 LookDir = Vector3.forward;
        internal bool Alive;
        internal int Team = -1;
        internal int PlayerId = -1;
        /// <summary>What the bot is doing, as a short label (constant strings, so setting it every frame is free).</summary>
        internal string State = "idle";
        private const string FightState = "fight";
        private float _fightDist, _fightErr;

        internal readonly Perception Eyes = new Perception();
        internal readonly Gunplay Gun = new Gunplay();
        internal readonly Awareness Hearing = new Awareness();
        internal readonly Tactics Cover = new Tactics();
        internal readonly Grenades Nade = new Grenades();
        internal Doctrine Style = new Doctrine();
        internal readonly BotStats Stats = new BotStats();

        // What chat and the director read about this bot.
        internal string WeaponName;
        internal string GunLevelText;
        internal int EnemiesAlive;
        internal bool SameTeamAsHuman;
        internal float LastHumanContactAt = -1f;
        internal float MagFraction = 1f;
        internal bool QuitScheduled;

        private CharacterController _cc;
        private Transform _ccTransform;
        private Transform _eye;
        private object _moveState;
        private object _mc;
        private int _refsForGroup = -1;
        private bool _wasAlive;
        private int _doctrineNature = -1;
        private int _lastFrame = -1;
        private int _lastButtons;
        private float _dt;
        private float _nextEpisodeRoll;
        private WeaponView _weapon;

        private ToggleKey _aimKey;
        private ToggleKey _walkKey;

        internal float LastTick { get; private set; }

        /// <summary>Out in the open right now (looked at twice a second, for the report).</summary>
        internal bool OpenNow { get; private set; }
        private float _openSampleAt;

        /// <summary>State with the numbers behind it, built only when the debug overlay or a report asks.</summary>
        internal string StateDetail()
        {
            if (ReferenceEquals(State, FightState))
                return Style.Name + " " + (Eyes.TargetName ?? "?") + " d=" + _fightDist.ToString("F0") + " e=" + _fightErr.ToString("F1")
                       + (Gun.Firing ? " FIRE" : string.Empty) + (_stopToShoot ? " stop" : " move");
            if (Time.frameCount - _steerFrame <= 1) return State + " " + PathIndex + "/" + Path.Count;
            return State;
        }

        internal float Yaw { get { return Brain != null && Brain.Aim != null ? Brain.Aim.Yaw : 0f; } }

        /// <summary>Alive and the body is placed (the view has been snapped to the spawn).</summary>
        internal bool Spawned { get { return _wasAlive; } }

        /// <summary>Busy with something other than looking: typing, reloading, away from keyboard.</summary>
        internal bool Distracted
        {
            get
            {
                if (Brain == null) return false;
                if (Brain.Mood.Current == Episode.Afk) return true;
                var dir = BotDirector.Instance;
                return Gun.Reloading || (dir != null && dir.Talk.IsTyping(Group, Time.time));
            }
        }

        internal float SightScale
        {
            get
            {
                var dir = BotDirector.Instance;
                return (Distracted ? 0.6f : 1f) * (dir != null ? dir.Senses.Sight : 1f);
            }
        }

        internal void BindServer(object serverPlayer)
        {
            if (!ReferenceEquals(Server, serverPlayer)) { Server = serverPlayer; Invalidate(); }
        }

        private void Invalidate()
        {
            _refsForGroup = -1;
            _cc = null;
            _ccTransform = null;
            _eye = null;
            _moveState = null;
            Eyes.Forget();
            Hearing.Clear();
            Cover.Forget();
            Nade.Reset();
            Gun.Reset();
            _doctrineNature = -1;
            ResetMovement();
        }

        internal void OnDamaged(object attacker, Vector3 from, float damage)
        {
            if (Seat != 0)
            {
                Split.SplitScreen.OnHurt(this);
                return;
            }
            bool sawItComing = Eyes.Noticed && ReferenceEquals(Eyes.Target, attacker);
            Hearing.OnDamaged(attacker, from, damage, sawItComing);
            if (!sawItComing) Eyes.PreferTarget(attacker);
            if (Brain == null) return;
            if (!sawItComing) Startled(0.35f);
            if (Brain.Aim != null) Brain.Aim.Flinch(Mathf.Clamp(damage * 0.06f, 0.4f, 3f));
            if (Brain.Mood.Current == Episode.Afk) EndAfk();
            if (Brain.Mood.Current == Episode.Troll && !Refl.IsBotPlayer(attacker)) Brain.Mood.ForceEnd(Time.time);
            if (!Refl.IsBotPlayer(attacker)) LastHumanContactAt = Time.time;
        }

        /// <summary>
        /// One frame of this bot. <paramref name="late"/>: the lobby is over its thinking budget for
        /// this frame, so a bot that is not in a fight and thought last frame keeps last frame's keys
        /// and view for one more frame. Nobody is put off two frames running.
        /// </summary>
        internal int Think(BotDirector dir, bool late)
        {
            if (_lastFrame == Time.frameCount) return _lastButtons;
            if (late && Seat == 0 && _wasAlive && _lastFrame == Time.frameCount - 1 && !Eyes.Visible && Brain != null && Brain.Aim != null)
            {
                Perf.Skipped();
                ApplyLook();
                return _lastButtons;
            }
            _lastFrame = Time.frameCount;
            _dt = Mathf.Clamp(Time.time - LastTick, 0.001f, 0.1f);
            LastTick = Time.time;
            _lastButtons = Decide(dir);
            Stats.Frame(this, _lastButtons, _dt);
            return _lastButtons;
        }

        private int Decide(BotDirector dir)
        {
            if (Server == null) { State = "no body"; return 0; }
            if (Brain == null)
            {
                // Identity hook missed this body (joined some other way): give it a person anyway.
                var ui = Refl.UserInfo(Server);
                if (ui == null) { State = "no brain"; return 0; }
                Brain = dir.BindIdentity(Group, ui);
            }

            var info = Refl.PlayerInfo(Server);
            Alive = info != null && !Refl.Dead(info) && Refl.PlayerType(info) != 2;
            Team = info == null ? -1 : Refl.PlayerType(info);

            if (!Alive)
            {
                if (_wasAlive) { _wasAlive = false; Invalidate(); }
                State = "dead";
                return 0;
            }
            if (!ResolveRefs()) { State = "unspawned"; return 0; }

            Position = _ccTransform.position;
            Muzzle = _eye != null ? _eye.position : Position + Vector3.up * 1.5f;
            if (!_wasAlive) OnSpawned(dir);

            float now = Time.time;
            if (Seat != 0) return Piloted(dir, now);
            var b = Brain;
            if (!Plugin.Antics.Value && b.Mood.Current != Episode.None) b.Mood.ForceEnd(now);
            b.Mood.Tick(_dt, now);
            TrackEpisode(dir);
            if (now >= _nextEpisodeRoll) RollEpisode(dir, now);

            _weapon = WeaponView.Read(Server, _weapon);
            WeaponName = _weapon.Name;
            int full = Mathf.Max(1, b.FullMag(_weapon));
            MagFraction = Mathf.Clamp01(_weapon.Clips / (float)full);
            RefreshDoctrine();
            LookDir = Quaternion.Euler(b.Aim.Pitch, b.Aim.Yaw, 0f) * Vector3.forward;

            Eyes.Scan(dir, this);
            if (Eyes.Noticed && !Eyes.TargetIsBot) LastHumanContactAt = now;
            if (now >= _openSampleAt)
            {
                _openSampleAt = now + 0.5f;
                OpenNow = StandingInOpen(3.5f);
            }

            int buttons;
            if (b.Mood.Current == Episode.Afk) buttons = AfkThink();
            else buttons = Act(dir, now);

            ApplyLook();
            buttons = StuckLogic(dir, buttons, now);
            buttons |= _aimKey.Drive(Gun.WantsAds && Eyes.Noticed, _weapon.IsAim, Btn.Aim, now);
            buttons |= _walkKey.Drive(WantsWalk && (buttons & MoveMask) != 0, Refl.IsWalking(_moveState), Btn.Walk, now);
            return buttons;
        }

        private int Act(BotDirector dir, float now)
        {
            int nadeButtons = Nade.Update(dir, this);
            if (Nade.Throwing)
            {
                Brain.Aim.Look(Nade.AimEuler.y, Nade.AimEuler.x, _dt, 1f);
                State = "grenade (" + Nade.Why + ")";
                return nadeButtons;
            }

            // Real players stop to type when nothing is happening.
            if (!Eyes.Noticed && Plugin.StopToType.Value && dir.Talk.IsTyping(Group, now) && !Hearing.RecentlyHurt(3f) && !OpenNow)
            {
                State = "typing";
                Brain.Aim.Look(Brain.Aim.Yaw, RestPitch, _dt, 0.1f);
                return 0;
            }

            int buttons;
            if (Eyes.Noticed && WillFight()) buttons = Fight(dir, now);
            else
            {
                buttons = Navigate(dir, now);
                if (!_planting) buttons |= Gun.Idle(this, _weapon);
            }
            buttons |= nadeButtons;
            buttons |= WeaponSwitch(now);
            return buttons;
        }

        private void OnSpawned(BotDirector dir)
        {
            _wasAlive = true;
            float yaw = Refl.Euler(_moveState).y;
            Brain.AimFor(yaw, 0f).Snap(yaw, 0f);
            Split.Seat seat = Split.SplitScreen.SeatOf(this);
            if (seat != null) seat.Snap(yaw);
            Brain.SpawnedAt = Time.time;
            Gun.Reset();
            ResetMovement();
            // A spawn in a part of the map with no way out on the walk map is not one to come back to.
            int node = dir.Grid != null ? dir.Grid.Nearest(Feet, 4f) : -1;
            if (node < 0 || !dir.Grid.DeadEnd(dir.Grid.RegionOf(node))) dir.NoteSpawn(Team, Feet);
            Startled(1.2f);
        }

        private void RollEpisode(BotDirector dir, float now)
        {
            _nextEpisodeRoll = now + Brain.Rng.Range(2f, 4f);
            bool calm = !Eyes.HasMemory(6f) && !Hearing.RecentlyHurt(8f) && now - Brain.SpawnedAt > 6f;
            var started = Brain.Mood.RollEpisode(Brain.Rng, now, Plugin.Antics.Value, calm, dir.IsTeamGame);
            if (started != Episode.None) OnEpisodeStarted(dir, started);
        }

        private void RefreshDoctrine()
        {
            if (_weapon.Nature == _doctrineNature) return;
            _doctrineNature = _weapon.Nature;
            Style = Doctrine.For(_weapon.Nature, _weapon.Range, Group);
        }

        /// <summary>An enemy for this bot right now (respects teams, and a trolling bot's truce with the human).</summary>
        internal bool IsHostile(object sp, bool teamGame)
        {
            var info = Refl.PlayerInfo(sp);
            if (info == null || Refl.Dead(info)) return false;
            int type = Refl.PlayerType(info);
            if (type == 2) return false;
            if (teamGame && type == Team) return false;
            if (Brain != null && Brain.Mood.Current == Episode.Troll && !Refl.IsBotPlayer(sp)) return false;
            return true;
        }

        /// <summary>Was the bot looking for someone there? Pre-aimed angles and heard positions react faster.</summary>
        internal bool ExpectsContactAt(Vector3 point)
        {
            Vector3 d = point - Muzzle;
            if (Vector3.Angle(LookDir, d) < 12f) return true;
            if (Hearing.HeardFrom(point, 4f, 9f)) return true;
            var dir = BotDirector.Instance;
            Vector3 c;
            return dir != null && dir.Blackboard.Contact(Team, 6f, out c) && (c - point).sqrMagnitude < 100f;
        }

        private void ApplyLook()
        {
            var cmd = Refl.BotCmd(Bot);
            if (cmd == null) return;
            var aim = Brain.Aim;
            Refl.SetCmdEuler(cmd, new Vector3(Mathf.Repeat(aim.Pitch - 90f, 360f), aim.Yaw, 0f));
        }

        private bool ResolveRefs()
        {
            // The server builds a new body (a pooled one) for every spawn, gun game's in-place gun swaps
            // too: the old body sits in the pool, still "alive" to Unity, at the pool's corner of the
            // world. Reading it made bots aim and walk from where that body was left (looking down at
            // nothing, "no way on from (0, 0, 0)"), so the controller is checked every frame.
            var mc = Refl.Controller(Server);
            if (_refsForGroup == Group && _cc != null && _ccTransform != null && _moveState != null && ReferenceEquals(mc, _mc)) return true;
            _mc = mc;
            if (mc == null) { _cc = null; _ccTransform = null; _moveState = null; return false; }

            _cc = Refl.CharController(mc);
            if (_cc == null) return false;
            _ccTransform = _cc.transform;
            _eye = Refl.RootCamera(mc);
            _moveState = Refl.State(mc);
            _refsForGroup = Group;
            return _moveState != null;
        }

        internal static float YawTo(Vector3 from, Vector3 to)
        {
            return Mathf.Atan2(to.x - from.x, to.z - from.z) * Mathf.Rad2Deg;
        }

        /// <summary>Unity pitch (positive looks down) from one point to another.</summary>
        internal static float PitchTo(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            float flat = new Vector2(d.x, d.z).magnitude;
            return -Mathf.Atan2(d.y, Mathf.Max(0.01f, flat)) * Mathf.Rad2Deg;
        }

        /// <summary>
        /// Walk and aim can be hold or toggle keys depending on the host's own settings; this drives
        /// them from the actual state so both work: hold while wanted, tap to switch off if it stuck on.
        /// </summary>
        internal struct ToggleKey
        {
            private bool _held;
            private float _quietUntil;

            internal int Drive(bool want, bool isOn, int bit, float now)
            {
                if (want)
                {
                    // Already on without us holding it: a toggle key; pressing again would switch it off.
                    if (isOn && !_held) return 0;
                    _held = true;
                    return bit;
                }
                if (_held) { _held = false; _quietUntil = now + 0.25f; return 0; }
                if (isOn && now >= _quietUntil) { _quietUntil = now + 0.35f; return bit; }
                return 0;
            }
        }
    }
}
