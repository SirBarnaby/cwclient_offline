using System;
using System.Reflection;
using CW.Bots.Core;
using HarmonyLib;
using UnityEngine;

namespace CW.Bots.Split
{
    /// <summary>What one player's hands ask for this frame, whatever they are holding.</summary>
    internal struct PlayerInput
    {
        /// <summary>Their device is there (a plugged-in gamepad, or the keyboard and mouse).</summary>
        internal bool Connected;
        /// <summary>Movement and action buttons, without aim and walk.</summary>
        internal int Buttons;
        internal bool WantsAim, WantsWalk;
        /// <summary>The crouch control itself, for player one (the game decides whether it holds or toggles).</summary>
        internal bool CrouchHeld;
        /// <summary>How far the view turns this frame, in degrees: to the right, and up.</summary>
        internal float TurnX, TurnY;
    }

    /// <summary>
    /// Every player on this PC has their own controls: the keyboard and mouse, or one of four
    /// gamepads, with their own look speed, invert and button layout. Only one player can have the
    /// keyboard and mouse (the PC has one of each): the first player set to it gets it.
    /// </summary>
    internal static class Controls
    {
        internal const int KeyboardMouse = 0;

        private static readonly Pad[] Before = new Pad[4];
        private static readonly bool[] Crouch = new bool[4];
        private static readonly bool[] AimToggle = new bool[4];
        private static readonly bool[] WalkToggle = new bool[4];
        private static readonly float[] Rim = new float[4];

        internal static int Device(int player)
        {
            if (player < 1 || player > 4) return -1;
            return Mathf.Clamp(Plugin.PlayerDevice[player - 1].Value, 0, 4);
        }

        /// <summary>People playing right now: 1, or more while split-screen runs.</summary>
        internal static int Players { get { return 1 + Mathf.Clamp(SplitScreen.SeatsWanted, 0, 3); } }

        /// <summary>The player who has the keyboard and mouse; 0 when nobody is set to them.</summary>
        internal static int KeyboardPlayer
        {
            get
            {
                int n = Players;
                for (int p = 1; p <= n; p++)
                    if (Device(p) == KeyboardMouse) return p;
                return 0;
            }
        }

        /// <summary>"keyboard and mouse" or "gamepad 2", for the messages in a view.</summary>
        internal static string DeviceName(int player)
        {
            int d = Device(player);
            return d == KeyboardMouse ? "keyboard and mouse" : "gamepad " + d;
        }

        /// <summary>
        /// Reads a player's device. <paramref name="assist"/> is the aim slowdown factor (1 for none);
        /// <paramref name="sidearmOut"/> says the pistol or knife is in hand (the swap button then takes the main gun).
        /// </summary>
        internal static PlayerInput Read(int player, float dt, bool aiming, bool sidearmOut, float assist)
        {
            var r = new PlayerInput();
            int i = player - 1;
            int device = Device(player);
            if (device < 0) return r;
            if (device == KeyboardMouse)
            {
                if (KeyboardPlayer == player) ReadKeyboard(i, aiming, sidearmOut, ref r);
                return r;
            }

            Pad pad = XPad.Read(device - 1);
            Pad before = Before[i];
            Before[i] = pad;
            if (!pad.Connected) return r;
            r.Connected = true;

            int layout = Mathf.Clamp(Plugin.PlayerLayout[i].Value, 0, 2);
            float moveX = pad.LX, moveY = pad.LY, lookX = pad.RX, lookY = pad.RY;
            int lookClick = Pad.RStick;
            if (layout == 2)
            {
                moveX = pad.RX; moveY = pad.RY; lookX = pad.LX; lookY = pad.LY;
                lookClick = Pad.LStick;
            }

            r.WantsAim = pad.LT > 0.35f;
            float push = Mathf.Sqrt(lookX * lookX + lookY * lookY);
            Rim[i] = push > 0.92f ? Rim[i] + dt : 0f;
            float rate = Mathf.Clamp(Plugin.PlayerLook[i].Value, 0.3f, 3f) * (r.WantsAim ? 0.5f : 1f) * assist * PadMath.RimBoost(Rim[i]);
            float up = Plugin.PlayerInvert[i].Value ? -lookY : lookY;
            r.TurnX = PadMath.LookCurve(lookX) * 250f * rate * dt;
            r.TurnY = PadMath.LookCurve(up) * 150f * rate * dt;

            int buttons = Btn.Move(moveY, moveX);
            r.WantsWalk = buttons != 0 && Mathf.Sqrt(moveX * moveX + moveY * moveY) < 0.55f;
            int jump = layout == 1 ? Pad.LB : Pad.A;
            int knife = layout == 1 ? Pad.A : Pad.LB;
            r.CrouchHeld = pad.Held(Pad.B) || pad.Held(lookClick);
            if (pad.Pressed(Pad.B, before) || pad.Pressed(lookClick, before)) Crouch[i] = !Crouch[i];
            if (pad.Held(jump)) { buttons |= Btn.Jump; Crouch[i] = false; }
            if (Crouch[i]) buttons |= Btn.Sit;
            if (pad.RT > 0.3f) buttons |= Btn.Fire;
            if (pad.Held(Pad.X)) buttons |= Btn.Reload;
            if (pad.Held(Pad.RB)) buttons |= Btn.Grenade;
            if (pad.Pressed(knife, before)) buttons |= Btn.Knife;
            if (pad.Pressed(Pad.Y, before)) buttons |= sidearmOut ? Btn.Primary : Btn.Secondary;
            if (pad.Held(Pad.DDown)) buttons |= Btn.Interaction;
            if (pad.Pressed(Pad.DUp, before)) buttons |= Btn.Auto;
            r.Buttons = buttons;
            return r;
        }

