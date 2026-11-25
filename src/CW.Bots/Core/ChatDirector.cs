using System;
using System.Collections.Generic;

namespace CW.Bots.Core
{
    /// <summary>The moments a bot might type something.</summary>
    public enum ChatEvent
    {
        /// <summary>Joined the server.</summary>
        Hello,
        Kill,
        Death,
        /// <summary>Reached a streak of five.</summary>
        Streak,
        /// <summary>The human is on a long streak.</summary>
        HumanStreak,
        RoundEnd,
        MatchEnd,
        /// <summary>Something the bot is visibly doing: going away from the keyboard, coming back, leaving.</summary>
        Status,
        /// <summary>A meltdown or a joke from the antics system.</summary>
        Outburst,
        /// <summary>Answering something the human typed.</summary>
        Reply
    }

    /// <summary>Who is asking to speak, and what is going on for them.</summary>
    public struct ChatAsk
    {
        public int Who;
        public ChatEvent Event;
        public Fact Facts;
        public float Chattiness;
        public float Toxicity;
        /// <summary>Dead players have time to type.</summary>
        public bool Dead;
        /// <summary>An enemy is in view or shots are being traded: nobody types then.</summary>
        public bool InCombat;
        /// <summary>The human used this bot's name.</summary>
        public bool Addressed;
    }

    /// <summary>
    /// Decides who gets to type, and how often, so the chat reads like a public server: quiet most
    /// of the time, a handful of regular voices, most players never saying a word.
    ///
    /// Three limits stack. Voices: only the chattiest third of the lobby ever starts a line.
    /// Budget: the whole lobby shares a slow token bucket, so a busy minute cannot flood the chat.
    /// Caps: one player only says a few things per match. Answers to the human use their own small
    /// bucket so a real person who talks still gets a reply.
    /// </summary>
    public sealed class ChatDirector
    {
        public const float BucketSize = 3f;
        public const float ReplyBucketSize = 2f;
        private const float RefillAtTwelve = 40f;
        private const float ReplyRefill = 20f;

        private readonly Dictionary<int, int> _said = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _cap = new Dictionary<int, int>();
        private readonly HashSet<int> _voices = new HashSet<int>();
        private readonly HashSet<int> _lateVoices = new HashSet<int>();
        private float _tokens = BucketSize, _replyTokens = ReplyBucketSize;
        private float _last = -1f;
        private int _lobby;
        private int _lateAllowed;
        private float _scale = 1f;
        private bool _ended;

        public int Lines { get; private set; }
        public int Speakers { get { return _said.Count; } }
        public bool IsVoice(int who) { return _voices.Contains(who); }
        public float Tokens { get { return _tokens; } }

        /// <summary>Unprompted chat multiplier from the settings and the mode (1 = normal, 0 = replies only).</summary>
        public float Scale { get { return _scale; } set { _scale = Math.Max(0f, value); } }

        /// <summary>Seconds for one token to come back at this lobby size.</summary>
        public float RefillSeconds
        {
            get { return RefillAtTwelve * 12f / MathX.Clamp(_lobby, 4, 14); }
        }

        /// <summary>
        /// Start of a match (or the lobby changed): pick the voices. <paramref name="ids"/> and
        /// <paramref name="chattiness"/> run in parallel. Counts and caps carry over for ids that stay.
        /// </summary>
        public void SetLobby(IList<int> ids, IList<float> chattiness, Rng rng)
        {
            _lobby = ids.Count;
            _voices.Clear();
            var order = new List<int>();
            var score = new Dictionary<int, float>();
            for (int i = 0; i < ids.Count; i++)
            {
                order.Add(ids[i]);
                score[ids[i]] = chattiness[i] + rng.Range(0f, 0.25f) + (_said.ContainsKey(ids[i]) ? 1f : 0f);
                if (!_cap.ContainsKey(ids[i])) _cap[ids[i]] = 3 + (int)Math.Round(3f * MathX.Clamp01(chattiness[i]));
            }
            order.Sort((a, b) => score[b].CompareTo(score[a]));
            int voices = Math.Max(1, (ids.Count + 2) / 3);
            for (int i = 0; i < voices && i < order.Count; i++) _voices.Add(order[i]);
            // A few of the quiet ones may still say "gg" at the end. Together with the voices this
            // stays at half the lobby or fewer.
            _lateAllowed = Math.Max(0, ids.Count / 2 - voices);
        }

