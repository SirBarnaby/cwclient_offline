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
        /// <summary>
        /// For player one on keys read here instead of by the game: the game's other keys as its own
        /// button bits (next weapon, sonar, mortar, flashlight, team, radio, clan ability, hide HUD).
        /// </summary>
        internal int Extra;
    }

    /// <summary>
    /// Every player on this PC has their own controls, with their own look speed and invert:
    /// the keyboard and mouse, one of four gamepads, one of two sets of keys on a shared keyboard
    /// (keys to walk, keys to look), the mouse alone, or a keyboard and mouse of their own when the
    /// PC has several.
    /// </summary>
    internal static class Controls
    {
        /// <summary>
        /// Device settings. 0 is the keyboard and mouse (number 1 when players have their own), 1 to 4
        /// a gamepad, 5 and 6 the two sets of keys on a shared keyboard, 7 to 9 keyboard and mouse 2 to 4,
        /// 10 the mouse alone (mouse 1 when players have their own).
        /// </summary>
        internal const int KeyboardMouse = 0, KeysLeft = 5, KeysRight = 6, FirstNumbered = 7, LastNumbered = 9, MouseAlone = 10, LastDevice = 10;

        private static readonly Pad[] Before = new Pad[4];
        private static readonly bool[] Crouch = new bool[4];
        private static readonly bool[] AimToggle = new bool[4];
        private static readonly bool[] WalkToggle = new bool[4];
        private static readonly float[] Rim = new float[4];
        private static readonly float[] Turning = new float[4];
        private static readonly float[] ReloadUntil = new float[4];

        internal static bool IsPad(int device) { return device >= 1 && device <= 4; }
        internal static bool IsKeyLook(int device) { return device == KeysLeft || device == KeysRight; }
        internal static bool IsNumbered(int device) { return device >= FirstNumbered && device <= LastNumbered; }

        /// <summary>The view is turned with a mouse (so no aim slowdown, and the game's own mouse feel).</summary>
        internal static bool IsMouse(int device) { return device == KeyboardMouse || device == MouseAlone || IsNumbered(device); }

        /// <summary>The setting means "the" mouse: the one mouse of the PC, or mouse 1 of several. Only one player can have it.</summary>
        internal static bool HasTheMouse(int device) { return device == KeyboardMouse || device == MouseAlone; }

        /// <summary>Which keyboard and mouse a setting means once players have their own: 1 for "the keyboard and mouse", else 2 to 4.</summary>
        internal static int NumberOf(int device) { return IsNumbered(device) ? device - 5 : 1; }

        /// <summary>
        /// What a player plays with. Player one in a CW Kex split screen copy has what split screen
        /// gave them; alone, player one is on the keyboard and mouse or a gamepad (the old shared-keyboard
        /// and numbered-keyboard choices belonged to the bot-body split screen, now retired).
        /// </summary>
        internal static int Device(int player)
        {
            if (player < 1 || player > 4) return -1;
            if (player == 1 && CouchSeat.Running) return CouchSeat.Device;
            int d = Mathf.Clamp(Plugin.PlayerDevice[player - 1].Value, 0, LastDevice);
            return player == 1 && !IsPad(d) ? KeyboardMouse : d;
        }

        /// <summary>Which player's settings (look speed, invert, layout) a player uses: a split screen copy's player uses their own.</summary>
        private static int SettingsIndex(int player) { return (player == 1 ? CouchSeat.Player : player) - 1; }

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

        /// <summary>The player who has the mouse (with the keyboard or alone); 0 when nobody is set to it.</summary>
        internal static int MousePlayer
        {
            get
            {
                int n = Players;
                for (int p = 1; p <= n; p++)
                    if (HasTheMouse(Device(p))) return p;
                return 0;
            }
        }

        /// <summary>Someone playing right now has a second (third, fourth) keyboard and mouse: every keyboard and mouse is then read on its own.</summary>
        internal static bool OwnKeyboards
        {
            get
            {
                int n = Players;
                for (int p = 1; p <= n; p++)
                    if (IsNumbered(Device(p))) return true;
                return false;
            }
        }

        /// <summary>The settings ask for a numbered keyboard and mouse for one of the players (in a match or not).</summary>
        internal static bool NumberedInSettings
        {
            get
            {
                int n = Mathf.Clamp(Plugin.SplitPlayers.Value, 1, 4);
                if (n < 2) return false;
                for (int p = 1; p <= n; p++)
                    if (IsNumbered(Device(p))) return true;
                return false;
            }
        }

        /// <summary>A player other than <paramref name="player"/> plays on keys right now (shared or their own).</summary>
        internal static bool KeysWithOthers(int player)
        {
            int n = Players;
            for (int p = 1; p <= n; p++)
            {
                int d = Device(p);
                if (p != player && !IsPad(d) && d != MouseAlone) return true;
            }
            return false;
        }

        /// <summary>
        /// A key that belongs to a player on a set of keys right now. The game's own shortcuts on such a
        /// key (chat is on Y) stay quiet during play; Enter, Esc and the menu keep working.
        /// </summary>
        internal static bool KeyTaken(KeyCode key)
        {
            if (key == KeyCode.None || key == KeyCode.Return || key == KeyCode.Escape || !CouchSeat.Locked) return false;
            int n = Players;
            for (int p = 1; p <= n; p++)
            {
                int d = Device(p);
                if (IsKeyLook(d) && KeyLayout.For(d).Uses(key)) return true;
            }
            return false;
        }

        /// <summary>"keyboard and mouse" or "gamepad 2", for the messages in a view.</summary>
        internal static string DeviceName(int player)
        {
            int d = Device(player);
            if (IsPad(d)) return "gamepad " + d;
            if (d == KeysLeft) return "the keyboard (WASD)";
            if (d == KeysRight) return "the keyboard (arrows)";
            if (d == MouseAlone) return OwnKeyboards ? "mouse 1" : "the mouse";
            if (IsNumbered(d) || OwnKeyboards) return "keyboard " + NumberOf(d) + " and mouse " + NumberOf(d);
            return "keyboard and mouse";
        }

        /// <summary>What a player whose device is not there yet has to do, for the message in their view.</summary>
        internal static string Waiting(int player)
        {
            int d = Device(player);
            if (IsPad(d)) return "connect " + DeviceName(player);
            if (OwnKeyboards && IsMouse(d))
                return d == MouseAlone ? "click mouse 1" : "press a key on keyboard " + NumberOf(d) + " or click mouse " + NumberOf(d);
            return d == MouseAlone ? "another player has the mouse" : "another player has the keyboard and mouse";
        }

        /// <summary>
        /// Reads a player's device. <paramref name="assist"/> is the aim slowdown factor (1 for none);
        /// <paramref name="sidearmOut"/> says the pistol or knife is in hand (the swap button then takes the main gun).
        /// </summary>
        internal static PlayerInput Read(int player, float dt, bool aiming, bool sidearmOut, float assist)
        {
            var r = new PlayerInput();
            int i = SettingsIndex(player);
            int device = Device(player);
            if (device < 0) return r;
            if (IsMouse(device))
            {
                // With several keyboards and mice in play each player's own are read; otherwise the
                // one player set to the mouse has every keyboard and mouse there is.
                KeySource from = OwnKeyboards ? RawDevices.Source(NumberOf(device)) : KeySource.Unity;
                if (HasTheMouse(device) && MousePlayer != player) return r;
                if (device == MouseAlone) ReadMouseAlone(i, from, aiming, sidearmOut, ref r);
                else ReadKeys(i, from, aiming, sidearmOut, ref r);
                return r;
            }
            if (IsKeyLook(device))
            {
                ReadKeyLook(i, KeyLayout.For(device), dt, sidearmOut, assist, ref r);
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

        // The game's own button bits for the keys only player one's soldier has (see UKeyCode in the game).
        internal const int NextWeapon = 0x20000;
        private const int Sonar = 0x2000, Mortar = 0x4000, Flashlight = 0x8000, Clan = 0x1000000, TeamChoose = 0x4000000,
                          Radio = 0x10000000, HideInterface = 0x40000000;

        /// <summary>
        /// A player on a keyboard and mouse, with the keys set on the game's CONTROLS tab (each
        /// player's own): every keyboard and mouse as one, or one keyboard and one mouse of several.
        /// </summary>
        private static void ReadKeys(int i, KeySource from, bool aiming, bool sidearmOut, ref PlayerInput r)
        {
            r.Connected = from.Connected;
            // Menus, chat and the scoreboard free the cursor: the soldier stands still meanwhile.
            if (!r.Connected || !CouchSeat.Locked) return;
            GameKeys k = GameKeys.For(i + 1);
            bool one = i == 0;

            int b = 0;
            if (from.Held(k.Up)) b |= Btn.Up;
            if (from.Held(k.Down)) b |= Btn.Down;
            if (from.Held(k.Left)) b |= Btn.Left;
            if (from.Held(k.Right)) b |= Btn.Right;
            if (k.HoldSit) Crouch[i] = from.Held(k.Sit);
            else if (from.Down(k.Sit)) Crouch[i] = !Crouch[i];
            if (from.Held(k.Jump)) { b |= Btn.Jump; if (!k.HoldSit) Crouch[i] = false; }
            if (Crouch[i]) b |= Btn.Sit;
            r.CrouchHeld = from.Held(k.Sit);
            if (from.Held(k.Fire)) b |= Btn.Fire;
            if (from.Held(k.Reload)) b |= Btn.Reload;
            if (from.Held(k.Grenade)) b |= Btn.Grenade;
            if (from.Down(k.Knife)) b |= Btn.Knife;
            if (from.Down(k.Pistol)) b |= Btn.Secondary;
            if (from.Down(k.Weapon)) b |= Btn.Primary;
            float wheel = from.Wheel;
            bool swap = from.Down(k.Toggle) || wheel > 0.01f || wheel < -0.01f;
            if (one)
            {
                // Player one's soldier is the game's own: its keys go through as the game's own bits.
                if (from.Held(k.Pistol)) b |= Btn.Secondary;
                if (from.Held(k.Weapon)) b |= Btn.Primary;
                if (from.Held(k.Knife)) b |= Btn.Knife;
                if (from.Held(k.Burst)) b |= Btn.Auto;
                int extra = 0;
                if (!from.Held(k.Statistics) && (from.Held(k.Toggle) || wheel > 0.01f || wheel < -0.01f)) extra |= NextWeapon;
                if (from.Held(k.Support)) extra |= Sonar;
                if (from.Held(k.Mortar)) extra |= Mortar;
                if (from.Down(k.Flashlight)) extra |= Flashlight;
                if (from.Down(k.TeamChoose)) extra |= TeamChoose;
                if (from.Held(k.Radio)) extra |= Radio;
                if (from.Held(k.Clan)) extra |= Clan;
                if (from.Held(k.HideInterface)) extra |= HideInterface;
                r.Extra = extra;
            }
            else if (swap) b |= sidearmOut ? Btn.Primary : Btn.Secondary;
            if (from.Held(k.Interaction)) b |= Btn.Interaction;
            if (from.Down(k.Burst)) b |= Btn.Auto;
            r.Buttons = b;

            if (k.HoldAim) AimToggle[i] = from.Held(k.Aim);
            else if (from.Down(k.Aim)) AimToggle[i] = !AimToggle[i];
            r.WantsAim = one ? from.Held(k.Aim) : AimToggle[i];
            if (k.HoldWalk) WalkToggle[i] = from.Held(k.Walk);
            else if (from.Down(k.Walk)) WalkToggle[i] = !WalkToggle[i];
            r.WantsWalk = one ? from.Held(k.Walk) : WalkToggle[i];

            // The game turns 5.4 degrees per unit of mouse travel at sensitivity 1. Player one's travel
            // goes back into the game's own mouse reading, which has its own speed and aiming slowdown.
            float turn = 5.4f * k.Sens * (one ? 1f : Mathf.Clamp(Plugin.PlayerLook[i].Value, 0.3f, 3f) * (aiming ? 0.6f : 1f));
            float my = from.MouseY;
            // Player one's "invert" is the game's own, which the game applies itself.
            if (one ? k.InvertMouse : k.InvertMouse != Plugin.PlayerInvert[i].Value) my = -my;
            r.TurnX = from.MouseX * turn;
            r.TurnY = my * turn;
        }

        /// <summary>
        /// A player with nothing but the mouse, so that one keyboard and one mouse seat three: move
        /// the mouse to look, left button fires, right button aims, the wheel button held walks
        /// forward, wheel up reloads, wheel down swaps weapon, the side buttons jump and crouch.
        /// </summary>
        private static void ReadMouseAlone(int i, KeySource from, bool aiming, bool sidearmOut, ref PlayerInput r)
        {
            r.Connected = from.Connected;
            if (!r.Connected || !CouchSeat.Locked) return;
            GameKeys k = GameKeys.For(i + 1);
            bool one = i == 0;

            int b = 0;
            if (from.Held(KeyCode.Mouse2)) b |= Btn.Up;
            if (from.Held(KeyCode.Mouse0)) b |= Btn.Fire;
            if (from.Down(KeyCode.Mouse4)) Crouch[i] = !Crouch[i];
            if (from.Held(KeyCode.Mouse3)) { b |= Btn.Jump; Crouch[i] = false; }
            if (Crouch[i]) b |= Btn.Sit;
            r.CrouchHeld = from.Held(KeyCode.Mouse4);
            float wheel = from.Wheel;
            // A notch of the wheel lasts one frame; a reload is held a moment so the game sees it.
            if (wheel > 0.01f) ReloadUntil[i] = Time.time + 0.15f;
            if (Time.time < ReloadUntil[i]) b |= Btn.Reload;
            if (wheel < -0.01f)
            {
                if (one) r.Extra |= NextWeapon;
                else b |= sidearmOut ? Btn.Primary : Btn.Secondary;
            }
            r.Buttons = b;
            r.WantsAim = from.Held(KeyCode.Mouse1);

            float turn = 5.4f * k.Sens * (one ? 1f : Mathf.Clamp(Plugin.PlayerLook[i].Value, 0.3f, 3f) * (aiming ? 0.6f : 1f));
            float my = from.MouseY;
            if (one ? k.InvertMouse : k.InvertMouse != Plugin.PlayerInvert[i].Value) my = -my;
            r.TurnX = from.MouseX * turn;
            r.TurnY = my * turn;
        }

        /// <summary>
        /// A player on one of the two sets of keys of a shared keyboard: keys to walk, keys to turn
        /// the view. A tap turns a little and a held key speeds up, so small corrections and quick
        /// turns both work without a mouse.
        /// </summary>
        private static void ReadKeyLook(int i, KeyLayout k, float dt, bool sidearmOut, float assist, ref PlayerInput r)
        {
            r.Connected = true;
            if (!CouchSeat.Locked) return;

            int b = 0;
            if (Input.GetKey(k.Up)) b |= Btn.Up;
            if (Input.GetKey(k.Down)) b |= Btn.Down;
            if (Input.GetKey(k.Left)) b |= Btn.Left;
            if (Input.GetKey(k.Right)) b |= Btn.Right;
            if (Input.GetKeyDown(k.Sit)) Crouch[i] = !Crouch[i];
            if (Input.GetKey(k.Jump)) { b |= Btn.Jump; Crouch[i] = false; }
            if (Crouch[i]) b |= Btn.Sit;
            r.CrouchHeld = Input.GetKey(k.Sit);
            if (Input.GetKey(k.Fire)) b |= Btn.Fire;
            if (Input.GetKey(k.Reload)) b |= Btn.Reload;
            if (Input.GetKey(k.Grenade)) b |= Btn.Grenade;
            if (Input.GetKeyDown(k.Knife)) b |= Btn.Knife;
            if (Input.GetKeyDown(k.Swap))
            {
                // Player one's soldier is the game's own: its "next weapon" goes both ways.
                if (i == 0) r.Extra |= NextWeapon;
                else b |= sidearmOut ? Btn.Primary : Btn.Secondary;
            }
            if (Input.GetKey(k.Interaction)) b |= Btn.Interaction;
            if (Input.GetKeyDown(k.Burst)) b |= Btn.Auto;
            r.Buttons = b;
            r.WantsAim = Input.GetKey(k.Aim);
            r.WantsWalk = k.Walk != KeyCode.None && Input.GetKey(k.Walk);

            float x = (Input.GetKey(k.LookRight) ? 1f : 0f) - (Input.GetKey(k.LookLeft) ? 1f : 0f);
            float y = (Input.GetKey(k.LookUp) || Input.GetKey(k.LookUp2) ? 1f : 0f) - (Input.GetKey(k.LookDown) || Input.GetKey(k.LookDown2) ? 1f : 0f);
            Turning[i] = x != 0f || y != 0f ? Turning[i] + dt : 0f;
            float rate = Mathf.Clamp(Plugin.PlayerLook[i].Value, 0.3f, 3f) * (r.WantsAim ? 0.45f : 1f) * assist * PadMath.KeyTurnRamp(Turning[i]);
            if (Plugin.PlayerInvert[i].Value) y = -y;
            r.TurnX = x * 190f * rate * dt;
            r.TurnY = y * 110f * rate * dt;
        }

        /// <summary>A new body, a new life: nothing held over.</summary>
        internal static void Reset(int player)
        {
            if (player < 1 || player > 4) return;
            Crouch[player - 1] = AimToggle[player - 1] = WalkToggle[player - 1] = false;
            Rim[player - 1] = Turning[player - 1] = ReloadUntil[player - 1] = 0f;
        }
    }

    /// <summary>The keys set on the game's own CONTROLS tab, read by name once a second, for each player.</summary>
    internal sealed class GameKeys
    {
        internal KeyCode Up = KeyCode.W, Down = KeyCode.S, Left = KeyCode.A, Right = KeyCode.D, Sit = KeyCode.C, Walk = KeyCode.LeftShift,
                         Interaction = KeyCode.F, Knife = KeyCode.V, Pistol = KeyCode.Alpha1, Weapon = KeyCode.Alpha2, Toggle = KeyCode.Mouse2,
                         Reload = KeyCode.R, Burst = KeyCode.Z, Fire = KeyCode.Mouse0, Aim = KeyCode.Mouse1, Jump = KeyCode.Space, Grenade = KeyCode.G,
                         Support = KeyCode.Alpha3, Mortar = KeyCode.Alpha4, Clan = KeyCode.B, Flashlight = KeyCode.L, HideInterface = KeyCode.K,
                         TeamChoose = KeyCode.M, Radio = KeyCode.X, Statistics = KeyCode.Tab;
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
            Support = Key(t, b, "support", Support); Mortar = Key(t, b, "mortar", Mortar); Clan = Key(t, b, "clanSpecialAbility", Clan);
            Flashlight = Key(t, b, "flashlight", Flashlight); HideInterface = Key(t, b, "hideInterface", HideInterface);
            TeamChoose = Key(t, b, "teamChoose", TeamChoose); Radio = Key(t, b, "radio", Radio); Statistics = Key(t, b, "statistics", Statistics);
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
    /// <summary>
    /// One of the two sets of keys two players share a keyboard with: keys to walk and keys to turn
    /// the view, a hand each. The left set is W A S D with Y G H J to look; the right set is the
    /// arrows with the number pad's 8 4 5 6. Each key can be changed in the settings file.
    /// The defaults keep off the keys the game reads by itself (Tab, Q, T, M, Esc).
    /// </summary>
    internal sealed class KeyLayout
    {
        internal const string LeftDefault = "Up=W;Down=S;Left=A;Right=D;LookUp=Y;LookDown=H;LookLeft=G;LookRight=J;Fire=Space;Aim=LeftShift;Jump=E;"
            + "Sit=C;Reload=R;Knife=V;Grenade=F;Swap=Alpha2;Interaction=X;Burst=Z;Walk=None";
        internal const string RightDefault = "Up=UpArrow;Down=DownArrow;Left=LeftArrow;Right=RightArrow;LookUp=Keypad8;LookDown=Keypad5;LookDown2=Keypad2;"
            + "LookLeft=Keypad4;LookRight=Keypad6;Fire=Keypad0;Aim=RightControl;Jump=RightShift;Sit=KeypadEnter;Reload=KeypadPlus;Knife=Keypad7;"
            + "Grenade=Keypad9;Swap=Keypad1;Interaction=Keypad3;Burst=KeypadPeriod;Walk=None";

        internal KeyCode Up, Down, Left, Right, LookUp, LookDown, LookUp2, LookDown2, LookLeft, LookRight, Fire, Aim, Jump, Sit, Reload, Knife, Grenade,
                         Swap, Interaction, Burst, Walk;

        private static readonly KeyLayout[] Per = new KeyLayout[2];
        private static readonly string[] From = new string[2];
        private KeyCode[] _all;

        /// <summary>One of this set's keys.</summary>
        internal bool Uses(KeyCode key)
        {
            if (key == KeyCode.None) return false;
            if (_all == null)
                _all = new[] { Up, Down, Left, Right, LookUp, LookDown, LookUp2, LookDown2, LookLeft, LookRight, Fire, Aim, Jump, Sit, Reload, Knife,
                               Grenade, Swap, Interaction, Burst, Walk };
            for (int i = 0; i < _all.Length; i++)
                if (_all[i] == key) return true;
            return false;
        }

        internal static KeyLayout For(int device)
        {
            int i = device == Controls.KeysRight ? 1 : 0;
            string text = (i == 1 ? Plugin.KeysRight.Value : Plugin.KeysLeft.Value) ?? string.Empty;
            if (Per[i] == null || From[i] != text)
            {
                From[i] = text;
                Per[i] = Parse(i == 1 ? RightDefault : LeftDefault, text);
            }
            return Per[i];
        }

        /// <summary>The defaults with the settings file's keys laid over them; a name or key it does not know is skipped.</summary>
        private static KeyLayout Parse(string defaults, string text)
        {
            var k = new KeyLayout();
            Lay(k, defaults);
            if (text != defaults) Lay(k, text);
            return k;
        }

        private static void Lay(KeyLayout k, string text)
        {
            foreach (string part in text.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string name = part.Substring(0, eq).Trim(), value = part.Substring(eq + 1).Trim();
                KeyCode key;
                try { key = (KeyCode)Enum.Parse(typeof(KeyCode), value, true); }
                catch (Exception) { continue; }
                switch (name.ToLowerInvariant())
                {
                    case "up": k.Up = key; break;
                    case "down": k.Down = key; break;
                    case "left": k.Left = key; break;
                    case "right": k.Right = key; break;
                    case "lookup": k.LookUp = key; break;
                    case "lookdown": k.LookDown = key; break;
                    case "lookup2": k.LookUp2 = key; break;
                    case "lookdown2": k.LookDown2 = key; break;
                    case "lookleft": k.LookLeft = key; break;
                    case "lookright": k.LookRight = key; break;
                    case "fire": k.Fire = key; break;
                    case "aim": k.Aim = key; break;
                    case "jump": k.Jump = key; break;
                    case "sit": k.Sit = key; break;
                    case "reload": k.Reload = key; break;
                    case "knife": k.Knife = key; break;
                    case "grenade": k.Grenade = key; break;
                    case "swap": k.Swap = key; break;
                    case "interaction": k.Interaction = key; break;
                    case "burst": k.Burst = key; break;
                    case "walk": k.Walk = key; break;
                }
            }
        }
    }
}