        /// <summary>A player other than player one on the keyboard and mouse, with the keys set on the game's CONTROLS tab.</summary>
        private static void ReadKeyboard(int i, bool aiming, bool sidearmOut, ref PlayerInput r)
        {
            r.Connected = true;
            // Menus, chat and the scoreboard free the cursor: the soldier stands still meanwhile.
            if (!Screen.lockCursor) return;
            GameKeys k = GameKeys.For(i + 1);

            int b = 0;
            if (Input.GetKey(k.Up)) b |= Btn.Up;
            if (Input.GetKey(k.Down)) b |= Btn.Down;
            if (Input.GetKey(k.Left)) b |= Btn.Left;
            if (Input.GetKey(k.Right)) b |= Btn.Right;
            if (k.HoldSit) Crouch[i] = Input.GetKey(k.Sit);
            else if (Input.GetKeyDown(k.Sit)) Crouch[i] = !Crouch[i];
            if (Input.GetKey(k.Jump)) { b |= Btn.Jump; if (!k.HoldSit) Crouch[i] = false; }
            if (Crouch[i]) b |= Btn.Sit;
            r.CrouchHeld = Input.GetKey(k.Sit);
            if (Input.GetKey(k.Fire)) b |= Btn.Fire;
            if (Input.GetKey(k.Reload)) b |= Btn.Reload;
            if (Input.GetKey(k.Grenade)) b |= Btn.Grenade;
            if (Input.GetKeyDown(k.Knife)) b |= Btn.Knife;
            if (Input.GetKeyDown(k.Pistol)) b |= Btn.Secondary;
            if (Input.GetKeyDown(k.Weapon)) b |= Btn.Primary;
            float wheel = Input.GetAxis("Mouse ScrollWheel");
            if (Input.GetKeyDown(k.Toggle) || wheel > 0.01f || wheel < -0.01f) b |= sidearmOut ? Btn.Primary : Btn.Secondary;
            if (Input.GetKey(k.Interaction)) b |= Btn.Interaction;
            if (Input.GetKeyDown(k.Burst)) b |= Btn.Auto;
            r.Buttons = b;

            if (k.HoldAim) AimToggle[i] = Input.GetKey(k.Aim);
            else if (Input.GetKeyDown(k.Aim)) AimToggle[i] = !AimToggle[i];
            r.WantsAim = AimToggle[i];
            if (k.HoldWalk) WalkToggle[i] = Input.GetKey(k.Walk);
            else if (Input.GetKeyDown(k.Walk)) WalkToggle[i] = !WalkToggle[i];
            r.WantsWalk = WalkToggle[i];

            // The game turns 5.4 degrees per unit of mouse travel at sensitivity 1.
            float turn = 5.4f * k.Sens * Mathf.Clamp(Plugin.PlayerLook[i].Value, 0.3f, 3f) * (aiming ? 0.6f : 1f);
            float my = Input.GetAxis("Mouse Y");
            if (k.InvertMouse != Plugin.PlayerInvert[i].Value) my = -my;
            r.TurnX = Input.GetAxis("Mouse X") * turn;
            r.TurnY = my * turn;
        }

