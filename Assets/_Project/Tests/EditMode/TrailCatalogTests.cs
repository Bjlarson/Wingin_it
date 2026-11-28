using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    /// <summary>Smoke trails (Phase 9 cosmetics): the catalog, the profile's books, the shop rules, the cloud merge and when one streams.</summary>
    public class TrailCatalogTests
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
            TrailCatalog.Current = null;
            foreach (var o in _made)
                Object.DestroyImmediate(o);
            _made.Clear();
        }

        TrailCatalog Make(params TrailCatalog.Trail[] trails)
        {
            var c = TrailCatalog.Create(trails);
            _made.Add(c);
            return c;
        }

        static Gradient Solid(Color c)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(c, 0f) }, new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        static TrailCatalog.Trail Trail(string id, int price, Color? color = null) =>
            new() { id = id, displayName = "Name", price = price, colors = Solid(color ?? new Color(1f, 0.3f, 0.6f)) };

        static PlayerProfile Profile(int coins, ProfileData data = null)
        {
            var p = new PlayerProfile(new MemoryStore { Data = data });
            p.AddCoins(coins);
            return p;
        }

        [Test]
        public void NoTrail_IsAlwaysFirst_AlwaysOwned_AndWornOutOfTheBox()
        {
            var c = Make(Trail("lime", 300));
            Assert.AreEqual(PlayerProfile.NoTrailId, c.Trails[0].id);
            Assert.AreEqual(2, c.Trails.Count);
            var p = Profile(0);
            Assert.AreEqual(PlayerProfile.NoTrailId, p.EquippedTrail);
            Assert.IsTrue(p.OwnsTrail(PlayerProfile.NoTrailId));
            Assert.IsTrue(c.Resolve(PlayerProfile.NoTrailId).IsNone);
        }

        [Test]
        public void UnknownIds_FlyNoTrail()
        {
            var c = Make(Trail("lime", 300));
            Assert.IsTrue(c.Resolve("from-a-newer-build").IsNone);
            Assert.IsTrue(c.Resolve(null).IsNone);
        }

        [Test]
        public void Validate_RejectsGreyWhiteAndBlack_ButNotTeamTrails()
        {
            Assert.IsEmpty(Make(Trail("lime", 300)).Validate());
            foreach (var dull in new[] { Color.white, Color.grey, Color.black, new Color(0.8f, 0.75f, 0.75f) })
                Assert.IsNotEmpty(Make(Trail("dull", 100, dull)).Validate(), $"{dull} reads as damage smoke");
            var team = new TrailCatalog.Trail { id = "team", displayName = "Team", teamTinted = true, colors = Solid(Color.white) };
            Assert.IsEmpty(Make(team).Validate());
        }

        [Test]
        public void Validate_CatchesAuthoringMistakes()
        {
            Assert.IsNotEmpty(Make(Trail("Lime ", 1)).Validate());
            Assert.IsNotEmpty(Make(Trail("lime", 1), Trail("lime", 2)).Validate());
            Assert.IsNotEmpty(Make(Trail(PlayerProfile.NoTrailId, 50)).Validate(), "no trail must be free");
            Assert.IsNotEmpty(Make(new TrailCatalog.Trail { id = "nameless", price = 1, colors = Solid(Color.red) }).Validate());
        }

        [Test]
        public void TheShippedCatalog_LoadsFromResources_AndIsValid()
        {
            var shipped = Resources.Load<TrailCatalog>(TrailCatalog.ResourcePath);
            Assert.IsNotNull(shipped, "Resources/TrailCatalog is missing: run TrailCatalogBuilder.Build()");
            CollectionAssert.IsEmpty(shipped.Validate());
            Assert.IsNotNull(shipped.Material, "trails need their material");
            Assert.GreaterOrEqual(shipped.Trails.Count, 6);
            Assert.IsTrue(shipped.Trails.Any(t => t.teamTinted && t.price == 0), "a free team-colour trail");
        }

        [Test]
        public void BuyingATrail_TakesTheCoins_AndTheShopWearsIt()
        {
            var c = Make(Trail("lime", 300));
            var p = Profile(500);
            string armed = null;
            Assert.AreEqual(ShopOffer.Buy, Shop.OfferFor(p, c.Find("lime")));
            Assert.IsFalse(Shop.PressTrail(p, c, "lime", ref armed), "the first press only arms");
            Assert.AreEqual(500, p.Coins);
            Assert.IsTrue(Shop.PressTrail(p, c, "lime", ref armed));
            Assert.AreEqual(200, p.Coins);
            Assert.IsTrue(p.OwnsTrail("lime"));
            Assert.AreEqual("lime", p.EquippedTrail);
            Assert.AreEqual(PlayerProfile.DefaultSkinId, p.EquippedSkin, "buying a trail leaves the skin alone");
            Assert.IsFalse(p.Owns("lime"), "a trail isn't a skin");

            Assert.IsTrue(Shop.PressTrail(p, c, PlayerProfile.NoTrailId, ref armed), "an owned one equips on one press");
            Assert.AreEqual(PlayerProfile.NoTrailId, p.EquippedTrail);
        }

        [Test]
        public void ATrailTooDear_IsNotBought()
        {
            var c = Make(Trail("lime", 300));
            var p = Profile(299);
            string armed = null;
            Assert.AreEqual(ShopOffer.TooDear, Shop.OfferFor(p, c.Find("lime")));
            Assert.IsFalse(Shop.PressTrail(p, c, "lime", ref armed));
            Assert.IsFalse(Shop.PressTrail(p, c, "lime", ref armed));
            Assert.AreEqual(299, p.Coins);
            Assert.IsFalse(p.OwnsTrail("lime"));
            Assert.IsFalse(p.EquipTrail("lime"), "can't fly one not owned");
        }

        [Test]
        public void ADamagedSave_IsRepaired()
        {
            var p = Profile(0, new ProfileData { ownedTrails = new List<string> { "", "lime", "lime" }, equippedTrail = "ocean" });
            Assert.AreEqual(PlayerProfile.NoTrailId, p.EquippedTrail, "an unowned trail isn't flown");
            CollectionAssert.AreEqual(new[] { PlayerProfile.NoTrailId, "lime" }, p.OwnedTrails);
            var old = Profile(0, new ProfileData { ownedTrails = null, equippedTrail = null }); // a save from before trails
            Assert.AreEqual(PlayerProfile.NoTrailId, old.EquippedTrail);
        }

        [Test]
        public void CloudMerge_KeepsTrailsOwnedOnEitherSide()
        {
            var local = new ProfileData { playerId = "p", revision = 9, ownedTrails = new List<string> { "lime" }, equippedTrail = "lime" };
            var cloud = new ProfileData { playerId = "p", revision = 3, ownedTrails = new List<string> { "ocean" } };
            var r = ProfileSync.Merge(local, cloud, "p", out bool push);
            CollectionAssert.AreEquivalent(new[] { "ocean", "lime" }, r.ownedTrails);
            Assert.AreEqual("lime", r.equippedTrail);
            Assert.IsTrue(push);
        }

        [Test]
        public void CloudMerge_AGuestSave_KeepsItsEquippedTrail()
        {
            var local = new ProfileData { ownedTrails = new List<string> { "none", "lime" }, equippedTrail = "lime" };
            var cloud = new ProfileData { playerId = "p", revision = 5, ownedTrails = new List<string> { "ocean" }, equippedTrail = "ocean" };
            var r = ProfileSync.Merge(local, cloud, "p", out _);
            Assert.AreEqual("lime", r.equippedTrail);
            CollectionAssert.IsSupersetOf(r.ownedTrails, new[] { "ocean", "lime" });
        }

        [Test]
        public void ATrailStreams_OnlyFromAHealthyPlaneInTheAir()
        {
            Assert.IsTrue(PlaneTrail.ShouldEmit(true, false, BodyDamageState.Healthy, false));
            Assert.IsFalse(PlaneTrail.ShouldEmit(true, true, BodyDamageState.Healthy, false), "not on the ground");
            Assert.IsFalse(PlaneTrail.ShouldEmit(false, false, BodyDamageState.Healthy, false), "not once down");
            Assert.IsFalse(PlaneTrail.ShouldEmit(true, false, BodyDamageState.Damaged, false), "damage smoke wins");
            Assert.IsFalse(PlaneTrail.ShouldEmit(true, false, BodyDamageState.Critical, false), "damage smoke wins");
            Assert.IsFalse(PlaneTrail.ShouldEmit(true, false, BodyDamageState.Healthy, true), "a dead engine smokes black instead");
        }

        [Test]
        public void ATeamTrail_IsPaintedInTheTeamColour_WithItsFade()
        {
            var trail = new TrailCatalog.Trail { id = "team", displayName = "Team", teamTinted = true, colors = Solid(Color.white) };
            var g = PlaneTrail.Colors(trail, Color.red);
            Assert.AreEqual(Color.red.r, g.Evaluate(0.5f).r, 1e-3);
            Assert.AreEqual(0f, g.Evaluate(0.5f).g, 1e-3);
            Assert.AreEqual(1f, g.Evaluate(0f).a, 1e-3);
            Assert.AreEqual(0f, g.Evaluate(1f).a, 1e-3);
        }
    }
}
