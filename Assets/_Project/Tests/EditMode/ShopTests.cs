using NUnit.Framework;
using UnityEngine;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    public class ShopTests
    {
        sealed class MemoryStore : IProfileStore
        {
            public ProfileData Data;
            public ProfileData Load() => Data;
            public void Save(ProfileData data) => Data = data;
        }

        SkinCatalog _catalog;

        [SetUp]
        public void SetUp() => _catalog = SkinCatalog.Create(new[]
        {
            new SkinCatalog.Skin { id = "racer", displayName = "Racer", price = 300 },
            new SkinCatalog.Skin { id = "gift", displayName = "Gift", price = 0 },
        });

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_catalog);

        static PlayerProfile Profile(int coins)
        {
            var p = new PlayerProfile(new MemoryStore());
            p.AddCoins(coins);
            return p;
        }

        SkinCatalog.Skin Racer => _catalog.Find("racer");

        [Test]
        public void OffersFollowTheProfile()
        {
            var p = Profile(299);
            Assert.AreEqual(ShopOffer.Equipped, Shop.OfferFor(p, _catalog.Default));
            Assert.AreEqual(ShopOffer.TooDear, Shop.OfferFor(p, Racer));
            Assert.AreEqual(ShopOffer.Buy, Shop.OfferFor(p, _catalog.Find("gift")), "free skins are always affordable");
            p.AddCoins(1);
            Assert.AreEqual(ShopOffer.Buy, Shop.OfferFor(p, Racer));
        }

        [Test]
        public void APricedSkinTakesTwoPressesThenIsWorn()
        {
            var p = Profile(500);
            string armed = null;
            Assert.IsFalse(Shop.Press(p, _catalog, "racer", ref armed), "the first press only arms");
            Assert.AreEqual("racer", armed);
            Assert.AreEqual(500, p.Coins);
            Assert.IsTrue(Shop.Press(p, _catalog, "racer", ref armed));
            Assert.IsNull(armed);
            Assert.AreEqual(200, p.Coins);
            Assert.IsTrue(p.Owns("racer"));
            Assert.AreEqual("racer", p.EquippedSkin);
        }

        [Test]
        public void PressingAnotherSkinDisarms()
        {
            var p = Profile(500);
            string armed = null;
            Shop.Press(p, _catalog, "racer", ref armed);
            Shop.Press(p, _catalog, PlayerProfile.DefaultSkinId, ref armed);
            Assert.IsNull(armed);
            Assert.IsFalse(Shop.Press(p, _catalog, "racer", ref armed), "arms again rather than buying");
            Assert.AreEqual(500, p.Coins);
        }

        [Test]
        public void AFreeSkinIsClaimedAndWornOnOnePress()
        {
            var p = Profile(0);
            string armed = null;
            Assert.IsTrue(Shop.Press(p, _catalog, "gift", ref armed));
            Assert.AreEqual("gift", p.EquippedSkin);
        }

        [Test]
        public void OwnedSkinsEquipAndTooDearOnesDoNothing()
        {
            var p = Profile(300);
            string armed = null;
            Shop.Press(p, _catalog, "racer", ref armed);
            Shop.Press(p, _catalog, "racer", ref armed);
            Assert.IsTrue(Shop.Press(p, _catalog, PlayerProfile.DefaultSkinId, ref armed), "back to the factory finish");
            Assert.AreEqual(PlayerProfile.DefaultSkinId, p.EquippedSkin);
            Assert.IsTrue(Shop.Press(p, _catalog, "racer", ref armed), "owned: equips at once");
            Assert.IsNull(armed);
            Assert.AreEqual("racer", p.EquippedSkin);

            var poor = Profile(10);
            Assert.IsFalse(Shop.Press(poor, _catalog, "racer", ref armed));
            Assert.IsFalse(Shop.Press(poor, _catalog, "racer", ref armed));
            Assert.IsNull(armed);
            Assert.AreEqual(10, poor.Coins);
        }

        [Test]
        public void UnknownIdsDoNothing()
        {
            var p = Profile(1000);
            string armed = "racer";
            Assert.IsFalse(Shop.Press(p, _catalog, "nope", ref armed));
            Assert.IsNull(armed);
            Assert.AreEqual(1000, p.Coins);
        }
    }
}
