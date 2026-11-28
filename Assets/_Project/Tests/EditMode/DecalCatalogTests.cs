using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    /// <summary>Nose art (Phase 9 cosmetics): the catalog, its atlas cells, the profile's books, the shop rules, the cloud merge.</summary>
    public class DecalCatalogTests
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
            DecalCatalog.Current = null;
            foreach (var o in _made)
                Object.DestroyImmediate(o);
            _made.Clear();
        }

        Texture2D Atlas()
        {
            var t = new Texture2D(8, 4);
            _made.Add(t);
            return t;
        }

        DecalCatalog Make(Texture2D atlas, params DecalCatalog.Decal[] decals)
        {
            var c = DecalCatalog.Create(decals, atlas);
            _made.Add(c);
            return c;
        }

        DecalCatalog Make(params DecalCatalog.Decal[] decals) => Make(Atlas(), decals);

        static DecalCatalog.Decal Decal(string id, int price, int cell) => new() { id = id, displayName = "Name", price = price, cell = cell };

        static PlayerProfile Profile(int coins, ProfileData data = null)
        {
            var p = new PlayerProfile(new MemoryStore { Data = data });
            p.AddCoins(coins);
            return p;
        }

        [Test]
        public void NoEmblem_IsAlwaysFirst_AlwaysOwned_AndWornOutOfTheBox()
        {
            var c = Make(Decal("skull", 300, 1));
            Assert.AreEqual(PlayerProfile.NoDecalId, c.Decals[0].id);
            Assert.IsFalse(c.Draws(c.Decals[0]));
            Assert.AreEqual(2, c.Decals.Count);
            var p = Profile(0);
            Assert.AreEqual(PlayerProfile.NoDecalId, p.EquippedDecal);
            Assert.IsTrue(p.OwnsDecal(PlayerProfile.NoDecalId));
        }

        [Test]
        public void UnknownIds_WearNone()
        {
            var c = Make(Decal("skull", 300, 1));
            Assert.IsTrue(c.Resolve("from-a-newer-build").IsNone);
            Assert.IsTrue(c.Resolve(null).IsNone);
            Assert.AreEqual(1, c.Resolve("skull").cell);
        }

        [Test]
        public void CellRect_ReadsLeftToRight_TopRowFirst_WithVFromTheBottom()
        {
            var c = Make(Decal("a", 0, 0), Decal("b", 0, 3), Decal("c", 0, 5));
            Assert.AreEqual(new Vector4(0f, 0.5f, 0.25f, 0.5f), c.CellRect(c.Find("a")), "cell 0 is the top left");
            Assert.AreEqual(new Vector4(0.75f, 0.5f, 0.25f, 0.5f), c.CellRect(c.Find("b")));
            Assert.AreEqual(new Vector4(0.25f, 0f, 0.25f, 0.5f), c.CellRect(c.Find("c")), "the second row is the bottom half");
        }

        [Test]
        public void Validate_CatchesAuthoringMistakes()
        {
            Assert.IsEmpty(Make(Decal("skull", 300, 1)).Validate());
            Assert.IsNotEmpty(Make(Decal("Skull ", 1, 1)).Validate());
            Assert.IsNotEmpty(Make(Decal("skull", 1, 1), Decal("skull", 2, 2)).Validate(), "an id twice");
            Assert.IsNotEmpty(Make(Decal("skull", 1, 1), Decal("bolt", 2, 1)).Validate(), "a cell twice");
            Assert.IsNotEmpty(Make(Decal("skull", 1, 8)).Validate(), "past the 4 x 2 atlas");
            Assert.IsNotEmpty(Make(Decal("skull", 1, -1)).Validate(), "an emblem with no cell");
            Assert.IsNotEmpty(Make(Decal(PlayerProfile.NoDecalId, 50, -1)).Validate(), "none must be free");
            Assert.IsNotEmpty(Make(Decal(PlayerProfile.NoDecalId, 0, 2)).Validate(), "none draws nothing");
            Assert.IsNotEmpty(Make((Texture2D)null, Decal("skull", 1, 1)).Validate(), "no atlas");
            Assert.IsNotEmpty(Make(new DecalCatalog.Decal { id = "nameless", price = 1, cell = 1 }).Validate());
        }

        [Test]
        public void TheShippedCatalog_LoadsFromResources_AndIsValid()
        {
            var shipped = Resources.Load<DecalCatalog>(DecalCatalog.ResourcePath);
            Assert.IsNotNull(shipped, "Resources/DecalCatalog is missing: run DecalCatalogBuilder.Build()");
            CollectionAssert.IsEmpty(shipped.Validate());
            Assert.GreaterOrEqual(shipped.Decals.Count, 8);
            Assert.IsNotNull(shipped.Atlas);
            Assert.IsTrue(shipped.Decals.Any(d => !d.IsNone && d.price == 0), "a free emblem");
            Assert.IsTrue(shipped.Decals.Skip(1).All(shipped.Draws), "every emblem draws");
        }

        [Test]
        public void SkinMaterial_CarriesTheEmblemsCell_AndIsSharedPerSkinAndEmblem()
        {
            var shader = Shader.Find("Winging It/Plane Skin");
            Assert.IsNotNull(shader);
            var source = new Material(shader);
            var skin = new Texture2D(4, 4);
            _made.Add(source);
            _made.Add(skin);
            var c = Make(Decal("skull", 300, 1), Decal("bolt", 300, 2));

            Assert.AreSame(source, PlaneVisuals.SkinMaterial(source, null, c, c.None), "no skin, no emblem: the factory paint");
            var skull = PlaneVisuals.SkinMaterial(source, null, c, c.Find("skull"));
            Assert.AreNotSame(source, skull);
            Assert.AreEqual(1f, skull.GetFloat("_DecalOn"));
            Assert.AreEqual(0f, skull.GetFloat("_SkinOn"), "nose art on the factory finish");
            Assert.AreEqual(c.CellRect(c.Find("skull")), skull.GetVector("_DecalRect"));
            Assert.AreSame(c.Atlas, skull.GetTexture("_DecalMap"));
            Assert.AreSame(skull, PlaneVisuals.SkinMaterial(source, null, c, c.Find("skull")), "shared, for the SRP Batcher");

            var both = PlaneVisuals.SkinMaterial(source, skin, c, c.Find("bolt"));
            Assert.AreEqual(1f, both.GetFloat("_SkinOn"));
            Assert.AreEqual(1f, both.GetFloat("_DecalOn"));
            Assert.AreNotSame(both, PlaneVisuals.SkinMaterial(source, skin, c, c.Find("skull")));
            Assert.AreEqual(0f, PlaneVisuals.SkinMaterial(source, skin).GetFloat("_DecalOn"), "a skin alone wears no emblem");
        }

        [Test]
        public void BuyingAnEmblem_TakesTheCoins_AndTheShopEquipsIt()
        {
            var c = Make(Decal("skull", 300, 1));
            var p = Profile(1000);
            string armed = null;
            Assert.AreEqual(ShopOffer.Buy, Shop.OfferFor(p, c.Find("skull")));
            Assert.IsFalse(Shop.PressDecal(p, c, "skull", ref armed), "the first press only arms");
            Assert.AreEqual(1000, p.Coins);
            Assert.IsTrue(Shop.PressDecal(p, c, "skull", ref armed));
            Assert.AreEqual(700, p.Coins);
            Assert.IsTrue(p.OwnsDecal("skull"));
            Assert.AreEqual("skull", p.EquippedDecal);
            Assert.AreEqual(PlayerProfile.DefaultSkinId, p.EquippedSkin, "buying an emblem leaves the skin alone");
            Assert.IsFalse(p.Owns("skull"), "an emblem isn't a skin");

            Assert.IsTrue(Shop.PressDecal(p, c, PlayerProfile.NoDecalId, ref armed), "an owned one equips on one press");
            Assert.AreEqual(PlayerProfile.NoDecalId, p.EquippedDecal);
        }

        [Test]
        public void AFreeEmblem_IsClaimedInOnePress_AndOneTooDearIsNotBought()
        {
            var c = Make(Decal("star", 0, 0), Decal("crown", 1200, 6));
            var p = Profile(1199);
            string armed = null;
            Assert.IsTrue(Shop.PressDecal(p, c, "star", ref armed));
            Assert.AreEqual("star", p.EquippedDecal);
            Assert.AreEqual(ShopOffer.TooDear, Shop.OfferFor(p, c.Find("crown")));
            Assert.IsFalse(Shop.PressDecal(p, c, "crown", ref armed));
            Assert.IsFalse(Shop.PressDecal(p, c, "crown", ref armed));
            Assert.AreEqual(1199, p.Coins);
            Assert.IsFalse(p.EquipDecal("crown"), "can't equip one not owned");
        }

        [Test]
        public void ADamagedSave_IsRepaired()
        {
            var p = Profile(0, new ProfileData { ownedDecals = new List<string> { "", "skull", "skull" }, equippedDecal = "crown" });
            Assert.AreEqual(PlayerProfile.NoDecalId, p.EquippedDecal, "an unowned emblem isn't equipped");
            CollectionAssert.AreEqual(new[] { PlayerProfile.NoDecalId, "skull" }, p.OwnedDecals);
            var old = Profile(0, new ProfileData { ownedDecals = null, equippedDecal = null }); // a save from before nose art
            Assert.AreEqual(PlayerProfile.NoDecalId, old.EquippedDecal);
        }

        [Test]
        public void CloudMerge_KeepsEmblemsOwnedOnEitherSide_AndAGuestsEquippedOne()
        {
            var local = new ProfileData { playerId = "p", revision = 9, ownedDecals = new List<string> { "skull" }, equippedDecal = "skull" };
            var cloud = new ProfileData { playerId = "p", revision = 3, ownedDecals = new List<string> { "bolt" } };
            var r = ProfileSync.Merge(local, cloud, "p", out bool push);
            CollectionAssert.AreEquivalent(new[] { "bolt", "skull" }, r.ownedDecals);
            Assert.AreEqual("skull", r.equippedDecal);
            Assert.IsTrue(push);

            var guest = new ProfileData { ownedDecals = new List<string> { "none", "ace" }, equippedDecal = "ace" };
            var cloud2 = new ProfileData { playerId = "p", revision = 5, ownedDecals = new List<string> { "bolt" }, equippedDecal = "bolt" };
            var g = ProfileSync.Merge(guest, cloud2, "p", out _);
            Assert.AreEqual("ace", g.equippedDecal);
            CollectionAssert.IsSupersetOf(g.ownedDecals, new[] { "bolt", "ace" });
        }
    }
}
