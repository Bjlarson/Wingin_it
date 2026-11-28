using System.Collections.Generic;

namespace WingingIt.Net
{
    /// <summary>
    /// The server's queue of one client's numbered inputs: packets repeat recent inputs and may arrive out of order, so
    /// anything already queued or used is skipped. The server takes one input per step, and the queue is its jitter
    /// buffer, which sizes itself:
    /// <list type="bullet">
    /// <item>With none waiting (packets came late), it flies the last input again. The client's inputs keep coming at
    /// one a step, so each such step leaves one more waiting: the buffer grows until it covers the jitter.</item>
    /// <item>Once even the shortest the queue got over <see cref="TrimWindow"/> steps was more than
    /// <see cref="SpareAllowed"/>, the buffer is bigger than the jitter needs, and one input is dropped to bring the
    /// delay down a step.</item>
    /// <item>Past <see cref="MaxQueued"/> (a long stall, then a burst) the oldest go at once.</item>
    /// </list>
    /// Every repeat or drop puts the server one step off what the client predicted, which costs it one correction.
    /// </summary>
    public class ServerInputQueue
    {
        /// <summary>Steps over which the queue's shortest length is watched (2 s at 50 Hz).</summary>
        public const int TrimWindow = 100;
        /// <summary>Inputs that may always wait without being trimmed.</summary>
        public const int SpareAllowed = 2;
        public const int MaxQueued = 12;

        readonly Queue<(uint seq, PackedInput input)> _queue = new();
        uint _newestSeen;
        PackedInput _last;
        int _windowSteps;
        int _windowMin = int.MaxValue;

        /// <summary>The number of the input used last (0 before the first), which snapshots acknowledge.</summary>
        public uint LastUsedSeq { get; private set; }
        public int Queued => _queue.Count;
        /// <summary>Steps flown on a repeated input because none was waiting.</summary>
        public int Starved { get; private set; }
        /// <summary>Inputs dropped, trimmed or past the cap.</summary>
        public int Dropped { get; private set; }

        /// <summary>Queues a packet's inputs (<paramref name="inputs"/> ending at <paramref name="lastSeq"/>), skipping known ones.</summary>
        public void Add(uint lastSeq, PackedInput[] inputs)
        {
            if (inputs == null)
                return;
            for (int i = 0; i < inputs.Length; i++)
            {
                long seq = (long)lastSeq - (inputs.Length - 1 - i);
                if (seq <= _newestSeen || seq <= 0)
                    continue;
                _queue.Enqueue(((uint)seq, inputs[i]));
                _newestSeen = (uint)seq;
            }
            while (_queue.Count > MaxQueued)
                Drop();
        }

        /// <summary>The input for this step: the next one queued, or the last one again.</summary>
        public PackedInput Next()
        {
            if (LastUsedSeq > 0)
                TrimIfOversized();
            if (_queue.Count > 0)
            {
                var (seq, input) = _queue.Dequeue();
                LastUsedSeq = seq;
                _last = input;
            }
            else if (LastUsedSeq > 0)
                Starved++;
            return _last;
        }

        void TrimIfOversized()
        {
            _windowMin = System.Math.Min(_windowMin, _queue.Count);
            if (++_windowSteps < TrimWindow)
                return;
            if (_windowMin > SpareAllowed)
                Drop();
            _windowSteps = 0;
            _windowMin = int.MaxValue;
        }

        void Drop()
        {
            _last = _queue.Dequeue().input; // never flown: the next acknowledgement skips past it
            Dropped++;
        }
    }
}
