using NUnit.Framework;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.Net;

namespace WingingIt.Tests
{
    /// <summary>The network layer's plain logic: input packing, the input history and queue, interpolation, launch options.</summary>
    public class NetLogicTests
    {
        static PackedInput Input(sbyte pitch) => new() { Pitch = pitch };

        [Test]
        public void PackedInput_RoundTrips_AxesWithinAByteStep_AndEveryButton()
        {
            var input = new FlightInput
            {
                Pitch = 0.5f, Roll = -1f, Yaw = 0.01f, Throttle = 1f, AutoThrottle = true, Boost = true, FireGuns = true,
                FireRockets = true, FireMissile = true, DropBomb = true, UseAbility = true, Eject = true, Style = ControlStyle.Bank,
            };
            var back = PackedInput.Pack(input).Unpack();
            Assert.AreEqual(input.Pitch, back.Pitch, 1f / 127f);
            Assert.AreEqual(input.Roll, back.Roll, 1f / 127f);
            Assert.AreEqual(input.Yaw, back.Yaw, 1f / 127f);
            Assert.AreEqual(input.Throttle, back.Throttle, 1f / 127f);
            Assert.IsTrue(back.AutoThrottle && back.Boost && back.FireGuns && back.FireRockets && back.FireMissile
                && back.DropBomb && back.UseAbility && back.Eject);
            Assert.AreEqual(ControlStyle.Bank, back.Style);
        }

        [Test]
        public void PackedInput_PackingAnUnpackedInputAgain_ChangesNothing()
        {
            // The owner flies on the unpacked copy, which must pack to the very bytes the server gets.
            var once = PackedInput.Pack(new FlightInput { Pitch = 0.337f, Roll = -0.71f, Throttle = 0.2f });
            var twice = PackedInput.Pack(once.Unpack());
            Assert.AreEqual(once.Pitch, twice.Pitch);
            Assert.AreEqual(once.Roll, twice.Roll);
            Assert.AreEqual(once.Throttle, twice.Throttle);
        }

        [Test]
        public void InputHistory_Acknowledge_DropsThatInputAndOlder_KeepsTheRestInOrder()
        {
            var history = new InputHistory();
            for (uint seq = 1; seq <= 5; seq++)
                history.Add(seq, Input((sbyte)seq));
            history.Acknowledge(3);
            Assert.AreEqual(2, history.Count);
            Assert.AreEqual(4u, history.Pending[0].Seq);
            Assert.AreEqual(5u, history.Pending[1].Seq);
            Assert.IsFalse(history.TryGet(3, out _));
        }

        [Test]
        public void InputHistory_RemembersThePredictedStatePerInput()
        {
            var history = new InputHistory();
            history.Add(7, Input(1));
            history.Add(8, Input(2));
            history.SetPredicted(8, new PlaneState { Speed = 42f });
            Assert.IsTrue(history.TryGet(8, out var entry));
            Assert.IsTrue(entry.HasPredicted);
            Assert.AreEqual(42f, entry.Predicted.Speed);
            Assert.IsTrue(history.TryGet(7, out entry));
            Assert.IsFalse(entry.HasPredicted);
        }

        [Test]
        public void InputHistory_Newest_IsTheLastFewOldestFirst()
        {
            var history = new InputHistory();
            for (uint seq = 1; seq <= 6; seq++)
                history.Add(seq, Input((sbyte)seq));
            var newest = history.Newest(4);
            CollectionAssert.AreEqual(new sbyte[] { 3, 4, 5, 6 }, System.Array.ConvertAll(newest, i => i.Pitch));
        }

        [Test]
        public void InputHistory_StaysWithinCapacity()
        {
            var history = new InputHistory();
            for (uint seq = 1; seq <= InputHistory.Capacity + 10; seq++)
                history.Add(seq, default);
            Assert.AreEqual(InputHistory.Capacity, history.Count);
            Assert.AreEqual(11u, history.Pending[0].Seq);
        }

