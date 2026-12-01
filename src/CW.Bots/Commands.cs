using CW.Bots.Core;
using CW.Bots.Nav;
using UnityEngine;

namespace CW.Bots
{
    internal static class Commands
    {
        internal static readonly string[] Names =
        {
            "bots", "botskill", "botmix", "botchat", "botantics", "botroster", "botspots", "botkits",
            "navbake", "navinfo", "navdraw", "navforget", "botdebug", "botreport", "botlevel", "botpersonality", "botmoves", "botperf", "split", "botcam"
        };

        internal static void Run(string cmd, string[] args)
        {
            var dir = BotDirector.Instance;
            if (dir == null) { Refl.Print(cmd + ": director not running"); return; }
            switch (cmd)
            {
                case "bots": Bots(dir, args); break;
                case "botskill": BotSkill(dir, args); break;
                case "botmix": dir.ApplySettings(dir.Wanted, dir.SkillTier, args.Length == 0 ? !dir.Mixed : args[0] == "on" || args[0] == "1"); Refl.Print("botmix: " + OnOff(dir.Mixed)); break;
                case "botchat": BotChat(dir, args); break;
                case "botantics": Toggle(args, "botantics", Plugin.Antics); break;
                case "botroster": BotRoster(dir); break;
                case "botspots": BotSpots(dir, args); break;
                case "botkits": BotKits(dir, args); break;
                case "navbake": NavBake(dir, args); break;
                case "navinfo": NavInfo(dir); break;
                case "navdraw": NavDraw(args); break;
                case "botreport": Telemetry.Report(dir); break;
                case "botlevel": BotLevel(dir, args); break;
                case "botpersonality": BotPersonality(dir, args); break;
                case "botmoves": BotMoves(dir); break;
                case "botperf": Perf.Report(dir); break;
                case "split": Split(args); break;
                case "botcam": BotCam.Start(dir, args); break;
                case "navforget": Refl.Print("navforget: forgot " + dir.ForgetLearned() + " stretches the bots had learned to avoid on this map"); break;
                case "botdebug":
                    dir.ShowDebug = args.Length == 0 ? !dir.ShowDebug : args[0] != "0";
                    Refl.Print("botdebug: " + (dir.ShowDebug ? "on" : "off"));
                    break;
            }
        }

        private static string Describe(BotDirector dir)
        {
            return dir.BodyCount + " on server, " + dir.Wanted + " wanted, " + SkillProfile.NameOf(dir.SkillTier)
                   + (dir.Mixed ? " (mixed)" : string.Empty) + ", accounts " + GameLevel.NameOf(dir.Band)
                   + ", personality " + dir.Strength.ToString("F2") + (dir.StackTag != null ? ", clan [" + dir.StackTag + "]" : string.Empty) + ", chat " + OnOff(Plugin.ChatEnabled.Value) + ", antics " + OnOff(Plugin.Antics.Value);
        }

        private static string OnOff(bool v) { return v ? "on" : "off"; }

        /// <summary>'split' shows split-screen; 'split 2' to 'split 4' sets the players, 'split off' ends it.</summary>
        private static void Split(string[] args)
        {
            if (args.Length > 0)
            {
                int n;
                if (args[0] == "off") n = 1;
                else if (!int.TryParse(args[0], out n) || n < 1 || n > 4) { Refl.Print("split: 1 to 4 players, or off"); return; }
                Plugin.SplitPlayers.Value = n;
            }
            string pads = BotsApi.Gamepads;
            Refl.Print("split: " + Plugin.SplitPlayers.Value + " player(s), " + CW.Bots.Split.SplitScreen.Views + " view(s) on screen, gamepads connected: "
                       + pads.Replace("1", "yes ").Replace("0", "no ").Trim() + (CW.Bots.Split.XPad.Available ? string.Empty : " (XInput not found)"));
        }

        private static void Bots(BotDirector dir, string[] args)
        {
            if (args.Length == 0 || args[0] == "status")
            {
                Refl.Print("bots: " + Describe(dir));
                Refl.Print("nav: " + (dir.Grid == null ? "none" : dir.Grid.Count + " nodes") + "  spots: "
                           + (dir.Spots == null ? "none" : dir.Spots.Status) + "  bake: " + dir.BakeStatus);
                foreach (var a in dir.Agents)
                {
                    var b = a.Brain;
                    Refl.Print("  " + (b == null ? "g" + a.Group : b.Name + " [" + b.P.Tag + ", " + b.Skill.TierName + " " + b.P.Skill.ToString("F2")
                               + ", " + b.Mood.Kills + "/" + b.Mood.Deaths + (b.Mood.Current != Episode.None ? ", " + b.Mood.Current.ToString().ToLowerInvariant() : string.Empty) + "]")
                               + " " + a.StateDetail());
                }
                return;
            }

            int n;
            if (args[0] == "off" || args[0] == "stop") n = 0;
            else if (!int.TryParse(args[0], out n)) { Refl.Print("usage: bots <count|off|status>"); return; }
            dir.ApplySettings(n, dir.SkillTier, dir.Mixed);
            Refl.Print("bots: " + Describe(dir));
        }

