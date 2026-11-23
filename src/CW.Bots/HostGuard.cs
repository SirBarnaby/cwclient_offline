using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace CW.Bots
{
    /// <summary>
    /// Keeps the host in its own match when a bot leaves it.
    /// <para>
    /// The game was written with one local ("virtual") player per server: the host. Local bots are
    /// virtual players too, so the server's ways of dropping a player turn into "the host leaves":
    /// <c>ServerNetPlayer.PlayerDisconnected</c> and <c>DisconnectPlayer</c> send the dropped player
    /// <c>OpenConnectionFailed</c>, which for a virtual player runs <c>Peer.OpenConnectionFailed</c>
    /// on this PC, and <c>eNetwork.CloseConnection</c> of a virtual player calls <c>Peer.Disconnect</c>.
    /// <c>Peer.AddBot</c> refusing a bot (server full) calls <c>OpenConnectionFailed</c> directly.
    /// One bot being dropped, refused or leaving closed the whole hosted match seconds after it began.
    /// </para>
    /// The patches in Patch_HostGuard.cs mark when the game is dropping or refusing a bot, and this
    /// class decides: inside such a call, the host-side disconnect is skipped and the bot leaves alone.
    /// </summary>
    internal static class HostGuard
    {
        /// <summary>Bot drops in progress (ServerNetPlayer.PlayerDisconnected / DisconnectPlayer of a bot).</summary>
        internal static int DroppingBot;

        /// <summary>Peer.AddBot calls in progress.</summary>
        internal static int AddingBot;

        private static readonly Dictionary<object, int> Links = new Dictionary<object, int>(new SameObject());

        /// <summary>Remember a bot body's network player (its eNetworkPlayer), so closing it is known to be a bot.</summary>
        internal static void Link(object networkPlayer, int group)
        {
            if (networkPlayer != null) Links[networkPlayer] = group;
        }

        internal static bool IsBotLink(object networkPlayer, out int group)
        {
            group = -1;
            return networkPlayer != null && Links.TryGetValue(networkPlayer, out group);
        }

        internal static void Unlink(object networkPlayer)
        {
            if (networkPlayer != null) Links.Remove(networkPlayer);
        }

        /// <summary>Forget every link (the match ended). The counters balance themselves.</summary>
        internal static void Clear() { Links.Clear(); }

        /// <summary>True when an OpenConnectionFailed now is about a bot, not about this PC's own connection.</summary>
        internal static bool FailureIsABot { get { return DroppingBot > 0 || AddingBot > 0; } }

        private sealed class SameObject : IEqualityComparer<object>
        {
            bool IEqualityComparer<object>.Equals(object a, object b) { return ReferenceEquals(a, b); }
            int IEqualityComparer<object>.GetHashCode(object o) { return RuntimeHelpers.GetHashCode(o); }
        }
    }
}
