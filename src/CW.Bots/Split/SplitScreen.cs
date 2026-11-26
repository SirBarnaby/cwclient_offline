using System;
using System.Collections;
using System.Collections.Generic;
using CW.Bots.Ai;
using CW.Bots.Core;
using UnityEngine;

namespace CW.Bots.Split
{
    /// <summary>
    /// Split-screen for up to four people on one PC. Player one plays the game as always (keyboard
    /// and mouse, the game's own view and HUD, in their part of the screen). Players two to four
    /// each take over one of the bodies the bots play, with a gamepad instead of the bot's brain:
    /// the same buttons and view angles go into the same input command, so everything a bot body
    /// can do, they can do. Each has an over-the-shoulder view (the game only builds first-person
    /// arms for player one) and a small HUD of their own. The rest of the lobby stays bots.
    /// </summary>
    internal static class SplitScreen
    {
        internal const string ViewName = "CW split view ";

        internal static readonly Seat[] Seats = { new Seat(2), new Seat(3), new Seat(4) };

        /// <summary>Bodies the lobby needs on top of the bot count: one per extra player.</summary>
        internal static int SeatsWanted { get; private set; }

        /// <summary>How many views are on screen right now (1 when split-screen is not running).</summary>
        internal static int Views { get; private set; }

        private static readonly Dictionary<Camera, Rect> SavedRects = new Dictionary<Camera, Rect>();
        private static float _nextBind;
        private static int _failures;
        private static bool _broken;

        static SplitScreen() { Views = 1; }

        internal static Seat SeatOf(BotAgent agent)
        {
            if (agent == null || agent.Seat < 2 || agent.Seat > 4) return null;
            Seat s = Seats[agent.Seat - 2];
            return ReferenceEquals(s.Agent, agent) ? s : null;
        }

        /// <summary>The part of the screen player one has, in GUI pixels (the whole screen when alone).</summary>
        internal static Rect MainGuiRect
        {
            get
            {
                if (Views <= 1) return new Rect(0f, 0f, Screen.width, Screen.height);
                float x, y, w, h;
                PadMath.ViewRect(Views, Plugin.SplitStacked.Value, 0, out x, out y, out w, out h);
                return new Rect(x * Screen.width, (1f - y - h) * Screen.height, w * Screen.width, h * Screen.height);
            }
        }

        // ------------------------------------------------------------------ every frame

        internal static void Tick()
        {
            var dir = BotDirector.Instance;
            bool hosting = dir != null && dir.CachedGame != null;
            int want = hosting && !_broken ? Mathf.Clamp(Plugin.SplitPlayers.Value, 1, 4) - 1 : 0;
            SeatsWanted = want;

            bool bindNow = Time.time >= _nextBind;
            if (bindNow) _nextBind = Time.time + 0.25f;
            int views = 1;
            for (int i = 0; i < Seats.Length; i++)
            {
                Seat s = Seats[i];
                if (i >= want) { Release(s); continue; }
                if (s.Agent != null && (s.Agent.QuitScheduled || !ReferenceEquals(dir.AgentByGroup(s.Agent.Group), s.Agent))) Release(s);
                if (s.Agent == null && bindNow) Bind(s, dir);
                if (s.Agent == null) continue;
                s.EnsureView();
                if (bindNow) s.ReadVitals();
                views++;
            }
            Views = views;
        }

