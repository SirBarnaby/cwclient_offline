using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using CW.Bots.Core;

namespace CW.Bots.Brain
{
    internal enum RadioCall
    {
        CoverMe,
        EyesOn,
        Clear,
        Stop,
        GoodWork,
        FollowMe,
        Go,
        Roger,
        Negative,
        NeedHelp,
        Empty,
        Grenade,
        KillConfirmed,
        TeammateDown,
        Hurt,
        Contact
    }

    /// <summary>
    /// Everything bots say. Text chat goes through the game's own server chat (so it shows with
    /// the bot's nick, the (All)/(dead) tags and the right colours), team calls go through the
    /// game's own radio, which plays the real voice lines to that team.
    /// </summary>
    internal sealed class Talk
    {
        private struct Pending
        {
            internal float At;
            internal int Group;
            internal string Text;
            internal int Info;
            internal bool Urgent;
        }

        private readonly List<Pending> _queue = new List<Pending>();
        private readonly Dictionary<string, string> _vars = new Dictionary<string, string>();
        private readonly Rng _rng = new Rng((ulong)DateTime.Now.Ticks);
        private readonly float[] _teamRadioAt = { -99f, -99f };
        private readonly float[] _teamRadioFree = { -99f, -99f };
        private readonly Dictionary<int, FloodWindow> _flood = new Dictionary<int, FloodWindow>();

        /// <summary>Mirror of the server's flood counter (g_floodTimer 10 s, kick above g_floodCounter 3).</summary>
        private struct FloodWindow
        {
            internal float Until;
            internal int Count;
        }
        private float _lastAnyChat = -99f;
        private ChatBook _book = new ChatBook();


        internal static string FilePath
        {
            // A new file name for the 3.0 chat: the 2.0 file (chat_en.txt) had the long, made-up lines.
            get { return Path.Combine(Path.Combine(Paths.ConfigPath, "cw_bots"), "chat_v3.txt"); }
        }

        internal static string DefaultText()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CW.Bots.ChatDefaults.txt"))
            {
                if (s == null) return string.Empty;
                using (var rd = new StreamReader(s, Encoding.UTF8)) return rd.ReadToEnd();
            }
        }

