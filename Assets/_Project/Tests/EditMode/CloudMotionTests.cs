using NUnit.Framework;
using UnityEngine;
using WingingIt.World;

namespace WingingIt.Tests
{
    /// <summary>Drifting clouds (living-world.md, section 3): where a bank is and what shape, as a pure function of time.</summary>
    public class CloudMotionTests
    {
        static readonly CloudPuff[] Bank =
        {
            new(Vector3.zero, new Vector3(120f, 70f, 120f)),
            new(new Vector3(100f, -10f, 0f), new Vector3(70f, 50f, 70f)),
            new(new Vector3(-40f, 40f, 60f), new Vector3(60f, 45f, 60f)),
        };

        /// <summary>Drifts east (+x) at 8 m/s on the lane 300 m south of the middle (to the right of an east wind).</summary>
        static CloudDrift East() => new()
        {
            enabled = true, middle = Vector2.zero, wind = Vector2.right, reach = 3000f, fade = 600f, speed = 8f, start = -500f,
            lane = 300f, sway = 150f, swayPeriod = 300f, swayPhase = 0.4f, bob = 10f, bobPeriod = 80f, bobPhase = 1f,
            breathe = 0.05f, seed = 7, altitude = 500f,
        };

        static Vector3 Pose(CloudDrift d, double t, CloudKeepOut[] keepOuts, out CloudPuff[] puffs)
        {
            puffs = new CloudPuff[Bank.Length];
            return CloudMotion.Pose(d, Bank, t, keepOuts, puffs);
        }

        [Test]
        public void Along_DriftsAtItsSpeed_AndWrapsUpwind()
        {
            var d = East();
            Assert.AreEqual(-500f, CloudMotion.Along(d, 0d), 1e-3f);
            Assert.AreEqual(-420f, CloudMotion.Along(d, 10d), 1e-3f);
            Assert.AreEqual(-3000f + 100f, CloudMotion.Along(d, (3500d + 100d) / 8d), 1e-2f, "past the reach it starts again upwind");
            Assert.AreEqual(-500f, CloudMotion.Along(d, 6000d / 8d), 1e-2f, "round the loop in 2 reach / speed");
            Assert.AreEqual(CloudMotion.Along(d, 1e6d), CloudMotion.Along(d, 1e6d + 6000d / 8d), 0.05f, "still exact a long time in");
        }

        [Test]
        public void Origin_StaysInItsLane_WithinItsSway_AndBobs()
        {
            var d = East();
            for (double t = 0d; t < 1000d; t += 7d)
            {
                Vector3 o = CloudMotion.Origin(d, t);
                Assert.AreEqual(CloudMotion.Along(d, t), o.x, 1e-2f, "down the wind");
                Assert.LessOrEqual(Mathf.Abs(-o.z - d.lane), d.sway + 1e-3f, "across the wind, within its sway");
                Assert.LessOrEqual(Mathf.Abs(o.y - d.altitude), d.bob + 1e-3f);
            }
        }

        [Test]
        public void Pose_IsTheSameForTheSameTime_AndMovesWithTime()
        {
            var d = East();
            var o1 = Pose(d, 812.5d, null, out var a);
            var o2 = Pose(d, 812.5d, null, out var b);
            Assert.AreEqual(o1, o2);
            CollectionAssert.AreEqual(a, b, "every peer gets the same puffs at the same time");
            var later = Pose(d, 822.5d, null, out var c);
            Assert.AreEqual(80f, later.x - o1.x, 1e-2f);
            Assert.AreNotEqual(a[1].radii, c[1].radii, "the puffs breathe");
            for (int i = 0; i < Bank.Length; i++)
                Assert.AreEqual(1f, a[i].radii.x / Bank[i].radii.x, d.breathe + 1e-4f, "only a few percent");
        }

        [Test]
        public void Life_IsFullOverTheMap_AndShrinksAwayBeforeItWraps()
        {
            var d = East();
            d.lane = 0f;
            d.sway = 0f;
            Assert.AreEqual(1f, CloudMotion.Life(d, new Vector3(2000f, 500f, 0f)));
            Assert.AreEqual(0.5f, CloudMotion.Life(d, new Vector3(2700f, 500f, 0f)), 1e-3f);
            Assert.AreEqual(0f, CloudMotion.Life(d, new Vector3(3000f, 500f, 0f)));
            // Just before and just after it wraps it's nothing at all: never a pop.
            Pose(d, (3500d - 1d) / 8d, null, out var before);
            Pose(d, (3500d + 1d) / 8d, null, out var after);
            foreach (var p in before)
                Assert.Less(p.radii.x, 0.01f);
            foreach (var p in after)
                Assert.Less(p.radii.x, 0.01f);
        }

        [Test]
        public void SecondsLeft_CountsDownToWhereItStartsToShrink()
        {
            var d = East();
            d.lane = 0f;
            Assert.AreEqual((2400f + 500f) / 8f, CloudMotion.SecondsLeft(d, 0d), 1e-2f);
            Assert.AreEqual(0f, CloudMotion.SecondsLeft(d, 2950d / 8d), 1e-2f, "already shrinking");
        }

