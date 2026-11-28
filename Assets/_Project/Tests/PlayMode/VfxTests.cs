using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using WingingIt.CameraSystem;
using WingingIt.Effects;
using WingingIt.Flight;
using WingingIt.World;

namespace WingingIt.Tests
{
    /// <summary>The VFX pack (Pack 8): the library, the pool, and the plane's damage smoke on the FlightTest plane.</summary>
    public class VfxTests
    {
        PlaneController _plane;
        PlaneHealth _health;

        [UnitySetUp]
        public IEnumerator LoadScene()
        {
            yield return FlightTestScene.Load();
            _plane = FlightTestScene.Player;
            _health = _plane.GetComponent<PlaneHealth>();
        }

        [Test]
        public void Library_HasAnEffectForEveryKind_AndTheShieldAndFlameMeshes()
        {
            var library = Vfx.Library;
            Assert.IsNotNull(library, "Resources/VfxLibrary is missing: run the scene builder");
            foreach (VfxKind kind in System.Enum.GetValues(typeof(VfxKind)))
                Assert.IsNotNull(library.Get(kind), $"no prefab for {kind}");
            Assert.IsNotNull(library.shieldMesh);
            Assert.IsNotNull(library.afterburnerMesh);
        }

        [UnityTest]
        public IEnumerator OneShot_RecyclesIntoThePool_AndIsReused()
        {
            var first = Vfx.Play(VfxKind.ExplosionAir, new Vector3(0f, 300f, 0f));
            Assert.IsNotNull(first);
            Assert.IsTrue(first.IsPlaying);
            Assert.AreEqual(1, Vfx.PlayingCount(VfxKind.ExplosionAir));

            yield return new WaitForSeconds(first.Lifetime + 0.2f);
            Assert.IsFalse(first.IsPlaying, "a one-shot ends once its last particle is gone");
            Assert.AreEqual(0, Vfx.PlayingCount(VfxKind.ExplosionAir));

            var second = Vfx.Play(VfxKind.ExplosionAir, new Vector3(0f, 300f, 0f));
            Assert.AreSame(first, second, "the pooled copy is played again rather than a new one made");
        }

        [UnityTest]
        public IEnumerator Looping_FollowsItsParent_ThenStopsAndFinishes()
        {
            var carrier = new GameObject("Carrier").transform;
            carrier.position = new Vector3(0f, 300f, 0f);
            var smoke = Vfx.Attach(VfxKind.DamageSmokeHeavy, carrier, Vector3.zero);
            Assert.IsNotNull(smoke);
            for (int i = 0; i < 20; i++)
            {
                carrier.position += Vector3.forward * 3f;
                yield return null;
            }
            Assert.AreEqual(carrier, smoke.transform.parent);
            Assert.Greater(smoke.GetComponentInChildren<ParticleSystem>().particleCount, 0, "puffs stream out as it moves");

            smoke.Stop();
            Assert.AreNotEqual(carrier, smoke.transform.parent, "a stopped emitter lets go of what it followed");
            Assert.IsTrue(smoke.IsPlaying, "its puffs finish first");
            yield return new WaitForSeconds(smoke.Lifetime + 0.2f);
            Assert.IsFalse(smoke.IsPlaying);
            Object.Destroy(carrier.gameObject);
        }

        [UnityTest]
        public IEnumerator DamageSmoke_FollowsTheBodyState()
        {
            var body = _health.GetPart(PlanePartType.Body);
            _health.ApplyDamage(body, body.MaxHealth * 0.5f, body.transform.position); // Damaged
            yield return null;
            Assert.AreEqual(1, Vfx.PlayingCount(VfxKind.DamageSmokeLight), "grey wisps when Damaged");
            Assert.AreEqual(0, Vfx.PlayingCount(VfxKind.DamageFire));

            _health.ApplyDamage(body, body.MaxHealth * 0.35f, body.transform.position); // Critical
            yield return null;
            Assert.AreEqual(1, Vfx.PlayingCount(VfxKind.DamageSmokeHeavy), "black smoke when Critical");
            Assert.AreEqual(1, Vfx.PlayingCount(VfxKind.DamageFire), "and fire");
            foreach (var e in _plane.GetComponentsInChildren<VfxEffect>())
                Assert.AreNotEqual(VfxKind.DamageSmokeLight, e.Kind, "the wisps let go when the smoke thickens");

            _health.RestoreAll();
            yield return null;
            Assert.IsEmpty(_plane.GetComponentsInChildren<VfxEffect>(), "a repaired plane stops smoking");
        }

