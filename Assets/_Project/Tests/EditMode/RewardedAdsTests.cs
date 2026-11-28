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

        [Test]
        public void ExpiredOfferIsGone()
        {
            var p = new PlayerProfile(new MemoryStore());
            var offer = new DoubleCoinsOffer(Paid);
            var ads = new FakeAdBackend();
            offer.Expire(); // online: the next round's play started
            Assert.AreEqual(DoubleCoinsOffer.State.Expired, offer.Current);
            Assert.IsFalse(offer.Offered(ads));
            Assert.IsFalse(offer.Watch(p, ads));
            Assert.AreEqual(0, p.Coins);
            Assert.AreEqual(130, offer.Total);

            var doubled = new DoubleCoinsOffer(Paid);
            doubled.Watch(p, ads);
            doubled.Expire();
            Assert.AreEqual(DoubleCoinsOffer.State.Doubled, doubled.Current, "a paid double stays paid");
            Assert.AreEqual(260, doubled.Total);
        }

        [Test]
        public void AdPlayingAtExpiryStillPaysIfWatched()
        {
            var p = new PlayerProfile(new MemoryStore());
            var ads = new FakeAdBackend { Hold = true };
            var watched = new DoubleCoinsOffer(Paid);
            watched.Watch(p, ads);
            watched.Expire();
            Assert.AreEqual(DoubleCoinsOffer.State.Showing, watched.Current);
            ads.Finish(AdResult.Rewarded);
            Assert.AreEqual(DoubleCoinsOffer.State.Doubled, watched.Current);
            Assert.AreEqual(130, p.Coins);

            var skipped = new DoubleCoinsOffer(Paid);
            skipped.Watch(p, ads);
            skipped.Expire();
            ads.Finish(AdResult.Skipped);
            Assert.AreEqual(DoubleCoinsOffer.State.Expired, skipped.Current, "no TRY AGAIN once the time is up");
            Assert.IsFalse(skipped.Offered(ads));
            Assert.AreEqual(130, p.Coins);
        }

        [Test]
        public void ButtonLabelFollowsTheOffer()
        {
            var p = new PlayerProfile(new MemoryStore());
            var ads = new FakeAdBackend { Hold = true };
            var offer = new DoubleCoinsOffer(new CoinPayout(50, 1200, 50));
            Assert.AreEqual("WATCH AD · +1,300", offer.ButtonLabel(ads));
            offer.Watch(p, ads);
            Assert.AreEqual("AD PLAYING", offer.ButtonLabel(ads));
            ads.Finish(AdResult.Failed);
            Assert.AreEqual("TRY AGAIN · +1,300", offer.ButtonLabel(ads));
            ads.Ready = false;
            Assert.AreEqual("LOADING AD", offer.ButtonLabel(ads));
        }
    }
}
