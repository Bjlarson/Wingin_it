using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using WingingIt.Profile;

namespace WingingIt.Tests
{
    public class ProfileSyncTests
    {
        sealed class MemoryStore : IProfileStore
        {
            public ProfileData Data;
            public ProfileData Load() => Data;
            public void Save(ProfileData data) => Data = data;
        }

        /// <summary>A cloud that answers at once (so the sync runs synchronously), and can be switched off.</summary>
        sealed class FakeCloud : ICloudProfileBackend
        {
            public string Id = "player-1";
            public string Stored;
            public bool Down;
            public readonly List<string> Writes = new();
            public Task<string> SignIn() => Down ? Task.FromException<string>(new Exception("no network")) : Task.FromResult(Id);
            public Task<string> Load() => Task.FromResult(Stored);
            public Task Save(string json)
            {
                if (Down)
                    return Task.FromException(new Exception("no network"));
                Stored = json;
                Writes.Add(json);
                return Task.CompletedTask;
            }
        }

        static ProfileData Data(int coins, int revision, string playerId, params string[] skins) =>
            new() { coins = coins, revision = revision, playerId = playerId, ownedSkins = new List<string>(skins) };

        // --- Merge ---

        [Test]
        public void NoCloudCopy_UploadsTheLocalSave_AsThisPlayers()
        {
            var r = ProfileSync.Merge(Data(120, 4, "", "jungle"), null, "p", out bool push);
            Assert.IsTrue(push);
            Assert.AreEqual(120, r.coins);
            Assert.AreEqual("p", r.playerId);
            CollectionAssert.Contains(r.ownedSkins, "jungle");
        }

        [Test]
        public void SamePlayer_HigherRevisionWins()
        {
            var r = ProfileSync.Merge(Data(300, 9, "p"), Data(100, 5, "p"), "p", out bool push);
            Assert.AreEqual(300, r.coins);
            Assert.IsTrue(push, "the newer local copy goes up");

            r = ProfileSync.Merge(Data(300, 5, "p"), Data(100, 9, "p"), "p", out push);
            Assert.AreEqual(100, r.coins);
            Assert.IsFalse(push, "the cloud already has the result");
        }

        [Test]
        public void SamePlayer_Tie_GoesToTheCloud()
        {
            var r = ProfileSync.Merge(Data(300, 7, "p"), Data(100, 7, "p"), "p", out bool push);
            Assert.AreEqual(100, r.coins);
            Assert.IsFalse(push);
        }

        [Test]
        public void SkinsOwnedOnEitherSide_AreKept()
        {
            var r = ProfileSync.Merge(Data(50, 9, "p", "default", "shark"), Data(500, 3, "p", "default", "tiger"), "p", out bool push);
            CollectionAssert.AreEquivalent(new[] { "default", "shark", "tiger" }, r.ownedSkins);
            Assert.AreEqual(50, r.coins);
            Assert.IsTrue(push);
        }

        [Test]
        public void AnotherPlayersLocalSave_LosesToTheCloud_AndKeepsNothing()
        {
            var r = ProfileSync.Merge(Data(900, 40, "someone-else", "gilded"), Data(10, 2, "p", "desert"), "p", out bool push);
            Assert.AreEqual(10, r.coins);
            CollectionAssert.DoesNotContain(r.ownedSkins, "gilded");
            Assert.AreEqual("p", r.playerId);
            Assert.IsFalse(push);
        }

        [Test]
        public void GuestSave_MeetingACloudCopy_AddsItsCoins_AndKeepsItsEquippedSkin()
        {
            var local = Data(80, 3, "", "default", "candy");
            local.equippedSkin = "candy";
            var cloud = Data(400, 12, "p", "default", "arctic");
            cloud.equippedSkin = "arctic";

            var r = ProfileSync.Merge(local, cloud, "p", out bool push);
            Assert.AreEqual(480, r.coins);
            Assert.AreEqual(13, r.revision, "newer than both, so the next sign-in elsewhere takes it");
            Assert.AreEqual("candy", r.equippedSkin);
            CollectionAssert.AreEquivalent(new[] { "default", "arctic", "candy" }, r.ownedSkins);
            Assert.IsTrue(push);
        }

        [Test]
        public void Merge_DoesNotChangeItsInputs()
        {
            var local = Data(1, 1, "");
            var cloud = Data(2, 2, "p", "tiger");
            ProfileSync.Merge(local, cloud, "p", out _);
            Assert.AreEqual("", local.playerId);
            Assert.AreEqual(2, cloud.coins);
            Assert.AreEqual(1, cloud.ownedSkins.Count);
        }

        [Test]
        public void SamePlayer_KeepsTheHigherXp_WhicheverCopyWins()
        {
            var local = Data(10, 5, "p");
            local.xp = 900;
            var cloud = Data(20, 7, "p");
            cloud.xp = 400;
            var r = ProfileSync.Merge(local, cloud, "p", out bool push);
            Assert.AreEqual(20, r.coins, "the newer cloud copy wins");
            Assert.AreEqual(900, r.xp, "but a level is never lost");
            Assert.IsTrue(push);
        }

