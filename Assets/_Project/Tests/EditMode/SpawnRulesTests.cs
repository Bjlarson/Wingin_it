using NUnit.Framework;
using UnityEngine;
using WingingIt.World;

namespace WingingIt.Tests
{
    public class SpawnRulesTests
    {
        static readonly Vector3 West = new(-1500f, 0f, -400f), East = new(1800f, 0f, 400f);
        static Vector3 Middle => (West + East) * 0.5f;

        [Test]
        public void AirSpawn_AHomeFacesTheMapsMiddle_Level()
        {
            Vector3 heading = SpawnRules.AirSpawnHeading(West + Vector3.up * 16f, Middle, East, Vector3.forward);
            Vector3 toMiddle = Vector3.ProjectOnPlane(Middle - West, Vector3.up).normalized;
            Assert.AreEqual(0f, heading.y, 1e-5f, "level");
            Assert.AreEqual(1f, Vector3.Dot(heading, toMiddle), 1e-4f, "toward the middle, not down the runway");
        }

        [Test]
        public void AirSpawn_AFieldAtTheMiddle_FacesTheEnemyHome()
        {
            Vector3 central = Middle + new Vector3(100f, 30f, -150f); // inside the middle radius
            Vector3 heading = SpawnRules.AirSpawnHeading(central, Middle, West, Vector3.forward);
            Vector3 toWest = Vector3.ProjectOnPlane(West - central, Vector3.up).normalized;
            Assert.AreEqual(1f, Vector3.Dot(heading, toWest), 1e-4f);
        }

        [Test]
        public void AirSpawn_NoMiddleAndNoEnemy_KeepsTheFallbackHeading()
        {
            Vector3 heading = SpawnRules.AirSpawnHeading(Middle, Middle, null, new Vector3(0f, -0.5f, 2f));
            Assert.AreEqual(Vector3.forward, heading);
        }

        [Test]
        public void AirSpawn_Height_ClearsTheFieldAndTheGround_UnderTheCeiling()
        {
            Assert.AreEqual(16f + SpawnRules.AirSpawnHeight, SpawnRules.AirSpawnAltitude(16f, 40f, 1500f), "over flat ground: off the field");
            Assert.AreEqual(700f + SpawnRules.AirSpawnClearance, SpawnRules.AirSpawnAltitude(600f, 700f, 1500f), "a ridge nearby: over it");
            Assert.AreEqual(1100f - SpawnRules.CeilingMargin, SpawnRules.AirSpawnAltitude(600f, 1000f, 1100f), "never into the ceiling's band");
            Assert.AreEqual(266f, SpawnRules.AirSpawnAltitude(16f, 0f, float.PositiveInfinity), "no ceiling");
        }

        [Test]
        public void TakeoffOrder_SlowestToFlyingSpeedAtTheBack_TiesKeepTheirOrder()
        {
            float fighter = SpawnRules.SecondsToFlyingSpeed(32f, 22f), heavy = SpawnRules.SecondsToFlyingSpeed(28f, 14f),
                interceptor = SpawnRules.SecondsToFlyingSpeed(40f, 30f);
            var order = SpawnRules.TakeoffOrder(new[] { fighter, interceptor, heavy, fighter });
            CollectionAssert.AreEqual(new[] { 2, 0, 3, 1 }, order, "Heavy in slot 0 (the back), the Fighters in join order, the Interceptor up front");
        }

        [Test]
        public void TakeoffOrder_Empty() => Assert.IsEmpty(SpawnRules.TakeoffOrder(new float[0]));
    }
}