        [Test]
        public void ServerInputQueue_SkipsRepeatedInputs_AndHandsThemOutInOrder()
        {
            var queue = new ServerInputQueue();
            queue.Add(2, new[] { Input(1), Input(2) });
            queue.Add(3, new[] { Input(1), Input(2), Input(3) }); // 1 and 2 again: already queued
            Assert.AreEqual(3, queue.Queued);
            Assert.AreEqual(1, queue.Next().Pitch);
            Assert.AreEqual(1u, queue.LastUsedSeq);
            Assert.AreEqual(2, queue.Next().Pitch);
            Assert.AreEqual(3, queue.Next().Pitch);
            Assert.AreEqual(3u, queue.LastUsedSeq);
        }

        [Test]
        public void ServerInputQueue_WithNothingWaiting_FliesTheLastInputAgain_WithoutAcknowledgingMore()
        {
            var queue = new ServerInputQueue();
            queue.Add(1, new[] { Input(9) });
            queue.Next();
            Assert.AreEqual(9, queue.Next().Pitch);
            Assert.AreEqual(1u, queue.LastUsedSeq);
            Assert.AreEqual(1, queue.Starved);
        }

        [Test]
        public void ServerInputQueue_ALatePacketOlderThanWhatWasFlown_IsIgnored()
        {
            var queue = new ServerInputQueue();
            queue.Add(5, new[] { Input(5) });
            queue.Next();
            queue.Add(4, new[] { Input(3), Input(4) });
            Assert.AreEqual(0, queue.Queued);
        }

        [Test]
        public void ServerInputQueue_PastTheCap_DropsTheOldest()
        {
            var queue = new ServerInputQueue();
            int n = ServerInputQueue.MaxQueued + 2;
            var inputs = new PackedInput[n];
            for (int i = 0; i < n; i++)
                inputs[i] = Input((sbyte)(i + 1));
            queue.Add((uint)n, inputs);
            Assert.AreEqual(ServerInputQueue.MaxQueued, queue.Queued);
            Assert.AreEqual(2, queue.Dropped);
            Assert.AreEqual(3, queue.Next().Pitch);
            Assert.AreEqual(3u, queue.LastUsedSeq);
        }

        /// <summary>
        /// The client makes one input per step; in every 10 steps, packets stop for <paramref name="gap"/> steps (from
        /// the 5th) and then everything held back arrives at once. The server takes its input after each arrival.
        /// </summary>
        static void Run(ServerInputQueue queue, ref uint seq, int steps, int gap)
        {
            int held = 0;
            for (int step = 0; step < steps; step++)
            {
                seq++;
                held++;
                if (step % 10 < 5 || step % 10 >= 5 + gap)
                {
                    queue.Add(seq, new PackedInput[System.Math.Min(held, InputPacket.Redundancy)]);
                    held = 0;
                }
                queue.Next();
            }
        }

        [Test]
        public void ServerInputQueue_LatePackets_GrowABufferThatStopsTheRepeats()
        {
            var queue = new ServerInputQueue();
            uint seq = 0;
            Run(queue, ref seq, 200, gap: 3);
            int starvedEarly = queue.Starved;
            Run(queue, ref seq, 1000, gap: 3);
            Assert.AreEqual(3, starvedEarly, "the first gap runs the queue dry");
            Assert.AreEqual(starvedEarly, queue.Starved, "after that the buffer covers it: no more repeats");
            Assert.AreEqual(0, queue.Dropped, "a buffer that gets used isn't trimmed");
        }

        [Test]
        public void ServerInputQueue_ABufferBiggerThanNeeded_IsTrimmedSlowly()
        {
            var queue = new ServerInputQueue();
            queue.Add(8, new PackedInput[8]); // a stall's backlog: 8 waiting
            uint seq = 8;
            Run(queue, ref seq, ServerInputQueue.TrimWindow * 10, gap: 0);
            Assert.LessOrEqual(queue.Queued, ServerInputQueue.SpareAllowed);
            Assert.Greater(queue.Dropped, 0);
            Assert.AreEqual(0, queue.Starved);
        }

        static PlaneState At(float x) => new() { Position = new Vector3(x, 0f, 0f), Rotation = Quaternion.identity, Speed = x };

