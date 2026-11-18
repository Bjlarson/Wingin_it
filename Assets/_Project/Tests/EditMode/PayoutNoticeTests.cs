using NUnit.Framework;
using Unity.Collections;
using Unity.Netcode;
using WingingIt.Net;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    public class PayoutNoticeTests
    {
        [Test]
        public void SettleMatchesTheRatesAndGrantPaysIt()
        {
            var notice = PayoutNotice.Settle(250, true);
            var expected = CoinRates.Current.Payout(250, true);
            Assert.AreEqual(expected.Total, notice.Coins.Total);
            var profile = new PlayerProfile(null);
            int before = profile.Coins;
            CoinRates.Grant(profile, notice.Coins);
            Assert.AreEqual(before + expected.Total, profile.Coins);
        }

        [Test]
        public void XpGrantMatchesAward()
        {
            var a = new PlayerProfile(null);
            var b = new PlayerProfile(null);
            var notice = PayoutNotice.Settle(400, false);
            LevelRates.Current.Grant(a, notice.XpBase, notice.XpScore, notice.XpWin);
            LevelRates.Current.Award(b, 400, false);
            Assert.AreEqual(b.Xp, a.Xp);
            Assert.AreEqual(b.Coins, a.Coins);
        }

        [Test]
        public void SurvivesTheWire()
        {
            var notice = PayoutNotice.Settle(90, true);
            using var w = new FastBufferWriter(64, Allocator.Temp);
            w.WriteNetworkSerializable(notice);
            using var r = new FastBufferReader(w, Allocator.Temp);
            r.ReadNetworkSerializable(out PayoutNotice back);
            Assert.AreEqual(notice.CoinBase, back.CoinBase);
            Assert.AreEqual(notice.CoinWin, back.CoinWin);
            Assert.AreEqual(notice.XpScore, back.XpScore);
        }
    }
}
