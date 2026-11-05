using NUnit.Framework;
using UnityEngine;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    public class CoinRatesTests
    {
        CoinRates _rates;

        [SetUp]
        public void SetUp() => _rates = CoinRates.Create(50, 10, 40);

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_rates);
            CoinRates.Current = null;
        }

        [Test]
        public void Payout_IsBase_PlusFlooredScoreShare_PlusTheWinBonus()
        {
            Assert.AreEqual(new CoinPayout(50, 13, 40), _rates.Payout(139, true));
            Assert.AreEqual(103, _rates.Payout(139, true).Total);
            Assert.AreEqual(new CoinPayout(50, 13, 0), _rates.Payout(139, false), "a loss or a draw: no bonus");
        }

        [Test]
        public void Breakdown_ShowsTheTotalThenEachPart()
        {
            Assert.AreEqual("+103 COINS · MATCH 50 · SCORE 13 · WIN 40", _rates.Payout(139, true).Breakdown);
            Assert.AreEqual("+50 COINS · MATCH 50 · SCORE 0 · WIN 0", _rates.Payout(0, false).Breakdown);
        }

        [Test]
        public void Payout_AlwaysPaysTheBase_EvenWithNoOrNegativeScore()
        {
            Assert.AreEqual(50, _rates.Payout(0, false).Total);
            Assert.AreEqual(50, _rates.Payout(-200, false).Total);
        }

        [Test]
        public void Pay_AddsTheTotalToTheProfile()
        {
            var profile = new PlayerProfile(null);
            var paid = _rates.Pay(profile, 500, true);
            Assert.AreEqual(140, paid.Total);
            Assert.AreEqual(140, profile.Coins);
        }

        [Test]
        public void TheShippedRates_Load_AndPayTheCheapestSkinInAbout2Matches_TheDearestIn20()
        {
            var rates = CoinRates.Current;
            Assert.IsNotNull(rates);
            Assert.AreEqual("CoinRates", rates.name, "loaded from Resources, not the fallback");
            // an average match: 4 kills and 2 assists (240 points), won half the time
            float perMatch = rates.MatchBase + 240 / rates.PointsPerCoin + rates.WinBonus / 2f;
            int cheapest = int.MaxValue, dearest = 0;
            foreach (var skin in SkinCatalog.Current.Skins)
                if (skin.price > 0)
                {
                    cheapest = Mathf.Min(cheapest, skin.price);
                    dearest = Mathf.Max(dearest, skin.price);
                }
            if (cheapest == int.MaxValue)
                Assert.Pass("no priced skins yet");
            // decided 2026-11-04: the cheapest in about 2 matches, the dearest in about 20
            Assert.That(cheapest / perMatch, Is.InRange(1.5f, 3f), $"{perMatch} coins a match, cheapest skin {cheapest}");
            Assert.That(dearest / perMatch, Is.InRange(15f, 25f), $"{perMatch} coins a match, dearest skin {dearest}");
        }
    }
}
