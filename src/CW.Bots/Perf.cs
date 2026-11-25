using System.Diagnostics;
using System.Text;
using CW.Bots.Core;
using UnityEngine;

namespace CW.Bots
{
    /// <summary>
    /// Where the bots' share of a frame goes, measured all the time at almost no cost and printed
    /// by 'botperf'. It answers "is it the bots?" when the game feels laggy: how long a frame takes,
    /// how much of that is bot thinking, and what the game's own network settings are.
    /// </summary>
    internal static class Perf
    {
        private const float Window = 5f;

        private static int _frame = -1;
        private static long _thinkThisFrame;
        private static float _windowStart;
        private static int _frames;
        private static double _thinkSum, _directorSum, _frameSum;
        private static float _thinkMax, _frameMax;
        private static int _skipped;
        private static float _lastRealtime;

        // The last finished window, which is what the report shows.
        private static float _avgFrame, _maxFrame, _avgThink, _maxThink, _avgDirector;
        private static int _lastSkipped, _lastFrames;

        private static readonly double MsPerTick = 1000.0 / Stopwatch.Frequency;

        internal static long Now { get { return Stopwatch.GetTimestamp(); } }

        /// <summary>Milliseconds the bots have spent thinking so far this frame.</summary>
        internal static float ThinkMsThisFrame
        {
            get { return _frame == Time.frameCount ? (float)(_thinkThisFrame * MsPerTick) : 0f; }
        }

        internal static void AddThink(long ticks)
        {
            Roll();
            _thinkThisFrame += ticks;
        }

        internal static void AddDirector(long ticks)
        {
            Roll();
            _directorSum += ticks * MsPerTick;
        }

        internal static void Skipped() { _skipped++; }

        /// <summary>Closes the previous frame's numbers the first time anything is measured in a new frame.</summary>
        private static void Roll()
        {
            int f = Time.frameCount;
            if (f == _frame) return;

            float real = Time.realtimeSinceStartup;
            if (_frame >= 0)
            {
                float think = (float)(_thinkThisFrame * MsPerTick);
                float frameMs = (real - _lastRealtime) * 1000f / Mathf.Max(1, f - _frame);
                _frames++;
                _thinkSum += think;
                _frameSum += frameMs;
                if (think > _thinkMax) _thinkMax = think;
                if (frameMs > _frameMax) _frameMax = frameMs;
            }
            _frame = f;
            _lastRealtime = real;
            _thinkThisFrame = 0;

            if (real - _windowStart < Window || _frames == 0) return;
            _avgFrame = (float)(_frameSum / _frames);
            _avgThink = (float)(_thinkSum / _frames);
            _avgDirector = (float)(_directorSum / _frames);
            _maxFrame = _frameMax;
            _maxThink = _thinkMax;
            _lastSkipped = _skipped;
            _lastFrames = _frames;
            _windowStart = real;
            _frames = 0;
            _thinkSum = _directorSum = _frameSum = 0.0;
            _thinkMax = _frameMax = 0f;
            _skipped = 0;
        }

        internal static void Report(BotDirector dir)
        {
            if (_lastFrames == 0)
            {
                Refl.Print("botperf: still measuring, ask again in a few seconds (needs bots in a match)");
                return;
            }
            float share = _avgFrame > 0f ? (_avgThink + _avgDirector) * 100f / _avgFrame : 0f;
            var sb = new StringBuilder();
            sb.Append("botperf: ").Append(dir.AgentCount).Append(" bots, frame ").Append(_avgFrame.ToString("F1")).Append(" ms (")
              .Append((_avgFrame > 0f ? 1000f / _avgFrame : 0f).ToString("F0")).Append(" fps), worst ").Append(_maxFrame.ToString("F0")).Append(" ms");
            Refl.Print(sb.ToString());
            Refl.Print("  bot thinking " + _avgThink.ToString("F2") + " ms a frame (worst " + _maxThink.ToString("F1") + "), lobby upkeep "
                       + _avgDirector.ToString("F2") + " ms: " + share.ToString("F0") + "% of the frame; " + _lastSkipped + " thinks put off of "
                       + (_lastFrames * Mathf.Max(1, dir.AgentCount)) + " (budget " + Plugin.ThinkBudgetMs.Value.ToString("F1") + " ms)");
            Refl.Print("  game reads: " + (FastField.Enabled ? "compiled" : "reflection") + ", " + FastField.Fallbacks + " fell back to reflection");
            Refl.Print("  game: " + NetFacts());
            Refl.Print(share < 15f
                ? "  verdict: the bots' own thinking is a small part of the frame; lag is coming from elsewhere (see frame time and send rate above)"
                : "  verdict: bot thinking is a real part of the frame; lower the bot count or the think budget");
        }

        /// <summary>The engine settings that decide how "laggy" a hosted match feels.</summary>
        private static string NetFacts()
        {
            var sb = new StringBuilder();
            sb.Append("target fps ").Append(Application.targetFrameRate).Append(", vsync ").Append(QualitySettings.vSyncCount)
              .Append(", physics step ").Append((Time.fixedDeltaTime * 1000f).ToString("F1")).Append(" ms");
#if !TYPECHECK
            sb.Append(", network send rate ").Append(Network.sendRate.ToString("F0")).Append("/s");
#endif
            return sb.ToString();
        }
    }
}
