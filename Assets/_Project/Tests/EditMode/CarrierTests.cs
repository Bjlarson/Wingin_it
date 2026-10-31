using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using WingingIt.Maps;
using WingingIt.World;

namespace WingingIt.Tests
{
    /// <summary>
    /// The carrier a sea field is built as (<c>Prefabs/Carrier.prefab</c>, in the mode piece kit): a whole airfield on a
    /// ship, laid out so the mode builder, Domination's defenses and the spawns treat it like the land one.
    /// </summary>
    public class CarrierTests
    {
        static GameObject Carrier()
        {
            var kit = AssetDatabase.LoadAssetAtPath<ModePieceKit>("Assets/_Project/Maps/ModePieceKit.asset");
            Assert.IsNotNull(kit, "the mode piece kit");
            Assert.IsNotNull(kit.carrierPrefab, "the kit's carrier (run the carrier pack's Blender script, then rebuild the kit)");
            return kit.carrierPrefab;
        }

        [Test]
        public void IsAnAirfield_WithItsRunwayDownTheDeck()
        {
            var carrier = Carrier();
            var field = carrier.GetComponent<Airfield>();
            Assert.IsNotNull(field);
            Assert.AreEqual(new Vector2(40f, 400f), field.RunwaySize);
            Assert.IsNotNull(field.RepairZone, "repair zone");
            Assert.IsNotNull(field.RunwaySpawn, "runway spawn");
            Assert.IsNotNull(field.AirSpawn, "air spawn");
            Assert.IsNotNull(field.HangarSpot, "the menu's parking spot");
            Assert.IsNotNull(carrier.GetComponent<AirfieldColors>(), "team colours");
        }

        [Test]
        public void HasTheTowerAndFourAAGuns_DominationLooksFor()
        {
            var carrier = Carrier();
            var tower = carrier.transform.Find("Buildings/Control Tower");
            Assert.IsNotNull(tower, "the island is the control tower");
            Assert.IsNotNull(tower.GetComponent<Collider>(), "the island is solid");
            for (int n = 1; n <= 4; n++)
                Assert.IsNotNull(carrier.transform.Find($"AA Guns/AA Gun {n}")?.GetComponent<AAGun>(), $"AA Gun {n}");
        }

        [Test]
        public void DeckIsLevelWithTheRunway_UnderEveryWaitingPlane()
        {
            var carrier = Object.Instantiate(Carrier());
            try
            {
                Physics.SyncTransforms();
                var field = carrier.GetComponent<Airfield>();
                for (int slot = 0; slot < Airfield.RunwaySpawnSlots; slot++)
                {
                    Vector3 p = field.RunwaySpawnSlot(slot).position;
                    Assert.IsTrue(Physics.Raycast(p + Vector3.up * 20f, Vector3.down, out var hit, 40f), $"deck under slot {slot}");
                    Assert.AreEqual(0.1f, hit.point.y, 0.05f, $"slot {slot} stands on the deck");
                }
                foreach (float z in new[] { -195f, 0f, 195f })
                {
                    Assert.IsTrue(Physics.Raycast(new Vector3(0f, 20f, z), Vector3.down, out var hit, 40f), $"runway at z {z}");
                    Assert.AreEqual(0.1f, hit.point.y, 0.05f, $"runway at z {z}");
                }
            }
            finally { Object.DestroyImmediate(carrier); }
        }
    }
}
