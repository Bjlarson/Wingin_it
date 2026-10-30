using NUnit.Framework;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.Net;

namespace WingingIt.Tests
{
    /// <summary>
    /// The network layer's plain logic: input, health, gun and ordnance packing, the input history and queue, timed
    /// events, interpolation, launch options.
    /// </summary>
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
            var o = NetLaunch.Parse(new[] { "Planes.exe", "-client", "10.0.0.5", "-port", "9000", "-autopilot", "-hunt", "-quitAfter", "30",
                "-ordnance", "-class", "2" });
            Assert.AreEqual(NetLaunch.Mode.Client, o.LaunchMode);
            Assert.AreEqual("10.0.0.5", o.Address);
            Assert.AreEqual(9000, o.Port);
            Assert.IsTrue(o.Autopilot);
            Assert.IsTrue(o.Hunt);
            Assert.AreEqual(30f, o.QuitAfter);
            Assert.IsTrue(o.Ordnance);
            Assert.AreEqual(2, o.ClassIndex);

            var server = NetLaunch.Parse(new[] { "Planes.exe", "-batchmode", "-server", "-map", "Map_BroadReach" });
            Assert.AreEqual(NetLaunch.Mode.Server, server.LaunchMode);
            Assert.AreEqual("Map_BroadReach", server.Map);

