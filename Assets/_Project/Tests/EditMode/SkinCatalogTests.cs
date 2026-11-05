using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    public class SkinCatalogTests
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
            SkinCatalog.Current = null;
            foreach (var o in _made)
                Object.DestroyImmediate(o);
            _made.Clear();
        }

        SkinCatalog Make(params SkinCatalog.Skin[] skins)
        {
            var c = SkinCatalog.Create(skins);
            _made.Add(c);
            return c;
        }

        static SkinCatalog.Skin Skin(string id, int price, string name = "Name") => new() { id = id, displayName = name, price = price };

        static PlayerProfile Profile(int coins)
        {
            var p = new PlayerProfile(new MemoryStore());
            p.AddCoins(coins);
            return p;
        }

        [Test]
        public void AnEmptyCatalog_StillHasAFreeDefaultSkin()
        {
            var c = Make();
            Assert.AreEqual(1, c.Skins.Count);
            Assert.AreEqual(PlayerProfile.DefaultSkinId, c.Skins[0].id);
            Assert.AreEqual(0, c.Default.price);
            Assert.IsTrue(c.Contains(PlayerProfile.DefaultSkinId));
            Assert.IsEmpty(c.Validate());
        }

        [Test]
        public void Skins_PutTheDefaultFirst_AndSkipBlankOrRepeatedIds()
        {
            var c = Make(Skin("tiger", 300), Skin(PlayerProfile.DefaultSkinId, 0, "Stock"), null, Skin("", 5), Skin("tiger", 900), Skin("checkers", 200));
            CollectionAssert.AreEqual(new[] { PlayerProfile.DefaultSkinId, "tiger", "checkers" }, c.Skins.Select(s => s.id));
            Assert.AreEqual("Stock", c.Default.displayName);
            Assert.AreEqual(300, c.Find("tiger").price, "the first listing of a repeated id wins");
        }

        [Test]
        public void Resolve_FallsBackToTheDefault_ForUnknownOrMissingIds()
        {
            var c = Make(Skin("tiger", 300));
            Assert.AreEqual("tiger", c.Resolve("tiger").id);
            Assert.AreEqual(PlayerProfile.DefaultSkinId, c.Resolve("from_a_newer_build").id);
            Assert.AreEqual(PlayerProfile.DefaultSkinId, c.Resolve(null).id);
            Assert.AreEqual(PlayerProfile.DefaultSkinId, c.Resolve("").id);
            Assert.IsNull(c.Find("from_a_newer_build"));
            Assert.IsFalse(c.Contains("from_a_newer_build"));
        }

        [Test]
        public void TryBuy_ChargesTheListedPrice()
        {
            var c = Make(Skin("tiger", 300));
            var p = Profile(500);
            Assert.IsTrue(c.TryBuy(p, "tiger"));
            Assert.AreEqual(200, p.Coins);
            Assert.IsTrue(p.Owns("tiger"));
            Assert.IsFalse(c.TryBuy(p, "tiger"), "already owned");
            Assert.AreEqual(200, p.Coins);
        }

        [Test]
        public void TryBuy_RefusesUnknownSkins_AndShortFunds()
        {
            var c = Make(Skin("tiger", 300));
            var p = Profile(100);
            Assert.IsFalse(c.TryBuy(p, "tiger"));
            Assert.IsFalse(c.TryBuy(p, "not_in_the_shop"));
            Assert.IsFalse(c.TryBuy(p, PlayerProfile.DefaultSkinId), "the default is already owned");
            Assert.AreEqual(100, p.Coins);
            CollectionAssert.AreEqual(new[] { PlayerProfile.DefaultSkinId }, p.OwnedSkins);
        }

        [Test]
        public void TryBuy_ClaimsAFreeSkin()
        {
            var c = Make(Skin("starter", 0));
            var p = Profile(0);
            Assert.IsTrue(c.TryBuy(p, "starter"));
            Assert.IsTrue(p.Owns("starter"));
        }

        [Test]
        public void Validate_FlagsAuthoringMistakes()
        {
            var c = Make(Skin("tiger", 300), Skin("tiger", 300), Skin("Shark Mouth", 100), Skin("camo", 100, ""),
                Skin(PlayerProfile.DefaultSkinId, 50), null);
            var problems = c.Validate();
            Assert.AreEqual(5, problems.Count, string.Join("\n", problems));
            Assert.IsTrue(problems.Any(p => p.Contains("listed twice")));
            Assert.IsTrue(problems.Any(p => p.Contains("lower case")));
            Assert.IsTrue(problems.Any(p => p.Contains("no name")));
            Assert.IsTrue(problems.Any(p => p.Contains("must be free")));
            Assert.IsTrue(problems.Any(p => p.Contains("no id")));
        }

        static SkinCatalog.Skin Reward(string id) => new() { id = id, displayName = "Reward", firstFlightReward = true };

        [Test]
        public void TheFirstFlightReward_IsHiddenAndUnsold_UntilAMatchGivesIt()
        {
            var c = Make(Skin("tiger", 300), Reward("racer"));
            var p = Profile(1000);
            Assert.AreEqual("racer", c.FirstFlightReward.id);
            CollectionAssert.AreEqual(new[] { PlayerProfile.DefaultSkinId, "tiger" }, c.ShopSkins(p).Select(s => s.id), "hidden in the shop");
            Assert.IsFalse(c.TryBuy(p, "racer"), "never sold");
            string armed = null;
            Assert.IsFalse(Shop.Press(p, c, "racer", ref armed), "a press can't claim it either");
            Assert.IsFalse(p.Owns("racer"));

            Assert.AreSame(c.FirstFlightReward, c.GrantFirstFlight(p), "the first match gives it");
            Assert.IsTrue(p.Owns("racer"));
            Assert.AreEqual(1000, p.Coins, "for free");
            Assert.AreEqual(PlayerProfile.DefaultSkinId, p.EquippedSkin, "not put on");
            CollectionAssert.AreEqual(new[] { PlayerProfile.DefaultSkinId, "tiger", "racer" }, c.ShopSkins(p).Select(s => s.id), "now in the shop");
            Assert.IsTrue(Shop.Press(p, c, "racer", ref armed), "and equips like any owned skin");
            Assert.AreEqual("racer", p.EquippedSkin);

            Assert.IsNull(c.GrantFirstFlight(p), "only once");
        }

        [Test]
        public void ACatalogWithoutAReward_GivesNothing()
        {
            var c = Make(Skin("tiger", 300));
            var p = Profile(0);
            Assert.IsNull(c.FirstFlightReward);
            Assert.IsNull(c.GrantFirstFlight(p));
            CollectionAssert.AreEqual(new[] { PlayerProfile.DefaultSkinId }, p.OwnedSkins);
        }

        [Test]
        public void Validate_CatchesBadRewards()
        {
            var priced = Reward("racer");
            priced.price = 100;
            Assert.That(Make(priced).Validate(), Has.Some.Contains("no price"));
            Assert.That(Make(Reward("a"), Reward("b")).Validate(), Has.Some.Contains("More than one"));
            Assert.IsEmpty(Make(Reward("a"), Skin("b", 10)).Validate());
        }

        [Test]
        public void TheShippedCatalog_GivesRacerForTheFirstFlight()
        {
            SkinCatalog.Current = null;
            var shipped = SkinCatalog.Current;
            Assert.AreEqual("racer", shipped.FirstFlightReward?.id);
            Assert.AreEqual(0, shipped.FirstFlightReward.price);
        }

        [Test]
        public void TheShippedCatalog_LoadsFromResources_AndIsValid()
        {
            SkinCatalog.Current = null;
            var shipped = Resources.Load<SkinCatalog>(SkinCatalog.ResourcePath);
            Assert.IsNotNull(shipped, $"Resources/{SkinCatalog.ResourcePath} is missing");
            Assert.AreSame(shipped, SkinCatalog.Current);
            Assert.IsEmpty(shipped.Validate(), string.Join("\n", shipped.Validate()));
        }

        [Test]
        public void EveryShippedTheme_PaintsAllFourClasses()
        {
            var shipped = Resources.Load<SkinCatalog>(SkinCatalog.ResourcePath);
            Assert.That(shipped.Default.textures, Is.Null.Or.Empty, "the default is the factory finish");
            foreach (var skin in shipped.Skins.Skip(1))
            {
                Assert.IsNotNull(skin.textures, skin.id);
                var classes = skin.textures.Where(t => t.stats != null && t.texture != null).Select(t => t.stats.displayName).Distinct();
                Assert.That(classes, Is.EquivalentTo(new[] { "Fighter", "Interceptor", "Heavy Fighter", "Support" }),
                    $"'{skin.id}' has a texture per class (run ArtSource/Skins/build_skins.py, then rebuild the plane prefab)");
            }
        }
    }
}
