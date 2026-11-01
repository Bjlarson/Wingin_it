using NUnit.Framework;
using UnityEngine;
using WingingIt.World;

namespace WingingIt.Tests
{
    /// <summary>
    /// Boats under way (living-world.md, section 4): a boat's place is a pure function of the shared clock, stays on its
    /// route, wraps cleanly and turns smoothly; and the loop walk the cable car shares.
    /// </summary>
    public class BoatRouteTests
    {
        const float Radius = 100f, Speed = 4f, Heave = 0.4f;

        static Vector3[] Circle(int n, bool clockwise = false)
        {
            var points = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                float t = (clockwise ? -i : i) * Mathf.PI * 2f / n;
                points[i] = new Vector3(Mathf.Sin(t), 0f, Mathf.Cos(t)) * Radius;
            }
            return points;
        }

        static BoatRoute Boat(Vector3[] route, float start = 0.25f)
        {
            var boat = new GameObject("Boat").AddComponent<BoatRoute>();
            boat.Configure(route, Speed, start, Heave, 3f, 5f, new Vector3(0f, 0.1f, -4f), 1f);
            return boat;
        }

        [TearDown]
        public void CleanUp()
        {
            foreach (var boat in Object.FindObjectsByType<BoatRoute>())
                Object.DestroyImmediate(boat.gameObject);
        }

        [Test]
        public void LoopPath_WalksBySpan_AndWrapsBothWays()
        {
            var square = new[] { Vector3.zero, new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 10f), new Vector3(0f, 0f, 10f) };
            var cumulative = LoopPath.Measure(square);
            CollectionAssert.AreEqual(new[] { 0f, 10f, 20f, 30f, 40f }, cumulative);
            Assert.AreEqual(new Vector3(10f, 0f, 5f), LoopPath.At(square, cumulative, 15f).point);
            Assert.AreEqual(Vector3.forward, LoopPath.At(square, cumulative, 15f).direction);
            Assert.AreEqual(new Vector3(0f, 0f, 5f), LoopPath.At(square, cumulative, 35f).point, "the closing leg back to the start");
            Assert.AreEqual(LoopPath.At(square, cumulative, 3f).point, LoopPath.At(square, cumulative, 43f).point, "past the end");
            Assert.AreEqual(LoopPath.At(square, cumulative, 37f).point, LoopPath.At(square, cumulative, -3f).point, "before the start");
            Assert.AreEqual(new Vector3(10f, 0f, 0f), LoopPath.At(square, cumulative, 10f).point, "on a corner");
        }

        [Test]
        public void StaysOnItsRoute_RidingTheSwell()
        {
            var boat = Boat(Circle(96));
            for (double t = 0d; t < 300d; t += 1.7d)
            {
                var (p, _) = boat.PoseAt(t);
                float off = new Vector2(p.x, p.z).magnitude - Radius;
                Assert.That(off, Is.InRange(-0.2f, 0.05f), $"on the route at {t:F1} s");
                Assert.That(p.y, Is.InRange(-Heave - 1e-4f, Heave + 1e-4f), "bobs no more than its heave");
            }
        }

        [Test]
        public void MovesAtItsSpeed_AndComesRoundAgain()
        {
            var boat = Boat(Circle(96));
            float lap = boat.Length / Speed;
            Assert.AreEqual(Speed, boat.DistanceAt(11d) - boat.DistanceAt(10d), 1e-3f, "metres a second along the route");
            foreach (double t in new[] { 0d, 37.5d, 1000d })
                Assert.AreEqual(boat.DistanceAt(t), boat.DistanceAt(t + lap), 0.01f, $"a lap after {t} s it is back");
            // Long into a server's life the clock is big; it still wraps into the route.
            Assert.That(boat.DistanceAt(9e6d), Is.InRange(0f, boat.Length));
        }

        [Test]
        public void SameClock_SamePlace_OnEveryPeer()
        {
            var route = Circle(64);
            BoatRoute a = Boat(route), b = Boat(route);
            foreach (double t in new[] { 0d, 12.25d, 480d })
            {
                var (pa, ra) = a.PoseAt(t);
                var (pb, rb) = b.PoseAt(t);
                Assert.AreEqual(pa, pb);
                Assert.AreEqual(ra, rb);
            }
            Assert.AreNotEqual(Boat(route, 0.75f).PoseAt(5d).position, a.PoseAt(5d).position, "the start spreads boats apart");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FacesAlongTheRoute_LeaningIntoTheTurn(bool clockwise)
        {
            var boat = new GameObject("Boat").AddComponent<BoatRoute>();
            boat.Configure(Circle(96, clockwise), Speed, 0f, 0f, 0f, 5f, Vector3.zero, 1f); // no bob or rock: only the lean
            for (double t = 0d; t < 120d; t += 5d)
            {
                var (p, r) = boat.PoseAt(t);
                Vector3 forward = r * Vector3.forward, centre = -new Vector3(p.x, 0f, p.z).normalized;
                Assert.Less(Mathf.Abs(Vector3.Dot(new Vector3(forward.x, 0f, forward.z).normalized, centre)), 0.1f,
                    "bow along the circle, not toward the middle");
                float lean = Mathf.Asin(Vector3.Dot(r * Vector3.up, centre)) * Mathf.Rad2Deg;
                Assert.That(lean, Is.InRange(0.5f, 6f), $"the mast tips toward the middle of the turn at {t} s");
            }
        }
    }
}