        /// <summary>Loads the editable chat file, writing the defaults first if it is missing.</summary>
        internal int Reload()
        {
            string text = null;
            try
            {
                if (!File.Exists(FilePath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                    File.WriteAllText(FilePath, DefaultText(), Encoding.UTF8);
                }
                text = File.ReadAllText(FilePath, Encoding.UTF8);
            }
            catch (IOException e) { Plugin.Log.LogWarning("chat file: " + e.Message); }
            catch (UnauthorizedAccessException e) { Plugin.Log.LogWarning("chat file: " + e.Message); }

            var book = ChatBook.Parse(string.IsNullOrEmpty(text) ? DefaultText() : text);
            if (book.Categories == 0) book = ChatBook.Parse(DefaultText());
            _book = book;
            return book.Categories;
        }

        internal void Clear()
        {
            _queue.Clear();
            _flood.Clear();
            Director.NewMatch();
        }

        /// <summary>Who may type and how often (voices, the lobby's budget, per-player caps).</summary>
        internal readonly ChatDirector Director = new ChatDirector();

        /// <summary>
        /// Maybe say a line. <paramref name="facts"/> is what is known to be true about the moment:
        /// only lines whose claims are all among those facts can be picked, so nobody describes a
        /// thing that did not happen. Whether anything is said at all is up to the chat director.
        /// Returns true when a line was queued.
        /// </summary>
        internal bool Say(BotAgent who, string category, ChatEvent ev, Fact facts, bool teamOnly, string otherName, bool addressed = false)
        {
            if (!Plugin.ChatEnabled.Value || who == null || who.Brain == null || who.QuitScheduled || who.Seat != 0) return false;
            var b = who.Brain;
            float now = UnityEngine.Time.time;
            bool urgent = ev == ChatEvent.Reply || ev == ChatEvent.Status || ev == ChatEvent.Outburst;
            if (!b.CanChat(now, urgent) || _book.Count(category) == 0) return false;

            var dir = BotDirector.Instance;
            bool team = dir != null && dir.IsTeamGame;
            var speaker = b.AsSpeaker(team, facts | ChatLint.Implied(category));
            // Is there anything this person could truthfully say? Checked before the budget is spent.
            string line = _book.Pick(b.Rng, category, speaker);
            if (string.IsNullOrEmpty(line)) return false;

            var ask = new ChatAsk
            {
                Who = who.Group,
                Event = ev,
                Facts = facts,
                Chattiness = b.P.Chattiness,
                Toxicity = b.P.Toxicity,
                Dead = !who.Alive,
                InCombat = who.Alive && (who.Eyes.Noticed || who.Hearing.RecentlyHurt(2f)),
                Addressed = addressed
            };
            if (!Director.Allow(ask, now, _rng)) return false;

            FillVars(who, otherName);
            line = ChatBook.Fill(line, _vars);
            bool lineIsTeam = teamOnly && team;
            Queue(who, line, lineIsTeam ? Refl.ChatTeam : Refl.ChatAll, urgent, now);
            b.Chatted(now);
            return true;
        }

        /// <summary>Tells the chat director who is on the server (it picks the few who talk).</summary>
        internal void SetLobby(BotDirector dir)
        {
            var ids = new List<int>();
            var chatty = new List<float>();
            foreach (var a in dir.Agents)
            {
                if (a.Brain == null || a.QuitScheduled) continue;
                ids.Add(a.Group);
                chatty.Add(a.Brain.P.Chattiness);
            }
            Director.SetLobby(ids, chatty, _rng);
        }

        private void FillVars(BotAgent who, string otherName)
        {
            var b = who.Brain;
            _vars["name"] = otherName ?? string.Empty;
            _vars["me"] = b.Name;
            _vars["k"] = b.Mood.Kills.ToString();
            _vars["d"] = b.Mood.Deaths.ToString();
            _vars["streak"] = b.Mood.Streak.ToString();
            _vars["level"] = who.GunLevelText ?? b.Level.ToString();
            _vars["map"] = Refl.MapName;
            _vars["weapon"] = who.WeaponName ?? "gun";
            _vars["n"] = who.EnemiesAlive.ToString();
        }

        private void Queue(BotAgent who, string line, int info, bool urgent, float now)
        {
            var b = who.Brain;
            bool angry = b.Mood.Tilt > 0.65f || b.Mood.Current == Episode.CrashOut;
            string[] parts = line.Split(new[] { "//" }, StringSplitOptions.RemoveEmptyEntries);
            float at = Math.Max(now, _lastAnyChat + 0.4f);
            for (int i = 0; i < parts.Length; i++)
            {
                string fix;
                string styled = ChatStyle.Apply(b.Rng, parts[i].Trim(), b.P, angry, out fix);
                if (styled.Length == 0) continue;
                at += ChatStyle.TypingTime(b.Rng, styled, b.P) * (i == 0 ? 1f : 0.6f);
                _queue.Add(new Pending { At = at, Group = who.Group, Text = styled, Info = info, Urgent = urgent });
                if (fix != null)
                {
                    at += 0.6f + fix.Length / Math.Max(2f, b.P.TypingCps);
                    _queue.Add(new Pending { At = at, Group = who.Group, Text = fix, Info = info, Urgent = true });
                }
            }
            _lastAnyChat = at;
        }

        /// <summary>The game's own radio: voice to the team plus the matching text line.</summary>
        internal bool Radio(BotAgent who, RadioCall call) { return Radio(who, call, false); }

        /// <summary>
        /// <paramref name="answer"/>: a reply to the human's own radio call, which is always worth
        /// hearing. Anything else keeps the team's radio quiet for a good while afterwards, so calls
        /// stay occasional the way they are with people.
        /// </summary>
        internal bool Radio(BotAgent who, RadioCall call, bool answer)
        {
            if (!Plugin.ChatEnabled.Value || who == null || who.Brain == null || who.Server == null || who.QuitScheduled || who.Seat != 0) return false;
            var dir = BotDirector.Instance;
            if (dir == null || !dir.IsTeamGame) return false;

            float now = UnityEngine.Time.time;
            int team = who.Team == 0 ? 0 : 1;
            if (now - _teamRadioAt[team] < 3f || (!answer && now < _teamRadioFree[team])) return false;

            int v = _rng.Next(2);
            string voice, textKey;
            int info = Refl.ChatRadio;
            switch (call)
            {
                case RadioCall.CoverMe: voice = v == 0 ? "bear_coverme1" : "bear_coverme2"; textKey = "RadioCover" + v; break;
                case RadioCall.EyesOn: voice = v == 0 ? "bear_eyesopen1" : "bear_eyesopen2"; textKey = "RadioAttention" + v; break;
                case RadioCall.Clear: voice = v == 0 ? "bear_clear1" : "bear_clear2"; textKey = "RadioClear" + v; break;
                case RadioCall.Stop: voice = v == 0 ? "bear_stop1" : "bear_stop2"; textKey = "RadioStop" + v; break;
                case RadioCall.GoodWork: voice = v == 0 ? "bear_goodwork1" : "bear_goodwork2"; textKey = "RadioGood" + v; break;
                case RadioCall.FollowMe: voice = v == 0 ? "bear_followme1" : "bear_followme2"; textKey = "RadioFollowMe" + v; break;
                case RadioCall.Go: voice = v == 0 ? "bear_gogogo1" : "bear_gogogo2"; textKey = "RadioStart" + v; break;
                case RadioCall.Roger: voice = v == 0 ? "bear_rogerthat1" : "bear_rogerthat2"; textKey = "RadioReceived" + v; break;
                case RadioCall.Negative: voice = v == 0 ? "bear_negative1" : "bear_negative2"; textKey = "RadioCancel" + v; break;
                case RadioCall.NeedHelp: voice = v == 0 ? "bear_needhelp" : "bear_needhelp2"; textKey = "RadioHelp" + v; break;
                case RadioCall.Empty: voice = v == 0 ? "bear_empty1" : "bear_empty2"; textKey = "RadioEmpty" + v; info = Refl.ChatRadioAtHit; break;
                case RadioCall.Grenade: voice = v == 0 ? "bear_grenade" : "bear_grenade2"; textKey = "GrenadeThrowMessage" + (v + 1); info = Refl.ChatRadioAtHit; break;
                case RadioCall.KillConfirmed: voice = "bear_killconfirmed" + (_rng.Next(3) + 1); textKey = null; break;
                case RadioCall.TeammateDown: voice = "bear_teammatedown"; textKey = null; break;
                case RadioCall.Hurt: voice = v == 0 ? "bear_hurt1" : "bear_hurt2"; textKey = null; break;
                default: voice = "bear_contact"; textKey = null; break;
            }

            if (!Refl.ServerRadio(voice, who.Team == 0)) return false;
            who.Stats.Radio++;
            _teamRadioAt[team] = now;
            if (!answer) _teamRadioFree[team] = now + _rng.Range(15f, 25f);
            string text = textKey == null ? null : Refl.Lang(textKey);
            if (!string.IsNullOrEmpty(text) && (info == Refl.ChatRadioAtHit || TakeFloodSlot(who.Group, now))) Refl.ServerChat(who.Server, text, info);
            return true;
        }

        internal void Update(BotDirector dir)
        {
            if (_queue.Count == 0) return;
            if (!Plugin.ChatEnabled.Value) { _queue.Clear(); return; }
            float now = UnityEngine.Time.time;
            for (int i = 0; i < _queue.Count; i++)
            {
                var m = _queue[i];
                if (m.At > now) continue;
                var who = dir.AgentByGroup(m.Group);
                if (who != null && who.Server != null && !TakeFloodSlot(m.Group, now))
                {
                    // Would trip the flood kick: hold it for the next window, or drop it once stale.
                    m.At = _flood[m.Group].Until + 0.1f;
                    if (m.At - now < 6f) { _queue[i] = m; continue; }
                }
                _queue.RemoveAt(i);
                i--;
                if (who == null || who.Server == null) continue;
                try { Refl.ServerChat(who.Server, m.Text, m.Info); who.Stats.Chat++; }
                catch (Exception e) { Plugin.Log.LogWarning("bot chat failed: " + e.Message); }
            }
        }

        /// <summary>True if one more line now stays under the server's flood limit (at most 3 per window).</summary>
        private bool TakeFloodSlot(int group, float now)
        {
            FloodWindow w;
            _flood.TryGetValue(group, out w);
            if (now >= w.Until) { w.Until = now + 10.5f; w.Count = 0; }
            if (w.Count >= 3) { _flood[group] = w; return false; }
            w.Count++;
            _flood[group] = w;
            return true;
        }

        /// <summary>Is this bot in the middle of typing (real players stop to type)?</summary>
        internal bool IsTyping(int group, float now)
        {
            for (int i = 0; i < _queue.Count; i++)
                if (_queue[i].Group == group && _queue[i].At > now && _queue[i].At - now < 3f && !_queue[i].Urgent) return true;
            return false;
        }

        // ---- the human's chat ----

        internal void OnHumanChat(BotDirector dir, string nick, string msg, bool teamChat)
        {
            if (!Plugin.ChatEnabled.Value || string.IsNullOrEmpty(msg)) return;
            var intent = ChatBrain.Classify(msg);
            float now = UnityEngine.Time.time;

            var agents = new List<BotAgent>(dir.Agents);
            int replies = 0;
            int maxReplies = intent == Intent.GoodGame ? 4 : (intent == Intent.Greeting ? 3 : 2);
            Shuffle(agents);

            foreach (var a in agents)
            {
                if (a.Brain == null || a.Server == null) continue;
                bool addressed = ChatBrain.Mentions(msg, a.Brain.Name);
                if (teamChat && dir.IsTeamGame && !a.SameTeamAsHuman && !addressed) continue;

                bool involved = a.LastHumanContactAt > 0f && now - a.LastHumanContactAt < 25f;
                float sting = ChatBrain.Sting(intent);
                if (sting > 0f && (involved || addressed)) a.Brain.Mood.OnTaunted(sting);

                if (replies >= maxReplies && !addressed) continue;
                float c = ChatBrain.ReplyChance(intent, a.Brain.P, addressed, involved, agents.Count);
                if (!_rng.Chance(c)) continue;

                string cat = ChatBrain.CategoryFor(intent) ?? (addressed ? "reply_name" : null);
                if (cat == null) continue;

                if (Say(a, cat, ChatEvent.Reply, Fact.Human, teamChat, nick, addressed)) replies++;
            }
        }

        private void Shuffle<T>(List<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                var t = list[i];
                list[i] = list[j];
                list[j] = t;
            }
        }
    }
}
