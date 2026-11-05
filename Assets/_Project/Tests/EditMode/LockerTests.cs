using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    /// <summary>The hangar's LOADOUT section: only owned cosmetics, in shop order, the out-of-the-box one first.</summary>
    public class LockerTests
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

        T Keep<T>(T o) where T : Object
        {
            _made.Add(o);
            return o;
        }

        static PlayerProfile Profile(int coins)
        {
            var p = new PlayerProfile(new MemoryStore());
            p.AddCoins(coins);
            return p;
        }

        [Test]
        public void ANewPilotOwnsOnlyTheOutOfTheBoxChoices()
        {
            var p = Profile(0);
            var skins = Keep(SkinCatalog.Create(new[] { new SkinCatalog.Skin { id = "racer", price = 300 } }));
            var decals = Keep(DecalCatalog.Create(new[] { new DecalCatalog.Decal { id = "skull", price = 300, cell = 0 } }));
            var trails = Keep(TrailCatalog.Create(new[] { new TrailCatalog.Trail { id = "red", price = 300 } }));
            var blasts = Keep(ExplosionCatalog.Create(new[] { new ExplosionCatalog.Explosion { id = "confetti", price = 300 } }));

            CollectionAssert.AreEqual(new[] { PlayerProfile.DefaultSkinId }, Locker.Skins(p, skins).Select(s => s.id));
            CollectionAssert.AreEqual(new[] { PlayerProfile.NoDecalId }, Locker.Decals(p, decals).Select(d => d.id));
            CollectionAssert.AreEqual(new[] { PlayerProfile.NoTrailId }, Locker.Trails(p, trails).Select(t => t.id));
            CollectionAssert.AreEqual(new[] { PlayerProfile.DefaultExplosionId }, Locker.Blasts(p, blasts).Select(b => b.id));
        }

        [Test]
        public void BoughtItemsJoin_InShopOrder_NotBuyOrder()
        {
            var p = Profile(1000);
            var skins = Keep(SkinCatalog.Create(new[]
            {
                new SkinCatalog.Skin { id = "jungle", price = 300 },
                new SkinCatalog.Skin { id = "racer", price = 300 },
                new SkinCatalog.Skin { id = "tiger", price = 300 },
            }));
            Assert.IsTrue(skins.TryBuy(p, "tiger"));
            Assert.IsTrue(skins.TryBuy(p, "jungle"));
            CollectionAssert.AreEqual(new[] { PlayerProfile.DefaultSkinId, "jungle", "tiger" }, Locker.Skins(p, skins).Select(s => s.id));
            Assert.AreEqual((3, 4), Locker.Count(p, skins.Skins, s => p.Owns(s.id)));
        }

        [Test]
        public void TheFirstFlightRewardShowsOnceEarned()
        {
            var p = Profile(0);
            var skins = Keep(SkinCatalog.Create(new[] { new SkinCatalog.Skin { id = "racer", price = 300, firstFlightReward = true } }));
            Assert.AreEqual(1, Locker.Skins(p, skins).Count);
            skins.GrantFirstFlight(p);
            CollectionAssert.Contains(Locker.Skins(p, skins).Select(s => s.id).ToList(), "racer");
        }

        [Test]
        public void OwnedIdsTheCatalogNoLongerListsAreLeftOut()
        {
            var p = Profile(1000);
            var old = Keep(SkinCatalog.Create(new[] { new SkinCatalog.Skin { id = "retired", price = 100 } }));
            Assert.IsTrue(old.TryBuy(p, "retired"));
            var now = Keep(SkinCatalog.Create(new[] { new SkinCatalog.Skin { id = "racer", price = 300 } }));
            CollectionAssert.AreEqual(new[] { PlayerProfile.DefaultSkinId }, Locker.Skins(p, now).Select(s => s.id));
        }
    }
}
