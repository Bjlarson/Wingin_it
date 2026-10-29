using System.Collections.Generic;
using UnityEngine;
using WingingIt.Flight;

namespace WingingIt.Net
{
    /// <summary>
    /// The last second or so of a remote plane's snapshots, by server time, for drawing it a little in the past
    /// (<see cref="RenderClock"/>) between two snapshots it really had, instead of guessing ahead.
    /// </summary>
    public class SnapshotBuffer
    {
        readonly List<(double time, PlaneState state)> _snapshots = new();
        readonly double _keep;

        /// <param name="keepSeconds">Snapshots older than this behind the newest are dropped.</param>
        public SnapshotBuffer(double keepSeconds = 1.0) => _keep = keepSeconds;

        public int Count => _snapshots.Count;
        public double NewestTime => _snapshots.Count > 0 ? _snapshots[^1].time : 0;

        /// <summary>Adds a snapshot; one older than the newest (arrived out of order) slots into place, a repeat is ignored.</summary>
        public void Add(double time, in PlaneState state)
        {
            int i = _snapshots.Count;
            while (i > 0 && _snapshots[i - 1].time > time)
                i--;
            if (i > 0 && _snapshots[i - 1].time == time)
                return;
            _snapshots.Insert(i, (time, state));
            double oldest = NewestTime - _keep;
            while (_snapshots.Count > 2 && _snapshots[1].time < oldest)
                _snapshots.RemoveAt(0);
        }

        public void Clear() => _snapshots.Clear();

        /// <summary>
        /// The pose at <paramref name="time"/>: blended between the snapshots either side, or the nearest end one if
        /// the time is outside them (no extrapolation). <paramref name="newer"/> is the later of the two, for the rest
        /// of the state. False if empty.
        /// </summary>
        public bool Sample(double time, out Vector3 position, out Quaternion rotation, out PlaneState newer)
        {
            position = default;
            rotation = Quaternion.identity;
            newer = default;
            int n = _snapshots.Count;
            if (n == 0)
                return false;
            if (time <= _snapshots[0].time || n == 1)
                return End(0, out position, out rotation, out newer);
            if (time >= _snapshots[n - 1].time)
                return End(n - 1, out position, out rotation, out newer);

            int b = 1;
            while (_snapshots[b].time < time)
                b++;
            var (ta, a) = _snapshots[b - 1];
            var (tb, s) = _snapshots[b];
            float t = (float)((time - ta) / (tb - ta));
            position = Vector3.Lerp(a.Position, s.Position, t);
            rotation = Quaternion.Slerp(a.Rotation, s.Rotation, t);
            newer = s;
            return true;
        }

        bool End(int i, out Vector3 position, out Quaternion rotation, out PlaneState newer)
        {
            newer = _snapshots[i].state;
            position = newer.Position;
            rotation = newer.Rotation;
            return true;
        }
    }

    /// <summary>
    /// The server time a client draws remote planes at: a fixed delay behind the newest snapshot, so there's nearly
    /// always a later one to blend toward. It runs on the local clock and only eases toward that target, so jittery
    /// packet arrival doesn't make planes stutter; a big gap (a stall, the first snapshot) snaps.
    /// </summary>
    public class RenderClock
    {
        readonly double _delay;
        readonly double _snapAfter;
        bool _started;

        /// <param name="delay">How far behind the newest snapshot to draw (s): about two to three send intervals.</param>
        /// <param name="snapAfter">Further than this from the target (s), jump instead of easing.</param>
        public RenderClock(double delay = 0.1, double snapAfter = 0.5)
        {
            _delay = delay;
            _snapAfter = snapAfter;
        }

        public double Time { get; private set; }

        /// <summary>Moves on by <paramref name="dt"/> local seconds, easing toward <paramref name="newestSnapshot"/> − delay.</summary>
        public double Advance(double dt, double newestSnapshot)
        {
            double target = newestSnapshot - _delay;
            if (!_started || System.Math.Abs(target - (Time + dt)) > _snapAfter)
            {
                _started = true;
                Time = target;
                return Time;
            }
            Time += dt;
            // A gentle pull (about half the gap closed every third of a second) keeps the speed-ups too small to see.
            Time += (target - Time) * System.Math.Min(1.0, dt * 2.0);
            return Time;
        }
    }
}
