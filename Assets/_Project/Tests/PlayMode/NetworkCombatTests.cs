using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using WingingIt.Flight;

namespace WingingIt.Tests
{
    /// <summary>
    /// What a network client does with guns and damage, without a network: its planes never decide damage themselves,
    /// take every part's HP from the server (<see cref="PlaneHealth.ApplyServerHealth"/>), and fire bullets that are
    /// only for show; someone else's plane fires on the server's word (<see cref="PlaneGuns.ApplyServerState"/>).
    /// </summary>
    public class NetworkCombatTests
    {
        PlaneController _plane;
        PlaneHealth _health;
        PlaneGuns _guns;
        PlaneController _target;
        PlaneHealth _targetHealth;

        [UnitySetUp]
        public IEnumerator LoadScene()
        {
            yield return FlightTestScene.Load();
            _plane = FlightTestScene.Player;
            _health = _plane.GetComponent<PlaneHealth>();
            _guns = _plane.GetComponent<PlaneGuns>();
            var dummy = FlightTestScene.Dummies[0];
            dummy.enabled = false;
            dummy.gameObject.SetActive(true);
            _target = dummy.GetComponent<PlaneController>();
            _targetHealth = dummy.GetComponent<PlaneHealth>();
            _target.SetStats(_plane.Stats);
            var start = new Vector3(0f, 600f, -1500f);
            _plane.Respawn(start, Quaternion.identity);
            _target.Respawn(start + Vector3.forward * 200f, Quaternion.identity);
        }

        [TearDown]
        public void RestoreRole()
        {
            if (_plane != null)
                _plane.Role = SimRole.Authority;
        }

        static float[] Fractions(float body = 1f, float wingLeft = 1f)
        {
            var f = new float[PlanePart.TypeCount];
            for (int i = 0; i < f.Length; i++)
                f[i] = 1f;
            f[(int)PlanePartType.Body] = body;
            f[(int)PlanePartType.WingLeft] = wingLeft;
            return f;
        }

        static float TotalHealth(PlaneHealth health)
        {
            float total = 0f;
            for (int i = 0; i < PlanePart.TypeCount; i++)
                total += health.GetPart((PlanePartType)i).Health;
            return total;
        }

        [UnityTest]
        public IEnumerator AClientsPlane_TakesNoDamageItself()
        {
            _plane.Role = SimRole.Predicted;
            var body = _health.GetPart(PlanePartType.Body);
            Assert.AreEqual(0f, _health.ApplyDamage(body, 50f, body.transform.position, _target));
            Assert.AreEqual(body.MaxHealth, body.Health);
            Assert.AreEqual(0f, _health.HealFraction(0.5f));
            yield return null;
        }

