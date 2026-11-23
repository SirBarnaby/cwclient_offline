namespace CW.Bots
{
    internal static class BotHook
    {
        public static int Think(int saved, object bot)
        {
            var dir = BotDirector.Instance;
            // The game's own 'botstop' holds every bot where it stands until 'botstart'.
            if (dir == null || !Refl.Ready || !Refl.BotsMayMove) return 0;

            try
            {
                var agent = dir.Agent(bot);
                return agent == null ? 0 : agent.Think(dir);
            }
            catch (System.Exception e)
            {
                Telemetry.Error("bot think", e);
                return 0;
            }
        }
    }
}
