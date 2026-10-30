using System.Collections.Generic;
using WingingIt.Flight;

namespace WingingIt.Net
{
    /// <summary>
    /// The owning client's record of the inputs it has flown on but the server hasn't acknowledged yet, each with the
    /// state its own prediction reached after it. When a snapshot acknowledges input N, the state predicted after N is
    /// compared with the server's: equal, nothing happens; different, the client restores the server's and replays the
    /// inputs after N (<see cref="Pending"/>).
    /// </summary>
    public class InputHistory
    {
        public struct Entry
        {
            public uint Seq;
            public PackedInput Input;
            /// <summary>When it was sent (realtime s), for measuring how long the server takes to answer.</summary>
            public double SentAt;
            public PlaneState Predicted;
            /// <summary>The ammo the prediction had after it, to correct by what the server's differs.</summary>
            public PackedOrdnance PredictedOrdnance;
            public bool HasPredicted;
        }

        /// <summary>A plane can't run this far ahead of its acknowledgements (~2.5 s at 50 Hz); older entries are dropped.</summary>
        public const int Capacity = 128;

        readonly List<Entry> _entries = new();

        public int Count => _entries.Count;
        public uint NewestSeq => _entries.Count > 0 ? _entries[^1].Seq : 0;
        /// <summary>Everything not yet acknowledged, oldest first.</summary>
        public IReadOnlyList<Entry> Pending => _entries;

        public void Add(uint seq, PackedInput input, double sentAt = 0)
        {
            if (_entries.Count >= Capacity)
                _entries.RemoveAt(0);
            _entries.Add(new Entry { Seq = seq, Input = input, SentAt = sentAt });
        }

        /// <summary>Records what the prediction reached after input <paramref name="seq"/>.</summary>
        public void SetPredicted(uint seq, in PlaneState state, in PackedOrdnance ordnance = default)
        {
            int i = IndexOf(seq);
            if (i < 0)
                return;
            var e = _entries[i];
            e.Predicted = state;
            e.PredictedOrdnance = ordnance;
            e.HasPredicted = true;
            _entries[i] = e;
        }

        /// <summary>
        /// Shifts the predicted <paramref name="kind"/> ammo of every entry by <paramref name="delta"/>: the server has
        /// corrected it, so the predictions after the one it acknowledged were off by as much.
        /// </summary>
        public void CorrectAmmo(WeaponKind kind, int delta)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                e.PredictedOrdnance = e.PredictedOrdnance.WithAmmo(kind, e.PredictedOrdnance.Ammo(kind) + delta);
                _entries[i] = e;
            }
        }

        public bool TryGet(uint seq, out Entry entry)
        {
            int i = IndexOf(seq);
            entry = i >= 0 ? _entries[i] : default;
            return i >= 0;
        }

        /// <summary>Forgets <paramref name="seq"/> and everything older: the server has it.</summary>
        public void Acknowledge(uint seq)
        {
            int n = 0;
            while (n < _entries.Count && _entries[n].Seq <= seq)
                n++;
            _entries.RemoveRange(0, n);
        }

        /// <summary>Up to <paramref name="count"/> of the newest inputs, oldest first, for the next packet.</summary>
        public PackedInput[] Newest(int count)
        {
            int n = System.Math.Min(count, _entries.Count);
            var result = new PackedInput[n];
            for (int i = 0; i < n; i++)
                result[i] = _entries[_entries.Count - n + i].Input;
            return result;
        }

        public void Clear() => _entries.Clear();

        int IndexOf(uint seq)
        {
            // Sequence numbers are consecutive, so the index is the offset from the oldest.
            if (_entries.Count == 0 || seq < _entries[0].Seq)
                return -1;
            long i = seq - _entries[0].Seq;
            return i < _entries.Count && _entries[(int)i].Seq == seq ? (int)i : -1;
        }
    }
}
