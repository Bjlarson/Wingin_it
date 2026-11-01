using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using WingingIt.Bots;
using WingingIt.Flight;
using WingingIt.Input;
using WingingIt.Match;
using WingingIt.Settings;
using WingingIt.World;

namespace WingingIt.Tests
{
    /// <summary>Teams in the Island: the Summit Radar is taken by flying low over it, and its owner sees the enemies near it.</summary>
    public class TeamsRadarTests
    {
        MatchManager _match;
        PlaneController _player;
        PlaneController _enemy;
        TeamsMode _mode;

        RadarStation Station => _match.Radar.Stations.Single();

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

            // Just the player, and one enemy bot parked out of play until a test wants it.
            _match.Roster.enabled = false;
            _enemy = PlaneController.All.First(p => p != _player && p.Team != _player.Team && p.GetComponent<BotBrain>() != null);
            foreach (var plane in PlaneController.All.ToArray())
                if (plane != _player)
                    plane.gameObject.SetActive(false);
            _player.GetComponent<PlayerFlightInput>().enabled = false;
            yield return null;
            Assert.IsNotNull(_match.Radar, "Teams' radar station is up after the first frame of play");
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

        /// <summary>The enemy bot, flying level at <paramref name="offset"/> from the station.</summary>
        void PutEnemy(Vector3 offset)
        {
            _enemy.gameObject.SetActive(true);
            _enemy.Respawn(Station.Position + offset, Quaternion.LookRotation(Vector3.forward));
        }

        [UnityTest]
        public IEnumerator TheSummitRadar_StartsNeutral_AndSeesNothing()
        {
            Assert.AreEqual("Summit Radar", Station.DisplayName);
            Assert.AreEqual(RadarStation.Neutral, Station.Owner);
            Assert.AreSame(_match.Radar, RadarWorld.Active);
            PutEnemy(new Vector3(800f, 400f, 0f));
            yield return null;
            Assert.IsFalse(PlaneAbility.IsRevealedTo(_enemy, _player.Team), "a neutral station shows nobody");
        }

        [UnityTest]
        public IEnumerator FlyingLowOverIt_TakesIt_Scores_AndShowsTheEnemiesNearIt()
        {
            _mode.RadarStations.Board.CaptureTime = 1f;
            // Level, 230 m over the station's foot (over the 156 m mast), heading through the middle of the zone.
            _player.Respawn(Station.Position + new Vector3(-280f, 230f, 0f), Quaternion.LookRotation(Vector3.right));
            yield return WaitUntil(() => Station.Owner == _player.Team, 5f);

            Assert.AreEqual(_player.Team, Station.Owner, "a second in the zone (1 s capture) takes it");
            var rules = _mode.RadarStations;
            Assert.GreaterOrEqual(_match.Score.TeamScore(_player.Team), rules.CapturePoints + rules.PilotCapturePoints, "the capture scored");
            Assert.AreEqual(1, _match.Score.Get(_player).Captures);

            PutEnemy(new Vector3(1200f, 400f, 900f)); // 1500 m out: under the 1800 m it sees
            yield return null;
            Assert.IsTrue(PlaneAbility.IsRevealedTo(_enemy, _player.Team), "the station shows an enemy 1.5 km from it");
            Assert.IsFalse(PlaneAbility.IsRevealedTo(_player, _enemy.Team), "...but not us to them");
            PutEnemy(new Vector3(-1800f, 400f, 900f)); // 2 km out
            yield return null;
            Assert.IsFalse(PlaneAbility.IsRevealedTo(_enemy, _player.Team), "2 km out is past what it sees");
        }

        [UnityTest]
        public IEnumerator TheRadarSlotBot_FliesOverToTakeIt()
        {
            var brain = _enemy.GetComponent<BotBrain>();
            brain.RosterSlot = _mode.RadarStations.BotDutySlot;
            PutEnemy(new Vector3(1500f, 500f, -1000f));
            yield return null;
            Assert.IsTrue(brain.OnRadarDuty);

            Time.timeScale = 4f;
            yield return WaitUntil(() => Station.Owner == _enemy.Team || !_enemy.IsAlive, 120f);
            Time.timeScale = 1f;
            Assert.IsTrue(_enemy.IsAlive, "the bot flew into something on its way");
            Assert.AreEqual(_enemy.Team, Station.Owner, "the bot circled in the zone long enough to take it");
            Assert.IsFalse(brain.OnRadarDuty, "held: back to the usual patrol");
        }
    }
}