        private static void BotSkill(BotDirector dir, string[] args)
        {
            if (args.Length == 0)
            {
                Refl.Print("botskill: " + dir.SkillTier + " (" + SkillProfile.NameOf(dir.SkillTier) + ")" + (dir.Mixed ? ", mixed" : string.Empty));
                for (int i = 0; i < SkillProfile.TierCount; i++) Refl.Print("  " + i + " = " + SkillProfile.NameOf(i));
                Refl.Print("  add 'mixed' for a lobby of all levels around it, e.g. 'botskill 2 mixed'");
                return;
            }

            int tier;
            if (!int.TryParse(args[0], out tier))
            {
                tier = args[0] == "elite" ? SkillProfile.TierCount - 1 : -1; // the 2.0 name for pro
                for (int i = 0; i < SkillProfile.TierCount; i++)
                    if (SkillProfile.NameOf(i) == args[0].ToLowerInvariant()) tier = i;
                if (tier < 0) { Refl.Print("usage: botskill <0-" + (SkillProfile.TierCount - 1) + "|name> [mixed]"); return; }
            }
            tier = Mathf.Clamp(tier, 0, SkillProfile.TierCount - 1);
            bool mixed = args.Length > 1 ? args[1] == "mixed" || args[1] == "1" : dir.Mixed;
            dir.ApplySettings(dir.Wanted, tier, mixed);
            Refl.Print("botskill: " + SkillProfile.NameOf(tier) + (mixed ? " (mixed)" : string.Empty) + " - bots who don't fit swap out over the next moments");
        }

        private static void BotLevel(BotDirector dir, string[] args)
        {
            LevelBand band;
            if (args.Length == 0 || !GameLevel.TryParse(args[0], out band))
            {
                Refl.Print("botlevel: " + GameLevel.NameOf(dir.Band) + " - usage: botlevel <low|mid|high|max|mixed>");
                Refl.Print("  account level decides guns, skills and armour, not how well a bot plays (that is botskill)");
                return;
            }
            Plugin.GameLevel.Value = GameLevel.NameOf(band);
            dir.SetBand(band);
            Refl.Print("botlevel: " + GameLevel.NameOf(band) + " - new kits from the next respawn (the level on the scoreboard shows how well a bot plays, not this)");
        }