        [Test]
        public void SnapshotBuffer_BlendsBetweenTheTwoSnapshotsEitherSide()
        {
            var buffer = new SnapshotBuffer();
            buffer.Add(1.0, At(0f));
            buffer.Add(1.1, At(10f));
            buffer.Add(1.2, At(30f));
            Assert.IsTrue(buffer.Sample(1.15, out var position, out _, out var newer));
            Assert.AreEqual(20f, position.x, 1e-3f);
            Assert.AreEqual(30f, newer.Speed, "the rest of the state comes from the later snapshot");
        }

        [Test]
        public void SnapshotBuffer_OutsideItsSnapshots_HoldsTheNearestEnd_NoExtrapolation()
        {
            var buffer = new SnapshotBuffer();
            buffer.Add(1.0, At(0f));
            buffer.Add(1.1, At(10f));
            buffer.Sample(5.0, out var late, out _, out _);
            buffer.Sample(0.0, out var early, out _, out _);
            Assert.AreEqual(10f, late.x);
            Assert.AreEqual(0f, early.x);
        }

        [Test]
        public void SnapshotBuffer_AnOutOfOrderSnapshot_SlotsIntoPlace()
        {
            var buffer = new SnapshotBuffer();
            buffer.Add(1.0, At(0f));
            buffer.Add(1.2, At(20f));
            buffer.Add(1.1, At(10f));
            buffer.Sample(1.05, out var position, out _, out _);
            Assert.AreEqual(5f, position.x, 1e-3f);
        }

        [Test]
        public void SnapshotBuffer_DropsSnapshotsOlderThanItKeeps()
        {
            var buffer = new SnapshotBuffer(keepSeconds: 0.5);
            for (int i = 0; i <= 20; i++)
                buffer.Add(i * 0.1, At(i));
            Assert.LessOrEqual(buffer.Count, 7);
            Assert.AreEqual(2.0, buffer.NewestTime, 1e-9);
        }

        [Test]
        public void RenderClock_StartsADelayBehindTheNewest_ThenRunsOnTheLocalClock()
        {
            var clock = new RenderClock(delay: 0.1);
            Assert.AreEqual(0.9, clock.Advance(0.02, 1.0), 1e-9);
            // Snapshots keep coming on time: the clock keeps the same distance behind them.
            double t = 0;
            for (int i = 1; i <= 100; i++)
                t = clock.Advance(0.02, 1.0 + i * 0.02);
            Assert.AreEqual(1.0 + 100 * 0.02 - 0.1, t, 0.01);
        }

        [Test]
        public void RenderClock_EasesTowardALateSnapshotStream_InsteadOfJumping()
        {
            var clock = new RenderClock(delay: 0.1);
            clock.Advance(0.02, 1.0);
            double before = clock.Time;
            double after = clock.Advance(0.02, 1.2); // a burst arrives early: target jumps 0.2 s
            Assert.Greater(after - before, 0.02);
            Assert.Less(after - before, 0.1);
        }

        [Test]
        public void RenderClock_AStall_Snaps()
        {
            var clock = new RenderClock(delay: 0.1, snapAfter: 0.5);
            clock.Advance(0.02, 1.0);
            Assert.AreEqual(4.9, clock.Advance(0.02, 5.0), 1e-9);
        }

        [Test]
        public void NetLaunch_ParsesTheModeAndOptions()
        {
            var o = NetLaunch.Parse(new[] { "Planes.exe", "-client", "10.0.0.5", "-port", "9000", "-autopilot", "-quitAfter", "30" });
            Assert.AreEqual(NetLaunch.Mode.Client, o.LaunchMode);
            Assert.AreEqual("10.0.0.5", o.Address);
            Assert.AreEqual(9000, o.Port);
            Assert.IsTrue(o.Autopilot);
            Assert.AreEqual(30f, o.QuitAfter);

            var server = NetLaunch.Parse(new[] { "Planes.exe", "-batchmode", "-server", "-map", "Map_BroadReach" });
            Assert.AreEqual(NetLaunch.Mode.Server, server.LaunchMode);
            Assert.AreEqual("Map_BroadReach", server.Map);

            var bare = NetLaunch.Parse(new[] { "Planes.exe", "-client" });
            Assert.AreEqual(NetLaunch.DefaultAddress, bare.Address);
            Assert.AreEqual(NetLaunch.Mode.None, NetLaunch.Parse(new[] { "Planes.exe" }).LaunchMode);
        }
    }
}