            var bare = NetLaunch.Parse(new[] { "Planes.exe", "-client" });
            Assert.AreEqual(NetLaunch.DefaultAddress, bare.Address);
            Assert.IsFalse(bare.Hunt);
            Assert.AreEqual(-1, bare.ClassIndex, "the server picks");
            Assert.AreEqual(NetLaunch.Mode.None, NetLaunch.Parse(new[] { "Planes.exe" }).LaunchMode);
        }

        [Test]
        public void CorrectionSmoother_KeepsTheDrawnPose_WhereItWas_WhenTheSimulationJumps()
        {
            var smoother = new CorrectionSmoother();
            Vector3 from = new(10f, 50f, 0f), to = new(13f, 49f, 2f);
            Quaternion fromRot = Quaternion.Euler(0f, 30f, 10f), toRot = Quaternion.Euler(2f, 35f, 0f);
            smoother.Correct(from, fromRot, to, toRot);
            Assert.That(Vector3.Distance(to + smoother.Position, from), Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(smoother.Rotation * toRot, fromRot), Is.LessThan(0.01f));

            // A second correction before the first has faded starts from what's drawn, not from the simulation.
            Vector3 drawn = to + smoother.Position;
            Quaternion drawnRot = smoother.Rotation * toRot;
            Vector3 next = new(15f, 48f, 1f);
            Quaternion nextRot = Quaternion.Euler(-3f, 40f, 5f);
            smoother.Correct(to, toRot, next, nextRot);
            Assert.That(Vector3.Distance(next + smoother.Position, drawn), Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(smoother.Rotation * nextRot, drawnRot), Is.LessThan(0.01f));
        }

        [Test]
        public void CorrectionSmoother_FadesOutEvenly_AndThenIsGone()
        {
            var smoother = new CorrectionSmoother { Duration = 0.3f };
            smoother.Correct(new Vector3(3f, 0f, 0f), Quaternion.Euler(0f, 9f, 0f), Vector3.zero, Quaternion.identity);
            smoother.Decay(0.1f);
            Assert.AreEqual(2f, smoother.Position.x, 1e-3f);
            Assert.AreEqual(6f, Quaternion.Angle(Quaternion.identity, smoother.Rotation), 0.05f);
            smoother.Decay(0.1f);
            Assert.AreEqual(1f, smoother.Position.x, 1e-3f, "the same share each tenth of a second");
            smoother.Decay(0.15f);
            Assert.IsFalse(smoother.Active);
            Assert.AreEqual(Vector3.zero, smoother.Position);
            Assert.AreEqual(Quaternion.identity, smoother.Rotation);
        }

        [Test]
        public void CorrectionSmoother_SnapsAJumpTooBigToHide()
        {
            var smoother = new CorrectionSmoother { SnapDistance = 25f };
            smoother.Correct(new Vector3(30f, 0f, 0f), Quaternion.identity, Vector3.zero, Quaternion.Euler(0f, 90f, 0f));
            Assert.IsFalse(smoother.Active);
        }

        static T RoundTrip<T>(T value) where T : INetworkSerializable, new()
        {
            using var writer = new FastBufferWriter(64, Allocator.Temp);
            writer.WriteNetworkSerializable(value);
            using var reader = new FastBufferReader(writer, Allocator.Temp);
            reader.ReadNetworkSerializable(out T back);
            return back;
        }

        [Test]
        public void PackedHealth_KeepsEachPartWithinAByteStep_AndOnlyZeroAsLost()
        {
            var fractions = new[] { 0.5f, 0f, 1f, 0.001f, 0.75f, 0.333f };
            var back = new float[PlanePart.TypeCount];
            RoundTrip(PackedHealth.Pack(fractions)).Unpack(back);
            for (int i = 0; i < fractions.Length; i++)
            {
                Assert.AreEqual(fractions[i], back[i], 1f / 255f, $"part {(PlanePartType)i}");
                Assert.GreaterOrEqual(back[i], fractions[i], "rounded up, never down");
            }
            Assert.AreEqual(0f, back[(int)PlanePartType.WingLeft]);
            Assert.Greater(back[(int)PlanePartType.HorizontalStabilizer], 0f, "a sliver of HP isn't a lost part");
            Assert.AreEqual(1f, back[(int)PlanePartType.WingRight]);
        }

        [Test]
        public void PackedHealth_PackingAnUnpackedHealthAgain_ChangesNothing()
        {
            // A client keeps the unpacked HP; the next identical snapshot must read as no change.
            var once = PackedHealth.Pack(new[] { 0.61f, 0.2f, 0.99f, 1f, 0.05f, 0.5f });
            var fractions = new float[PlanePart.TypeCount];
            once.Unpack(fractions);
            Assert.AreEqual(once.Parts, PackedHealth.Pack(fractions).Parts);
        }

        [Test]
        public void PackedGuns_RoundTrips_HeatAndEveryFlag()
        {
            var back = RoundTrip(PackedGuns.Pack(0.4f, firing: true, overheated: false, jammed: true));
            Assert.AreEqual(0.4f, back.HeatFraction, 1f / 255f);
            Assert.IsTrue(back.Firing);
            Assert.IsFalse(back.Overheated);
            Assert.IsTrue(back.Jammed);
            Assert.IsTrue(RoundTrip(PackedGuns.Pack(1f, false, true, false)).Overheated);
        }

        [Test]
        public void WeaponHit_RoundTrips()
        {
            var hit = new WeaponHit
            {
                Weapon = WeaponKind.Missiles, Target = 12345678901UL, Part = (byte)PlanePartType.Engine,
                LocalPoint = new Vector3(1f, -2f, 3.5f), Damage = 2.5f,
            };
            var back = RoundTrip(hit);
            Assert.AreEqual(WeaponKind.Missiles, back.Weapon);
            Assert.AreEqual(hit.Target, back.Target);
            Assert.AreEqual(hit.Part, back.Part);
            Assert.AreEqual(hit.LocalPoint, back.LocalPoint);
            Assert.AreEqual(hit.Damage, back.Damage);
        }

        [Test]
        public void PackedOrdnance_RoundTrips_AmmoAndTheLock_AndNoLockIsNoTarget()
        {
            var back = RoundTrip(PackedOrdnance.Pack(6, 1, 4, lockTarget: 9876543210UL, lockProgress: 0.4f, locking: true));
            Assert.AreEqual(6, back.Ammo(WeaponKind.Rockets));
            Assert.AreEqual(1, back.Ammo(WeaponKind.Missiles));
            Assert.AreEqual(4, back.Ammo(WeaponKind.Bombs));
            Assert.AreEqual(0, back.Ammo(WeaponKind.Guns));
            Assert.IsTrue(back.HasLock);
            Assert.AreEqual(9876543210UL, back.LockTarget);
            Assert.AreEqual(0.4f, back.LockProgress, 1f / 254f);

            var starting = RoundTrip(PackedOrdnance.Pack(0, 2, 0, lockTarget: 5, lockProgress: 0f, locking: true));
            Assert.IsTrue(starting.HasLock, "a lock just started still names its target");
            Assert.AreEqual(5UL, starting.LockTarget);
            Assert.AreEqual(0f, starting.LockProgress);

            var none = RoundTrip(PackedOrdnance.Pack(300, -2, 0, lockTarget: 5, lockProgress: 1f, locking: false));
            Assert.IsFalse(none.HasLock);
            Assert.AreEqual(0UL, none.LockTarget);
            Assert.AreEqual(255, none.Ammo(WeaponKind.Rockets), "clamped to a byte");
            Assert.AreEqual(0, none.Ammo(WeaponKind.Missiles));
        }

        [Test]
        public void OrdnanceMessage_RoundTrips_EachKind()
        {
            var launch = RoundTrip(new OrdnanceMessage
            {
                Weapon = WeaponKind.Missiles, Kind = OrdnanceEventKind.Launch, Number = 3, ServerTime = 812.34,
                Point = new Vector3(10f, 200f, -30f), Velocity = new Vector3(0f, 1f, 150f), Plane = 42,
            });
            Assert.AreEqual(WeaponKind.Missiles, launch.Weapon);
            Assert.AreEqual(OrdnanceEventKind.Launch, launch.Kind);
            Assert.AreEqual(3, launch.Number);
            Assert.AreEqual(812.34, launch.ServerTime);
            Assert.AreEqual(new Vector3(10f, 200f, -30f), launch.Point);
            Assert.AreEqual(new Vector3(0f, 1f, 150f), launch.Velocity);
            Assert.AreEqual(42UL, launch.Plane);

            var blast = RoundTrip(new OrdnanceMessage
            {
                Weapon = WeaponKind.Bombs, Kind = OrdnanceEventKind.Blast, Number = 65000, ServerTime = 1.5,
                Point = new Vector3(1f, 2f, 3f), Plane = 7, LocalPoint = new Vector3(0.5f, -1f, 2f),
                Surface = BlastSurface.Ground, Ground = Effects.GroundSurface.Sand,
            });
            Assert.AreEqual(65000, blast.Number);
            Assert.AreEqual(new Vector3(1f, 2f, 3f), blast.Point);
            Assert.AreEqual(7UL, blast.Plane);
            Assert.AreEqual(new Vector3(0.5f, -1f, 2f), blast.LocalPoint);
            Assert.AreEqual(BlastSurface.Ground, blast.Surface);
            Assert.AreEqual(Effects.GroundSurface.Sand, blast.Ground);

            var lost = RoundTrip(new OrdnanceMessage
            {
                Weapon = WeaponKind.Missiles, Kind = OrdnanceEventKind.Lost, Number = 2, ServerTime = 9.0, Point = Vector3.one,
            });
            Assert.AreEqual(OrdnanceEventKind.Lost, lost.Kind);
            Assert.AreEqual(2, lost.Number);
            Assert.AreEqual(Vector3.zero, lost.Point, "a loss carries only its number");
        }

        [Test]
        public void TimedQueue_LetsItemsOutInTimeOrder_WhenTheClockReachesThem()
        {
            var queue = new TimedQueue<string>();
            queue.Add(2.0, "blast");
            queue.Add(1.0, "launch");
            queue.Add(2.0, "second blast"); // the same time: after the first
            Assert.IsFalse(queue.TryTake(0.9, out _, out _));
            Assert.IsTrue(queue.TryTake(1.0, out var first, out double at));
            Assert.AreEqual("launch", first);
            Assert.AreEqual(1.0, at);
            Assert.IsFalse(queue.TryTake(1.5, out _, out _));
            Assert.IsTrue(queue.TryTake(2.5, out var second, out _));
            Assert.IsTrue(queue.TryTake(2.5, out var third, out _));
            Assert.AreEqual("blast", second);
            Assert.AreEqual("second blast", third);
            Assert.AreEqual(0, queue.Count);
        }

        [Test]
        public void TimedQueue_OverCapacity_LetsTheOldestOutAnyway()
        {
            var queue = new TimedQueue<int>();
            for (int i = 0; i <= TimedQueue<int>.Capacity; i++)
                queue.Add(100.0 + i, i);
            Assert.IsTrue(queue.TryTake(0.0, out int oldest, out _), "a stalled clock doesn't hold them forever");
            Assert.AreEqual(0, oldest);
            Assert.IsFalse(queue.TryTake(0.0, out _, out _));
        }

        [Test]
        public void InputHistory_CorrectAmmo_ShiftsEveryPendingPrediction()
        {
            var history = new InputHistory();
            var state = new PlaneState();
            for (uint seq = 1; seq <= 3; seq++)
            {
                history.Add(seq, Input(0));
                history.SetPredicted(seq, state, PackedOrdnance.Pack(8 - (int)seq, 2, 4));
            }
            history.CorrectAmmo(WeaponKind.Rockets, -2);
            Assert.IsTrue(history.TryGet(3, out var newest));
            Assert.AreEqual(3, newest.PredictedOrdnance.Ammo(WeaponKind.Rockets));
            Assert.AreEqual(2, newest.PredictedOrdnance.Ammo(WeaponKind.Missiles), "only that weapon");
            Assert.IsTrue(history.TryGet(1, out var oldest));
            Assert.AreEqual(5, oldest.PredictedOrdnance.Ammo(WeaponKind.Rockets));
        }

        [Test]
        public void InputPacket_RoundTrips_ItsViewTime()
        {
            var packet = new InputPacket { LastSeq = 77, ViewTime = 1234.56789, Inputs = new[] { Input(5), Input(-9) } };
            var back = RoundTrip(packet);
            Assert.AreEqual(77u, back.LastSeq);
            Assert.AreEqual(packet.ViewTime, back.ViewTime);
            Assert.AreEqual(2, back.Inputs.Length);
            Assert.AreEqual(-9, back.Inputs[1].Pitch);
        }

        [Test]
        public void ViewTimeLog_KeepsEachInputsReport_AndFillsAGapAStepEarlierPerInput()
        {
            const float dt = 0.02f;
            var log = new ViewTimeLog();
            Assert.IsFalse(log.TryGet(5, dt, out _), "no report yet");
            log.Add(5, 10.0);
            log.Add(6, 10.0); // the same frame: the view didn't move
            log.Add(8, 10.05); // 7's packet was lost
            Assert.IsTrue(log.TryGet(6, dt, out double six));
            Assert.AreEqual(10.0, six, 1e-9);
            Assert.IsTrue(log.TryGet(7, dt, out double seven));
            Assert.AreEqual(10.03, seven, 1e-9);
            Assert.IsFalse(log.TryGet(9, dt, out _), "not reported yet");
            log.Add(9, 0); // nobody to draw
            Assert.IsFalse(log.TryGet(9, dt, out _));
        }

        [Test]
        public void Rewind_IsHowLongAgoThePilotSawTheOthers_NeverAheadAndCapped()
        {
            Assert.AreEqual(0.25f, LagCompensation.RewindFor(10.25, 10.0), 1e-5f);
            Assert.AreEqual(0f, LagCompensation.RewindFor(10.0, 0), "nobody drawn");
            Assert.AreEqual(0f, LagCompensation.RewindFor(10.0, 10.2), "never ahead");
            Assert.AreEqual(LagCompensation.MaxRewind, LagCompensation.RewindFor(20.0, 10.0));
        }

        [Test]
        public void HitRewind_MovesAPathWithThePlane_FromThenToNow()
        {
            var then = new Pose(new Vector3(100f, 50f, 0f), Quaternion.identity);
            var now = new Pose(new Vector3(100f, 50f, 30f), Quaternion.Euler(0f, 90f, 0f));
            // A path that passed 2 m above the plane's nose then...
            Vector3 point = then.position + new Vector3(0f, 2f, 5f), direction = Vector3.right;
            HitRewind.Map(then, now, ref point, ref direction);
            // ...passes 2 m above its nose now, turned with it.
            Vector3 local = Quaternion.Inverse(now.rotation) * (point - now.position);
            Assert.AreEqual(0f, Vector3.Distance(new Vector3(0f, 2f, 5f), local), 1e-4f);
            Assert.AreEqual(0f, Vector3.Distance(now.rotation * Vector3.right, direction), 1e-4f);
        }

        [Test]
        public void ClosestApproach_IsTheNearestPassWithinTheBulletsLife()
        {
            // 100 m ahead, 3 m to the side, closing at 200 m/s: passes 3 m off after half a second.
            Assert.AreEqual(3f, Ballistics.ClosestApproach(new Vector3(3f, 0f, 100f), new Vector3(0f, 0f, -200f), 2f), 1e-4f);
            // The same with only a quarter second to live: still 50 m out.
            Assert.AreEqual(Mathf.Sqrt(9f + 2500f), Ballistics.ClosestApproach(new Vector3(3f, 0f, 100f), new Vector3(0f, 0f, -200f), 0.25f), 1e-3f);
            // Moving away: nearest now.
            Assert.AreEqual(5f, Ballistics.ClosestApproach(new Vector3(0f, 5f, 0f), new Vector3(0f, 10f, 0f), 2f), 1e-4f);
        }

        [Test]
        public void HitRewind_DistanceToSegment_ClampsToTheEnds()
        {
            Vector3 a = Vector3.zero, b = new(10f, 0f, 0f);
            Assert.AreEqual(3f, HitRewind.DistanceToSegment(new Vector3(5f, 3f, 0f), a, b), 1e-5f);
            Assert.AreEqual(4f, HitRewind.DistanceToSegment(new Vector3(14f, 0f, 0f), a, b), 1e-5f);
            Assert.AreEqual(5f, HitRewind.DistanceToSegment(new Vector3(-3f, 4f, 0f), a, a), 1e-5f);
        }
    }
}
