using System;
using NUnit.Framework;
using UnityEngine;
using WingingIt.Profile;
using Object = UnityEngine.Object;

namespace WingingIt.Tests
{
    public class LevelRatesTests
    {
        LevelRates _rates;

        [SetUp]
        public void SetUp()
        {
            _rates = LevelRates.Create(matchXp: 100, xpPerPoint: 1, winXp: 100, firstLevel: 600, perLevel: 100, levelUpCoins: 100);
            LevelRates.Current = _rates;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_rates);
            LevelRates.Current = null;
        }

        [Test]
        public void Curve_EachLevelCostsMoreThanTheLast()
        {
            Assert.AreEqual(600, _rates.XpToNext(1));
            Assert.AreEqual(700, _rates.XpToNext(2));
            Assert.AreEqual(0, _rates.XpForLevel(1));
            Assert.AreEqual(600, _rates.XpForLevel(2));
            Assert.AreEqual(1300, _rates.XpForLevel(3));
            Assert.AreEqual(9000, _rates.XpForLevel(10));
        }

        [Test]
        public void LevelAt_MatchesTheCurve_AtAndAroundEveryThreshold()
        {
            Assert.AreEqual(1, _rates.LevelAt(0));
            Assert.AreEqual(1, _rates.LevelAt(-50));
            for (int level = 2; level < 500; level++)
            {
                long at = _rates.XpForLevel(level);
                Assert.AreEqual(level, _rates.LevelAt(at), $"exactly at level {level}");
                Assert.AreEqual(level - 1, _rates.LevelAt(at - 1), $"just short of level {level}");
            }
            Assert.Greater(_rates.LevelAt(int.MaxValue), 1000, "a huge XP total still works out a level");
        }

        [Test]
        public void LevelAt_WithAFlatCurve()
        {
            var flat = LevelRates.Create(100, 1, 100, 1000, 0, 100);
            Assert.AreEqual(1, flat.LevelAt(999));
            Assert.AreEqual(2, flat.LevelAt(1000));
            Assert.AreEqual(11, flat.LevelAt(10500));
            Object.DestroyImmediate(flat);
        }

        [Test]
        public void Progress_IsXpIntoTheLevel_OfItsCost()
        {
            Assert.AreEqual((0L, 600L), _rates.Progress(0));
            Assert.AreEqual((100L, 700L), _rates.Progress(700));
        }

        [Test]
        public void Earned_IsFinishing_PlusScore_PlusTheWinBonus()
        {
            Assert.AreEqual((100, 240, 100), _rates.Earned(240, true));
            Assert.AreEqual((100, 0, 0), _rates.Earned(-30, false), "negative score counts as none, finishing always counts");
        }

        [Test]
        public void Award_AddsXp_AndPaysCoinsForEveryLevelGained()
        {
            var profile = new PlayerProfile(null);
            var first = _rates.Award(profile, 240, true); // 440 xp: still level 1
            Assert.AreEqual(440, first.Total);
            Assert.AreEqual(0, first.LevelsGained);
            Assert.AreEqual(0, profile.Coins);
            Assert.AreEqual("+440 XP · LEVEL 1", first.Breakdown);

            var second = _rates.Award(profile, 1200, false); // 1300 more: 1740 total, past 600 and 1300
            Assert.AreEqual(1, second.LevelBefore);
            Assert.AreEqual(3, second.LevelAfter);
            Assert.AreEqual(200, second.LevelCoins);
            Assert.AreEqual(200, profile.Coins);
            Assert.AreEqual(1740, profile.Xp);
            Assert.AreEqual(3, profile.Level);
            Assert.AreEqual("+1300 XP · LEVEL UP 3 (+200 COINS)", second.Breakdown);
        }

        [Test]
        public void AddXp_IsOneSave_AndRefusesNegatives()
        {
            var profile = new PlayerProfile(null);
            int changes = 0;
            profile.Changed += () => changes++;
            profile.AddXp(50, 100);
            Assert.AreEqual(1, changes);
            Assert.AreEqual(1, profile.Revision);
            profile.AddXp(0);
            Assert.AreEqual(1, changes, "nothing to add: no save");
            Assert.Throws<ArgumentOutOfRangeException>(() => profile.AddXp(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => profile.AddXp(1, -1));
            profile.AddXp(int.MaxValue);
            Assert.AreEqual(int.MaxValue, profile.Xp, "stops at the top rather than wrapping");
        }

        [Test]
        public void TheShippedRates_Load_AndReachLevel2InAbout2Matches_Level10InAbout30()
        {
            LevelRates.Current = null;
            var rates = LevelRates.Current;
            Assert.AreEqual("LevelRates", rates.name, "loaded from Resources, not the fallback");
            // an average match: 4 kills and 2 assists (240 points), won half the time
            float perMatch = rates.MatchXp + 240 * rates.XpPerPoint + rates.WinXp / 2f;
            Assert.That(rates.XpForLevel(2) / perMatch, Is.InRange(1.5f, 3f));
            Assert.That(rates.XpForLevel(10) / perMatch, Is.InRange(20f, 40f));
        }
    }
}
