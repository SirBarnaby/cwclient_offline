namespace CW.Kex.Movement
{
    /// <summary>
    /// The game has hold-to-aim already: a "Hold: Aim" box on the CONTROLS tab beside hold to walk
    /// and crouch, and the aim code honours it. Its servers switched the box off (the HoldAim
    /// server setting); offline nothing switches it on, so CW Kex does, and the box shows.
    /// </summary>
    internal static class HoldToAim
    {
        internal static void Tick()
        {
            if (!CVars.HoldAim) CVars.HoldAim = true;
        }
    }
}
