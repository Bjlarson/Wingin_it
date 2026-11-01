using UnityEngine;
using WingingIt.Net;

namespace WingingIt.World
{
    /// <summary>
    /// The clock the moving scenery runs on (living-world.md: "position = function of time"): the server's in a network
    /// match, so every client sees the boats and gondolas in the same places with nothing to sync, else the game's own.
    /// </summary>
    public static class WorldClock
    {
        /// <summary>Seconds on the shared clock. Like <see cref="Time.time"/>, it stands still while the game is paused.</summary>
        public static double Now
        {
            get
            {
                var net = NetSession.Instance != null ? NetSession.Instance.Network : null;
                return net != null && net.IsListening ? net.ServerTime.Time : Time.timeAsDouble;
            }
        }
    }
}