        /// <summary>A new body, a new life: nothing held over.</summary>
        internal static void Reset(int player)
        {
            if (player < 1 || player > 4) return;
            Crouch[player - 1] = AimToggle[player - 1] = WalkToggle[player - 1] = false;
            Rim[player - 1] = 0f;
        }
    }

    /// <summary>The keys set on the game's own CONTROLS tab, read by name once a second, for each player.</summary>
    internal sealed class GameKeys
    {
        internal KeyCode Up = KeyCode.W, Down = KeyCode.S, Left = KeyCode.A, Right = KeyCode.D, Sit = KeyCode.C, Walk = KeyCode.LeftShift,
                         Interaction = KeyCode.F, Knife = KeyCode.V, Pistol = KeyCode.Alpha1, Weapon = KeyCode.Alpha2, Toggle = KeyCode.Mouse2,
                         Reload = KeyCode.R, Burst = KeyCode.Z, Fire = KeyCode.Mouse0, Aim = KeyCode.Mouse1, Jump = KeyCode.Space, Grenade = KeyCode.G;
        internal float Sens = 1f;
        internal bool InvertMouse, HoldAim, HoldWalk = true, HoldSit;

        private static readonly GameKeys[] Per = new GameKeys[5];
        private static readonly object[] Source = new object[5];
        private static PropertyInfo _binds;
        private static bool _looked;
        private float _nextRead = -1f;

        /// <summary>Player one's keys: the ones on the game's CONTROLS tab.</summary>
        internal static GameKeys Current { get { return For(1); } }

        /// <summary>
        /// The keys of <paramref name="player"/>: their own profile's when CW Kex has handed them over
        /// (each player sets theirs on the CONTROLS tab while their tab of the main menu is open),
        /// otherwise player one's.
        /// </summary>
        internal static GameKeys For(int player)
        {
            if (player < 1 || player > 4) player = 1;
            GameKeys k = Per[player] ?? (Per[player] = new GameKeys());
            if (Time.realtimeSinceStartup >= k._nextRead)
            {
                k._nextRead = Time.realtimeSinceStartup + 1f;
                try { k.Refresh(Source[player]); }
                catch (Exception) { /* the defaults above are the game's own defaults */ }
            }
            return k;
        }

        /// <summary>The binds object of a player's own profile; null goes back to player one's.</summary>
        internal static void SetSource(int player, object binds)
        {
            if (player < 2 || player > 4) return;
            Source[player] = binds;
            if (Per[player] != null) Per[player]._nextRead = -1f;
        }

        private void Refresh(object own)
        {
            if (!_looked)
            {
                _looked = true;
                if (Refl.TMain != null) _binds = AccessTools.Property(Refl.TMain, "Binds");
            }
            object b = own ?? (_binds == null ? null : _binds.GetValue(null, null));
            if (b == null) return;
            Type t = b.GetType();
            Up = Key(t, b, "up", Up); Down = Key(t, b, "down", Down); Left = Key(t, b, "left", Left); Right = Key(t, b, "right", Right);
            Sit = Key(t, b, "sit", Sit); Walk = Key(t, b, "walk", Walk); Interaction = Key(t, b, "interaction", Interaction);
            Knife = Key(t, b, "knife", Knife); Pistol = Key(t, b, "pistol", Pistol); Weapon = Key(t, b, "weapon", Weapon);
            Toggle = Key(t, b, "toggle", Toggle); Reload = Key(t, b, "reload", Reload); Burst = Key(t, b, "burst", Burst);
            Fire = Key(t, b, "fire", Fire); Aim = Key(t, b, "aim", Aim); Jump = Key(t, b, "jump", Jump); Grenade = Key(t, b, "grenade", Grenade);
            Sens = Value(t, b, "sens", Sens);
            if (Sens < 0.05f) Sens = 0.05f;
            InvertMouse = Value(t, b, "invertMouse", InvertMouse);
            HoldAim = Value(t, b, "holdAim", HoldAim);
            HoldWalk = Value(t, b, "holdWalk", HoldWalk);
            HoldSit = Value(t, b, "holdSit", HoldSit);
        }

        private static KeyCode Key(Type t, object binds, string name, KeyCode fallback) { return Value(t, binds, name, fallback); }

        private static T Value<T>(Type t, object binds, string name, T fallback)
        {
            FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            object v = f == null ? null : f.GetValue(binds);
            return v is T ? (T)v : fallback;
        }
    }
}
