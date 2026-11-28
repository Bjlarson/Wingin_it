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
    /// <summary>Teams in the Island: supply crates come down on a schedule, away from the homes, and flying through one repairs, rearms and scores.</summary>
    public class TeamsSupplyTests
    {
        MatchManager _match;
        PlaneController _player;
        PlaneController _ally;
        TeamsMode _mode;

        SupplyRules Rules => _mode.SupplyDrops;

        [UnitySetUp]
        public IEnumerator LoadScene()
        {
            GameSettings.UseForTests(new GameSettings(false, null));
            yield return MapTestScene.Load();
            _match = Object.FindAnyObjectByType<MatchManager>();
            _player = GameObject.Find("Player Plane").GetComponent<PlaneController>();
            _mode = new TeamsMode();
            _mode.SupplyDrops.FirstDrop = 1000f; // no drop until a test wants one
            _match.SetMode(_mode);
            _match.CountdownLength = 0.2f;
            _match.IntroLength = 0f;
            _match.OpenClassSelect();
            _match.SelectClass(0);
            float t = Time.realtimeSinceStartup;
            while (_match.Phase != MatchPhase.Playing && Time.realtimeSinceStartup - t < 3f)
                yield return null;
            Assert.AreEqual(MatchPhase.Playing, _match.Phase);

            // Just the player, and one friendly bot parked out of play until a test wants it.
            _match.Roster.enabled = false;
            _ally = PlaneController.All.First(p => p != _player && p.Team == _player.Team && p.GetComponent<BotBrain>() != null);
            foreach (var plane in PlaneController.All.ToArray())
                if (plane != _player)
                    plane.gameObject.SetActive(false);
            _player.GetComponent<PlayerFlightInput>().enabled = false;
            yield return null;
            Assert.IsNotNull(_match.Supplies, "Teams' supply drops are up after the first frame of play");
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
        public IEnumerator ACrate_ComesDown_OnTheSchedule_AwayFromTheHomes()
        {
            Assert.AreSame(_match.Supplies, SupplyWorld.Active);
            Assert.AreEqual(0, _match.Supplies.Drops.Count);
            Rules.FirstDrop = _match.Supplies.Clock + 0.5f;
            yield return WaitUntil(() => _match.Supplies.Drops.Count > 0, 3f);

            Assert.AreEqual(1, _match.Supplies.Drops.Count, "the first drop came on time");
            var drop = _match.Supplies.Drops[0];
            Assert.IsNotNull(drop.Crate, "it's drawn");
            Assert.GreaterOrEqual(drop.Ground.y, -0.5f, "it lands on the ground or the sea, not under it");
            Assert.Greater(drop.Position.y - drop.Ground.y, Rules.DropHeight - 20f, "it starts high");
            foreach (var field in Airfield.All.Where(f => f.IsHome && f.IsOpen))
            {
                Vector3 d = drop.Ground - field.transform.position;
                Assert.GreaterOrEqual(new Vector2(d.x, d.z).magnitude, Rules.HomeClearance, $"clear of {field.DisplayName}");
            }
            float height = drop.Position.y;
            yield return new WaitForSeconds(1f);
            Assert.Less(drop.Position.y, height - 3f, "it's coming down");
        }

        [UnityTest]
        public IEnumerator FlyingThroughIt_RepairsRearmsAndScores()
        {
            var health = _player.GetComponent<PlaneHealth>();
            var body = health.GetPart(PlanePartType.Body);
            var missiles = _player.GetComponent<PlaneMissiles>();

            // Level at 400 m, heading east, with a crate 150 m ahead at the same height.
            Vector3 start = FlightBoundary.Active.Center + new Vector3(-600f, 400f, 300f);
            _player.Respawn(start, Quaternion.LookRotation(Vector3.right));
            health.ApplyDamage(PlanePartType.Body, body.MaxHealth * 0.4f, _player.Position); // the respawn healed it
            missiles.SetServerAmmo(0);
            Assert.Less(body.Health, body.MaxHealth);
            var drop = _match.Supplies.DropAt(start + Vector3.right * 150f + Vector3.down * Rules.DropHeight);
            yield return WaitUntil(() => _match.Supplies.Drops.Count == 0, 5f);

            Assert.AreEqual(0, _match.Supplies.Drops.Count, "the crate was taken");
            Assert.IsNull(drop.Crate, "...and is gone");
            Assert.AreEqual(body.MaxHealth, body.Health, 1e-3f, "a full repair");
            if (missiles.IsEquipped)
                Assert.Greater(missiles.Ammo, 0, "rearmed");
            Assert.GreaterOrEqual(_match.Score.Get(_player).Points, Rules.GrabPoints, "it scored");
            Assert.AreEqual(1, _match.Supplies.Taken);
        }

        [UnityTest]
        public IEnumerator ACrateNobodyTakes_IsGoneAfterItLands()
        {
            Rules.DropHeight = 6f; // a second's fall
            Rules.GroundTime = 1f;
            _player.Respawn(FlightBoundary.Active.Center + new Vector3(0f, 900f, 0f), Quaternion.LookRotation(Vector3.right));
            var drop = _match.Supplies.DropNow();
            yield return WaitUntil(() => drop.Landed, 3f);
            Assert.IsTrue(drop.Landed);
            Assert.AreEqual(drop.Ground.y, drop.Position.y, 1e-3f, "on the ground");
            yield return WaitUntil(() => _match.Supplies.Drops.Count == 0, 3f);
            Assert.AreEqual(0, _match.Supplies.Drops.Count);
            Assert.AreEqual(0, _match.Supplies.Taken);
        }

        [UnityTest]
        public IEnumerator AFreeBot_FliesThroughACrate()
        {
            var brain = _ally.GetComponent<BotBrain>();
            brain.RosterSlot = Rules.BotFirstSlot;
            Vector3 middle = FlightBoundary.Active.Center;
            _ally.gameObject.SetActive(true);
            _ally.Respawn(middle + new Vector3(-1200f, 600f, 0f), Quaternion.LookRotation(Vector3.right));
            _player.Respawn(middle + new Vector3(0f, 1200f, -2500f), Quaternion.LookRotation(Vector3.left)); // well away
            var drop = _match.Supplies.DropAt(new Vector3(middle.x, 400f, middle.z)); // 700 m up, over the middle
            yield return null;
            Assert.IsTrue(brain.OnSupplyRun, "the free bot goes for it");
            yield return new WaitForFixedUpdate();
            Rules.BotReach = 100f; // it would no longer start this run (as when a turn has cost it time): it keeps on
            yield return new WaitForSeconds(1f);
            Assert.IsTrue(brain.OnSupplyRun, "a bot sees a run through once it's out");

            yield return WaitUntil(() => _match.Supplies.Drops.Count == 0 || !_ally.IsAlive, 40f);
            Assert.IsTrue(_ally.IsAlive, "the bot flew into something on its way");
            Assert.AreEqual(1, _match.Supplies.Taken, "the bot flew through the crate");
            Assert.IsNull(drop.Crate);
            Assert.IsFalse(brain.OnSupplyRun);
        }
    }
}
