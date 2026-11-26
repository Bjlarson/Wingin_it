using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    public class PurchasesTests
    {
        sealed class MemoryStore : IProfileStore
        {
            public ProfileData Data;
            public ProfileData Load() => Data;
            public void Save(ProfileData data) => Data = data;
        }

        static PurchaseReceipt Paid(string productId, string tx) =>
            new() { ProductId = productId, TransactionId = tx, Status = ReceiptStatus.Validated };

        [Test]
        public void CoinPacksAreTheGentleLadder()
        {
            var packs = StoreProducts.CoinPacks();
            Assert.AreEqual(4, packs.Count);
            CollectionAssert.AreEqual(new[] { 300, 1800, 4000, 9000 }, packs.ConvertAll(p => p.Coins));
            CollectionAssert.AreEqual(new[] { 99, 499, 999, 1999 }, packs.ConvertAll(p => p.UsdCents));
            CollectionAssert.AreEqual(new[] { 0, 19, 32, 49 }, packs.ConvertAll(p => p.BonusPercent));
            Assert.AreEqual("$4.99", packs[1].UsdText);
        }

        [Test]
        public void PackIdsAreStoreSafeAndUnique()
        {
            var seen = new HashSet<string>();
            foreach (var p in StoreProducts.CoinPacks())
            {
                Assert.IsTrue(Regex.IsMatch(p.Id, "^[a-z0-9_.]+$"), $"'{p.Id}' isn't a valid store product id");
                Assert.IsTrue(seen.Add(p.Id), $"'{p.Id}' is listed twice");
                Assert.AreEqual(p.Coins, StoreProducts.Find(p.Id).Coins);
            }
            Assert.IsNull(StoreProducts.Find("skin_gilded"), "cosmetics are never sold for money");
        }

        [Test]
        public void CoinPackPaysOncePerTransaction()
        {
            var p = new PlayerProfile(new MemoryStore());
            Assert.AreEqual(Purchases.Outcome.Granted, Purchases.Apply(p, Paid("coins_1800", "tx1")));
            Assert.AreEqual(1800, p.Coins);
            Assert.AreEqual(Purchases.Outcome.AlreadyGranted, Purchases.Apply(p, Paid("coins_1800", "tx1")));
            Assert.AreEqual(1800, p.Coins);
            Assert.AreEqual(Purchases.Outcome.Granted, Purchases.Apply(p, Paid("coins_1800", "tx2")));
            Assert.AreEqual(3600, p.Coins);
        }

        [Test]
        public void OnlyValidatedReceiptsPay()
        {
            var p = new PlayerProfile(new MemoryStore());
            foreach (var status in new[] { ReceiptStatus.Cancelled, ReceiptStatus.Pending, ReceiptStatus.Failed })
                Assert.AreEqual(Purchases.Outcome.NotValidated,
                    Purchases.Apply(p, new PurchaseReceipt { ProductId = "coins_300", TransactionId = "tx", Status = status }));
            Assert.AreEqual(Purchases.Outcome.NotValidated, Purchases.Apply(p, Paid("coins_300", "")));
            Assert.AreEqual(Purchases.Outcome.UnknownProduct, Purchases.Apply(p, Paid("coins_999999", "tx")));
            Assert.AreEqual(0, p.Coins);
        }

        [Test]
        public void BelgiumGetsNoCoinPacks()
        {
            Assert.IsFalse(Purchases.CoinPacksAllowed("BE"));
            Assert.IsFalse(Purchases.CoinPacksAllowed("be"));
            Assert.IsTrue(Purchases.CoinPacksAllowed("US"));
            Assert.IsTrue(Purchases.CoinPacksAllowed(""), "an unknown region isn't blocked");
        }

        [Test]
        public void GrantedPurchasesSurviveSaveAndCloudMerge()
        {
            var store = new MemoryStore();
            var p = new PlayerProfile(store);
            Purchases.Apply(p, Paid("coins_300", "tx-local"));
            var reloaded = new PlayerProfile(store);
            Assert.IsTrue(reloaded.HasPurchase("tx-local"));

            var local = reloaded.Snapshot();
            local.playerId = "player";
            var cloud = new ProfileData { playerId = "player", revision = local.revision + 5, grantedPurchases = new List<string> { "tx-cloud" } };
            var merged = ProfileSync.Merge(local, cloud, "player", out _);
            CollectionAssert.AreEquivalent(new[] { "tx-local", "tx-cloud" }, merged.grantedPurchases);
        }

        [Test]
        public void FakeStoreBuysAndCancels()
        {
            var p = new PlayerProfile(new MemoryStore());
            var fake = new FakeStoreBackend();
            PurchaseReceipt got = null;
            fake.Buy("coins_4000", r => got = r);
            Assert.AreEqual(Purchases.Outcome.Granted, Purchases.Apply(p, got));
            Assert.AreEqual(4000, p.Coins);

            fake.NextStatus = ReceiptStatus.Cancelled;
            fake.Buy("coins_300", r => got = r);
            Assert.AreEqual(ReceiptStatus.Cancelled, got.Status);
            Assert.AreEqual(Purchases.Outcome.NotValidated, Purchases.Apply(p, got));
            Assert.AreEqual(4000, p.Coins);
        }
    }
}
