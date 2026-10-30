using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using WingingIt.Flight;

namespace WingingIt.Tests
{
    /// <summary>
    /// What rockets, missiles and bombs do on a network server and client, without a network (see <see cref="IOrdnance"/>):
    /// the server numbers and broadcasts every launch and blast; a client's own rockets fire at once but damage nothing;
    /// someone else's fly here only on the server's word, through whatever they meet, until the server's blast; and a
    /// client's missiles lock and launch only when the server says.
    /// </summary>
    public class NetworkOrdnanceTests
    {
        static readonly Vector3 Start = new(0f, 600f, -1500f);

        PlaneController _plane;
        PlaneRockets _rockets;
        PlaneMissiles _missiles;
        PlaneBombs _bombs;
        FlightStats _stats;
        PlaneController _target;
        PlaneHealth _targetHealth;

        [UnitySetUp]
        public IEnumerator LoadScene()
        {
            yield return FlightTestScene.Load();
            _plane = FlightTestScene.Player;
            _rockets = _plane.GetComponent<PlaneRockets>();
            _missiles = _plane.GetComponent<PlaneMissiles>();
            _bombs = _plane.GetComponent<PlaneBombs>();

            // One class carrying all three, rockets flying true.
            _stats = Object.Instantiate(FlightTestScene.FindClass(c => c.rockets != null));
            _stats.rockets = Object.Instantiate(_stats.rockets);
            _stats.rockets.spreadAngle = 0f;
            _stats.missiles = FlightTestScene.FindClass(c => c.missiles != null).missiles;
            _stats.bombs = FlightTestScene.FindClass(c => c.bombs != null).bombs;
            _plane.SetStats(_stats);

            var dummy = FlightTestScene.Dummies[0];
            dummy.enabled = false;
            dummy.gameObject.SetActive(true);
            _target = dummy.GetComponent<PlaneController>();
            _targetHealth = dummy.GetComponent<PlaneHealth>();
            _target.SetStats(_stats);
            _plane.Respawn(Start, Quaternion.identity);
            _target.Respawn(Start + Vector3.forward * 200f, Quaternion.identity);
        }

        [TearDown]
        public void TearDown()
        {
            if (_plane != null)
                _plane.Role = SimRole.Authority;
            if (_rockets != null)
                _rockets.Rewind = null;
            if (_stats != null)
            {
                Object.Destroy(_stats.rockets);
                Object.Destroy(_stats);
            }
        }

        static float TotalHealth(PlaneHealth health)
        {
            float total = 0f;
            for (int i = 0; i < PlanePart.TypeCount; i++)
                total += health.GetPart((PlanePartType)i).Health;
            return total;
        }

        IEnumerator Fly(float seconds, FlightInput input, float holdFor = float.MaxValue)
        {
            float start = Time.time, end = start + seconds;
            while (Time.time < end)
            {
                _plane.SetInput(Time.time - start < holdFor ? input : default);
                _target.SetInput(default);
                yield return new WaitForFixedUpdate();
            }
        }

        static OrdnanceEvent Blast(int number, Vector3 point) =>
            new() { Kind = OrdnanceEventKind.Blast, Number = number, Point = point, Surface = BlastSurface.Air };

        [UnityTest]
        public IEnumerator TheServersRockets_BroadcastEachLaunchAndBlast_NumberedAlike_AndAnchoredOnThePlaneHit()
        {
            var events = new List<OrdnanceEvent>();
            _rockets.Broadcast += e => events.Add(e);
            int hits = 0;
            _rockets.HitPlane += (_, target, _) => { if (target == _targetHealth) hits++; };

            yield return Fly(3f, new FlightInput { FireRockets = true }, holdFor: Time.fixedDeltaTime); // longer than a rocket lives

            var launches = events.FindAll(e => e.Kind == OrdnanceEventKind.Launch);
            var blasts = events.FindAll(e => e.Kind == OrdnanceEventKind.Blast);
            Assert.AreEqual(_stats.rockets.rocketsPerSalvo, launches.Count, "one salvo");
            for (int i = 0; i < launches.Count; i++)
                Assert.AreEqual(i + 1, launches[i].Number, "numbered from 1");
            Assert.AreEqual(launches.Count, _rockets.Launches);
            Assert.AreEqual(launches.Count, blasts.Count, "each went off");
            Assert.Greater(hits, 0, "the salvo hit the plane ahead");
            Assert.IsTrue(blasts.Exists(b => b.Plane == _target), "a hit's blast names the plane it hit");
            foreach (var b in blasts)
                Assert.IsTrue(launches.Exists(l => l.Number == b.Number), "a blast carries its launch's number");
        }

