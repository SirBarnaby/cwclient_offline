using System;
using System.Collections.Generic;
using CW.Kex.UI;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Players
{
    /// <summary>
    /// Four player tabs in the main menu, above the weapon-set tabs and drawn with the same art.
    /// Each tab is a whole player: their own account on the game server, so the menu under the tab
    /// (weapons, weapon tasks, armour, skills, sets, nick, the keys on the CONTROLS tab) is that
    /// player's, bought and saved the way the game always does it. The first time a tab is opened
    /// the player is signed in and their profile loads through the game's own requests, which takes
    /// a few seconds. The loaded profile is then kept, so every later switch is done in the same
    /// frame: the player being left is saved in the background and the kept profile takes the
    /// menu. A match changes what the server holds, so the kept profiles are dropped when one loads.
    /// Video and sound settings stay the PC's.
    /// </summary>
    [HarmonyPatch(typeof(MainGUI), "InterfaceGUI")]
    internal static class PlayerTabs
    {
        private enum Step { Idle, Saving, SigningIn, Loading, Mods }

        /// <summary>What the server knows a player by; a session stays good until that player signs in again.</summary>
        private struct Session
        {
            internal bool Has;
            internal int User;
            internal string Hash, Secret;
        }

        /// <summary>What the game signs a player in with (it signs in again by itself when a session runs out).</summary>
        private struct Login
        {
            internal bool Has;
            internal string Mail, Pass;
            internal bool SavePass, PassHashed;
        }

        private const string LocalPassword = "splitscreen";

        private static readonly Session[] Sessions = new Session[5];
        // What is kept of a player whose tab was open: the loaded profile, their weapon sets (the
        // game holds those outside the profile) and their keys.
        private static readonly UserInfo[] Profiles = new UserInfo[5];
        private static readonly Dictionary<int, Suit>[] Suits = new Dictionary<int, Suit>[5];
        private static readonly UserBinds[] Binds = new UserBinds[5];
        private static bool _forgotten = true;
        private static float _began, _stepBegan;
        private static string _timing;
        private static Login _owner;
        private static string _ownerLoginPref, _ownerPasswordPref;
        private static int _ownerSavePref;

        private static bool _drawFailed;
        private static Step _step = Step.Idle;
        private static int _target;
        private static float _deadline, _nextKeep;
        private static bool _saved, _signedIn, _signInFailed, _modsArrived;
        private static UserSettings _keep;
        private static DatabaseEvent.SomeAction _oldSuccess, _oldFail;

        /// <summary>The player whose tab is open: 1 to 4.</summary>
        internal static int Current { get; private set; } = 1;

        internal static bool Busy { get { return _step != Step.Idle; } }

        /// <summary>The tabs exist in the offline (standalone) game, in the main menu once START was pressed, outside a match.</summary>
        private static bool Offered
        {
            get
            {
                // Not while the screen is split: every player then has a copy of the game, and a menu, of their own.
                if (Couch.Couch.Running) return false;
                try { return CVars.IsStandaloneRealm && LoadProfile.profileLoaded && !LoadProfile.splashScreenOn && !Main.IsGameLoaded && !Peer.Dedicated; }
                catch (Exception) { return false; }
            }
        }

        /// <summary>
        /// A match is hosted as player one (the others join as split-screen players): true once player
        /// one's tab is open and settled; otherwise it starts the switch and answers false meanwhile.
        /// </summary>
        internal static bool ReadyToHost()
        {
            if (Busy) return false;
            if (Current == 1)
            {
                PlayerStore.Snapshot(1);
                return true;
            }
            if (!Begin(1)) Current = 1; // cannot switch (not signed in at all): host as whoever is there
            return false;
        }

        // ----------------------------------------------------------------------------------------
        // Drawing
        // ----------------------------------------------------------------------------------------

        /// <summary>While a profile is on its way the menu under the tabs is not drawn: it has nothing to show yet.</summary>
        private static bool Prefix(MainGUI __instance)
        {
            if (_step < Step.Loading) return true;
            try
            {
                MainGUI gui = __instance;
                gui.color = new Color(1f, 1f, 1f, 1f);
                GUI.DrawTexture(new Rect(-10f, -10f, Screen.width + 20, Screen.height + 20), gui.black);
                Texture2D back = gui.StandaloneBackground;
                if (back != null)
                {
                    gui.color = new Color(1f, 1f, 1f, gui.visibility);
                    GUI.DrawTexture(new Rect((Screen.width - back.width) / 2 + gui.rect.x, (Screen.height - back.height) / 2 + gui.rect.y, back.width, back.height), back);
                }
            }
            catch (Exception e) { Plugin.Log.LogError("player tabs (background): " + e); }
            return false;
        }

        private static void Postfix(MainGUI __instance)
        {
            MainGUI gui = __instance;
            if (!Offered || gui.TabSetButton == null || gui.TabSetButton.Length < 5 || gui.lastUpper.Count != 0) return;
            if (gui.League != null && gui.League.Enabled) return;
            if (_drawFailed) return;
            // After one failure the tabs stay away for the session, so the menu itself is never in danger.
            if (!KexWidgets.DrawSafely(gui, "player tabs", delegate { Draw(gui); })) _drawFailed = true;
        }

        private static void Draw(MainGUI gui)
        {
            Texture2D idle = gui.TabSetButton[0], over = gui.TabSetButton[1], glow = gui.TabSetButton[4];
            if (idle == null || over == null) return;
            int step = idle.width + 2;
            Rect menu = gui.Rect;
            // The weapon-set tabs sit at (211, 9) inside the menu window; ours stand on top of them.
            float y = Mathf.Max(0f, menu.y + 9f - idle.height - 3f);
            bool locked = Busy || gui.windowID != gui.FocusedWindow;
            gui.color = new Color(1f, 1f, 1f, Mathf.Clamp01(gui.visibility));

            gui.BeginGroup(new Rect(menu.x + 211f, y, step * 4, idle.height + 12), locked);
            for (int i = 0; i < 4; i++)
            {
                int player = i + 1;
                bool open = player == (Busy ? _target : Current);
                if (gui.Button(new Vector2(i * step, 0f), idle, over, over, string.Empty).Clicked && !open) Begin(player);
                if (open)
                {
                    if (glow != null) gui.Picture(new Vector2(i * step, over.height * 2 / 3), glow);
                    gui.Picture(new Vector2(i * step, 0f), over);
                }
                gui.TextLabel(new Rect(i * step, -9f, idle.width, idle.height), Text.PlayerTab, 9, "#000000_Tahoma", TextAnchor.MiddleCenter);
                gui.TextLabel(new Rect(i * step - 1, 4f, idle.width, idle.height), "0" + player, 10, "#a2a39d_Micra", TextAnchor.MiddleCenter);
                gui.TextLabel(new Rect(i * step - 2, 3f, idle.width, idle.height), "0" + player, 10, "#000000_Micra", TextAnchor.MiddleCenter);
            }
            gui.EndGroup();
        }

        // ----------------------------------------------------------------------------------------
        // Switching
        // ----------------------------------------------------------------------------------------

        /// <summary>Starts the switch to <paramref name="player"/>'s tab; false when it cannot start now.</summary>
        internal static bool Begin(int player)
        {
            if (Busy || player < 1 || player > 4 || player == Current || !Offered) return false;
            UserInfo info = Main.UserInfo;
            if (info == null || Main.AuthData == null || (int)info.userID <= 0 || string.IsNullOrEmpty(Main.AuthData.sharedSecret)) return false;

            PlayerStore.Snapshot(Current);
            Sessions[Current] = new Session { Has = true, User = (int)info.userID, Hash = info.HashID, Secret = Main.AuthData.sharedSecret };
            if (Current == 1 || !_owner.Has)
            {
                _owner = new Login { Has = true, Mail = Main.StandaloneMail, Pass = Main.StandalonePass, SavePass = Main.SavePass, PassHashed = Main.PassHashed };
                _ownerLoginPref = PlayerPrefs.GetString("Login");
                _ownerPasswordPref = PlayerPrefs.GetString("Password");
                _ownerSavePref = PlayerPrefs.GetInt("SavePass");
            }

            Profiles[Current] = info;
            _forgotten = false;
            Suits[Current] = MasteringSuitsInfo.Instance.Suits;
            Binds[Current] = info.settings != null ? info.settings.binds : null;

            _target = player;
            _saved = false;
            _began = _stepBegan = Time.realtimeSinceStartup;
            _timing = string.Empty;
            // The player being left is saved exactly as the game saves a profile. The request is
            // signed and sent here and now, so nothing has to wait for its answer.
            int left = Current;
            try
            {
                HtmlLayer.SendCompressed("?action=save", info.ToJSON(false),
                    delegate(string text, string url) { _saved = true; },
                    delegate(Exception e, string url) { _saved = true; Plugin.Log.LogWarning("player " + left + " could not be saved on leaving the tab: " + e.Message); });
            }
            catch (Exception e)
            {
                _saved = true;
                Plugin.Log.LogWarning("player " + left + " could not be saved on leaving the tab: " + e.Message);
            }
            Mark("save sent");
            if (Profiles[player] != null && Sessions[player].Has)
            {
                Swap(player);
                return true;
            }
            SignIn();
            return true;
        }

        private static void Mark(string what)
        {
            float now = Time.realtimeSinceStartup;
            _timing += (_timing.Length > 0 ? ", " : string.Empty) + what + " " + (now - _stepBegan).ToString("0.00") + " s";
            _stepBegan = now;
        }

        /// <summary>The player's profile is already here from an earlier visit: it takes the menu at once.</summary>
        private static void Swap(int player)
        {
            UserInfo old = Main.UserInfo;
            UserSettings shared = old != null ? old.settings : null;
            UserInfo next = Profiles[player];
            Main.AuthData.sharedSecret = Sessions[player].Secret;
            // The game's sign-in writes the new account's number onto whichever profile is open at
            // the time: the kept profile gets its own back.
            next.userID = Sessions[player].User;
            next.HashID = Sessions[player].Hash;
            if (shared != null)
            {
                if (Binds[player] != null) shared.binds = Binds[player];
                next.settings = shared;
            }
            Main.UserInfo = next;
            if (Suits[player] != null) MasteringSuitsInfo.Instance.Suits = Suits[player];
            UseLogin(player);
            if (player != 1) RestoreOwnerPrefs();
            Current = player;
            MainGUI menu = MainGUI.Instance;
            if (menu != null) menu._currentSuitIndex = -1;
            _step = Step.Idle;
            _nextKeep = 0f;
            Plugin.Log.LogInfo("main menu: player " + player + " (" + next.nick + "), from the kept profile in " + ((Time.realtimeSinceStartup - _began) * 1000f).ToString("0") + " ms");
        }

        /// <summary>The profiles kept for quick switching are dropped (the server's copies have moved on).</summary>
        private static void Forget()
        {
            _forgotten = true;
            for (int i = 0; i < Profiles.Length; i++)
            {
                Profiles[i] = null;
                Suits[i] = null;
                Binds[i] = null;
            }
        }

        /// <summary>How long the last switch took, step by step (for the self-test's report).</summary>
        internal static string LastTiming { get { return _timing ?? string.Empty; } }

        internal static void Tick()
        {
            try
            {
                switch (_step)
                {
                    case Step.Idle:
                        // Only once a profile is kept: that happens in the menu, and before the menu is up the game cannot say whether a match is loaded.
                        if (!_forgotten && Main.IsGameLoaded) Forget();
                        Keep();
                        break;
                    case Step.Saving:
                        if (_saved || Late) SignIn();
                        break;
                    case Step.SigningIn:
                        if (_signedIn) { Mark("sign-in"); Arrive(Sessions[_target]); }
                        else if (_signInFailed || Late)
                        {
                            // Player one's last session still stands when the server wants a password we do not keep.
                            if (_target == 1 && Sessions[1].Has) Arrive(Sessions[1]);
                            else Fail("sign-in");
                        }
                        break;
                    case Step.Loading:
                        if (Main.UserInfo != null && Main.UserInfo.ProfileLoaded) { Mark("profile"); LoadMods(); }
                        else if (Late) Settle("profile");
                        break;
                    case Step.Mods:
                        if (_modsArrived || Late) Settle(null);
                        break;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("player tabs: " + e);
                _step = Step.Idle;
            }
        }

        private static bool Late { get { return Time.realtimeSinceStartup > _deadline; } }

        /// <summary>
        /// Outside a switch: the open player's choice is noted for split-screen, and the PC's remembered
        /// login stays player one's (the game writes it on every sign-in, also the ones it does by itself).
        /// </summary>
        private static void Keep()
        {
            if (Time.realtimeSinceStartup < _nextKeep) return;
            _nextKeep = Time.realtimeSinceStartup + 2f;
            if (Current != 1 && _owner.Has) RestoreOwnerPrefs();
            if (Offered && Main.UserInfo != null && Main.UserInfo.ProfileLoaded) PlayerStore.Snapshot(Current);
        }

        private static void RestoreOwnerPrefs()
        {
            if (PlayerPrefs.GetString("Login") == _ownerLoginPref) return;
            PlayerPrefs.SetString("Login", _ownerLoginPref ?? string.Empty);
            PlayerPrefs.SetString("Password", _ownerPasswordPref ?? string.Empty);
            PlayerPrefs.SetInt("SavePass", _ownerSavePref);
            PlayerPrefs.Save();
        }

        private static void SignIn()
        {
            // Every switch signs the player in anew, so the session is always a live one. Players two to
            // four are accounts of their own on the game server, made on first use.
            InitUser request = Main.DatabaseObject.GetComponent<InitUser>() ?? Main.DatabaseObject.AddComponent<InitUser>();
            _oldSuccess = request.SuccessAction;
            _oldFail = request.FailedAction;
            _signedIn = _signInFailed = false;
            int target = _target;
            request.SuccessAction = delegate
            {
                request.SuccessAction = _oldSuccess;
                request.FailedAction = _oldFail;
                var session = new Session { Has = true, User = (int)Main.UserInfo.userID, Hash = Main.UserInfo.HashID, Secret = Main.AuthData.sharedSecret };
                if (target != 1) RestoreOwnerPrefs();
                if (_step == Step.SigningIn && _target == target)
                {
                    Sessions[target] = session;
                    _signedIn = true;
                }
                else Identify(Current); // the answer came after we gave up: stay who we are
            };
            request.FailedAction = delegate
            {
                request.SuccessAction = _oldSuccess;
                request.FailedAction = _oldFail;
                if (_step == Step.SigningIn && _target == target) _signInFailed = true;
            };
            UseLogin(target);
            _step = Step.SigningIn;
            _deadline = Time.realtimeSinceStartup + 15f;
            request.Initialize(new object[0]);
        }

        /// <summary>The sign-in the game uses from now on (also when it renews a session by itself).</summary>
        private static void UseLogin(int player)
        {
            if (player == 1)
            {
                if (!_owner.Has) return;
                Main.StandaloneMail = _owner.Mail;
                Main.StandalonePass = _owner.Pass;
                Main.SavePass = _owner.SavePass;
                Main.PassHashed = _owner.PassHashed;
                return;
            }
            Main.StandaloneMail = "Player" + player + "@splitscreen.local"; // the server names a new account after this
            Main.StandalonePass = LocalPassword;
            Main.SavePass = false;
            Main.PassHashed = false;
        }

        /// <summary>Requests are signed with the session of <paramref name="player"/> again.</summary>
        private static void Identify(int player)
        {
            Session s = Sessions[player];
            if (!s.Has) return;
            Main.AuthData.sharedSecret = s.Secret;
            if (Main.UserInfo != null)
            {
                Main.UserInfo.userID = s.User;
                Main.UserInfo.HashID = s.Hash;
            }
            UseLogin(player);
        }

        private static void Fail(string what)
        {
            Plugin.Log.LogWarning("player " + _target + ": " + what + " failed, staying on player " + Current);
            _step = Step.Idle;
            Identify(Current);
            RestoreOwnerPrefs();
            EventFactory.Call("ShowPopup", new Popup(WindowsID.Load, Language.CWMainLoadError, Language.CWMainLoadErrorDesc, PopupState.information, true, true, string.Empty, string.Empty));
        }

        /// <summary>Signed in as the target: an empty profile takes the old one's place and the game loads into it.</summary>
        private static void Arrive(Session session)
        {
            UserInfo old = Main.UserInfo;
            _keep = old.settings;
            Main.AuthData.sharedSecret = session.Secret;
            var fresh = new UserInfo(true);
            fresh.userID = session.User;
            fresh.HashID = session.Hash;
            fresh.socialID = old.socialID;
            Main.UserInfo = fresh;
            UseLogin(_target);
            Current = _target;

            MainGUI menu = MainGUI.Instance;
            if (menu != null) menu._currentSuitIndex = -1;
            if (SplashController.IsFirstStart) SplashController.IsFirstStart = false; // or the load would switch the screen mode

            _step = Step.Loading;
            _deadline = Time.realtimeSinceStartup + 20f;
            Main.AddDatabaseRequest<LoadProfile>(new object[0]);
        }

        /// <summary>
        /// The profile is in. The PC's video and sound settings stay; the keys are the player's own.
        /// Then the weapon tasks and attachments load, as after the game's first profile load.
        /// </summary>
        private static void LoadMods()
        {
            UserInfo info = Main.UserInfo;
            if (_keep != null && !ReferenceEquals(info.settings, _keep))
            {
                if (info.settings != null && info.settings.binds != null) _keep.binds = info.settings.binds;
                info.settings = _keep;
            }
            MainGUI menu = MainGUI.Instance;
            if (menu != null) menu._currentSuitIndex = -1;

            MasteringMainLoad request = Main.DatabaseObject.GetComponent<MasteringMainLoad>() ?? Main.DatabaseObject.AddComponent<MasteringMainLoad>();
            _modsArrived = false;
            _step = Step.Mods;
            _deadline = Time.realtimeSinceStartup + 10f;
            int player = Current;
            // The game asks for everything at once here: the player's weapon sets together with the
            // whole attachment catalogue (the same for every player, and already in memory). That
            // answer takes the server two seconds. The game also has two small requests for just the
            // player's own parts; those are used, and the big one only if they bring nothing.
            try
            {
                // Both answers are waited for: the menu draws the weapon sets as soon as they are in, and
                // that drawing reads the weapon progress too.
                string own = null, suits = null;
                bool ownIn = false, suitsIn = false;
                DatabaseEvent.SomeAction both = delegate
                {
                    if (!ownIn || !suitsIn || _step != Step.Mods || Current != player) return;
                    if (!LooksLikeSuits(suits)) CutMods(request, player);
                    else Wear(request, player, own, suits, "the short requests");
                };
                HtmlLayer.Request("adm.php?q=customization/player/load",
                    delegate(string text, string url) { own = LooksLikeObject(text) ? text : null; ownIn = true; both(); },
                    delegate(Exception e, string url) { ownIn = true; both(); }, string.Empty, string.Empty);
                HtmlLayer.Request("adm.php?q=customization/player/load_suits",
                    delegate(string text, string url) { suits = text; suitsIn = true; both(); },
                    delegate(Exception e, string url) { suitsIn = true; both(); }, string.Empty, string.Empty);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("player " + player + "'s weapon sets: " + e.Message);
                WholeMods(request);
            }
        }

        private static bool LooksLikeObject(string text)
        {
            return text != null && text.TrimStart().StartsWith("{", StringComparison.Ordinal);
        }

        /// <summary>Weapon sets are an object whose names are the sets' numbers.</summary>
        private static bool LooksLikeSuits(string text)
        {
            if (!LooksLikeObject(text)) return false;
            int open = text.IndexOf('"');
            int close = open < 0 ? -1 : text.IndexOf('"', open + 1);
            int number;
            return close > open + 1 && int.TryParse(text.Substring(open + 1, close - open - 1), out number)
                   && JsonSlice.TopLevel(text, text.Substring(open + 1, close - open - 1)) != null;
        }

        /// <summary>The player's sets (and weapon progress, when given) take their place and the chosen attachments go onto the guns.</summary>
        private static void Wear(MasteringMainLoad request, int player, string own, string suits, string how)
        {
            float t0 = Time.realtimeSinceStartup, t1 = t0;
            try
            {
                if (own != null && LooksLikeObject(own)) Main.UserInfo.Mastering.Initialize(own);
                MasteringSuitsInfo.Instance.Initialize(suits);
                t1 = Time.realtimeSinceStartup;
                // What the game does after its first profile load.
                if (request.SuccessAction != null) request.SuccessAction();
            }
            catch (Exception e) { Plugin.Log.LogWarning("player " + player + "'s attachments: " + e.Message); }
            _timing += (_timing.Length > 0 ? ", " : string.Empty) + how + " answered after " + (t0 - _stepBegan).ToString("0.00") + " s, read "
                       + ((t1 - t0) * 1000f).ToString("0") + " ms, onto the guns " + ((Time.realtimeSinceStartup - t1) * 1000f).ToString("0") + " ms";
            _modsArrived = true;
        }

        /// <summary>The big answer, of which only the player's own two parts are read.</summary>
        private static void CutMods(MasteringMainLoad request, int player)
        {
            try
            {
                HtmlLayer.Request("adm.php?q=customization/player/main_load",
                    delegate(string text, string url)
                    {
                        if (_step != Step.Mods || Current != player) return;
                        string suits = JsonSlice.TopLevel(text, "load_suits");
                        if (!LooksLikeSuits(suits)) { WholeMods(request); return; }
                        Wear(request, player, JsonSlice.TopLevel(text, "load"), suits, "the big request");
                    },
                    delegate(Exception e, string url) { if (_step == Step.Mods && Current == player) WholeMods(request); },
                    string.Empty, string.Empty);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("player " + player + "'s weapon sets: " + e.Message);
                WholeMods(request);
            }
        }

        /// <summary>The game's own way to load the weapon sets: slow, and what there is when the quick way finds nothing.</summary>
        private static void WholeMods(MasteringMainLoad request)
        {
            DatabaseEvent.SomeAction then = request.SuccessAction;
            request.SuccessAction = delegate
            {
                request.SuccessAction = then;
                try { if (then != null) then(); }
                catch (Exception e) { Plugin.Log.LogWarning("player " + Current + "'s attachments: " + e.Message); }
                _modsArrived = true;
            };
            request.Initialize(new object[0]);
        }

        private static void Settle(string failed)
        {
            _step = Step.Idle;
            _nextKeep = 0f;
            Mark("weapon sets");
            if (failed != null) Plugin.Log.LogWarning("player " + Current + ": the " + failed + " did not arrive");
            else Plugin.Log.LogInfo("main menu: player " + Current + " (" + Main.UserInfo.nick + "), loaded in " + (Time.realtimeSinceStartup - _began).ToString("0.0") + " s (" + _timing + ")");
            if (_keep != null && Main.UserInfo != null && !ReferenceEquals(Main.UserInfo.settings, _keep))
            {
                Main.UserInfo.settings = _keep;
            }
        }
    }
}