        internal static void LateTick()
        {
            if (Views <= 1) { RestoreMain(); return; }
            bool stacked = Plugin.SplitStacked.Value;
            float x, y, w, h;
            PadMath.ViewRect(Views, stacked, 0, out x, out y, out w, out h);
            var main = new Rect(x, y, w, h);
            var full = new Rect(0f, 0f, 1f, 1f);
            Camera[] all = Camera.allCameras;
            for (int i = 0; i < all.Length; i++)
            {
                Camera c = all[i];
                if (c == null || c.targetTexture != null || c.name.StartsWith(ViewName, StringComparison.Ordinal)) continue;
                // Only cameras that filled the screen follow player one's part of it; a camera the game
                // already keeps in a corner stays where it is.
                if (SavedRects.ContainsKey(c)) { if (c.rect != main) c.rect = main; }
                else if (c.rect == full) { SavedRects[c] = full; c.rect = main; }
            }
            int index = 1;
            for (int i = 0; i < Seats.Length; i++)
            {
                Seat s = Seats[i];
                if (s.Agent == null || s.View == null) continue;
                PadMath.ViewRect(Views, stacked, index++, out x, out y, out w, out h);
                s.View.rect = new Rect(x, y, w, h);
            }
        }

        /// <summary>The seats' HUDs and the lines between the views.</summary>
        internal static void Draw()
        {
            if (Views <= 1) return;
            for (int i = 0; i < Seats.Length; i++)
                if (Seats[i].Agent != null && Seats[i].View != null) SplitHud.Draw(Seats[i]);
            SplitHud.Borders(Views, Plugin.SplitStacked.Value);
        }

        internal static void Place(int number)
        {
            if (number < 2 || number > 4 || _broken) return;
            try { Seats[number - 2].Place(BotDirector.Instance); }
            catch (Exception e) { Failed("view", e); }
        }

        internal static void Shutdown()
        {
            for (int i = 0; i < Seats.Length; i++) Release(Seats[i]);
            RestoreMain();
            Views = 1;
            SeatsWanted = 0;
        }

        /// <summary>Split-screen is an extra: when it keeps failing it switches itself off and the match goes on.</summary>
        internal static void Failed(string where, Exception e)
        {
            _failures++;
            if (_failures <= 3) Plugin.Log.LogError("split-screen " + where + ": " + e);
            if (_failures == 12)
            {
                _broken = true;
                Plugin.Log.LogError("split-screen switched off after repeated errors");
                Shutdown();
            }
        }

        // ------------------------------------------------------------------ events

        internal static void OnHurt(BotAgent agent)
        {
            Seat s = SeatOf(agent);
            if (s != null) s.HurtAt = Time.time;
        }

        internal static void OnKill(BotAgent victim, BotAgent killer, string victimName, string killerName)
        {
            Seat k = SeatOf(killer);
            if (k != null) { k.KillAt = Time.time; k.KillText = victimName; }
            Seat v = SeatOf(victim);
            if (v != null) { v.DiedAt = Time.time; v.KilledBy = killerName; }
        }

        // ------------------------------------------------------------------ seats

        private static void Bind(Seat s, BotDirector dir)
        {
            BotAgent pick = null;
            foreach (BotAgent a in dir.Agents)
            {
                if (a.Seat != 0 || a.QuitScheduled || a.Brain == null || a.Server == null) continue;
                // On the couch you play together: a body on player one's team first.
                if (pick == null || (a.SameTeamAsHuman && !pick.SameTeamAsHuman)) pick = a;
            }
            if (pick == null) return;
            pick.Seat = s.Number;
            s.Take(pick);
            Plugin.Log.LogInfo("split-screen: player " + s.Number + " plays as " + pick.Brain.Name + " (gamepad " + (s.Number - 1) + ")");
        }

        private static void Release(Seat s)
        {
            if (s.Agent != null)
            {
                if (s.Agent.Seat == s.Number) s.Agent.Seat = 0;
                Plugin.Log.LogInfo("split-screen: player " + s.Number + " left; the bot plays on");
            }
            s.Leave();
        }

        private static void RestoreMain()
        {
            if (SavedRects.Count == 0) return;
            foreach (KeyValuePair<Camera, Rect> kv in SavedRects)
                if (kv.Key != null) kv.Key.rect = kv.Value;
            SavedRects.Clear();
        }
    }

    /// <summary>One extra player: their gamepad, their body, their view.</summary>
    internal sealed class Seat
    {
        internal readonly int Number;
        internal BotAgent Agent;
        internal Camera View;

