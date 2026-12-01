namespace CW.Kex.Movement
{
    /// <summary>
    /// The one move controller whose view is on screen: the local player's. The host also runs a
    /// controller for every bot, and each of them passes through the same patched methods; a view
    /// effect with state of its own (a spring, a kick) must only ever see the local one.
    /// </summary>
    internal static class LocalView
    {
        internal static bool Is(BaseMoveController c)
        {
            BaseClientGame game = Peer.ClientGame;
            ClientNetPlayer me = game != null ? game.LocalPlayer : null;
            return me != null && c != null && ReferenceEquals(me.Controller, c);
        }
    }
}
