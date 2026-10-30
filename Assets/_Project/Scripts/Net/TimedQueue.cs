using System.Collections.Generic;

namespace WingingIt.Net
{
    /// <summary>
    /// Things stamped with a server time, held until the clock they're shown on reaches it: how a client shows someone
    /// else's launches and blasts on the same delayed timeline it draws that plane on (<see cref="RenderClock"/>), so a
    /// rocket leaves the rail of the plane as drawn. Same-time items come out in the order they went in.
    /// </summary>
    public class TimedQueue<T>
    {
        /// <summary>More than this waiting (a stalled clock) lets the oldest out anyway.</summary>
        public const int Capacity = 64;

        readonly List<(double time, T item)> _items = new();

        public int Count => _items.Count;

        public void Add(double time, T item)
        {
            int i = _items.Count;
            while (i > 0 && _items[i - 1].time > time)
                i--;
            _items.Insert(i, (time, item));
        }

        /// <summary>The oldest item if its time has come by <paramref name="now"/> (or the queue is over capacity).</summary>
        public bool TryTake(double now, out T item, out double time)
        {
            if (_items.Count > 0 && (_items[0].time <= now || _items.Count > Capacity))
            {
                (time, item) = _items[0];
                _items.RemoveAt(0);
                return true;
            }
            item = default;
            time = 0;
            return false;
        }

        public void Clear() => _items.Clear();
    }
}