        [UnityTest]
        public IEnumerator AClientsOwnRockets_FireAtOnceAndBlast_ButDamageNothingAndBroadcastNothing()
        {
            _plane.Role = SimRole.Predicted;
            int ammo = _rockets.Ammo, blasts = 0, hits = 0, broadcasts = 0;
            _rockets.Exploded += (_, _) => blasts++;
            _rockets.HitPlane += (_, _, _) => hits++;
            _rockets.Broadcast += _ => broadcasts++;
            float before = TotalHealth(_targetHealth);

            yield return Fly(3f, new FlightInput { FireRockets = true }, holdFor: Time.fixedDeltaTime); // longer than a rocket lives

            Assert.AreEqual(_stats.rockets.rocketsPerSalvo, _rockets.Launches, "fired from our own input");
            Assert.AreEqual(ammo - _stats.rockets.rocketsPerSalvo, _rockets.Ammo);
            Assert.AreEqual(_rockets.Launches, blasts, "each blasts where it hit here");
            Assert.AreEqual(before, TotalHealth(_targetHealth), "only the server's rockets count");
            Assert.AreEqual(0, hits, "hit markers wait for the server");
            Assert.AreEqual(0, broadcasts);
        }

        [UnityTest]
        public IEnumerator OurOwnRocketsAndBombs_IgnoreTheServersLaunchesOfThem()
        {
            _plane.Role = SimRole.Predicted;
            _rockets.ShowServerEvent(OrdnanceEvent.Launch(1, _plane.Position, Vector3.forward * 300f), 0f);
            _bombs.ShowServerEvent(OrdnanceEvent.Launch(1, _plane.Position, Vector3.forward * 100f), 0f);
            Assert.AreEqual(0, _rockets.InFlight, "we fired our own already");
            Assert.AreEqual(0, _bombs.InFlight);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SomeoneElsesRocket_FliesThroughWhatItMeets_UntilTheServersBlast()
        {
            _plane.Role = SimRole.Interpolated;
            int blasts = 0;
            Vector3 blastAt = default;
            _rockets.Exploded += (_, point) => { blasts++; blastAt = point; };
            float before = TotalHealth(_targetHealth);

            // Launched 0.1 s ago on the server, straight at the plane ahead.
            Vector3 velocity = Vector3.forward * (_stats.rockets.rocketSpeed + _plane.Speed);
            _rockets.ShowServerEvent(OrdnanceEvent.Launch(5, _plane.Position, velocity), 0.1f);
            Assert.AreEqual(1, _rockets.InFlight);
            Assert.AreEqual(5, _rockets.Launches, "takes the server's numbering");

            yield return Fly(1f, default);
            Assert.AreEqual(1, _rockets.InFlight, "flew on past the plane: only the server's blast ends it");
            Assert.AreEqual(0, blasts);
            Assert.AreEqual(before, TotalHealth(_targetHealth));

            var point = _target.Position + Vector3.up;
            _rockets.ShowServerEvent(Blast(5, point), 0f);
            Assert.AreEqual(0, _rockets.InFlight);
            Assert.AreEqual(1, blasts);
            Assert.AreEqual(point, blastAt);
        }

        [UnityTest]
        public IEnumerator SomeoneElsesRocket_ThatTheServerNeverBlasts_QuietlyRunsOut()
        {
            _plane.Role = SimRole.Interpolated;
            int blasts = 0;
            _rockets.Exploded += (_, _) => blasts++;
            _rockets.ShowServerEvent(OrdnanceEvent.Launch(1, _plane.Position + Vector3.up * 50f, Vector3.up * 300f), 0f);
            yield return Fly(_stats.rockets.rocketLifetime + 0.8f, default);
            Assert.AreEqual(0, _rockets.InFlight);
            Assert.AreEqual(0, blasts, "no blast of its own");
        }

        [UnityTest]
        public IEnumerator SomeoneElsesBomb_FallsUntilTheServersBlast()
        {
            _plane.Role = SimRole.Interpolated;
            int blasts = 0;
            _bombs.Exploded += (_, _) => blasts++;
            _bombs.ShowServerEvent(OrdnanceEvent.Launch(3, _plane.Position + Vector3.down * 2f, _plane.Velocity), 0.2f);
            Assert.AreEqual(1, _bombs.InFlight);
            yield return Fly(0.5f, default);
            Assert.AreEqual(1, _bombs.InFlight);
            _bombs.ShowServerEvent(new OrdnanceEvent { Kind = OrdnanceEventKind.Blast, Number = 3, Point = Vector3.zero,
                Surface = BlastSurface.Ground, Ground = Effects.GroundSurface.Grass }, 0f);
            Assert.AreEqual(0, _bombs.InFlight);
            Assert.AreEqual(1, blasts);
        }

        [UnityTest]
        public IEnumerator AClientsMissiles_LockAndLaunchOnlyOnTheServersWord()
        {
            _plane.Role = SimRole.Predicted;
            _missiles.SetServerLock(null, 0f); // whatever it locked while it was the authority
            int launches = 0;
            _missiles.Fired += (_, _) => launches++;
            int ammo = _missiles.Ammo;

            // Dead ahead for longer than a lock takes, pressing fire throughout.
            float end = Time.time + _stats.missiles.lockTime + 1f;
            while (Time.time < end)
            {
                _plane.SetInput(new FlightInput { FireMissile = Mathf.Repeat(Time.time, 0.4f) < 0.2f });
                _target.SetInput(default);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsNull(_missiles.LockTarget, "the lock is the server's");
            Assert.AreEqual(0, launches);
            Assert.AreEqual(ammo, _missiles.Ammo);

            _missiles.SetServerLock(_target, 0.5f);
            Assert.AreEqual(_target, _missiles.LockTarget);
            Assert.IsTrue(PlaneMissiles.GetThreat(_target).BeingLocked);
            _missiles.SetServerLock(_target, 1f);
            Assert.IsTrue(_missiles.IsLocked);
            Assert.IsTrue(PlaneMissiles.GetThreat(_target).Locked, "the target's warning follows");
            _missiles.SetServerAmmo(ammo - 1);
            Assert.AreEqual(ammo - 1, _missiles.Ammo);
            _missiles.SetServerLock(null, 1f);
            Assert.IsNull(_missiles.LockTarget);
            Assert.AreEqual(0f, _missiles.LockProgress);
        }

        [UnityTest]
        public IEnumerator SomeoneElsesMissile_ChasesItsTarget_UntilTheServerSaysItsLost()
        {
            _plane.Role = SimRole.Interpolated;
            PlaneController evadedBy = null;
            _missiles.Evaded += (_, plane) => evadedBy = plane;
            Vector3 origin = _plane.Position + Vector3.down * 2f;
            _missiles.ShowServerEvent(OrdnanceEvent.Launch(2, origin, Vector3.forward * _plane.Speed, _target), 0.2f);
            Assert.AreEqual(1, _missiles.InFlight);
            Assert.AreEqual(1, PlaneMissiles.GetThreat(_target).Incoming, "the target is warned");

            _missiles.ShowServerEvent(OrdnanceEvent.Launch(2, origin, Vector3.forward * _plane.Speed, _target), 0f);
            Assert.AreEqual(1, _missiles.InFlight, "the same launch again is ignored");

            yield return Fly(0.3f, default);
            _missiles.ShowServerEvent(OrdnanceEvent.Lost(2), 0f);
            Assert.AreEqual(_target, evadedBy);
            Assert.AreEqual(0, PlaneMissiles.GetThreat(_target).Incoming);
            Assert.AreEqual(1, _missiles.InFlight, "flies on unguided");
        }

        [UnityTest]
        public IEnumerator OurOwnMissile_BurstsHere_AndTheServersBlastOfItIsntShownAgain()
        {
            _plane.Role = SimRole.Predicted;
            int blasts = 0;
            _missiles.Exploded += (_, _) => blasts++;
            float before = TotalHealth(_targetHealth);
            _missiles.ShowServerEvent(OrdnanceEvent.Launch(1, _plane.Position + Vector3.forward * 10f,
                Vector3.forward * _plane.Speed, _target), 0f);
            yield return Fly(3f, default);
            Assert.AreEqual(1, blasts, "burst on reaching the plane ahead");
            Assert.AreEqual(before, TotalHealth(_targetHealth), "the damage is the server's");

            _missiles.ShowServerEvent(Blast(1, _target.Position), 0f);
            Assert.AreEqual(1, blasts, "already shown");
        }

        [UnityTest]
        public IEnumerator Rockets_MissATargetOffToTheSide_WithoutARewind()
        {
            _target.Respawn(Start + new Vector3(30f, 0f, 200f), Quaternion.identity);
            float before = TotalHealth(_targetHealth);
            yield return Fly(3f, new FlightInput { FireRockets = true }, holdFor: Time.fixedDeltaTime);
            Assert.AreEqual(before, TotalHealth(_targetHealth));
        }

        [UnityTest]
        public IEnumerator RewoundRockets_HitTheTargetWhereThePilotSawIt()
        {
            // Flying alongside, 30 m to the right of the rockets' line; the pilot saw it dead ahead.
            _target.Respawn(Start + new Vector3(30f, 0f, 200f), Quaternion.identity);
            _rockets.Rewind = new NetworkCombatTests.FixedRewind { Target = _target, Offset = new Vector3(-30f, 0f, 0f) };
            int blasts = 0;
            float farthest = 0f;
            _rockets.Broadcast += e =>
            {
                if (e.Kind != OrdnanceEventKind.Blast || e.Plane != _target)
                    return;
                blasts++;
                farthest = Mathf.Max(farthest, Vector3.Distance(e.Point, _target.HitboxPose.position));
            };
            float before = TotalHealth(_targetHealth);

            yield return Fly(3f, new FlightInput { FireRockets = true }, holdFor: Time.fixedDeltaTime); // longer than a rocket lives

            Assert.Less(TotalHealth(_targetHealth), before, "seen dead ahead, so hit");
            Assert.Greater(blasts, 0, "a blast on the target");
            Assert.Less(farthest, HitRewind.PlaneReach, "the blast lands on the target as it is");
        }
    }
}
