using UnityEngine;

namespace WingingIt.Net
{
    /// <summary>
    /// How far back the server tests a shooter's bullets (<see cref="WingingIt.Flight.IHitRewind"/>). Each input packet
    /// says what server time the client was drawing other planes at when it made its newest input
    /// (<see cref="InputPacket.ViewTime"/>), and the server keeps those by input (<see cref="ViewTimeLog"/>). When it flies
    /// one, the rewind is how long ago, in server time, its pilot's view of the others was: the round trip, the server's
    /// input buffer and the client's interpolation delay together.
    /// </summary>
    public static class LagCompensation
    {
        /// <summary>
        /// The most the server rewinds (s): a 150 ms round trip plus the buffer and the 100 ms interpolation delay
        /// still fits; anything later is the shooter's own problem, so a laggy pilot can't hit planes long gone.
        /// </summary>
        public const float MaxRewind = 0.4f;

        /// <summary>Seconds to rewind at <paramref name="serverTime"/> for a pilot who saw the others at <paramref name="seenAt"/>.</summary>
        public static float RewindFor(double serverTime, double seenAt) =>
            seenAt > 0 ? Mathf.Clamp((float)(serverTime - seenAt), 0f, MaxRewind) : 0f;
    }

    /// <summary>
    /// The server's record of when (in server time) one client was drawing the others as it made each recent input.
    /// A packet reports only its newest input's, so one lost leaves a gap, which the nearest newer report fills a step
    /// earlier per input.
    /// </summary>
    public class ViewTimeLog
    {
        const int Size = 64;
        readonly uint[] _seqs = new uint[Size];
        readonly double[] _times = new double[Size];
        uint _newestSeq;
        double _newestTime;

        /// <summary>Input <paramref name="seq"/> was made while drawing the others at <paramref name="viewTime"/> (0: nobody drawn).</summary>
        public void Add(uint seq, double viewTime)
        {
            if (seq == 0)
                return;
            _seqs[seq % Size] = seq;
            _times[seq % Size] = viewTime;
            if (seq > _newestSeq)
            {
                _newestSeq = seq;
                _newestTime = viewTime;
            }
        }

        /// <summary>When input <paramref name="seq"/>'s pilot saw the others; false with no report to go on or nobody drawn.</summary>
        public bool TryGet(uint seq, float dt, out double seenAt)
        {
            seenAt = 0;
            if (seq == 0 || _newestSeq == 0)
                return false;
            if (_seqs[seq % Size] == seq)
                seenAt = _times[seq % Size];
            else if (seq < _newestSeq)
                seenAt = _newestTime - ((double)_newestSeq - seq) * dt;
            else
                return false;
            return seenAt > 0;
        }
    }
}
