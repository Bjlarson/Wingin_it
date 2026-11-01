using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WingingIt.Match;
using WingingIt.UI;

namespace WingingIt.Tests
{
    /// <summary>Radar stations (Phase 8): the capture zone, passes that add up, contesting, scoring and which modes play them.</summary>
    public class RadarRulesTests
    {
        const int West = 0, East = 1;

        readonly object _west = new(), _west2 = new(), _east = new();
        RadarRules _rules;
        List<FieldCapture> _captures;

        [SetUp]
        public void SetUp()
        {
            _rules = new RadarRules();
            _rules.SetStations(1);
            _captures = new List<FieldCapture>();
        }

        static FieldSample In(object pilot, int team) => new(pilot, team, 0);

        /// <summary>Runs <paramref name="seconds"/> in 0.1 s frames with the same planes in the zone.</summary>
        void Run(float seconds, params FieldSample[] planes)
        {
            for (int i = 0; i < Mathf.RoundToInt(seconds * 10f); i++)
                _rules.Board.Update(0.1f, planes, _captures);
        }

        [Test]
        public void TheZone_IsACylinderOverTheStationsFoot()
        {
            var station = new Vector3(100f, 800f, -200f);
            Assert.IsTrue(_rules.InZone(station + new Vector3(0f, 200f, 0f), station), "over the mast");
            Assert.IsTrue(_rules.InZone(station + new Vector3(299f, 299f, 0f), station), "at the edge, under the ceiling");
            Assert.IsFalse(_rules.InZone(station + new Vector3(220f, 100f, 220f), station), "311 m out");
            Assert.IsFalse(_rules.InZone(station + new Vector3(0f, 301f, 0f), station), "over the ceiling: too high to count");
        }

        [Test]
        public void AStation_SeesFlatDistance_NotHeight()
        {
            var station = new Vector3(0f, 900f, 0f);
            Assert.IsTrue(RadarRules.Sees(station, 1800f, new Vector3(1000f, 50f, 1400f)), "1720 m out, far below");
            Assert.IsFalse(RadarRules.Sees(station, 1800f, new Vector3(1300f, 900f, 1300f)), "1838 m out");
        }

        [Test]
        public void OnePlane_TakesItInEightSeconds()
        {
            Run(7.9f, In(_west, West));
            Assert.AreEqual(FieldBoard.Neutral, _rules.Board.Get(0).Owner);
            Run(0.2f, In(_west, West));
            Assert.AreEqual(West, _rules.Board.Get(0).Owner);
            CollectionAssert.AreEqual(new[] { _west }, _captures.Single().Pilots);
        }

        [Test]
        public void PassesAddUp_ProgressDrainsOverThirtySeconds()
        {
            // A wide-turning plane: 4 s in the zone, 4 s out, and again.
            Run(4f, In(_west, West));
            Run(4f);
            var f = _rules.Board.Get(0);
            Assert.AreEqual(0.5f - 4f / 30f, f.Progress, 0.001f, "4 s out drains 4/30, not half");
            Assert.AreEqual(West, f.CapturingTeam);
            Run(4f, In(_west, West));
            Run(4f);
            Run(2f, In(_west, West));
            Assert.AreEqual(FieldBoard.Neutral, f.Owner, "10 s in the zone over 18 s isn't quite enough");
            Run(0.5f, In(_west, West));
            Assert.AreEqual(West, f.Owner, "a third pass takes it");
        }

        [Test]
        public void AnEnemyInTheZone_Contests_AndAnotherTeamUndoesFirst()
        {
            Run(4f, In(_west, West));
            Run(10f, In(_west, West), In(_east, East));
            var f = _rules.Board.Get(0);
            Assert.IsTrue(f.Contested);
            Assert.AreEqual(0.5f, f.Progress, 0.001f);

            Run(2f, In(_east, East));
            Assert.AreEqual(West, f.CapturingTeam, "East first undoes West's progress");
            Assert.AreEqual(0.25f, f.Progress, 0.001f);
        }

        [Test]
        public void ACapture_Scores100ToTheTeam_And50ToEachPilot()
        {
            var score = new MatchScore(2);
            score.Register(_west, "w1", West);
            score.Register(_west2, "w2", West);
            score.Register(_east, "e1", East);
            Run(6f, In(_west, West), In(_west2, West));
            _rules.Apply(score, _captures);

            Assert.AreEqual(100 + 50 + 50, score.TeamScore(West));
            Assert.AreEqual(50, score.Get(_west).Points);
            Assert.AreEqual(1, score.Get(_west2).Captures);
            Assert.AreEqual(0, score.TeamScore(East));
            Assert.AreEqual(1, _rules.StationsHeld(West));
        }

        [Test]
        public void OnlyTeams_PlaysRadarStations()
        {
            Assert.IsNotNull(new TeamsMode().RadarStations);
            Assert.IsNull(new TeamsMode { CaptureRadar = false }.RadarStations);
            Assert.IsNull(new DominationMode().RadarStations);
            Assert.IsNull(new BannerMode().RadarStations);
            Assert.IsNull(new RamRoyaleMode().RadarStations);
        }

        [Test]
        public void Callouts_AndZoneHints()
        {
            Assert.AreEqual("YOU TOOK THE RADAR: ENEMIES NEAR IT ON YOUR MAP", HudText.RadarCallout(West, West, true, "WEST", out var tone));
            Assert.AreEqual(HudText.Tone.Good, tone);
            Assert.AreEqual("EAST TOOK THE RADAR: THEY SEE US NEAR IT", HudText.RadarCallout(East, West, false, "EAST", out tone));
            Assert.AreEqual(HudText.Tone.Bad, tone);

            Assert.AreEqual("TAKING THE RADAR 45%", HudText.RadarZoneHint(West, FieldBoard.Neutral, West, 0.455f, false, "WEST"));
            Assert.AreEqual("UNDOING EAST 30%", HudText.RadarZoneHint(West, FieldBoard.Neutral, East, 0.3f, false, "EAST"));
            Assert.AreEqual("CONTESTED: ENEMY IN THE ZONE", HudText.RadarZoneHint(West, East, -1, 0f, true, null));
            Assert.AreEqual("RADAR HELD BY YOUR TEAM", HudText.RadarZoneHint(West, West, -1, 0f, false, null));
        }
    }
}