        [Test]
        public void KeepOut_ShrinksAPuffAway_SoItNeverReachesIn()
        {
            var d = East();
            d.lane = 0f;
            d.sway = 0f;
            d.bob = 0f;
            var zone = new CloudKeepOut(new Vector3(0f, 500f, 0f), 400f); // the bank's path runs right through it
            bool shrunk = false, gone = false;
            for (double t = 0d; t < 200d; t += 0.5d)
            {
                Vector3 o = Pose(d, t, new[] { zone }, out var puffs);
                for (int i = 0; i < puffs.Length; i++)
                {
                    float r = CloudMotion.MaxRadius(puffs[i].radii);
                    if (r <= 0f)
                    {
                        gone = true;
                        continue;
                    }
                    Assert.Greater(zone.Distance(o + puffs[i].center) - r, 0f, $"puff {i} reaches into the zone at {t} s");
                    shrunk |= r < CloudMotion.MaxRadius(Bank[i].radii) * 0.9f;
                }
            }
            Assert.IsTrue(shrunk && gone, "it shrinks as it nears and is gone inside");
            var far = Pose(d, 0d, new[] { new CloudKeepOut(new Vector3(0f, 500f, 2000f), 400f) }, out var untouched);
            Pose(d, 0d, null, out var free);
            CollectionAssert.AreEqual(free, untouched, "a far zone changes nothing");
            Assert.AreNotEqual(Vector3.zero, far);
        }

        /// <summary>A bank crossing an approach lane at its own height rises over it, whole, instead of dissolving.</summary>
        [Test]
        public void Lane_UnderItsPath_IsRiddenOver_WithoutAPuffShrinking()
        {
            var d = East();
            d.lane = 0f;
            d.sway = 0f;
            d.bob = 0f;
            // A lane leg running north-south across the path at x = 0, climbing from 450 to 520 m.
            var lane = new CloudKeepOut(new Vector3(0f, 450f, -1500f), new Vector3(0f, 520f, 1500f), 40f, rideOver: true);
            float highest = 0f;
            for (double t = 0d; t < 200d; t += 0.5d)
            {
                Vector3 o = Pose(d, t, new[] { lane }, out var puffs);
                Pose(d, t, null, out var free);
                CollectionAssert.AreEqual(free, puffs, $"a puff shrank at {t} s");
                Assert.AreEqual(0f, CloudCover.ChordLength(puffs, o, lane.a, lane.b), 1e-3f, $"the lane runs through it at {t} s");
                highest = Mathf.Max(highest, o.y);
            }
            Assert.Greater(highest, d.altitude + 50f, "it rose over the lane");
            d.start = -1500f;
            Assert.AreEqual(d.altitude, Pose(d, 0d, new[] { lane }, out _).y, 1e-3f, "and is at its own height well off it");
        }

        [Test]
        public void KeepOut_Capsule_MeasuresFromTheSegment()
        {
            var leg = new CloudKeepOut(Vector3.zero, new Vector3(1000f, 0f, 0f), 40f);
            Assert.AreEqual(60f, leg.Distance(new Vector3(500f, 100f, 0f)), 1e-3f);
            Assert.AreEqual(60f, leg.Distance(new Vector3(1100f, 0f, 0f)), 1e-3f, "past the end: from the end");
            Assert.Less(leg.Distance(new Vector3(300f, 10f, 0f)), 0f, "inside");
        }

        [Test]
        public void Lift_RaisesItOverHighGround_BetweenSamples()
        {
            var d = East();
            d.bob = 0f;
            d.liftStep = 1000f;
            d.lift = new[] { 0f, 0f, 0f, 900f, 0f, 0f, 0f }; // -3000 .. 3000 m along
            Assert.AreEqual(900f, CloudMotion.Lift(d, 0f), 1e-3f);
            Assert.AreEqual(450f, CloudMotion.Lift(d, 500f), 1e-3f);
            d.start = 0f;
            Assert.AreEqual(900f, CloudMotion.Origin(d, 0d).y, 1e-3f, "lifted over the high ground");
            d.start = -2500f;
            Assert.AreEqual(d.altitude, CloudMotion.Origin(d, 0d).y, 1e-3f, "at its own altitude elsewhere");
        }

        [Test]
        public void IsHidden_ForOneBank_NeedsDepthAllRound()
        {
            Assert.IsTrue(CloudCover.IsHidden(Bank, Vector3.zero, Vector3.zero), "the core's middle");
            Assert.IsFalse(CloudCover.IsHidden(Bank, Vector3.zero, new Vector3(0f, 60f, 0f)), "just under the top");
            Assert.IsFalse(CloudCover.IsHidden(Bank, Vector3.zero, new Vector3(0f, 0f, 500f)), "outside");
        }
    }
}
