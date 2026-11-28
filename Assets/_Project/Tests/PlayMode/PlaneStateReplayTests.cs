using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using WingingIt.Flight;

namespace WingingIt.Tests
{
    /// <summary>
    /// What network prediction rests on: a plane's <see cref="PlaneState"/> holds everything its simulation carries, so
    /// restoring a saved state and replaying the same inputs lands exactly where the first run did.
    /// </summary>
    public class PlaneStateReplayTests
    {
        PlaneController _plane;

        [UnitySetUp]
        public IEnumerator LoadScene()
        {
            yield return FlightTestScene.Load();
            _plane = FlightTestScene.Player;
            // Stepped only by Replay here, so nothing else moves it between runs.
            _plane.Role = SimRole.Interpolated;
            _plane.Respawn(_plane.Position + Vector3.up * 500f, _plane.Rotation);
            // Damage wobble and sputter run on the sim clock and the plane's seed: they must replay too.
            _plane.Modifiers.Add(FlightStat.PitchWobble, ModifierOp.Add, 20f, this);
            _plane.Modifiers.Add(FlightStat.EngineSputter, ModifierOp.Add, 0.5f, this);
        }

        [TearDown]
        public void RestoreRole()
        {
            if (_plane != null)
                _plane.Role = SimRole.Authority;
        }

        static FlightInput InputAt(int step) => new()
        {
            Pitch = Mathf.Sin(step * 0.05f),
            Roll = Mathf.Cos(step * 0.031f),
            Yaw = Mathf.Sin(step * 0.017f) * 0.3f,
            Throttle = step % 120 < 60 ? 1f : -1f,
            Boost = step % 200 > 150,
        };

        void Fly(int from, int to)
        {
            for (int i = from; i < to; i++)
                _plane.Replay(InputAt(i), Time.fixedDeltaTime);
        }

        [UnityTest]
        public IEnumerator RestoringAMidwayState_AndReplaying_EndsWhereTheFullRunDid()
        {
            var start = _plane.CaptureState();
            Fly(0, 150);
            var midway = _plane.CaptureState();
            Fly(150, 300);
            var full = _plane.CaptureState();

            _plane.RestoreState(midway, teleport: true);
            Fly(150, 300);
            var replayed = _plane.CaptureState();

            Assert.IsTrue(_plane.IsAlive);
            Assert.Greater(Vector3.Distance(start.Position, full.Position), 200f, "it really flew");
            Assert.AreEqual(full.Position, replayed.Position);
            Assert.AreEqual(full.Rotation, replayed.Rotation);
            Assert.AreEqual(full.Speed, replayed.Speed);
            Assert.AreEqual(full.BoostMeter, replayed.BoostMeter);
            Assert.AreEqual(full.Throttle, replayed.Throttle);
            Assert.IsTrue(PlaneState.Matches(full, replayed, 0f, 0f, 0f));
            yield return null;
        }

        /// <summary>The ability pressed at steps 40–44, on top of <see cref="InputAt"/>.</summary>
        static FlightInput WithAbilityAt(int step)
        {
            var input = InputAt(step);
            input.UseAbility = step is >= 40 and < 45;
            return input;
        }

        [UnityTest]
        public IEnumerator AnAbility_Replays_FromBeforeThePress_AndFromWhileItRuns(
            [Values("Interceptor", "Fighter")] string cls)
        {
            _plane.SetStats(FlightTestScene.FindClass(c => c.displayName == cls));
            var ability = _plane.GetComponent<PlaneAbility>();
            var start = _plane.CaptureState();
            for (int i = 0; i < 60; i++)
                _plane.Replay(WithAbilityAt(i), Time.fixedDeltaTime);
            var midway = _plane.CaptureState();
            for (int i = 60; i < 300; i++)
                _plane.Replay(WithAbilityAt(i), Time.fixedDeltaTime);
            var full = _plane.CaptureState();
            Assert.IsTrue(midway.AbilityActive, "running at step 60");
            Assert.IsFalse(full.AbilityActive, "over by step 300");
            Assert.Greater(full.AbilityTimeLeft, 0f, "and recharging");

            foreach (var (from, step) in new[] { (start, 0), (midway, 60) })
            {
                _plane.RestoreState(from, teleport: true);
                Assert.AreEqual(from.AbilityActive, ability.IsActive);
                for (int i = step; i < 300; i++)
                    _plane.Replay(WithAbilityAt(i), Time.fixedDeltaTime);
                var replayed = _plane.CaptureState();
                Assert.AreEqual(full.Position, replayed.Position, $"from step {step}");
                Assert.AreEqual(full.Rotation, replayed.Rotation, $"from step {step}");
                Assert.AreEqual(full.Speed, replayed.Speed, $"from step {step}");
                Assert.AreEqual(full.AbilityTimeLeft, replayed.AbilityTimeLeft, $"from step {step}");
                Assert.IsTrue(PlaneState.Matches(full, replayed, 0f, 0f, 0f), $"from step {step}");
            }
            yield return null;
        }

        [UnityTest]
        public IEnumerator ADifferentInput_ChangesTheResult()
        {
            var start = _plane.CaptureState();
            Fly(0, 100);
            var a = _plane.CaptureState();
            _plane.RestoreState(start, teleport: true);
            for (int i = 0; i < 100; i++)
                _plane.Replay(new FlightInput { Pitch = 1f }, Time.fixedDeltaTime);
            Assert.IsFalse(PlaneState.Matches(a, _plane.CaptureState(), 0.05f, 0.5f, 0.1f));
            yield return null;
        }
    }
}
