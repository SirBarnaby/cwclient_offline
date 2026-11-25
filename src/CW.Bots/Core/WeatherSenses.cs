namespace CW.Bots.Core
{
    /// <summary>
    /// What weather does to senses. Rain shortens how far anyone sees and drowns quiet sounds;
    /// a storm more so. Bots get the same handicap the people on the server have.
    /// </summary>
    public struct WeatherSenses
    {
        /// <summary>Multiplier on how far a bot notices a player.</summary>
        public float Sight;
        /// <summary>Multiplier on how far a bot hears gunfire.</summary>
        public float Gunfire;
        /// <summary>Multiplier on how far a bot hears running footsteps.</summary>
        public float Footsteps;

        public static readonly WeatherSenses Clear = new WeatherSenses { Sight = 1f, Gunfire = 1f, Footsteps = 1f };

        /// <summary>"rain" and "storm" as CW Kex names them; anything else is clear weather.</summary>
        public static WeatherSenses For(string weather)
        {
            switch (weather)
            {
                case "rain": return new WeatherSenses { Sight = 0.78f, Gunfire = 0.85f, Footsteps = 0.6f };
                case "storm": return new WeatherSenses { Sight = 0.62f, Gunfire = 0.7f, Footsteps = 0.4f };
                default: return Clear;
            }
        }
    }
}
