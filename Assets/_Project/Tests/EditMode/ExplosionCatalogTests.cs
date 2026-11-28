using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WingingIt.Effects;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    /// <summary>Shoot-down blasts (Phase 9 cosmetics): the catalog, the profile's books, the shop rules and the cloud merge.</summary>
    public class ExplosionCatalogTests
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
            ExplosionCatalog.Current = null;
            foreach (var o in _made)
                Object.DestroyImmediate(o);
            _made.Clear();
        }

        ExplosionCatalog Make(params ExplosionCatalog.Explosion[] blasts)
        {
            var c = ExplosionCatalog.Create(blasts);
            _made.Add(c);
            return c;
        }

        static ExplosionCatalog.Explosion Blast(string id, int price, VfxKind effect = VfxKind.BlastConfetti) =>
            new() { id = id, displayName = "Name", price = price, effect = effect };

        static PlayerProfile Profile(int coins, ProfileData data = null)
        {
            var p = new PlayerProfile(new MemoryStore { Data = data });
            p.AddCoins(coins);
            return p;
        }

        [Test]
        public void TheClassicBlast_IsAlwaysFirst_AlwaysOwned_AndWornOutOfTheBox()
        {
            var c = Make(Blast("confetti", 600));
            Assert.AreEqual(PlayerProfile.DefaultExplosionId, c.Explosions[0].id);
            Assert.AreEqual(VfxKind.ExplosionPlane, c.Explosions[0].effect);
            Assert.AreEqual(2, c.Explosions.Count);
            var p = Profile(0);
            Assert.AreEqual(PlayerProfile.DefaultExplosionId, p.EquippedExplosion);
            Assert.IsTrue(p.OwnsExplosion(PlayerProfile.DefaultExplosionId));
        }

        [Test]
        public void UnknownIds_BlowUpTheUsualWay()
        {
            var c = Make(Blast("confetti", 600));
            Assert.AreEqual(VfxKind.ExplosionPlane, c.Resolve("from-a-newer-build").effect);
            Assert.AreEqual(VfxKind.ExplosionPlane, c.Resolve(null).effect);
            Assert.AreEqual(VfxKind.BlastConfetti, c.Resolve("confetti").effect);
        }

        [Test]
        public void Validate_CatchesAuthoringMistakes()
        {
            Assert.IsEmpty(Make(Blast("confetti", 600)).Validate());
            Assert.IsNotEmpty(Make(Blast("Confetti ", 1)).Validate());
            Assert.IsNotEmpty(Make(Blast("confetti", 1), Blast("confetti", 2)).Validate());
            Assert.IsNotEmpty(Make(Blast(PlayerProfile.DefaultExplosionId, 50, VfxKind.ExplosionPlane)).Validate(), "classic must be free");
            Assert.IsNotEmpty(Make(Blast(PlayerProfile.DefaultExplosionId, 0, VfxKind.BlastPoof)).Validate(), "classic is the usual blast");
            Assert.IsNotEmpty(Make(Blast("smoky", 100, VfxKind.DamageSmokeHeavy)).Validate(), "a loop isn't a blast");
            Assert.IsNotEmpty(Make(Blast("hit", 100, VfxKind.BulletHitPlane)).Validate(), "a bullet hit isn't a blast");
            Assert.IsNotEmpty(Make(new ExplosionCatalog.Explosion { id = "nameless", price = 1, effect = VfxKind.BlastPoof }).Validate());
        }

        [Test]
        public void OnlyTheTeamBlast_TakesTheTeamColour()
        {
            Assert.IsTrue(Blast("team", 0, VfxKind.BlastTeam).TeamTinted);
            Assert.IsFalse(Blast("confetti", 0).TeamTinted);
        }

        [Test]
        public void CosmeticBlasts_AreOneShots()
        {
            foreach (var kind in ExplosionCatalog.Effects)
                Assert.IsFalse(VfxKinds.IsLoop(kind), $"{kind} must recycle itself");
            Assert.IsTrue(VfxKinds.IsLoop(VfxKind.DamageSmokeLight));
            Assert.IsTrue(VfxKinds.IsLoop(VfxKind.BoatWake));
        }

        [Test]
        public void TheShippedCatalog_LoadsFromResources_AndIsValid()
        {
            var shipped = Resources.Load<ExplosionCatalog>(ExplosionCatalog.ResourcePath);
            Assert.IsNotNull(shipped, "Resources/ExplosionCatalog is missing: run ExplosionCatalogBuilder.Build()");
            CollectionAssert.IsEmpty(shipped.Validate());
            Assert.GreaterOrEqual(shipped.Explosions.Count, 5);
            Assert.IsTrue(shipped.Explosions.Any(e => e.TeamTinted && e.price == 0), "a free team-colour blast");
            foreach (var kind in new[] { VfxKind.BlastConfetti, VfxKind.BlastPoof, VfxKind.BlastFireworks, VfxKind.BlastKapow,
                         VfxKind.BlastZap, VfxKind.BlastFeathers })
                Assert.IsTrue(shipped.Explosions.Any(e => e.effect == kind && e.price > 0), $"{kind} is on sale");
            Assert.IsTrue(shipped.Explosions.Any(e => e.effect == VfxKind.BlastFireball && e.price == 0),
                "the old fiery blast is a free pick now the default is the cartoon cloud");
        }

        [Test]
        public void TheVfxLibrary_HasEveryBlastsEffect()
        {
            var library = Resources.Load<VfxLibrary>(VfxLibrary.ResourcePath);
            Assert.IsNotNull(library, "Resources/VfxLibrary is missing: rebuild the VFX pack");
            foreach (var kind in ExplosionCatalog.Effects)
                Assert.IsNotNull(library.Get(kind), $"no {kind} prefab: rebuild the VFX pack (VfxBuilder)");
        }

        [Test]
        public void BuyingABlast_TakesTheCoins_AndTheShopEquipsIt()
        {
            var c = Make(Blast("confetti", 600));
            var p = Profile(1000);
            string armed = null;
            Assert.AreEqual(ShopOffer.Buy, Shop.OfferFor(p, c.Find("confetti")));
            Assert.IsFalse(Shop.PressExplosion(p, c, "confetti", ref armed), "the first press only arms");
            Assert.AreEqual(1000, p.Coins);
            Assert.IsTrue(Shop.PressExplosion(p, c, "confetti", ref armed));
            Assert.AreEqual(400, p.Coins);
            Assert.IsTrue(p.OwnsExplosion("confetti"));
            Assert.AreEqual("confetti", p.EquippedExplosion);
            Assert.AreEqual(PlayerProfile.NoTrailId, p.EquippedTrail, "buying a blast leaves the trail alone");
            Assert.IsFalse(p.OwnsTrail("confetti"), "a blast isn't a trail");

            Assert.IsTrue(Shop.PressExplosion(p, c, PlayerProfile.DefaultExplosionId, ref armed), "an owned one equips on one press");
            Assert.AreEqual(PlayerProfile.DefaultExplosionId, p.EquippedExplosion);
        }

        [Test]
        public void AFreeBlast_IsClaimedInOnePress()
        {
            var c = Make(Blast("team", 0, VfxKind.BlastTeam));
            var p = Profile(0);
            string armed = null;
            Assert.IsTrue(Shop.PressExplosion(p, c, "team", ref armed));
            Assert.AreEqual("team", p.EquippedExplosion);
        }

        [Test]
        public void ABlastTooDear_IsNotBought()
        {
            var c = Make(Blast("confetti", 600));
            var p = Profile(599);
            string armed = null;
            Assert.AreEqual(ShopOffer.TooDear, Shop.OfferFor(p, c.Find("confetti")));
            Assert.IsFalse(Shop.PressExplosion(p, c, "confetti", ref armed));
            Assert.IsFalse(Shop.PressExplosion(p, c, "confetti", ref armed));
            Assert.AreEqual(599, p.Coins);
            Assert.IsFalse(p.EquipExplosion("confetti"), "can't equip one not owned");
        }

        [Test]
        public void ADamagedSave_IsRepaired()
        {
            var p = Profile(0, new ProfileData { ownedExplosions = new List<string> { "", "poof", "poof" }, equippedExplosion = "fireworks" });
            Assert.AreEqual(PlayerProfile.DefaultExplosionId, p.EquippedExplosion, "an unowned blast isn't equipped");
            CollectionAssert.AreEqual(new[] { PlayerProfile.DefaultExplosionId, "poof" }, p.OwnedExplosions);
            var old = Profile(0, new ProfileData { ownedExplosions = null, equippedExplosion = null }); // a save from before blasts
            Assert.AreEqual(PlayerProfile.DefaultExplosionId, old.EquippedExplosion);
        }

        [Test]
        public void CloudMerge_KeepsBlastsOwnedOnEitherSide()
        {
            var local = new ProfileData { playerId = "p", revision = 9, ownedExplosions = new List<string> { "poof" }, equippedExplosion = "poof" };
            var cloud = new ProfileData { playerId = "p", revision = 3, ownedExplosions = new List<string> { "confetti" } };
            var r = ProfileSync.Merge(local, cloud, "p", out bool push);
            CollectionAssert.AreEquivalent(new[] { "confetti", "poof" }, r.ownedExplosions);
            Assert.AreEqual("poof", r.equippedExplosion);
            Assert.IsTrue(push);
        }

        [Test]
        public void CloudMerge_AGuestSave_KeepsItsEquippedBlast()
        {
            var local = new ProfileData { ownedExplosions = new List<string> { "classic", "poof" }, equippedExplosion = "poof" };
            var cloud = new ProfileData { playerId = "p", revision = 5, ownedExplosions = new List<string> { "confetti" }, equippedExplosion = "confetti" };
            var r = ProfileSync.Merge(local, cloud, "p", out _);
            Assert.AreEqual("poof", r.equippedExplosion);
            CollectionAssert.IsSupersetOf(r.ownedExplosions, new[] { "confetti", "poof" });
        }
    }
}