        private static void BotPersonality(BotDirector dir, string[] args)
        {
            float v;
            if (args.Length == 0 || !float.TryParse(args[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v))
            {
                Refl.Print("botpersonality: " + dir.Strength.ToString("F2") + " - usage: botpersonality <0..1> (0 = everyone plays it straight, 1 = full characters)");
                return;
            }
            Plugin.Personality.Value = Mathf.Clamp01(v);
            dir.SetStrength(Plugin.Personality.Value);
            Refl.Print("botpersonality: " + dir.Strength.ToString("F2"));
        }

        /// <summary>The playbook: every move, how often each tier uses it, and how often it has been used this session.</summary>
        private static void BotMoves(BotDirector dir)
        {
            var used = LobbyTotals.Of(dir).Moves;
            Refl.Print("botmoves: chance per opportunity - recruit / regular / veteran / pro (used this session)");
            for (int i = 0; i < Playbook.Rows.Length; i++)
            {
                var r = Playbook.Rows[i];
                Refl.Print("  " + r.Name + ": " + Pct(r.Rate[0]) + " / " + Pct(r.Rate[1]) + " / " + Pct(r.Rate[2]) + " / " + Pct(r.Rate[3])
                           + " x" + dir.Mode.MoveScale[i].ToString("0.##") + " in " + dir.Mode.Name + " (" + used[i] + ") - " + r.What);
            }
        }

        private static string Pct(float v) { return v <= 0f ? "never" : (v * 100f).ToString(v < 0.1f ? "0.#" : "0") + "%"; }

        private static void Toggle(string[] args, string name, BepInEx.Configuration.ConfigEntry<bool> entry)
        {
            bool v = args.Length == 0 ? !entry.Value : args[0] == "on" || args[0] == "1";
            entry.Value = v;
            Refl.Print(name + ": " + OnOff(v));
        }

        private static void BotChat(BotDirector dir, string[] args)
        {
            if (args.Length > 0 && args[0] == "reload")
            {
                int cats = dir.Talk.Reload();
                Refl.Print("botchat: reloaded " + cats + " categories from " + Brain.Talk.FilePath);
                return;
            }
            Toggle(args, "botchat", Plugin.ChatEnabled);
        }

        private static void BotRoster(BotDirector dir)
        {
            Refl.Print("botroster: " + dir.Roster.Count + " regulars in " + Brain.Roster.FilePath);
            int shown = 0;
            foreach (var p in dir.Roster.People)
            {
                Refl.Print("  " + (p.ClanTag.Length > 0 ? "[" + p.ClanTag + "] " : string.Empty) + p.Name + " - " + p.Tag + ", "
                           + SkillProfile.NameOf(p.Tier) + " " + p.Skill.ToString("F2") + ", lvl " + p.Level);
                if (++shown >= 40) { Refl.Print("  ..."); break; }
            }
        }

        private static void BotSpots(BotDirector dir, string[] args)
        {
            if (args.Length > 0 && (args[0] == "rebake" || args[0] == "bake"))
            {
                if (dir.Grid == null) { Refl.Print("botspots: no nav grid yet (navbake first)"); return; }
                dir.RebakeSpots();
                Refl.Print("botspots: working out camping spots for " + dir.Grid.Map + " ...");
                return;
            }
            var s = dir.Spots;
            if (s == null) { Refl.Print("botspots: none for this map yet"); return; }
            int[] kinds = new int[4];
            foreach (var sp in s.Spots) kinds[(int)sp.Kind]++;
            Refl.Print("botspots: " + s.Status + " - corner " + kinds[0] + ", overwatch " + kinds[1] + ", sniper " + kinds[2] + ", flank " + kinds[3]);
            foreach (var a in dir.Agents)
                if (a.Camping && a.CampSpot != null && a.Brain != null)
                    Refl.Print("  " + a.Brain.Name + " camps a " + a.CampSpot.Kind.ToString().ToLowerInvariant() + " spot at " + a.CampSpot.Pos.ToString("F0"));
        }

        private static void BotKits(BotDirector dir, string[] args)
        {
            if (args.Length > 0 && (args[0] == "reroll" || args[0] == "new"))
            {
                dir.RerollKits();
                Refl.Print("botkits: rerolled (seed " + dir.KitSeed + ") - takes effect on next respawn");
                return;
            }
            Refl.Print("botkits: random=" + Plugin.RandomKits.Value + " seed=" + dir.KitSeed
                       + " skills=" + Plugin.SkillCount.Value + " grenades=" + Plugin.Grenades.Value);
            foreach (var a in dir.Agents)
            {
                var k = dir.PeekKit(a.Group);
                Refl.Print("  " + (a.Brain == null ? "g" + a.Group : a.Brain.Name) + " " + (k == null ? "<not rolled>" : k.Summary));
            }
        }

        private static void NavBake(BotDirector dir, string[] args)
        {
            if (!Refl.IsServer) { Refl.Print("navbake: only the host can bake"); return; }
            if (!Refl.IsGameLoaded) { Refl.Print("navbake: no map loaded"); return; }

            bool force = args.Length > 0 && (args[0] == "force" || args[0] == "1");
            string map = Refl.MapName;
            if (force) NavCache.Delete(map);
            if (dir.StartBake(map, force)) Refl.Print("navbake: baking " + map + " ...");
            else Refl.Print("navbake: already baked (use 'navbake force') or busy");
        }

        private static void NavInfo(BotDirector dir)
        {
            string map = Refl.MapName;
            Refl.Print("map: " + (string.IsNullOrEmpty(map) ? "<none>" : map));
            Refl.Print("cache: " + NavCache.PathFor(map ?? string.Empty) + (NavCache.Exists(map) ? " (present)" : " (absent)"));
            if (dir.Grid == null) { Refl.Print("grid: not loaded  bake: " + dir.BakeStatus); return; }
            var g = dir.Grid;
            Refl.Print("grid: " + g.Count + " nodes, " + g.LinkCount + " links, cell " + g.Cell);
            Refl.Print("bounds: " + g.Min + " .. " + g.Max);
        }

        private static void NavDraw(string[] args)
        {
            var d = NavDebug.Instance;
            if (d == null) { Refl.Print("navdraw: renderer not running"); return; }
            d.Enabled = args.Length == 0 ? !d.Enabled : args[0] != "0";
            Refl.Print("navdraw: " + (d.Enabled ? "on" : "off"));
        }
    }
}
