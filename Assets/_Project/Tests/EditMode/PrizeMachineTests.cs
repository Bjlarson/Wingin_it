using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    public class PrizeMachineTests
    {
        sealed class MemoryStore : IProfileStore
        {
            public ProfileData Data;
            public ProfileData Load() => Data;
            public void Save(ProfileData data) => Data = data;
        }

        readonly List<Object> _made = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _made)
                Object.DestroyImmediate(o);
            _made.Clear();
        }

        static PlayerProfile Profile(int coins)
        {
            var p = new PlayerProfile(new MemoryStore());
            p.AddCoins(coins);
            return p;
        }

        List<Prize> Pool(PlayerProfile p)
        {
            var skins = SkinCatalog.Create(new[]
            {
                new SkinCatalog.Skin { id = "racer", price = 0, firstFlightReward = true },
                new SkinCatalog.Skin { id = "jungle", price = 300 },
                new SkinCatalog.Skin { id = "sunset", price = 600 },
                new SkinCatalog.Skin { id = "gilded", price = 900 },
            });
            var decals = DecalCatalog.Create(new[] { new DecalCatalog.Decal { id = "skull", price = 200, cell = 0 } });
            var trails = TrailCatalog.Create(new[] { new TrailCatalog.Trail { id = "red", price = 300 } });
            var blasts = ExplosionCatalog.Create(new[] { new ExplosionCatalog.Explosion { id = "confetti", price = 450 } });
            _made.AddRange(new Object[] { skins, decals, trails, blasts });
            return PrizeMachine.Pool(p, skins, decals, trails, blasts);
        }

        [Test]
        public void PoolHoldsPricedItemsNotOwned_NeverTheRewardOrDefaults()
        {
            var p = Profile(0);
            var pool = Pool(p);
            CollectionAssert.AreEquivalent(new[] { "jungle", "sunset", "gilded", "skull", "red", "confetti" }, pool.Select(x => x.Id));
            p.AddCoins(300);
            p.TryBuy("jungle", 300);
            Assert.IsFalse(Pool(p).Any(x => x.Id == "jungle"));
        }

        [Test]
        public void RarityFollowsPrice()
        {
            Assert.AreEqual(Rarity.Common, PrizeMachine.RarityOf(300));
            Assert.AreEqual(Rarity.Rare, PrizeMachine.RarityOf(450));
            Assert.AreEqual(Rarity.Rare, PrizeMachine.RarityOf(700));
            Assert.AreEqual(Rarity.Epic, PrizeMachine.RarityOf(900));
        }

        [Test]
        public void OddsSumTo100_AndSkipEmptyTiers()
        {
            var pool = Pool(Profile(0));
            var odds = PrizeMachine.Odds(pool);
            Assert.AreEqual(100.0, odds.Values.Sum(), 1e-6);
            Assert.AreEqual(70.0, odds[Rarity.Common], 1e-6);

            var noEpic = pool.Where(x => x.Rarity != Rarity.Epic).ToList();
            odds = PrizeMachine.Odds(noEpic);
            Assert.AreEqual(0.0, odds[Rarity.Epic]);
            Assert.AreEqual(100.0, odds.Values.Sum(), 1e-6);
            Assert.AreEqual(70.0 / 95.0 * 100.0, odds[Rarity.Common], 1e-6);
        }

        [Test]
        public void SpinChargesGrantsAndEquips()
        {
            var p = Profile(PrizeMachine.SpinPrice + 10);
            var pool = Pool(p);
            var result = PrizeMachine.Spin(p, pool, () => 0.0, out var prize); // first common
            Assert.AreEqual(PrizeMachine.SpinResult.Won, result);
            Assert.AreEqual(10, p.Coins);
            Assert.AreEqual(Rarity.Common, prize.Rarity);
            bool owned = prize.Slot switch
            {
                Locker.Slot.Skin => p.Owns(prize.Id),
                Locker.Slot.Decal => p.OwnsDecal(prize.Id),
                Locker.Slot.Trail => p.OwnsTrail(prize.Id),
                _ => p.OwnsExplosion(prize.Id),
            };
            Assert.IsTrue(owned);
        }

        [Test]
        public void HighRollWinsEpic()
        {
            var p = Profile(500);
            PrizeMachine.Spin(p, Pool(p), () => 0.99, out var prize);
            Assert.AreEqual(Rarity.Epic, prize.Rarity);
            Assert.AreEqual("gilded", prize.Id);
        }

        [Test]
        public void TooFewCoins_ChangesNothing()
        {
            var p = Profile(PrizeMachine.SpinPrice - 1);
            var result = PrizeMachine.Spin(p, Pool(p), () => 0.5, out var prize);
            Assert.AreEqual(PrizeMachine.SpinResult.TooFewCoins, result);
            Assert.IsNull(prize);
            Assert.AreEqual(PrizeMachine.SpinPrice - 1, p.Coins);
        }

        [Test]
        public void EmptyPool_IsNothingLeft_AndKeepsTheCoins()
        {
            var p = Profile(1000);
            var result = PrizeMachine.Spin(p, new List<Prize>(), () => 0.5, out _);
            Assert.AreEqual(PrizeMachine.SpinResult.NothingLeft, result);
            Assert.AreEqual(1000, p.Coins);
        }

        [Test]
        public void SpinningUntilEmpty_NeverRepeats()
        {
            var p = Profile(100000);
            var rng = new System.Random(7);
            var seen = new HashSet<string>();
            while (true)
            {
                var pool = Pool(p);
                if (PrizeMachine.Spin(p, pool, () => rng.NextDouble(), out var prize) != PrizeMachine.SpinResult.Won)
                    break;
                Assert.IsTrue(seen.Add(prize.Slot + prize.Id), "repeated " + prize.Id);
            }
            Assert.AreEqual(6, seen.Count);
        }
    }
}
