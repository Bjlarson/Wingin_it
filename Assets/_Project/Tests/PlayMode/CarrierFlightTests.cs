using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using WingingIt.Flight;
using WingingIt.World;

namespace WingingIt.Tests
{
    /// <summary>
    /// The carrier (<c>Prefabs/Carrier.prefab</c>) flies like a land field on its shorter deck: a plane parked in the
    /// first takeoff slot gets off before the bow in every class, and a by-the-book landing stops on the deck in the
    /// repair zone. The carrier is put high over the FlightTest range, clear of its ground, as the player's own field.
    /// </summary>
    public class CarrierFlightTests
    {
        const float Bow = 232f; // the deck's forward edge, carrier-local z

        PlaneController _plane;
        Airfield _carrier;

        [UnitySetUp]
        public IEnumerator LoadScene()
        {
            yield return FlightTestScene.Load();
            _plane = FlightTestScene.Player;
#if UNITY_EDITOR
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Carrier.prefab");
#else
            GameObject prefab = null;
#endif
            if (prefab == null)
                Assert.Ignore("No carrier prefab (run the carrier pack's Blender script and rebuild the mode piece kit).");
            var go = Object.Instantiate(prefab, new Vector3(1200f, 700f, 0f), Quaternion.identity);
            _carrier = go.GetComponent<Airfield>();
            _carrier.SetIdentity("Test Carrier", _plane.Team, true);
            Physics.SyncTransforms();
            yield return new WaitForFixedUpdate();
        }

        Vector3 Local(Vector3 world) => _carrier.transform.InverseTransformPoint(world);

        static readonly string[] Classes = { "Fighter", "Interceptor", "Heavy Fighter", "Support" };

        [UnityTest]
        public IEnumerator FromTheFirstSlot_FullThrottle_LiftsOffBeforeTheBow([ValueSource(nameof(Classes))] string cls)
        {
            _plane.SetStats(FlightTestScene.FindClass(c => c.displayName == cls));
            Pose slot = _carrier.RunwaySpawnSlot(0);
            _plane.SpawnOnGround(slot.position, slot.rotation);
            var gear = _plane.GetComponent<LandingGear>();
            var input = new FlightInput { Throttle = 1f };
            _plane.SetInput(input);
            yield return new WaitForFixedUpdate();
            float liftoffZ = float.NaN;
            for (float t = 0f; t < 30f && _plane.IsAlive && gear.HeightAboveGround <= gear.RetractHeight + 5f; t += Time.fixedDeltaTime)
            {
                var step = input;
                step.Pitch = _plane.Speed >= _plane.Stats.stallSpeed + 2f
                    ? Mathf.Clamp((12f - RunwayLanding.Pitch(_plane)) * 0.1f, -1f, 1f) // hold ~12° nose up
                    : 0f;
                _plane.SetInput(step);
                yield return new WaitForFixedUpdate();
                if (float.IsNaN(liftoffZ) && !_plane.IsGrounded)
                    liftoffZ = Local(_plane.Position).z;
            }
            Assert.IsTrue(_plane.IsAlive, "crashed on takeoff");
            Assert.IsFalse(float.IsNaN(liftoffZ), $"never lifted off (speed {_plane.Speed:0.0})");
            Assert.Less(liftoffZ, Bow - 20f, "off the deck before the bow");
            Assert.Greater(Local(_plane.Position).y, 0f, "climbing away, not sinking off the bow");
        }

        [UnityTest]
        public IEnumerator Landing_StopsOnTheDeck_InTheRepairZone()
        {
            yield return RunwayLanding.FinalApproachAndLand(_plane, _carrier);
            yield return RunwayLanding.RollToAStop(_plane);
            Vector3 stop = Local(_plane.Position);
            Assert.IsTrue(_plane.IsGrounded, "on its wheels");
            Assert.Less(Mathf.Abs(stop.x), _carrier.RunwaySize.x * 0.5f, "on the runway");
            Assert.Less(stop.z, Bow, "short of the bow");
            yield return RunwayLanding.Fly(_plane, default, 1f);
            var repair = _plane.GetComponent<PlaneRepair>();
            Assert.IsTrue(repair.IsRepairing, $"repairing (stopped at z {stop.z:0})");
            Assert.AreSame(_carrier.RepairZone, repair.Zone);
        }
    }
}