        /// <summary>Where the view looks.</summary>
        internal float Yaw, Pitch;
        /// <summary>Where the body is told to look so its shots land under the view's crosshair.</summary>
        internal float AimYaw, AimPitch;
        internal bool WantsAim, WantsWalk;
        internal Pad In;
        internal bool Alive;

        // What the HUD shows.
        internal float Health = -1f;
        internal int Clips, Bag;
        internal string Weapon, KillText, KilledBy;
        internal float HurtAt = -9f, KillAt = -9f, DiedAt = -9f;

        private bool _crouch, _snapped;
        private float _rimTime, _assist = 1f, _nextAssist, _back = 2.3f, _pivotY;
        private int _mainSeen;

        internal Seat(int number) { Number = number; }

        internal void Take(BotAgent agent)
        {
            Agent = agent;
            _snapped = false;
            _crouch = false;
            Health = -1f;
            HurtAt = KillAt = DiedAt = -9f;
        }

        internal void Leave()
        {
            Agent = null;
            if (View != null)
            {
                Brain.Modes.SplitListener(Number, null);
                UnityEngine.Object.Destroy(View.gameObject);
            }
            View = null;
        }

        internal void Snap(float yaw)
        {
            Yaw = AimYaw = yaw;
            Pitch = AimPitch = 0f;
            _snapped = true;
            _crouch = false;
        }

        /// <summary>This frame's buttons from the gamepad; also turns the view.</summary>
        internal int Drive(BotAgent a, BotDirector dir, float dt, WeaponView weapon)
        {
            if (!_snapped) Snap(a.Yaw);
            Pad before = In;
            In = XPad.Read(Number - 2);
            Clips = weapon.Clips;
            Bag = weapon.Bag;
            Weapon = weapon.Name;
            if (!In.Connected)
            {
                WantsAim = WantsWalk = false;
                return 0;
            }

            WantsAim = In.LT > 0.35f;
            if (Time.time >= _nextAssist)
            {
                _nextAssist = Time.time + 0.1f;
                _assist = Plugin.SplitAimAssist.Value ? Assist(a, dir) : 1f;
            }
            float push = Mathf.Sqrt(In.RX * In.RX + In.RY * In.RY);
            _rimTime = push > 0.92f ? _rimTime + dt : 0f;
            float rate = Mathf.Clamp(Plugin.SplitStickSpeed.Value, 0.3f, 3f) * (WantsAim ? 0.5f : 1f) * _assist * PadMath.RimBoost(_rimTime);
            float up = Plugin.SplitInvertY.Value ? -In.RY : In.RY;
            Yaw = Mathf.Repeat(Yaw + PadMath.LookCurve(In.RX) * 250f * rate * dt, 360f);
            Pitch = Mathf.Clamp(Pitch - PadMath.LookCurve(up) * 150f * rate * dt, -80f, 80f);

            int buttons = Btn.Move(In.LY, In.LX);
            WantsWalk = buttons != 0 && Mathf.Sqrt(In.LX * In.LX + In.LY * In.LY) < 0.55f;
            if (In.Pressed(Pad.B, before) || In.Pressed(Pad.RStick, before)) _crouch = !_crouch;
            if (In.Held(Pad.A)) { buttons |= Btn.Jump; _crouch = false; }
            if (_crouch) buttons |= Btn.Sit;
            if (In.RT > 0.3f) buttons |= Btn.Fire;
            if (In.Held(Pad.X)) buttons |= Btn.Reload;
            if (In.Held(Pad.RB)) buttons |= Btn.Grenade;
            if (In.Pressed(Pad.LB, before)) buttons |= Btn.Knife;
            if (In.Pressed(Pad.Y, before)) buttons |= weapon.IsPistol || weapon.IsKnife ? Btn.Primary : Btn.Secondary;
            if (In.Held(Pad.DDown)) buttons |= Btn.Interaction;
            if (In.Pressed(Pad.DUp, before)) buttons |= Btn.Auto;
            return buttons;
        }

