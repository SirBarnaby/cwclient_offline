using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using CW.Bots.Core;

namespace CW.Bots.Brain
{
    /// <summary>
    /// The pool of people who "play" on this server. Identities persist in
    /// BepInEx/config/cw_bots/roster.txt, so the same regulars come back match after match with
    /// the same name, style and favourite spots, and new faces join when more are needed.
    /// A lobby picks people whose natural skill fits the chosen difficulty, so a recruit lobby is
    /// full of real newcomers (and their newcomer chat), not elites with bad aim.
    /// </summary>
    internal sealed class Roster
    {
        private readonly List<Persona> _people = new List<Persona>();
        private readonly HashSet<string> _inLobby = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Rng _rng;
        private bool _dirty;

        internal Roster(ulong seed) { _rng = new Rng(seed); }

        internal int Count { get { return _people.Count; } }
        internal IEnumerable<Persona> People { get { return _people; } }

        internal static string FilePath
        {
            get { return Path.Combine(Path.Combine(Paths.ConfigPath, "cw_bots"), "roster.txt"); }
        }

        internal void Load()
        {
            _people.Clear();
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    var p = Persona.Parse(line);
                    if (p != null && Find(p.Name) == null) _people.Add(p);
                }
            }
            catch (IOException e) { Plugin.Log.LogWarning("roster load failed: " + e.Message); }
            catch (UnauthorizedAccessException e) { Plugin.Log.LogWarning("roster load failed: " + e.Message); }
        }

        internal void SaveIfDirty()
        {
            if (!_dirty) return;
            _dirty = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var sb = new StringBuilder();
                sb.AppendLine("# CW.Bots roster: one bot identity per line. Delete a line to retire that bot; delete the file for a new crowd.");
                foreach (var p in _people) sb.AppendLine(p.Serialize());
                File.WriteAllText(FilePath, sb.ToString(), Encoding.UTF8);
            }
            catch (IOException e) { Plugin.Log.LogWarning("roster save failed: " + e.Message); }
            catch (UnauthorizedAccessException e) { Plugin.Log.LogWarning("roster save failed: " + e.Message); }
        }

        internal Persona Find(string name)
        {
            for (int i = 0; i < _people.Count; i++)
                if (string.Equals(_people[i].Name, name, StringComparison.OrdinalIgnoreCase)) return _people[i];
            return null;
        }

        /// <summary>Someone not yet in this lobby whose skill fits the request; recruits a new face if nobody does.</summary>
        internal Persona Draft(int tier, bool mixed, IEnumerable<string> takenNames)
        {
            var taken = new HashSet<string>(_inLobby, StringComparer.OrdinalIgnoreCase);
            if (takenNames != null) foreach (var n in takenNames) taken.Add(n);

            float want = SkillProfile.Roll(_rng, tier, mixed);
            var pool = new List<Persona>();
            for (int i = 0; i < _people.Count; i++)
            {
                var p = _people[i];
                if (taken.Contains(p.Name)) continue;
                if (Math.Abs(p.Skill - want) > 0.07f) continue;
                if (!mixed && p.Tier != tier) continue;
                pool.Add(p);
            }

            // Mostly regulars, sometimes a newcomer, so the crowd slowly grows and changes.
            Persona pick = pool.Count > 0 && !_rng.Chance(pool.Count < 3 ? 0.5f : 0.15f) ? pool[_rng.Next(pool.Count)] : null;
            if (pick == null)
            {
                for (int tries = 0; tries < 8 && pick == null; tries++)
                {
                    var fresh = Persona.Roll(new Rng(_rng.NextULong()), want);
                    if (Find(fresh.Name) == null && !taken.Contains(fresh.Name)) pick = fresh;
                }
                if (pick == null) return null;
                _people.Add(pick);
                _dirty = true;
            }
            _inLobby.Add(pick.Name);
            return pick;
        }

        /// <summary>Careers changed (a match ended): write the roster on the next save.</summary>
        internal void MarkDirty() { _dirty = true; }

        internal void Leave(string name) { if (name != null) _inLobby.Remove(name); }

        internal void ClearLobby() { _inLobby.Clear(); }

    }
}
