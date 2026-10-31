using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using WingingIt.Flight;
using WingingIt.Input;
using WingingIt.Match;
using WingingIt.Settings;
using WingingIt.World;

namespace WingingIt.Tests
{
    /// <summary>Teams in the Island: Central is the one capture field, landing on it takes it, and the other capture fields stay scenery.</summary>
    public class TeamsCentralTests
    {
        MatchManager _match;
        PlaneController _player;
        TeamsMode _mode;

        static Airfield Central => Airfield.All.Single(f => f.DisplayName == "Central Airfield");

        [UnitySetUp]
        public IEnumerator LoadScene()
        {
            GameSettings.UseForTests(new GameSettings(false, null));
            yield return MapTestScene.Load();
            _match = Object.FindAnyObjectByType<MatchManager>();
            _player = GameObject.Find("Player Plane").GetComponent<PlaneController>();
            _mode = new TeamsMode();
            _match.SetMode(_mode);
            _match.CountdownLength = 0.2f;
            _match.IntroLength = 0f;
            _match.OpenClassSelect();
            _match.SelectClass(0);
            float t = Time.realtimeSinceStartup;
            while (_match.Phase != MatchPhase.Playing && Time.realtimeSinceStartup - t < 3f)
                yield return null;
            Assert.AreEqual(MatchPhase.Playing, _match.Phase);

            // Just the player: no bots to shoot it off the runway mid-test.
            _match.Roster.enabled = false;
            foreach (var plane in PlaneController.All.ToArray())
                if (plane != _player)
                    plane.gameObject.SetActive(false);
            _player.GetComponent<PlayerFlightInput>().enabled = false;
            yield return null;
            Assert.IsNotNull(_match.Fields, "Teams' capture field is up after the first frame of play");
            _mode.CaptureFields.Board.CaptureTime = 1f;
        }

        [TearDown]
        public void ResetTime()
        {
            Time.timeScale = 1f;
            GameSettings.UseForTests(null);
        }

        IEnumerator WaitUntil(System.Func<bool> done, float seconds)
        {
            float t = Time.time;
            while (!done() && Time.time - t < seconds)
                yield return null;
        }

        [UnityTest]
        public IEnumerator OnlyCentral_IsCapturable_TheOtherFieldsStayScenery()
        {
            CollectionAssert.AreEqual(new[] { Central }, _match.Fields.Fields);
            Assert.IsTrue(Central.IsNeutral);
            Assert.IsTrue(Central.IsCapturable);
            Assert.IsTrue(Central.GetComponent<FieldDefenses>().IsActive, "Central's tower and light AA are live");
            foreach (var defenses in FieldDefenses.All)
                if (defenses.Airfield != Central)
                {
                    Assert.IsFalse(defenses.IsActive, defenses.Airfield.DisplayName);
                    Assert.IsFalse(defenses.Airfield.IsCapturable, defenses.Airfield.DisplayName);
                }
            yield break;
        }

        [UnityTest]
        public IEnumerator LandingAtCentral_CapturesIt_Scores_AndOpensItForRespawns()
        {
            yield return RunwayLanding.FinalApproachAndLand(_player, Central);
            yield return RunwayLanding.RollToAStop(_player);
            Assert.IsTrue(Central.RepairZone.Contains(_player.Position), "the auto-brake stops a capturer in the zone");
            yield return WaitUntil(() => Central.Team == _player.Team, 3f);

            Assert.AreEqual(_player.Team, Central.Team, "a second parked on Central (1 s capture) takes it");
            var fields = _mode.CaptureFields;
            Assert.GreaterOrEqual(_match.Score.TeamScore(_player.Team), fields.CapturePoints + fields.PilotCapturePoints, "the capture scored");
            Assert.AreEqual(1, _match.Score.Get(_player).Captures);
            CollectionAssert.AreEqual(new[] { Airfield.HomeOf(_player.Team), Central }, _match.SpawnFields, "home, then Central");
            Assert.IsNull(_mode.EarlyWinner(_match.Score), "holding the one field doesn't end a Teams match");
        }
    }
}
