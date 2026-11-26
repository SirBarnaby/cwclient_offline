using System;
using System.Collections.Generic;
using CW.Kex.ServerCreator;
using HarmonyLib;

namespace CW.Kex.Players
{
    /// <summary>
    /// What each of the four players last had selected in the main menu, kept between sessions.
    /// It holds exactly what the player's own client sends when it spawns (ClientNetPlayer.ChooseAmmunition),
    /// so a split-screen soldier is equipped the way an online player would be.
    /// </summary>
    internal static class PlayerStore
    {
        internal struct Kit
        {
            internal bool Has;
            internal int Suit, Secondary, Primary, MpExp;
            internal bool SecondaryMod, PrimaryMod;
            internal string SecondaryMods, PrimaryMods;
        }

        private static readonly Kit[] Kits = new Kit[4];
        private static bool _loaded, _pushed;

        internal static int UserOf(int player)
        {
            return player >= 1 && player <= 4 ? KexConfig.PlayerUser[player - 1].Value : 0;
        }

        internal static Kit KitOf(int player)
        {
            Load();
            return player >= 1 && player <= 4 ? Kits[player - 1] : default(Kit);
        }

        /// <summary>Reads what is on screen in the main menu right now as <paramref name="player"/>'s choice.</summary>
        internal static void Snapshot(int player)
        {
            if (player < 1 || player > 4) return;
            Load();
            try
            {
                UserInfo info = Main.UserInfo;
                MainGUI menu = MainGUI.Instance;
                if (info == null || menu == null || info.suits == null) return;
                int id = (int)info.userID;
                if (id <= 0) return;

                var kit = new Kit { Has = true, Suit = menu.CurrentSuitIndex };
                if (kit.Suit < 0 || kit.Suit >= info.suits.Length || info.suits[kit.Suit] == null) return;
                SuitInfo suit = info.suits[kit.Suit];
                kit.Secondary = suit.secondaryIndex;
                kit.Primary = suit.primaryIndex;
                kit.SecondaryMod = suit.secondaryMod;
                kit.PrimaryMod = suit.primaryMod;
                kit.MpExp = info.CurrentMpExp;
                kit.SecondaryMods = Mods(kit.Suit, kit.Secondary);
                kit.PrimaryMods = Mods(kit.Suit, kit.Primary);

                Kits[player - 1] = kit;
                string text = Encode(kit);
                bool changed = KexConfig.PlayerKit[player - 1].Value != text || KexConfig.PlayerUser[player - 1].Value != id;
                KexConfig.PlayerKit[player - 1].Value = text;
                KexConfig.PlayerUser[player - 1].Value = id;
                if (changed) KexConfig.File.Save();
                Push(player);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("player " + player + "'s loadout could not be read: " + e.Message);
            }
        }

        private static string Mods(int suit, int weapon)
        {
            Dictionary<int, Suit> suits = MasteringSuitsInfo.Instance.Suits;
            Suit s;
            WeaponMods mods;
            if (suits == null || !suits.TryGetValue(suit, out s) || s.CurrentWeaponsMods == null) return string.Empty;
            return s.CurrentWeaponsMods.TryGetValue(weapon, out mods) ? Utility.ModsToString(mods.Mods) : string.Empty;
        }

        /// <summary>Once CW.Bots is there, it gets everybody's saved loadout (it owns the split-screen soldiers).</summary>
        internal static void Tick()
        {
            if (_pushed || !BotsLink.HasBots) return;
            _pushed = true;
            Load();
            for (int p = 2; p <= 4; p++) Push(p);
        }

        private static void Push(int player)
        {
            if (player < 2) return;
            Kit k = Kits[player - 1];
            BotsLink.Call("SetSeatKit", player, k.Has, k.Secondary, k.Primary, k.SecondaryMod, k.PrimaryMod,
                          k.SecondaryMods ?? string.Empty, k.PrimaryMods ?? string.Empty, k.Suit, k.MpExp);
        }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            for (int i = 0; i < 4; i++) Kits[i] = Decode(KexConfig.PlayerKit[i].Value);
        }

        private static string Encode(Kit k)
        {
            return string.Join(";", new[]
            {
                k.Suit.ToString(), k.Secondary.ToString(), k.Primary.ToString(), k.SecondaryMod ? "1" : "0", k.PrimaryMod ? "1" : "0",
                k.MpExp.ToString(), (k.SecondaryMods ?? string.Empty).Trim(), (k.PrimaryMods ?? string.Empty).Trim(),
            });
        }

        private static Kit Decode(string text)
        {
            var k = new Kit();
            if (string.IsNullOrEmpty(text)) return k;
            string[] f = text.Split(';');
            if (f.Length < 8) return k;
            if (!int.TryParse(f[0], out k.Suit) || !int.TryParse(f[1], out k.Secondary) || !int.TryParse(f[2], out k.Primary)) return k;
            int.TryParse(f[5], out k.MpExp);
            k.SecondaryMod = f[3] == "1";
            k.PrimaryMod = f[4] == "1";
            k.SecondaryMods = f[6];
            k.PrimaryMods = f[7];
            k.Has = true;
            return k;
        }
    }
}