        [UnityTest]
        public IEnumerator ServerHealth_BreaksOffALostWing_SetsTheBodyState_AndRaisesTheEvents()
        {
            _plane.Role = SimRole.Predicted;
            var wing = _health.GetPart(PlanePartType.WingLeft);
            var body = _health.GetPart(PlanePartType.Body);
            int damaged = 0, destroyed = 0;
            float bodyDamage = 0f;
            _health.Damaged += (_, info) =>
            {
                damaged++;
                if (info.Part == body)
                    bodyDamage = info.Amount;
            };
            _health.PartDestroyed += (_, info) => { if (info.Part == wing) destroyed++; };

            _health.ApplyServerHealth(Fractions(body: 0.1f, wingLeft: 0f));

            Assert.IsTrue(wing.IsDestroyed && wing.IsDetached, "the wing is shot off");
            Assert.IsTrue(PartFlightEffects.Has(_health.LostPartsMask, PlanePartType.WingLeft));
            Assert.AreEqual(BodyDamageState.Critical, _health.BodyState);
            Assert.AreEqual(body.MaxHealth * 0.9f, bodyDamage, 0.01f);
            Assert.AreEqual(2, damaged);
            Assert.AreEqual(1, destroyed);
            Assert.IsTrue(_plane.IsAlive, "the server's death comes on its own");

            // The same again changes nothing and says nothing.
            _health.ApplyServerHealth(Fractions(body: 0.1f, wingLeft: 0f));
            Assert.AreEqual(2, damaged);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ServerHealth_BackToFull_PutsTheWingBack()
        {
            _plane.Role = SimRole.Predicted;
            _health.ApplyServerHealth(Fractions(body: 0.5f, wingLeft: 0f));
            int restored = 0;
            _health.Restored += _ => restored++;

            _health.ApplyServerHealth(Fractions());

            var wing = _health.GetPart(PlanePartType.WingLeft);
            Assert.IsFalse(wing.IsDestroyed || wing.IsDetached);
            Assert.AreEqual(0, _health.LostPartsMask);
            Assert.AreEqual(BodyDamageState.Healthy, _health.BodyState);
            Assert.IsTrue(_health.IsFullHealth);
            Assert.AreEqual(1, restored);
            yield return null;
        }

        [UnityTest]
        public IEnumerator AClientsBullets_HitThePlaneAhead_ButDamageNothing()
        {
            _plane.Role = SimRole.Predicted;
            float before = TotalHealth(_targetHealth);
            int reported = 0;
            _guns.HitPlane += (_, _, _) => reported++;
            float end = Time.time + 1.5f;
            while (Time.time < end)
            {
                _plane.SetInput(new FlightInput { FireGuns = Time.time < end - 0.5f });
                _target.SetInput(default);
                yield return new WaitForFixedUpdate();
            }
            Assert.Greater(_guns.PredictedHits, 0, "the bullets reach the plane ahead");
            Assert.AreEqual(before, TotalHealth(_targetHealth), "only the server's bullets count");
            Assert.AreEqual(0, reported, "hit markers wait for the server");
        }

        [UnityTest]
        public IEnumerator SomeoneElsesPlane_FiresOnTheServersWord_NotItsInput()
        {
            _target.gameObject.SetActive(false);
            _plane.Role = SimRole.Interpolated;
            int shots = 0;
            _guns.Fired += _ => shots++;

            _plane.SetInput(new FlightInput { FireGuns = true });
            for (int i = 0; i < 10; i++)
                yield return new WaitForFixedUpdate();
            Assert.AreEqual(0, shots, "its input isn't what fires it");

            _guns.ApplyServerState(0.3f, overheated: false, jammed: false, firing: true);
            _plane.SetInput(default);
            for (int i = 0; i < 25; i++)
                yield return new WaitForFixedUpdate();
            Assert.Greater(shots, 0);

            _guns.ApplyServerState(0.9f, overheated: true, jammed: false, firing: false);
            Assert.IsTrue(_guns.IsOverheated);
            Assert.AreEqual(0.9f, _guns.Heat, 1e-4f);
        }

        /// <summary>A server's lag compensation, faked: the shooter saw the target <see cref="Offset"/> from where it is.</summary>
        internal class FixedRewind : IHitRewind
        {
            public PlaneController Target;
            public Vector3 Offset;

            public bool Rewinds(PlaneController plane) => plane == Target;

            public void Gather(Vector3 from, Vector3 to, float reach, List<RewoundPlane> into)
            {
                var now = Target.HitboxPose;
                var then = new Pose(now.position + Offset, now.rotation);
                if (HitRewind.DistanceToSegment(then.position, from, to) <= reach)
                    into.Add(new RewoundPlane { Plane = Target, Then = then, Now = now });
            }
        }

        float _offTarget;

        /// <summary>Fires for a second with the target flying alongside, 30 m to the right of the guns' line.</summary>
        IEnumerator FireAtATargetOffToTheSide(List<PartDamageInfo> hits)
        {
            _offTarget = 0f;
            var start = new Vector3(0f, 600f, -1500f);
            _plane.Respawn(start, Quaternion.identity);
            _target.Respawn(start + new Vector3(30f, 0f, 200f), Quaternion.identity);
            _guns.HitPlane += (_, target, info) =>
            {
                if (target != _targetHealth)
                    return;
                hits.Add(info);
                _offTarget = Mathf.Max(_offTarget, Vector3.Distance(info.Point, _target.HitboxPose.position));
            };
            float end = Time.time + 1.2f;
            while (Time.time < end)
            {
                _plane.SetInput(new FlightInput { FireGuns = Time.time < end - 0.5f });
                _target.SetInput(default);
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator Bullets_MissATargetOffToTheSide_WithoutARewind()
        {
            var hits = new List<PartDamageInfo>();
            yield return FireAtATargetOffToTheSide(hits);
            Assert.AreEqual(0, hits.Count);
        }

        [UnityTest]
        public IEnumerator RewoundBullets_HitTheTargetWhereThePilotSawIt_AndLandOnItAsItIsNow()
        {
            _guns.Rewind = new FixedRewind { Target = _target, Offset = new Vector3(-30f, 0f, 0f) };
            try
            {
                float before = TotalHealth(_targetHealth);
                var hits = new List<PartDamageInfo>();
                yield return FireAtATargetOffToTheSide(hits);
                Assert.Greater(hits.Count, 0, "seen dead ahead, so hit");
                Assert.Less(TotalHealth(_targetHealth), before);
                Assert.Less(_offTarget, HitRewind.PlaneReach, "every hit lands on the target as it is");
            }
            finally
            {
                _guns.Rewind = null;
            }
        }

        [UnityTest]
        public IEnumerator RewoundBullets_MissWhereTheTargetIsNow_WhenThePilotSawItElsewhere()
        {
            // Aimed straight at it, but its pilot-side image was 300 m up: the plain casts don't count it.
            _guns.Rewind = new FixedRewind { Target = _target, Offset = new Vector3(0f, 300f, 0f) };
            try
            {
                var start = new Vector3(0f, 600f, -1500f);
                _plane.Respawn(start, Quaternion.identity);
                _target.Respawn(start + Vector3.forward * 200f, Quaternion.identity);
                float before = TotalHealth(_targetHealth);
                float end = Time.time + 1.2f;
                while (Time.time < end)
                {
                    _plane.SetInput(new FlightInput { FireGuns = Time.time < end - 0.5f });
                    _target.SetInput(default);
                    yield return new WaitForFixedUpdate();
                }
                Assert.AreEqual(before, TotalHealth(_targetHealth));
            }
            finally
            {
                _guns.Rewind = null;
            }
        }

        [UnityTest]
        public IEnumerator OwnGuns_TakeTheServersJam_OnlyAsItStarts()
        {
            _target.gameObject.SetActive(false);
            _plane.Role = SimRole.Predicted;
            int jams = 0;
            _guns.Jammed += _ => jams++;

            _guns.ApplyServerState(0f, overheated: false, jammed: true, firing: true);
            Assert.IsTrue(_guns.IsJammed);
            _guns.ApplyServerState(0f, overheated: false, jammed: true, firing: true);
            Assert.AreEqual(1, jams, "the same jam, still being reported");

            float end = Time.time + _plane.Stats.guns.jamDuration + 0.2f;
            while (Time.time < end)
                yield return new WaitForFixedUpdate();
            Assert.IsFalse(_guns.IsJammed, "clears on its own");
            _guns.ApplyServerState(0f, overheated: false, jammed: true, firing: true); // a late report of the old jam
            Assert.IsFalse(_guns.IsJammed);
        }
    }
}