        /// <summary>
        /// Aim slowdown, as console shooters do it: the view turns slower while the crosshair is on or
        /// right beside an enemy who is in plain sight. It never moves the crosshair by itself.
        /// </summary>
        private float Assist(BotAgent a, BotDirector dir)
        {
            IList players = dir == null || dir.CachedGame == null || View == null ? null : Refl.ServerPlayers(dir.CachedGame);
            if (players == null) return 1f;
            Vector3 eye = View.transform.position, forward = View.transform.forward;
            float best = 1f;
            for (int i = 0; i < players.Count; i++)
            {
                object sp = players[i];
                Vector3 at;
                if (sp == null || ReferenceEquals(sp, a.Server) || !a.IsHostile(sp, dir.IsTeamGame) || !Refl.TryPosition(sp, out at)) continue;
                at += Vector3.up * 1.1f;
                Vector3 to = at - eye;
                float dist = to.magnitude;
                if (dist < 1.5f || dist > 70f) continue;
                float bubble = 2.5f + Mathf.Atan2(0.9f, dist) * Mathf.Rad2Deg;
                float off = Vector3.Angle(forward, to);
                if (off >= bubble || Physics.Linecast(eye, at, dir.Mask)) continue;
                best = Mathf.Min(best, PadMath.AssistSlowdown(off, bubble, 0.45f));
            }
            return best;
        }

        internal void ReadVitals()
        {
            if (Agent == null) return;
            Alive = Agent.Alive;
            object info = Agent.Server == null ? null : Refl.PlayerInfo(Agent.Server);
            Health = Alive && info != null ? Refl.HealthOf(info) : -1f;
        }

        // ------------------------------------------------------------------ the view

        internal void EnsureView()
        {
            Camera main = Camera.main;
            if (View == null)
            {
                var go = new GameObject(SplitScreen.ViewName + Number);
                go.hideFlags = HideFlags.HideAndDontSave;
                View = go.AddComponent<Camera>();
                go.AddComponent<SeatCamera>().Number = Number;
                _mainSeen = 0;
                Brain.Modes.SplitListener(Number, go.transform);
            }
            // Same picture settings as player one's camera: what it draws, how far, the sky behind it.
            if (main != null && main.GetInstanceID() != _mainSeen && !main.name.StartsWith(SplitScreen.ViewName, StringComparison.Ordinal))
            {
                _mainSeen = main.GetInstanceID();
                Vector3 at = View.transform.position;
                Quaternion rot = View.transform.rotation;
                View.CopyFrom(main);
                View.transform.position = at;
                View.transform.rotation = rot;
                View.targetTexture = null;
                if (View.clearFlags == CameraClearFlags.Depth || View.clearFlags == CameraClearFlags.Nothing)
                    View.clearFlags = RenderSettings.skybox != null ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                View.depth = main.depth + 0.01f * Number;
                View.fieldOfView = 68f;
            }
        }