        [UnityTest]
        public IEnumerator PartBreakingOff_SparksAndTrailsSmoke()
        {
            var wing = _health.GetPart(PlanePartType.WingLeft);
            _health.ApplyDamage(wing, wing.MaxHealth, wing.transform.position);
            yield return null;
            Assert.AreEqual(1, Vfx.PlayingCount(VfxKind.PartDetach));
            var debris = Object.FindAnyObjectByType<PlaneDebris>();
            Assert.IsNotNull(debris);
            Assert.IsNotNull(debris.GetComponentInChildren<VfxEffect>(), "the falling wing trails smoke");
        }

        // ------------------------------------------------------------------ Phase 11 VFX pass

        /// <summary>High over the field, level, at cruise: clear of the ground and anything to hit.</summary>
        void FlyHigh() => _plane.Respawn(_plane.Position + Vector3.up * 600f, Quaternion.identity, 0.7f);

        [UnityTest]
        public IEnumerator BarrelRoll_StreamsVapourOffBothTips_ALostWingStopsItsSide()
        {
            var visuals = _plane.GetComponent<PlaneVisuals>();
            FlyHigh();
            for (int i = 0; i < 5; i++)
                yield return null;
            Assert.IsFalse(visuals.VapourEmitting(0) || visuals.VapourEmitting(1), "no vapour in level flight");

            _plane.StartBarrelRoll(360f, 2f);
            yield return null;
            yield return null;
            Assert.IsTrue(visuals.VapourEmitting(0), "left tip");
            Assert.IsTrue(visuals.VapourEmitting(1), "right tip");
            var tips = _plane.GetComponentsInChildren<TrailRenderer>();
            Assert.IsTrue(System.Array.Exists(tips, t => t.name == "VapourLeft" && t.transform.localPosition.x < -2f),
                "the left ribbon leaves from out on the left wing");

            var wing = _health.GetPart(PlanePartType.WingLeft);
            _health.ApplyDamage(wing, wing.MaxHealth, wing.transform.position);
            yield return null;
            Assert.IsFalse(visuals.VapourEmitting(0), "the lost wing's side stops");
            Assert.IsTrue(visuals.VapourEmitting(1));

            _plane.StopBarrelRoll();
            yield return null;
            Assert.IsFalse(visuals.VapourEmitting(1), "and the roll's over");
        }

        [UnityTest]
        public IEnumerator FlyingThroughACloud_PunchesIn_AndOut()
        {
            FlyHigh();
            yield return null;
            var cloud = new GameObject("Test Cloud").AddComponent<CloudBank>();
            cloud.transform.position = _plane.Position + _plane.transform.forward * 150f;
            cloud.Configure(new[] { new CloudPuff(Vector3.zero, Vector3.one * 30f) });
            try
            {
                bool wentIn = false, cameOut = false;
                int started = 0, playing = 0;
                void Count()
                {
                    int now = Vfx.PlayingCount(VfxKind.CloudPunch);
                    if (now > playing)
                        started += now - playing;
                    playing = now;
                }
                for (float t = 0f; t < 6f && !cameOut; t += Time.deltaTime)
                {
                    yield return null;
                    Count();
                    bool inside = CloudCover.IsInside(_plane.Position);
                    wentIn |= inside;
                    cameOut = wentIn && !inside;
                    if (wentIn && !cameOut)
                        Assert.LessOrEqual(started, 1, "one punch going in, none while inside");
                }
                Assert.IsTrue(cameOut, "the plane flew through the cloud");
                for (float t = 0f; t < PlaneVapour.CloudCheckInterval * 2f; t += Time.deltaTime)
                {
                    yield return null;
                    Count();
                }
                Assert.AreEqual(2, started, "one going in and one coming out");
            }
            finally
            {
                Object.Destroy(cloud.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator Boosting_DrawsSpeedLinesOnTheCamera()
        {
            var rig = Object.FindAnyObjectByType<FlightCameraRig>();
            Assert.IsNotNull(rig, "FlightTest has no camera rig");
            Assert.AreEqual(_plane, rig.Target);
            FlyHigh();
            for (int i = 0; i < 5; i++)
                yield return null;
            Assert.AreEqual(0f, rig.SpeedLineStrength, "none at cruise");

            for (float t = 0f; t < 0.6f; t += Time.fixedDeltaTime)
            {
                _plane.SetInput(new FlightInput { Boost = true, Throttle = 1f });
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(_plane.IsBoosting);
            Assert.Greater(rig.SpeedLineStrength, 0.9f, "full while boosting");
            Assert.AreEqual(1, Vfx.PlayingCount(VfxKind.SpeedLines), "one emitter, on the camera");
            var lines = rig.GetComponentInChildren<VfxEffect>();
            Assert.IsNotNull(lines, "it rides the camera rig");
            Assert.AreEqual(VfxKind.SpeedLines, lines.Kind);
            _plane.SetInput(default);
        }
    }
}
