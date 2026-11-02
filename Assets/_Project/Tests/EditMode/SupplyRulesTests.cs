using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using WingingIt.Match;
using WingingIt.UI;

namespace WingingIt.Tests
{
    /// <summary>Supply drops (Phase 8): the schedule, the fall, where crates come down, who takes one, scoring and which modes play them.</summary>
    public class SupplyRulesTests
    {
        const int West = 0, East = 1;

        SupplyRules _rules;

        [SetUp]
        public void SetUp() => _rules = new SupplyRules();

        [Test]
        public void TheFirstDrop_ComesAfter45s_ThenEvery75s_AtMostTwoOut()
        {
            Assert.IsFalse(_rules.Due(44f, -1f, 0));
            Assert.IsTrue(_rules.Due(45f, -1f, 0));
            Assert.IsFalse(_rules.Due(119f, 45f, 1));
            Assert.IsTrue(_rules.Due(120f, 45f, 1));
            Assert.IsFalse(_rules.Due(400f, 45f, 2), "two out: the next one waits");
        }

        [Test]
        public void ACrate_Falls300m_At6mPerSecond_ThenSits30s()
        {
            Assert.AreEqual(300f, _rules.HeightAt(0f), 1e-3f);
            Assert.AreEqual(150f, _rules.HeightAt(25f), 1e-3f);
            Assert.AreEqual(0f, _rules.HeightAt(60f), 1e-3f, "on the ground, not under it");
            Assert.AreEqual(50f, _rules.FallTime, 1e-3f);
            Assert.AreEqual(80f, _rules.Lifetime, 1e-3f);
        }

        [Test]
        public void Spots_AreInsideTheMap_AwayFromTheHomes_AndSpreadOut()
        {
            var rng = new System.Random(7);
            var center = new Vector2(100f, -50f);
            const float radius = 2800f;
            var homes = new List<Vector2> { center + new Vector2(-2000f, 0f), center + new Vector2(2000f, 0f) };
            Vector2? last = null;
            for (int i = 0; i < 200; i++)
            {
                var p = _rules.PickPoint(rng, center, radius, homes, last);
                Assert.LessOrEqual(Vector2.Distance(p, center), radius * _rules.AreaShare + 1e-3f, "inside the drop area");
                foreach (var h in homes)
                    Assert.GreaterOrEqual(Vector2.Distance(p, h), _rules.HomeClearance, "clear of the home fields");
                if (last != null)
                    Assert.GreaterOrEqual(Vector2.Distance(p, last.Value), _rules.Spread, "not on top of the last drop");
                last = p;
            }
        }

        [Test]
        public void ACrowdedMap_StillGetsASpot_AsFarFromTheHomesAsItCan()
        {
            var homes = new List<Vector2> { new(-300f, 0f), new(300f, 0f) };
            var p = _rules.PickPoint(new System.Random(3), Vector2.zero, 1000f, homes, null);
            Assert.LessOrEqual(p.magnitude, 750f + 1e-3f);
            Assert.Greater(Mathf.Min(Vector2.Distance(p, homes[0]), Vector2.Distance(p, homes[1])), 300f);
        }

        [Test]
        public void TheNearestPlaneInReach_TakesIt()
        {
            var crate = new Vector3(0f, 200f, 0f);
            var planes = new List<Vector3> { crate + new Vector3(29f, 0f, 0f), crate + new Vector3(0f, 10f, 5f), crate + new Vector3(500f, 0f, 0f) };
            Assert.AreEqual(1, _rules.Taker(crate, planes));
            planes.RemoveAt(1);
            Assert.AreEqual(0, _rules.Taker(crate, planes), "29 m: just in reach");
            planes[0] = crate + new Vector3(31f, 0f, 0f);
            Assert.AreEqual(-1, _rules.Taker(crate, planes), "31 m: past it");
        }

        [Test]
        public void TakingIt_Pays50_ToThePilotAndTeam()
        {
            var score = new MatchScore(2);
            object pilot = new();
            score.Register(pilot, "w1", West);
            _rules.Apply(score, pilot, West);
            Assert.AreEqual(50, score.TeamScore(West));
            Assert.AreEqual(50, score.Get(pilot).Points);
            Assert.AreEqual(0, score.TeamScore(East));
        }

        [Test]
        public void OnlyTeams_DropsSupplies()
        {
            Assert.IsNotNull(new TeamsMode().SupplyDrops);
            Assert.IsNull(new TeamsMode { DropSupplies = false }.SupplyDrops);
            Assert.IsNull(new DominationMode().SupplyDrops);
            Assert.IsNull(new BannerMode().SupplyDrops);
            Assert.IsNull(new RamRoyaleMode().SupplyDrops);
        }

        [Test]
        public void Callouts()
        {
            Assert.AreEqual("SUPPLY DROP: NORTH-EAST", HudText.SupplyDropCallout(new Vector2(900f, 1000f)));
            Assert.AreEqual("SUPPLY DROP: WEST", HudText.SupplyDropCallout(new Vector2(-1500f, 200f)));
            Assert.AreEqual("SUPPLY DROP: SOUTH", HudText.SupplyDropCallout(new Vector2(0f, -800f)));
            Assert.AreEqual("SUPPLY DROP: MID-MAP", HudText.SupplyDropCallout(new Vector2(100f, 100f)));

            Assert.AreEqual("SUPPLIES: REPAIRED AND REARMED", HudText.SupplyTakenCallout(West, West, true, "WEST", out var tone));
            Assert.AreEqual(HudText.Tone.Good, tone);
            Assert.AreEqual("WE GOT THE SUPPLIES", HudText.SupplyTakenCallout(West, West, false, "WEST", out tone));
            Assert.AreEqual("EAST GOT THE SUPPLIES", HudText.SupplyTakenCallout(East, West, false, "EAST", out tone));
            Assert.AreEqual(HudText.Tone.Bad, tone);
        }
    }
}
