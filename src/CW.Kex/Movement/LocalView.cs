using UnityEngine;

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

        /// <summary>The eye a view effect turns about: the player's camera when it rides on this view, else the view's root.</summary>
        internal static Transform Eye(ClientMoveController c)
        {
            Camera view = Fx.FxHost.View;
            Transform eye = view != null ? view.transform : null;
            return eye != null && eye.IsChildOf(c.camRoot) ? eye : c.camRoot;
        }

        /// <summary>
        /// Steps of at most 4 ms for the view's springs, so a slow frame moves them as far as a fast one
        /// (big steps damp far too much: at 15 frames a second a landing sank half as far).
        /// </summary>
        internal static int Steps(float dt, out float h)
        {
            int steps = Mathf.Clamp(Mathf.CeilToInt(dt / 0.004f), 1, 25);
            h = dt / steps;
            return steps;
        }

        /// <summary>One semi-implicit step of a damped spring.</summary>
        internal static void Spring(ref float x, ref float v, float k, float c, float h)
        {
            v += (-k * x - c * v) * h;
            x += v * h;
        }
    }
}
