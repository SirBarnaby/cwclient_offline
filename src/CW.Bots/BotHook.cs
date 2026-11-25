namespace CW.Bots
{
    internal static class BotHook
    {
        public static int Think(int saved, object bot)
        {
            var dir = BotDirector.Instance;
            // The game's own 'botstop' holds every bot where it stands until 'botstart'.
            if (dir == null || !Refl.Ready || !Refl.BotsMayMove) return 0;

            long t0 = Perf.Now;
            try
            {
                var agent = dir.Agent(bot);
                if (agent == null) return 0;
                // Over this frame's budget: bots that thought last frame coast on that decision for one frame.
                bool late = Perf.ThinkMsThisFrame > Plugin.ThinkBudgetMs.Value;
                return agent.Think(dir, late);
            }
            catch (System.Exception e)
            {
                Telemetry.Error("bot think", e);
                return 0;
            }
            finally
            {
                Perf.AddThink(Perf.Now - t0);
            }
        }
    }
}
