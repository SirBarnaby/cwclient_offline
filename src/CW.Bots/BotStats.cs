using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using CW.Bots.Brain;
using CW.Bots.Core;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// Cheap per-bot counters for the 'botreport' command: how far each bot moved, how it spent its
    /// time, how fast it answered a sighting with a shot, how hard it turned, what it said.
    /// </summary>
    internal sealed class BotStats
    {
        internal float Distance;
        internal int Shots;
        internal int Chat;
        internal int Radio;
        internal int Stucks;
        /// <summary>Times the body was moved onto the nearest walkable point, out of everyone's sight.</summary>
        internal int Nudges;
        /// <summary>Times nothing else worked and the bot started again from its spawn.</summary>
        internal int Respawns;
        /// <summary>How often each playbook move was used, indexed by <see cref="Move"/>.</summary>
        internal readonly int[] Moves = new int[Playbook.Rows.Length];
        /// <summary>Longest stretch spent jammed, in seconds.</summary>
        internal float LongestJam;
        internal int Camps;
        /// <summary>Times the bot stepped off open ground to look around from cover.</summary>
        internal int Tucks;
        /// <summary>Seconds alive spent standing still out in the open (nothing to hide behind within 3.5 m).</summary>
        internal float OpenStill;
        internal int HumanKills;
        internal int KilledByHuman;
        internal float MaxTurn;
        internal string MaxTurnState;
        internal readonly List<float> FirstShot = new List<float>();
        internal readonly Dictionary<string, float> StateTime = new Dictionary<string, float>();

        private const float TurnWindow = 0.05f;
        private static readonly char[] KeyBreaks = { ' ', '(' };
        private string _lastState;
        private string _lastKey;
        private Vector3 _lastPos;
        private bool _hasPos;
        private bool _firing;
        private float _windowYaw, _windowTime;
        private object _seen;
        private float _seenAt = -1f;

        internal void Used(Move m) { Moves[(int)m]++; }

        /// <summary>The moves used so far as "name x3, name x1", most used first; "-" when none.</summary>
        internal static string FormatMoves(int[] counts, int max)
        {
            var order = new List<int>();
            for (int i = 0; i < counts.Length; i++) if (counts[i] > 0) order.Add(i);
            if (order.Count == 0) return "-";
            order.Sort((x, y) => counts[y].CompareTo(counts[x]));
            var sb = new StringBuilder();
            for (int i = 0; i < order.Count && i < max; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(Playbook.Rows[order[i]].Name).Append(" x").Append(counts[order[i]]);
            }
            return sb.ToString();
        }

        internal void Frame(BotAgent a, int buttons, float dt)
        {
            if (!ReferenceEquals(a.State, _lastState)) { _lastState = a.State; _lastKey = StateKey(a.State); }
            string key = _lastKey;
            float t;
            StateTime.TryGetValue(key, out t);
            StateTime[key] = t + dt;

            // Not until the body is placed: the spawn snap of the view is a teleport, not a turn.
            if (!a.Alive || !a.Spawned) { _hasPos = false; _seen = null; _firing = false; return; }
            if (a.OpenNow && (buttons & BotAgent.MoveMask) == 0) OpenStill += dt;

            if (_hasPos)
            {
                float step = (a.Position - _lastPos).magnitude;
                if (step < 3f) Distance += step;
                // Turn speed over 50 ms windows: one uncapped frame of a few ms says nothing about the hand.
                _windowTime += dt;
                if (_windowTime >= TurnWindow)
                {
                    float turn = Mathf.Abs(Mathf.DeltaAngle(_windowYaw, a.Yaw)) / _windowTime;
                    if (turn > MaxTurn) { MaxTurn = turn; MaxTurnState = key; }
                    _windowYaw = a.Yaw;
                    _windowTime = 0f;
                }
            }
            else
            {
                _windowYaw = a.Yaw;
                _windowTime = 0f;
            }
            _lastPos = a.Position;
            _hasPos = true;

            bool fire = (buttons & Btn.Fire) != 0;
            var eyes = a.Eyes;
            if (eyes.Visible && !ReferenceEquals(eyes.Target, _seen)) { _seen = eyes.Target; _seenAt = eyes.VisibleSince; }
            else if (!eyes.Visible) _seen = null;
            if (fire && !_firing)
            {
                Shots++;
                if (_seen != null && _seenAt >= 0f)
                {
                    float d = Time.time - _seenAt;
                    if (d < 4f && FirstShot.Count < 400) FirstShot.Add(d);
                    _seenAt = -1f;
                }
            }
            _firing = fire;
        }

        /// <summary>The verb of a state line ("camp corner", "grenade (frag)" both bucket by their first word).</summary>
        private static string StateKey(string state)
        {
            if (string.IsNullOrEmpty(state)) return "?";
            int cut = state.IndexOfAny(KeyBreaks);
            return cut > 0 ? state.Substring(0, cut) : state;
        }

        /// <summary>Median of a list of seconds, or -1 when empty.</summary>
        internal static float Median(List<float> values)
        {
            if (values.Count == 0) return -1f;
            var copy = new List<float>(values);
            copy.Sort();
            return copy[copy.Count / 2];
        }

        /// <summary>The biggest time buckets, largest first: as percentages, or as seconds.</summary>
        internal static string FormatStates(Dictionary<string, float> states, int max, bool percent)
        {
            float total = 0f;
            foreach (var kv in states) total += kv.Value;
            if (total <= 0f) return "-";
            var list = new List<KeyValuePair<string, float>>(states);
            list.Sort((x, y) => y.Value.CompareTo(x.Value));
            var sb = new StringBuilder();
            for (int i = 0; i < list.Count && i < max; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(list[i].Key).Append(' ');
                if (percent) sb.Append(Mathf.RoundToInt(list[i].Value * 100f / total)).Append('%');
                else sb.Append(list[i].Value.ToString("F0")).Append('s');
            }
            return sb.ToString();
        }
    }

    /// <summary>The lobby added up, shared by 'botreport' and the self-test verdicts.</summary>
    internal sealed class LobbyTotals
    {
        internal int Bots, Named, Moved, Shooters, Kills, HumanKills, Chat, Radio, Following, Stucks, Nudges, Respawns, Tucks;
        internal float LongestJam, OpenStill;
        internal readonly int[] Moves = new int[Playbook.Rows.Length];
        internal float MaxTurn;
        internal string MaxTurnState;
        internal readonly List<float> FirstShots = new List<float>();
        internal readonly Dictionary<string, float> States = new Dictionary<string, float>();

        internal float MedianFirstShot { get { return BotStats.Median(FirstShots); } }

        internal static LobbyTotals Of(BotDirector dir)
        {
            var t = new LobbyTotals();
            var names = new HashSet<string>();
            foreach (var a in dir.Agents)
            {
                var s = a.Stats;
                t.Bots++;
                if (a.Brain != null && names.Add(a.Brain.Name)) t.Named++;
                if (a.Brain != null) t.Kills += a.Brain.Mood.Kills;
                if (s.Distance > 25f) t.Moved++;
                if (s.Shots > 0) t.Shooters++;
                if (s.StateTime.ContainsKey("following")) t.Following++;
                t.HumanKills += s.HumanKills;
                t.Chat += s.Chat;
                t.Radio += s.Radio;
                t.Stucks += s.Stucks;
                t.Nudges += s.Nudges;
                t.Respawns += s.Respawns;
                t.Tucks += s.Tucks;
                t.OpenStill += s.OpenStill;
                if (s.LongestJam > t.LongestJam) t.LongestJam = s.LongestJam;
                for (int m = 0; m < t.Moves.Length; m++) t.Moves[m] += s.Moves[m];
                if (s.MaxTurn > t.MaxTurn) { t.MaxTurn = s.MaxTurn; t.MaxTurnState = s.MaxTurnState; }
                t.FirstShots.AddRange(s.FirstShot);
                foreach (var kv in s.StateTime)
                {
                    float sum;
                    t.States.TryGetValue(kv.Key, out sum);
                    t.States[kv.Key] = sum + kv.Value;
                }
            }
            return t;
        }
    }

    /// <summary>Session-wide counters and the 'botreport' writer.</summary>
    internal static class Telemetry
    {
        internal static int Joins;
        internal static int Leaves;
        internal static int RageQuits;
        internal static int Drops;
        internal static int Refusals;
        internal static int Errors;
        private static readonly Dictionary<string, int> ErrorCounts = new Dictionary<string, int>();
        private static bool _reportStarted;

        /// <summary>Log an exception from the per-frame paths without flooding the log: first 3 of a kind, then every 500th.</summary>
        internal static void Error(string where, Exception e)
        {
            Errors++;
            string key = where + ":" + e.GetType().Name + ":" + e.Message;
            int n;
            ErrorCounts.TryGetValue(key, out n);
            ErrorCounts[key] = ++n;
            if (n <= 3 || n % 500 == 0) Plugin.Log.LogError(where + " failed (x" + n + "): " + e);
        }

        internal static void Report(BotDirector dir)
        {
            var lines = new List<string>();
            lines.Add("botreport " + DateTime.Now.ToString("HH:mm:ss") + " t=" + Time.time.ToString("F0") + "s map=" + (Refl.MapName ?? "?")
                      + " mode=" + Modes.Current + (dir.IsGunGame ? " (gun game)" : string.Empty));
            lines.Add("  lobby: " + dir.BodyCount + " bodies, " + dir.Wanted + " wanted, " + SkillProfile.NameOf(dir.SkillTier) + (dir.Mixed ? " mixed" : string.Empty)
                      + ", chat " + (Plugin.ChatEnabled.Value ? "on" : "off") + ", antics " + (Plugin.Antics.Value ? "on" : "off")
                      + "; joins " + Joins + ", leaves " + Leaves + ", rage quits " + RageQuits + ", dropped by the server " + Drops
                      + ", turned away " + Refusals + ", errors " + Errors);
            lines.Add("  nav: " + (dir.Grid == null ? "none" : dir.Grid.Count + " nodes") + ", bake " + dir.BakeStatus
                      + ", spots " + (dir.Spots == null ? "none" : dir.Spots.Status)
                      + (dir.Long == null ? string.Empty : ", long routes worked out " + dir.Long.Worked + " (most " + dir.Long.Longest + " places), no way " + dir.Long.Failed));

            foreach (var a in dir.Agents)
            {
                var b = a.Brain;
                var s = a.Stats;
                if (b == null) { lines.Add("  g" + a.Group + " (no brain) " + a.State); continue; }
                float med = BotStats.Median(s.FirstShot);
                lines.Add("  " + b.Name + " [" + b.P.Tag + " " + b.Skill.TierName + " " + b.P.Skill.ToString("F2") + "] team " + a.Team
                          + " k/d " + b.Mood.Kills + "/" + b.Mood.Deaths + " (human " + s.HumanKills + "/" + s.KilledByHuman + ")"
                          + " moved " + s.Distance.ToString("F0") + "m shots " + s.Shots
                          + " firstshot " + (med < 0f ? "-" : med.ToString("F2") + "s") + " maxturn " + s.MaxTurn.ToString("F0") + "/s (" + (s.MaxTurnState ?? "-") + ")"
                          + " chat " + s.Chat + " radio " + s.Radio + " stuck " + s.Stucks + "/" + s.Nudges + "/" + s.Respawns + " camps " + s.Camps
                          + " open-still " + s.OpenStill.ToString("F0") + "s tucks " + s.Tucks
                          + " moves [" + BotStats.FormatMoves(s.Moves, 5) + "]"
                          + (b.Mood.Current != Episode.None ? " mood " + b.Mood.Current.ToString().ToLowerInvariant() : string.Empty)
                          + " | " + BotStats.FormatStates(s.StateTime, 4, true) + " | now: " + a.StateDetail());
            }
            var t = LobbyTotals.Of(dir);
            float median = t.MedianFirstShot;
            lines.Add("  totals: " + t.Bots + " bots, " + t.Moved + " moved >25m, " + t.Shooters + " fired, " + t.Kills + " kills (" + t.HumanKills + " on humans), "
                      + t.Chat + " chat lines, " + t.Radio + " radio calls, first shot median "
                      + (median < 0f ? "-" : median.ToString("F2") + "s over " + t.FirstShots.Count));

            lines.Add("  movement: stuck " + t.Stucks + " times, moved to a walkable point " + t.Nudges + ", restarted from spawn " + t.Respawns
                      + ", longest jam " + t.LongestJam.ToString("F1") + "s, stood still in the open " + t.OpenStill.ToString("F0") + "s, stepped into cover " + t.Tucks
                      + "; moves used: " + BotStats.FormatMoves(t.Moves, 18));

            // Console gets the summary (Print also logs it); the log and the file get every line.
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Count; i++)
            {
                sb.AppendLine(lines[i]);
                if (i <= 1 || i >= lines.Count - 2) Refl.Print(lines[i]);
                else Plugin.Log.LogInfo(lines[i]);
            }
            WriteFile(sb.ToString());
        }

        private static void WriteFile(string text)
        {
            try
            {
                string path = Path.Combine(BepInEx.Paths.BepInExRootPath, "cw_bots_report.txt");
                if (_reportStarted) File.AppendAllText(path, text + Environment.NewLine);
                else File.WriteAllText(path, text + Environment.NewLine);
                _reportStarted = true;
            }
            catch (IOException e) { Plugin.Log.LogWarning("botreport file: " + e.Message); }
            catch (UnauthorizedAccessException e) { Plugin.Log.LogWarning("botreport file: " + e.Message); }
        }
    }
}
