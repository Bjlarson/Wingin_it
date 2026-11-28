using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    public class PlayerProfileTests
    {
        sealed class MemoryStore : IProfileStore
        {
            public ProfileData Data;
            public int Saves;
            public ProfileData Load() => Data;
            public void Save(ProfileData data)
            {
                Data = data;
                Saves++;
            }
        }

        sealed class FailingStore : IProfileStore
        {
            public ProfileData Load() => null;
            public void Save(ProfileData data) => throw new IOException("disk full");
        }

        string _dir;

        [SetUp]
        public void SetUp() => _dir = Path.Combine(Path.GetTempPath(), "WingingItProfileTests", Path.GetRandomFileName());

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir))
                Directory.Delete(_dir, true);
        }

        [Test]
        public void ANewProfile_HasNoCoins_AndWearsTheOwnedDefaultSkin()
        {
            var p = new PlayerProfile(new MemoryStore());
            Assert.AreEqual(0, p.Coins);
            Assert.AreEqual(PlayerProfile.DefaultSkinId, p.EquippedSkin);
            Assert.IsTrue(p.Owns(PlayerProfile.DefaultSkinId));
            CollectionAssert.AreEqual(new[] { PlayerProfile.DefaultSkinId }, p.OwnedSkins);
            Assert.IsFalse(p.Owns(null));
        }

        [Test]
        public void AddCoins_SavesAndAnnounces_AndStopsAtTheTop()
        {
            var store = new MemoryStore();
            var p = new PlayerProfile(store);
            int changes = 0;
            p.Changed += () => changes++;

            p.AddCoins(120);
            Assert.AreEqual(120, p.Coins);
            Assert.AreEqual(120, store.Data.coins);
            Assert.AreEqual(1, changes);

            p.AddCoins(0);
            Assert.AreEqual(1, store.Saves, "nothing earned, nothing saved");

            p.AddCoins(int.MaxValue);
            Assert.AreEqual(int.MaxValue, p.Coins, "no wrap to negative");
            Assert.Throws<System.ArgumentOutOfRangeException>(() => p.AddCoins(-5));
        }

        [Test]
        public void TryBuy_SpendsCoins_OnlyWhenAffordable_AndOnlyOnce()
        {
            var store = new MemoryStore();
            var p = new PlayerProfile(store);
            p.AddCoins(300);

            Assert.IsFalse(p.TryBuy("tiger", 500), "can't afford");
            Assert.AreEqual(300, p.Coins);
            Assert.IsFalse(p.Owns("tiger"));

            Assert.IsTrue(p.TryBuy("tiger", 250));
            Assert.AreEqual(50, p.Coins);
            Assert.IsTrue(p.Owns("tiger"));
            Assert.AreEqual(PlayerProfile.DefaultSkinId, p.EquippedSkin, "buying doesn't equip");
            CollectionAssert.Contains(store.Data.ownedSkins, "tiger");

            int saves = store.Saves;
            Assert.IsFalse(p.TryBuy("tiger", 0), "already owned");
            Assert.IsFalse(p.TryBuy(PlayerProfile.DefaultSkinId, 0), "the default is always owned");
            Assert.AreEqual(saves, store.Saves);

            Assert.IsTrue(p.TryBuy("starter", 0), "free skins are claimed the same way");
            Assert.AreEqual(50, p.Coins);
            Assert.Throws<System.ArgumentOutOfRangeException>(() => p.TryBuy("x", -1));
            Assert.Throws<System.ArgumentException>(() => p.TryBuy("", 10));
        }

        [Test]
        public void Equip_OnlyOwnedSkins()
        {
            var store = new MemoryStore();
            var p = new PlayerProfile(store);
            p.AddCoins(100);

            Assert.IsFalse(p.Equip("tiger"));
            Assert.AreEqual(PlayerProfile.DefaultSkinId, p.EquippedSkin);

            p.TryBuy("tiger", 100);
            Assert.IsTrue(p.Equip("tiger"));
            Assert.AreEqual("tiger", p.EquippedSkin);
            Assert.AreEqual("tiger", store.Data.equippedSkin);

            int saves = store.Saves;
            Assert.IsTrue(p.Equip("tiger"), "re-equipping is fine");
            Assert.AreEqual(saves, store.Saves, "and saves nothing");
            Assert.IsTrue(p.Equip(PlayerProfile.DefaultSkinId));
        }

        [Test]
        public void ADamagedSave_IsRepairedOnLoad()
        {
            var store = new MemoryStore
            {
                Data = new ProfileData
                {
                    coins = -40,
                    ownedSkins = new List<string> { "tiger", "", null, "tiger", PlayerProfile.DefaultSkinId },
                    equippedSkin = "stolen",
                },
            };
            var p = new PlayerProfile(store);
            Assert.AreEqual(0, p.Coins);
            CollectionAssert.AreEqual(new[] { PlayerProfile.DefaultSkinId, "tiger" }, p.OwnedSkins);
            Assert.AreEqual(PlayerProfile.DefaultSkinId, p.EquippedSkin, "an unowned equipped skin falls back to the default");

            store.Data = new ProfileData { ownedSkins = null, equippedSkin = null };
            p = new PlayerProfile(store);
            Assert.AreEqual(PlayerProfile.DefaultSkinId, p.EquippedSkin);
        }

        [Test]
        public void TheProfile_DoesntShareItsRecord_WithTheStore()
        {
            var store = new MemoryStore();
            var p = new PlayerProfile(store);
            p.AddCoins(10);
            store.Data.coins = 9999;
            Assert.AreEqual(10, p.Coins);

            var snap = p.Snapshot();
            snap.ownedSkins.Add("free");
            Assert.IsFalse(p.Owns("free"));
        }

        [Test]
        public void AFailedSave_KeepsTheChangeForThisSession()
        {
            var p = new PlayerProfile(new FailingStore());
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"\[Profile\] Couldn't save"));
            p.AddCoins(25);
            Assert.AreEqual(25, p.Coins);
        }

        [Test]
        public void JsonFile_RoundTrips_AndCreatesItsFolder()
        {
            string path = Path.Combine(_dir, "nested", JsonFileProfileStore.FileName);
            var store = new JsonFileProfileStore(path);
            Assert.IsNull(store.Load(), "nothing saved yet");

            var p = new PlayerProfile(store);
            p.AddCoins(500);
            p.TryBuy("checkers", 200);
            p.Equip("checkers");
            Assert.IsTrue(File.Exists(path));
            Assert.IsFalse(File.Exists(path + ".tmp"));

            var reloaded = new PlayerProfile(new JsonFileProfileStore(path));
            Assert.AreEqual(300, reloaded.Coins);
            Assert.IsTrue(reloaded.Owns("checkers"));
            Assert.AreEqual("checkers", reloaded.EquippedSkin);
        }

        [Test]
        public void JsonFile_FallsBackToTheTempFile_AfterACrashMidSwap()
        {
            string path = Path.Combine(_dir, JsonFileProfileStore.FileName);
            new JsonFileProfileStore(path).Save(new ProfileData { coins = 77 });
            File.Move(path, path + ".tmp"); // as if the old file was deleted and the move never happened

            Assert.AreEqual(77, new PlayerProfile(new JsonFileProfileStore(path)).Coins);
        }

        [Test]
        public void JsonFile_KeepsACorruptSaveAside()
        {
            string path = Path.Combine(_dir, JsonFileProfileStore.FileName);
            Directory.CreateDirectory(_dir);
            File.WriteAllText(path, "{ not json");

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"\[Profile\] Couldn't read"));
            var p = new PlayerProfile(new JsonFileProfileStore(path));
            Assert.AreEqual(0, p.Coins);
            Assert.AreEqual("{ not json", File.ReadAllText(path + ".corrupt"));
        }

        [Test]
        public void JsonFile_AnOlderSaveMissingFields_KeepsTheirDefaults()
        {
            string path = Path.Combine(_dir, JsonFileProfileStore.FileName);
            Directory.CreateDirectory(_dir);
            File.WriteAllText(path, "{\"coins\": 42}");

            var p = new PlayerProfile(new JsonFileProfileStore(path));
            Assert.AreEqual(42, p.Coins);
            Assert.AreEqual(PlayerProfile.DefaultSkinId, p.EquippedSkin);
        }
    }
}
