using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using WingingIt.Flight;

namespace WingingIt.Tests
{
    /// <summary>
    /// What a class ability does on a network client, without a network: someone else's plane only shows the server's
    /// ability; our own starts it at once from our input and replays it quietly when a correction lands, but leaves the
    /// missiles and locks a barrel roll shakes off to the server.
    /// </summary>
    public class NetworkAbilityTests
    {
        static readonly Vector3 Start = new(0f, 600f, -1500f);

        PlaneController _plane;
        PlaneAbility _ability;
        PlaneController _other;
        int _activations, _ends;

        [UnitySetUp]
        public IEnumerator LoadScene()
        {
            yield return FlightTestScene.Load();
            _plane = FlightTestScene.Player;
            _ability = _plane.GetComponent<PlaneAbility>();
            _ability.Activated += _ => _activations++;
            _ability.Ended += _ => _ends++;
            _activations = _ends = 0;
        }

        [TearDown]
        public void TearDown()
        {
            if (_plane != null)
                _plane.Role = SimRole.Authority;
            if (_other != null)
                _other.Role = SimRole.Authority;
        }

        void Become(string cls, SimRole role)
        {
            _plane.SetStats(FlightTestScene.FindClass(c => c.displayName == cls));
            _plane.Respawn(Start, Quaternion.identity);
            _plane.Role = role;
        }

        IEnumerator Fly(float seconds, bool useAbility)
        {
            float end = Time.time + seconds;
            while (Time.time < end)
            {
                _plane.SetInput(new FlightInput { UseAbility = useAbility });
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator SomeoneElsesPlane_IgnoresItsInput_AndShowsTheServersAbility()
        {
            Become("Interceptor", SimRole.Interpolated);
            yield return Fly(0.2f, useAbility: true);
            Assert.IsFalse(_ability.IsActive, "not simulated here: pressing does nothing");

            var state = _plane.CaptureState();
            state.AbilityActive = true;
            state.AbilityTimeLeft = 2f;
            _plane.RestoreState(state);
            Assert.IsTrue(_ability.IsActive);
            Assert.AreEqual(2f, _ability.ActiveTimeLeft);
            Assert.AreEqual(1, _activations, "shown starting, so the effects play");
            yield return Fly(0.3f, useAbility: false);
            Assert.AreEqual(2f, _ability.ActiveTimeLeft, "only the server's clock runs it");

            state.AbilityActive = false;
            state.AbilityTimeLeft = 10f;
            _plane.RestoreState(state);
            Assert.IsFalse(_ability.IsActive);
            Assert.AreEqual(10f, _ability.CooldownLeft);
            Assert.AreEqual(1, _ends);
        }

        [UnityTest]
        public IEnumerator OurOwnAbility_StartsAtOnce_AndACorrectionReplaysItQuietly()
        {
            Become("Interceptor", SimRole.Predicted);
            float cruise = _plane.Modifiers.Get(FlightStat.MaxSpeed);
            var before = _plane.CaptureState();
            yield return Fly(0.2f, useAbility: true);
            Assert.IsTrue(_ability.IsActive, "predicted at once");
            Assert.Greater(_plane.Modifiers.Get(FlightStat.MaxSpeed), cruise, "afterburner on");
            Assert.AreEqual(1, _activations);

            // A snapshot from before the press: put it back, then replay the press.
            _plane.RestoreState(before);
            Assert.IsFalse(_ability.IsActive);
            Assert.AreEqual(cruise, _plane.Modifiers.Get(FlightStat.MaxSpeed), "its modifiers go with it");
            for (int i = 0; i < 10; i++)
                _plane.Replay(new FlightInput { UseAbility = true }, Time.fixedDeltaTime);
            Assert.IsTrue(_ability.IsActive);
            Assert.Greater(_plane.Modifiers.Get(FlightStat.MaxSpeed), cruise);
            Assert.AreEqual(1, _activations, "the correction announces nothing");
            Assert.AreEqual(0, _ends);
        }

        [UnityTest]
        public IEnumerator TheShield_IsDrawnWithTheModel_WhileACorrectionGlides()
        {
            Become("Heavy Fighter", SimRole.Predicted);
            Assert.IsTrue(_ability.TryActivate());
            _plane.SetRenderOffset(_plane.Rotation * Vector3.right * 3f, Quaternion.identity);
            yield return null;
            yield return null;
            var shield = _plane.transform.Find("Ability Effects/Armor Shield");
            Assert.IsNotNull(shield);
            Assert.IsTrue(shield.gameObject.activeSelf);
            Assert.Less(Vector3.Distance(_plane.RenderPosition, shield.position), 0.3f, "where the model is drawn");
            Assert.Greater(Vector3.Distance(_plane.transform.position, shield.position), 2.5f);
            _plane.SetRenderOffset(Vector3.zero, Quaternion.identity);
        }

        [UnityTest]
        public IEnumerator OurOwnBarrelRoll_Rolls_ButLeavesTheLocksOnUsToTheServer()
        {
            Become("Fighter", SimRole.Predicted);
            var dummy = FlightTestScene.Dummies[0];
            dummy.enabled = false;
            dummy.gameObject.SetActive(true);
            _other = dummy.GetComponent<PlaneController>();
            _other.SetStats(FlightTestScene.FindClass(c => c.missiles != null));
            _other.Team = _plane.Team + 1;
            _other.Respawn(Start - Vector3.forward * 400f, Quaternion.identity);
            _other.Role = SimRole.Interpolated;
            var launcher = _other.GetComponent<PlaneMissiles>();
            launcher.SetServerLock(_plane, 0.7f);

            yield return Fly(0.1f, useAbility: true);
            Assert.IsTrue(_ability.IsActive);
            Assert.IsTrue(_plane.IsBarrelRolling);
            Assert.AreEqual(_plane, launcher.LockTarget);
            Assert.AreEqual(0.7f, launcher.LockProgress, 0.001f, "the server breaks it, and says so");
        }
    }
}
