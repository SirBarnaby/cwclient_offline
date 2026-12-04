using System;
using HarmonyLib;
using UnityEngine;

namespace CW.Kex.Couch
{
    /// <summary>
    /// When a sign-in goes through, the game writes it into the PC's remembered sign-in (the
    /// e-mail, whether to keep the password, the kept password), which every copy of the game
    /// shares. A player's copy signs in with that player's own account, so the PC would then
    /// remember player two's account, and player one's next start would sign in as player two
    /// (whose own copy was then turned away from player one's match: "already on this server").
    /// In a player's copy the remembered sign-in is put back as it was, in the same step, so
    /// another copy starting meanwhile never sees it changed.
    /// </summary>
    [HarmonyPatch(typeof(InitUser), "OnResponse")]
    internal static class SeatKeepsSignIn
    {
        private const string LoginKey = "Login", PasswordKey = "Password", SaveKey = "SavePass";

        private struct Remembered
        {
            internal bool Taken, HasLogin, HasPassword, HasSave;
            internal string Login, Password;
            internal int Save;
        }

        [ThreadStatic] private static Remembered _before;

        private static void Prefix()
        {
            _before = default(Remembered);
            if (!Couch.IsSeat) return;
            try
            {
                _before = new Remembered
                {
                    Taken = true,
                    HasLogin = PlayerPrefs.HasKey(LoginKey),
                    HasPassword = PlayerPrefs.HasKey(PasswordKey),
                    HasSave = PlayerPrefs.HasKey(SaveKey),
                    Login = PlayerPrefs.GetString(LoginKey),
                    Password = PlayerPrefs.GetString(PasswordKey),
                    Save = PlayerPrefs.GetInt(SaveKey)
                };
            }
            catch (Exception e) { Plugin.Log.LogWarning("split screen: the PC's remembered sign-in could not be read: " + e.Message); }
        }

        private static void Finalizer()
        {
            Remembered was = _before;
            _before = default(Remembered);
            if (!was.Taken) return;
            try
            {
                if (PlayerPrefs.GetString(LoginKey) == was.Login && PlayerPrefs.GetString(PasswordKey) == was.Password
                    && PlayerPrefs.GetInt(SaveKey) == was.Save && PlayerPrefs.HasKey(PasswordKey) == was.HasPassword) return;
                Put(LoginKey, was.HasLogin, was.Login);
                Put(PasswordKey, was.HasPassword, was.Password);
                if (was.HasSave) PlayerPrefs.SetInt(SaveKey, was.Save);
                else PlayerPrefs.DeleteKey(SaveKey);
                PlayerPrefs.Save();
            }
            catch (Exception e) { Plugin.Log.LogWarning("split screen: the PC's remembered sign-in could not be put back: " + e.Message); }
        }

        private static void Put(string key, bool had, string value)
        {
            if (had) PlayerPrefs.SetString(key, value);
            else PlayerPrefs.DeleteKey(key);
        }
    }
}
