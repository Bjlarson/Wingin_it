using System;
using NUnit.Framework;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    public class FreeGiftTests
    {
        sealed class MemoryStore : IProfileStore
        {
            public ProfileData Data;
            public ProfileData Load() => Data;
            public void Save(ProfileData data) => Data = data;
        }

        static readonly DateTime Noon = new(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc);

        [Test]
        public void FirstGiftIsReadyAndPays()
        {
            var p = new PlayerProfile(new MemoryStore());
            Assert.IsTrue(FreeGift.TryClaim(p, Noon));
            Assert.AreEqual(FreeGift.Coins, p.Coins);
            Assert.AreEqual(Noon.Ticks, p.LastGiftUtcTicks);
        }

        [Test]
        public void SecondClaimWaitsForTheInterval()
        {
            var p = new PlayerProfile(new MemoryStore());
            FreeGift.TryClaim(p, Noon);
            Assert.IsFalse(FreeGift.TryClaim(p, Noon.AddHours(3.9)));
            Assert.AreEqual(FreeGift.Coins, p.Coins);
            Assert.IsTrue(FreeGift.TryClaim(p, Noon.AddHours(4)));
            Assert.AreEqual(FreeGift.Coins * 2, p.Coins);
        }

        [Test]
        public void GiftsDoNotPileUp()
        {
            var p = new PlayerProfile(new MemoryStore());
            FreeGift.TryClaim(p, Noon);
            Assert.IsTrue(FreeGift.TryClaim(p, Noon.AddDays(7)));
            Assert.IsFalse(FreeGift.TryClaim(p, Noon.AddDays(7).AddMinutes(1)));
        }

        [Test]
        public void ClockSetBackDoesNotSkipTheWait()
        {
            var p = new PlayerProfile(new MemoryStore());
            FreeGift.TryClaim(p, Noon);
            Assert.IsFalse(FreeGift.TryClaim(p, Noon.AddDays(-2)));
            Assert.AreEqual(FreeGift.Interval, FreeGift.Remaining(p.LastGiftUtcTicks, Noon.AddDays(-2)));
        }

        [Test]
        public void CountdownText()
        {
            Assert.AreEqual("READY", FreeGift.Countdown(TimeSpan.Zero));
            Assert.AreEqual("2H 05M", FreeGift.Countdown(TimeSpan.FromMinutes(125)));
            Assert.AreEqual("14M", FreeGift.Countdown(TimeSpan.FromMinutes(13.2)));
        }

        [Test]
        public void ClaimTimeSurvivesSaveAndCloudMerge()
        {
            var store = new MemoryStore();
            var p = new PlayerProfile(store);
            FreeGift.TryClaim(p, Noon);
            Assert.AreEqual(Noon.Ticks, new PlayerProfile(store).LastGiftUtcTicks);

            var local = p.Snapshot();
            local.playerId = "me";
            var cloud = new ProfileData { playerId = "me", revision = 9, lastGiftUtcTicks = Noon.AddHours(1).Ticks };
            var merged = ProfileSync.Merge(local, cloud, "me", out _);
            Assert.AreEqual(Noon.AddHours(1).Ticks, merged.lastGiftUtcTicks);
            merged = ProfileSync.Merge(cloud, local, "me", out _);
            Assert.AreEqual(Noon.AddHours(1).Ticks, merged.lastGiftUtcTicks);
        }
    }
}
