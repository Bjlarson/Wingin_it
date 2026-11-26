using NUnit.Framework;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    public class RewardedAdsTests
    {
        sealed class MemoryStore : IProfileStore
        {
            public ProfileData Data;
            public ProfileData Load() => Data;
            public void Save(ProfileData data) => Data = data;
        }

        /// <summary>An ad network that answers every ad twice (a buggy SDK callback).</summary>
        sealed class EchoBackend : IAdBackend
        {
            public bool Ready => true;
            public void ShowRewarded(string placement, System.Action<AdResult> done)
            {
                done(AdResult.Rewarded);
                done(AdResult.Rewarded);
            }
        }

        static readonly CoinPayout Paid = new(50, 30, 50); // 130

        [Test]
        public void RewardedAdPaysTheMatchCoinsOnceMore()
        {
            var p = new PlayerProfile(new MemoryStore());
            var offer = new DoubleCoinsOffer(Paid);
            var ads = new FakeAdBackend();
            Assert.AreEqual(130, offer.Total);
            Assert.IsTrue(offer.CanWatch(ads));
            Assert.IsTrue(offer.Watch(p, ads));
            Assert.AreEqual(130, p.Coins);
            Assert.AreEqual(DoubleCoinsOffer.State.Doubled, offer.Current);
            Assert.AreEqual(260, offer.Total);
            Assert.IsFalse(offer.Offered(ads), "the button goes once the double is paid");
            Assert.IsFalse(offer.Watch(p, ads), "one double per match");
            Assert.AreEqual(130, p.Coins);
        }

        [Test]
        public void SkippedOrFailedAdPaysNothingAndStaysOpen()
        {
            var p = new PlayerProfile(new MemoryStore());
            var offer = new DoubleCoinsOffer(Paid);
            var ads = new FakeAdBackend();
            foreach (var result in new[] { AdResult.Skipped, AdResult.Failed })
            {
                ads.NextResult = result;
                Assert.IsTrue(offer.Watch(p, ads));
                Assert.AreEqual(0, p.Coins);
                Assert.AreEqual(DoubleCoinsOffer.State.Open, offer.Current);
                Assert.AreEqual(result, offer.LastResult);
                Assert.IsTrue(offer.CanWatch(ads));
            }
            offer.Watch(p, ads);
            Assert.AreEqual(130, p.Coins);
        }

        [Test]
        public void NoAdWhileOneIsPlayingOrNoneIsLoaded()
        {
            var p = new PlayerProfile(new MemoryStore());
            var offer = new DoubleCoinsOffer(Paid);
            var ads = new FakeAdBackend { Hold = true };
            Assert.IsTrue(offer.Watch(p, ads));
            Assert.AreEqual(DoubleCoinsOffer.State.Showing, offer.Current);
            Assert.IsTrue(offer.Offered(ads));
            Assert.IsFalse(offer.CanWatch(ads));
            Assert.IsFalse(offer.Watch(p, ads));
            ads.Finish(AdResult.Rewarded);
            Assert.AreEqual(130, p.Coins);

            var later = new DoubleCoinsOffer(Paid);
            ads.Ready = false;
            Assert.IsTrue(later.Offered(ads), "the button shows as LOADING AD");
            Assert.IsFalse(later.Watch(p, ads));
        }

        [Test]
        public void NothingOfferedWithoutAnAdNetworkOrCoins()
        {
            Assert.IsFalse(new DoubleCoinsOffer(Paid).Offered(null), "PC has no ads");
            Assert.IsFalse(new DoubleCoinsOffer(new CoinPayout(0, 0, 0)).Offered(new FakeAdBackend()));
        }

        [Test]
        public void DoubleCallbackPaysOnce()
        {
            var p = new PlayerProfile(new MemoryStore());
            var offer = new DoubleCoinsOffer(Paid);
            Assert.IsTrue(offer.Watch(p, new EchoBackend()));
            Assert.AreEqual(130, p.Coins);
        }
    }
}