        /// <summary>
        /// Puts the camera behind the right shoulder, pulled in when a wall is in the way, and works
        /// out what the crosshair is on so the body can aim at that exact point from its own eyes.
        /// </summary>
        internal void Place(BotDirector dir)
        {
            if (View == null || Agent == null || dir == null) return;
            int mask = dir.Mask;
            float dt = Mathf.Clamp(Time.deltaTime, 0.001f, 0.1f);
            Vector3 feet = Agent.LivePosition;
            float eyeHeight = Agent.Alive && Refl.Crouched(Agent.Server) ? 1.05f : 1.5f;
            _pivotY = Mathf.Abs(_pivotY - eyeHeight) > 1f ? eyeHeight : Mathf.Lerp(_pivotY, eyeHeight, 1f - Mathf.Exp(-12f * dt));
            Vector3 pivot = feet + Vector3.up * _pivotY;
            Quaternion look = Quaternion.Euler(Pitch, Yaw, 0f);
            Vector3 forward = look * Vector3.forward;

            Vector3 toShoulder = look * new Vector3(0.42f, 0.18f, 0f);
            float reach = toShoulder.magnitude;
            RaycastHit hit;
            Vector3 shoulder = pivot + toShoulder;
            if (Physics.SphereCast(pivot, 0.15f, toShoulder / reach, out hit, reach, mask))
                shoulder = pivot + toShoulder / reach * Mathf.Max(0f, hit.distance - 0.02f);

            float wanted = WantsAim ? 1.1f : 2.3f;
            if (Physics.SphereCast(shoulder, 0.18f, -forward, out hit, wanted, mask)) wanted = Mathf.Max(0.15f, hit.distance);
            // In at once when something is behind the camera, back out gently when it clears.
            _back = wanted < _back ? wanted : Mathf.Lerp(_back, wanted, 1f - Mathf.Exp(-6f * dt));
            Vector3 camera = shoulder - forward * _back;
            View.transform.position = camera;
            View.transform.rotation = look;
            View.fieldOfView = Mathf.Lerp(View.fieldOfView, WantsAim ? 48f : 68f, 1f - Mathf.Exp(-10f * dt));

            // The crosshair's line starts past the player's own body.
            Vector3 from = camera + forward * (_back + 0.4f);
            float far = 300f;
            if (Physics.Raycast(from, forward, out hit, far, mask)) far = hit.distance;
            IList players = dir.CachedGame == null ? null : Refl.ServerPlayers(dir.CachedGame);
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    object sp = players[i];
                    Vector3 at;
                    if (sp == null || ReferenceEquals(sp, Agent.Server) || !Refl.IsAlive(sp) || !Refl.TryPosition(sp, out at)) continue;
                    float along;
                    if (RayHitsBall(from, forward, at + Vector3.up * 1.0f, 0.55f, out along) && along < far) far = along;
                }
            }
            Vector3 target = from + forward * far;
            Vector3 eye = feet + Vector3.up * (_pivotY + 0.1f);
            if ((target - eye).sqrMagnitude > 2.25f)
            {
                AimYaw = BotAgent.YawTo(eye, target);
                AimPitch = Mathf.Clamp(BotAgent.PitchTo(eye, target), -85f, 85f);
            }
            else
            {
                AimYaw = Yaw;
                AimPitch = Pitch;
            }
        }

        private static bool RayHitsBall(Vector3 from, Vector3 dir, Vector3 centre, float radius, out float along)
        {
            Vector3 to = centre - from;
            along = Vector3.Dot(to, dir);
            if (along <= 0f) return false;
            float missSq = to.sqrMagnitude - along * along;
            if (missSq > radius * radius) return false;
            along -= Mathf.Sqrt(radius * radius - missSq);
            return along > 0f;
        }
    }

    /// <summary>Sits on a seat's camera: the view is placed right before it is drawn, after every body has moved.</summary>
    internal sealed class SeatCamera : MonoBehaviour
    {
        internal int Number;

        private void OnPreCull() { SplitScreen.Place(Number); }
    }

    /// <summary>Lives on the plugin's object and gives split-screen its place in the frame.</summary>
    internal sealed class SplitRunner : MonoBehaviour
    {
        // Drawn by hand at fixed places: no layout pass is needed.
        private void Awake() { useGUILayout = false; }

        private void Update()
        {
            try { SplitScreen.Tick(); }
            catch (Exception e) { SplitScreen.Failed("seats", e); }
        }

        private void LateUpdate()
        {
            try { SplitScreen.LateTick(); }
            catch (Exception e) { SplitScreen.Failed("screen", e); }
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            try { SplitScreen.Draw(); }
            catch (Exception e) { SplitScreen.Failed("HUD", e); }
        }

        private void OnDestroy() { SplitScreen.Shutdown(); }
    }
}