        [Test]
        public void GuestSave_MeetingACloudCopy_AddsItsXp()
        {
            var local = Data(0, 2, "");
            local.xp = 300;
            var cloud = Data(0, 9, "p");
            cloud.xp = 1000;
            Assert.AreEqual(1300, ProfileSync.Merge(local, cloud, "p", out _).xp);
        }

        [Test]
        public void UnreadableCloudRecord_CountsAsNone()
        {
            LogAssert.ignoreFailingMessages = true;
            Assert.IsNull(ProfileSync.Parse("{not json"));
            Assert.IsNull(ProfileSync.Parse(""));
            LogAssert.ignoreFailingMessages = false;
        }

        // --- the sync loop ---

        [Test]
        public void Changes_BumpTheRevision()
        {
            var p = new PlayerProfile(new MemoryStore());
            int r = p.Revision;
            p.AddCoins(10);
            p.Equip(PlayerProfile.DefaultSkinId); // already worn: no change
            Assert.AreEqual(r + 1, p.Revision);
        }

        [Test]
        public void SignIn_UploadsAGuestSave_ThenPushesEveryChange()
        {
            var store = new MemoryStore { Data = Data(200, 5, "", "default", "desert") };
            var p = new PlayerProfile(store);
            var cloud = new FakeCloud();
            var sync = new ProfileSync(p, cloud);

            sync.Start().Wait();
            Assert.AreEqual(ProfileSync.Status.Synced, sync.State);
            Assert.AreEqual(1, cloud.Writes.Count);
            Assert.AreEqual(200, ProfileSync.Parse(cloud.Stored).coins);
            Assert.AreEqual("player-1", store.Data.playerId, "the local save now belongs to the account");

            p.AddCoins(50);
            Assert.AreEqual(2, cloud.Writes.Count);
            Assert.AreEqual(250, ProfileSync.Parse(cloud.Stored).coins);
            Assert.AreEqual(p.Revision, ProfileSync.Parse(cloud.Stored).revision);
            sync.Stop();
        }

        [Test]
        public void SignIn_TakesTheNewerCloudCopy()
        {
            var store = new MemoryStore { Data = Data(10, 2, "player-1") };
            var p = new PlayerProfile(store);
            int changed = 0;
            p.Changed += () => changed++;
            var cloud = new FakeCloud { Stored = ProfileSync.ToJson(Data(700, 30, "player-1", "default", "shark")) };
            var sync = new ProfileSync(p, cloud);

            sync.Start().Wait();
            Assert.AreEqual(700, p.Coins);
            Assert.IsTrue(p.Owns("shark"));
            Assert.AreEqual(30, p.Revision, "applying the cloud copy doesn't count as a change");
            Assert.AreEqual(700, store.Data.coins, "and it's saved locally");
            Assert.AreEqual(1, changed);
            Assert.AreEqual(0, cloud.Writes.Count, "nothing to upload");
            sync.Stop();
        }

        [Test]
        public void NoNetwork_PlaysOffline_FromTheLocalSave()
        {
            LogAssert.ignoreFailingMessages = true;
            var p = new PlayerProfile(new MemoryStore { Data = Data(42, 1, "") });
            var sync = new ProfileSync(p, new FakeCloud { Down = true });
            sync.Start().Wait();
            Assert.AreEqual(ProfileSync.Status.Offline, sync.State);
            Assert.AreEqual(42, p.Coins);
            p.AddCoins(1); // not followed: no sign-in, no pushes
            Assert.AreEqual(43, p.Coins);
            LogAssert.ignoreFailingMessages = false;
        }

        [UnityTest]
        public System.Collections.IEnumerator FailedPush_IsRetried_WithTheLatestRecord()
        {
            LogAssert.ignoreFailingMessages = true;
            var p = new PlayerProfile(new MemoryStore { Data = Data(0, 1, "player-1") });
            var cloud = new FakeCloud { Stored = ProfileSync.ToJson(Data(0, 1, "player-1")) };
            var retry = new TaskCompletionSource<bool>();
            var sync = new ProfileSync(p, cloud, () => retry.Task);
            sync.Start().Wait();
            Assert.AreEqual(ProfileSync.Status.Synced, sync.State);
            cloud.Writes.Clear(); // sign-in uploaded the repaired record (the default skin added)

            cloud.Down = true;
            p.AddCoins(5);
            Assert.AreEqual(ProfileSync.Status.Offline, sync.State);
            p.AddCoins(7); // folded into the retry, no second loop
            Assert.AreEqual(0, cloud.Writes.Count);

            cloud.Down = false;
            retry.SetResult(true); // the push resumes on the main thread's next update
            for (int i = 0; i < 100 && cloud.Writes.Count == 0; i++)
                yield return null;
            Assert.AreEqual(1, cloud.Writes.Count, "one write carries both changes");
            Assert.AreEqual(12, ProfileSync.Parse(cloud.Stored).coins);
            Assert.AreEqual(ProfileSync.Status.Synced, sync.State);
            LogAssert.ignoreFailingMessages = false;
            sync.Stop();
        }
    }
}