        public void NewMatch()
        {
            _said.Clear();
            _cap.Clear();
            _lateVoices.Clear();
            _tokens = BucketSize;
            _replyTokens = ReplyBucketSize;
            _ended = false;
            Lines = 0;
        }

        /// <summary>The match is over: everyone who talks may say one more thing.</summary>
        public void MatchEnded()
        {
            if (_ended) return;
            _ended = true;
            _tokens = Math.Min(BucketSize + 2f, _tokens + 3f);
        }

        private void Refill(float now)
        {
            if (_last < 0f) { _last = now; return; }
            float dt = Math.Max(0f, now - _last);
            _last = now;
            float cap = _ended ? BucketSize + 2f : BucketSize;
            _tokens = Math.Min(cap, _tokens + dt / RefillSeconds);
            _replyTokens = Math.Min(ReplyBucketSize, _replyTokens + dt / ReplyRefill);
        }

        /// <summary>How likely this moment is to get a line from a player who talks, before limits.</summary>
        public static float BaseChance(ChatEvent ev, Fact f)
        {
            bool human = (f & Fact.Human) != 0;
            float p;
            switch (ev)
            {
                case ChatEvent.Hello: return 0.22f;
                case ChatEvent.Kill:
                    p = human ? 0.1f : 0.015f;
                    if ((f & Fact.Knife) != 0) p *= 3f;
                    if ((f & (Fact.Revenge | Fact.EndedStreak)) != 0) p *= 2f;
                    if ((f & (Fact.Headshot | Fact.LongRange | Fact.ThroughWall | Fact.LowHealthLeft)) != 0) p *= 1.4f;
                    return p;
                case ChatEvent.Death:
                    p = human ? 0.12f : 0.025f;
                    if ((f & Fact.Knife) != 0) p *= 3f;
                    if ((f & (Fact.Again | Fact.Nemesis | Fact.SpawnKill | Fact.Camper)) != 0) p *= 1.8f;
                    if ((f & (Fact.ThroughWall | Fact.FromBehind)) != 0) p *= 1.3f;
                    return p;
                case ChatEvent.Streak: return 0.12f;
                case ChatEvent.HumanStreak: return 0.25f;
                case ChatEvent.RoundEnd: return 0.06f;
                case ChatEvent.MatchEnd: return 0.6f;
                case ChatEvent.Status: return 0.7f;
                case ChatEvent.Outburst: return 0.8f;
                default: return 1f;
            }
        }

        /// <summary>
        /// May this player say a line now? True spends from the budget and counts the line.
        /// </summary>
        public bool Allow(ChatAsk ask, float now, Rng rng)
        {
            Refill(now);
            bool reply = ask.Event == ChatEvent.Reply;

            if (reply)
            {
                // The human said something: voices answer, and anyone answers to their own name.
                if (!ask.Addressed && !_voices.Contains(ask.Who)) return false;
                if (_replyTokens < 1f && _tokens < 1f) return false;
            }
            else
            {
                if (_scale <= 0f) return false;
                if (ask.InCombat && !ask.Dead) return false;
                if (!MayStart(ask)) return false;
                if (_tokens < 1f) return false;

                float p = BaseChance(ask.Event, ask.Facts) * MathX.Lerp(0.5f, 1.5f, ask.Chattiness) * _scale;
                if (ask.Dead && ask.Event != ChatEvent.MatchEnd) p *= 1.5f;
                if (ask.Event == ChatEvent.Death) p *= MathX.Lerp(0.8f, 1.5f, ask.Toxicity);
                if (!rng.Chance(p)) return false;
            }

            int said;
            _said.TryGetValue(ask.Who, out said);
            int cap;
            if (!_cap.TryGetValue(ask.Who, out cap)) cap = 3;
            if (said >= cap && !ask.Addressed) return false;

            if (reply && _replyTokens >= 1f) _replyTokens -= 1f;
            else _tokens -= 1f;
            _said[ask.Who] = said + 1;
            Lines++;
            return true;
        }

        private bool MayStart(ChatAsk ask)
        {
            if (_voices.Contains(ask.Who)) return true;
            if (ask.Event != ChatEvent.MatchEnd && ask.Event != ChatEvent.Status) return false;
            // Status lines (afk, leaving) are true whoever says them, but quiet players stay quiet
            // about it; "gg" at the end is open to a few more.
            if (ask.Event == ChatEvent.Status) return false;
            if (_lateVoices.Contains(ask.Who)) return true;
            if (_lateVoices.Count >= _lateAllowed) return false;
            _lateVoices.Add(ask.Who);
            return true;
        }
    }
}
