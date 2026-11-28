using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace WingingIt.Profile
{
    /// <summary>
    /// The cloud service the profile syncs with: sign in, then read and write one JSON record for that player.
    /// <c>WingingIt.Cloud</c> implements it on Unity Authentication + Cloud Save; tests use a fake. Every call may
    /// throw when the network or the service is down.
    /// </summary>
    public interface ICloudProfileBackend
    {
        /// <summary>Signs in (anonymously, reusing this device's session) and returns the player id.</summary>
        Task<string> SignIn();
        /// <summary>The player's saved record, or null if they've never saved one.</summary>
        Task<string> Load();
        Task Save(string json);
    }

    /// <summary>
    /// Keeps the local profile and the player's cloud copy in step (Phase 9: cloud save). At sign-in the two copies are
    /// merged (<see cref="Merge"/>) and the result goes to both; after that every change is pushed, one write at a
    /// time, later changes folded into the next write. When the cloud can't be reached the game carries on from the
    /// local copy and the push is retried. Coins and skins are still earned and spent on the client: the server-side
    /// payout is a later Phase 9 step.
    /// </summary>
    public sealed class ProfileSync
    {
        public enum Status { Off, SigningIn, Synced, Saving, Offline }

        /// <summary>Seconds between retries of a failed push.</summary>
        public const float RetrySeconds = 30f;

        static ProfileSync s_current;

        readonly PlayerProfile _profile;
        readonly ICloudProfileBackend _backend;
        readonly Func<Task> _retryWait;
        bool _dirty;
        bool _pushing;
        string _lastPushed;

        /// <param name="retryWait">What a failed push waits on before retrying; tests pass one they finish themselves.</param>
        public ProfileSync(PlayerProfile profile, ICloudProfileBackend backend, Func<Task> retryWait = null)
        {
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            _retryWait = retryWait ?? (() => Task.Delay(TimeSpan.FromSeconds(RetrySeconds)));
        }

        /// <summary>The running sync for <see cref="PlayerProfile.Current"/>, or null when the game plays offline only.</summary>
        public static ProfileSync Current => s_current;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_current = null;

        public Status State { get; private set; } = Status.Off;
        /// <summary>The signed-in player's id, or null before sign-in.</summary>
        public string PlayerId { get; private set; }

        /// <summary>Raised when <see cref="State"/> changes.</summary>
        public event Action StateChanged;

        /// <summary>
        /// Starts syncing <see cref="PlayerProfile.Current"/> through <paramref name="backend"/> (called once at boot by
        /// the cloud assembly). Returns the sync, already signing in.
        /// </summary>
        public static ProfileSync Begin(ICloudProfileBackend backend)
        {
            if (s_current != null)
                return s_current;
            s_current = new ProfileSync(PlayerProfile.Current, backend);
            _ = s_current.Start();
            return s_current;
        }

        /// <summary>Signs in, merges the two copies, then follows every change. Never throws: failures leave it <see cref="Status.Offline"/>.</summary>
        public async Task Start()
        {
            SetState(Status.SigningIn);
            ProfileData cloud;
            try
            {
                PlayerId = await _backend.SignIn();
                cloud = Parse(await _backend.Load());
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Cloud] Couldn't reach the cloud save ({e.Message}); playing from the local save");
                SetState(Status.Offline);
                return;
            }

            // read the local copy only now, so changes made while signing in aren't lost
            var local = _profile.Snapshot();
            var merged = Merge(local, cloud, PlayerId, out bool push);
            string mergedJson = ToJson(merged);
            if (mergedJson != ToJson(local))
                _profile.ApplySynced(merged);
            Debug.Log($"[Cloud] signed in as {PlayerId}: local r{local.revision} ({local.coins} coins), " +
                      $"cloud {(cloud != null ? $"r{cloud.revision} ({cloud.coins} coins)" : "empty")} -> r{merged.revision} " +
                      $"({merged.coins} coins, {merged.xp} xp, {merged.ownedSkins.Count} skins){(push ? ", uploading" : "")}");
            _lastPushed = push ? null : ToJson(cloud);
            _profile.Changed += OnChanged;
            if (push)
                OnChanged();
            else
                SetState(Status.Synced);
        }

        /// <summary>Stops following the profile (tests, or a sign-out later).</summary>
        public void Stop()
        {
            _profile.Changed -= OnChanged;
            SetState(Status.Off);
            if (s_current == this)
                s_current = null;
        }

        void OnChanged()
        {
            _dirty = true;
            if (!_pushing)
                _ = PushLoop();
        }

        async Task PushLoop()
        {
            _pushing = true;
            try
            {
                while (_dirty)
                {
                    _dirty = false;
                    var data = _profile.Snapshot();
                    data.playerId = PlayerId;
                    string json = ToJson(data);
                    if (json == _lastPushed)
                        continue;
                    SetState(Status.Saving);
                    try
                    {
                        await _backend.Save(json);
                        _lastPushed = json;
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[Cloud] Couldn't save to the cloud ({e.Message}); retrying in {RetrySeconds:0} s");
                        SetState(Status.Offline);
                        _dirty = true;
                        await _retryWait();
                        if (State == Status.Off)
                            return; // stopped while waiting
                    }
                }
                if (State != Status.Off)
                    SetState(Status.Synced);
            }
            finally
            {
                _pushing = false;
            }
        }

        void SetState(Status s)
        {
            if (State == s)
                return;
            State = s;
            StateChanged?.Invoke();
        }

        public static string ToJson(ProfileData d) => d == null ? null : JsonUtility.ToJson(d);

        /// <summary>A cloud record, or null if there's none or it can't be read (then the local copy is uploaded over it).</summary>
        public static ProfileData Parse(string json)
        {
            if (string.IsNullOrEmpty(json))
                return null;
            try
            {
                var d = new ProfileData();
                JsonUtility.FromJsonOverwrite(json, d);
                return d;
            }
            catch (ArgumentException e)
            {
                Debug.LogWarning($"[Cloud] The cloud save can't be read ({e.Message}); replacing it with the local save");
                return null;
            }
        }

        /// <summary>
        /// Merges this device's save with the player's cloud copy. Pure, so it's EditMode-tested.
        /// <list type="bullet">
        /// <item>No cloud copy yet: the local save is uploaded as this player's (a guest's progress carries over).</item>
        /// <item>The local save is another player's (signed in to a different account here): the cloud copy wins outright.</item>
        /// <item>The same player: the copy with the higher revision wins, ties go to the cloud.</item>
        /// <item>A guest save meeting an existing cloud copy (account linking, later): the guest's coins and XP are added
        /// to the cloud's.</item>
        /// </list>
        /// Skins, trails, blasts and emblems owned on either side are kept unless the local save is another player's: a bought skin is never lost.
        /// Likewise the same player's XP is the higher of the two copies, so a level is never lost either.
        /// </summary>
        /// <param name="push">True when the cloud copy should be replaced with the result.</param>
        public static ProfileData Merge(ProfileData local, ProfileData cloud, string playerId, out bool push)
        {
            local = local?.Clone() ?? new ProfileData();
            if (cloud == null)
            {
                local.playerId = playerId;
                push = true;
                return local;
            }
            string cloudJson = ToJson(cloud);
            cloud = cloud.Clone();
            cloud.playerId = playerId;

            bool guest = string.IsNullOrEmpty(local.playerId);
            if (!guest && local.playerId != playerId)
            {
                push = false;
                return cloud;
            }

            ProfileData result;
            if (guest)
            {
                result = cloud;
                result.coins = (int)Math.Min((long)cloud.coins + Math.Max(0, local.coins), int.MaxValue);
                result.xp = (int)Math.Min((long)Math.Max(0, cloud.xp) + Math.Max(0, local.xp), int.MaxValue);
                result.revision = Math.Max(local.revision, cloud.revision) + 1;
                if (Owned(local, local.equippedSkin) && local.equippedSkin != PlayerProfile.DefaultSkinId)
                    result.equippedSkin = local.equippedSkin;
                if (local.ownedTrails != null && local.ownedTrails.Contains(local.equippedTrail)
                    && local.equippedTrail != PlayerProfile.NoTrailId)
                    result.equippedTrail = local.equippedTrail;
                if (local.ownedExplosions != null && local.ownedExplosions.Contains(local.equippedExplosion)
                    && local.equippedExplosion != PlayerProfile.DefaultExplosionId)
                    result.equippedExplosion = local.equippedExplosion;
                if (local.ownedDecals != null && local.ownedDecals.Contains(local.equippedDecal)
                    && local.equippedDecal != PlayerProfile.NoDecalId)
                    result.equippedDecal = local.equippedDecal;
            }
            else
            {
                int xp = Math.Max(local.xp, cloud.xp);
                result = local.revision > cloud.revision ? local : cloud;
                result.xp = xp;
            }
            result.playerId = playerId;
            // the later claim wins, so a gift can't be taken once on each device inside one interval
            result.lastGiftUtcTicks = Math.Max(local.lastGiftUtcTicks, cloud.lastGiftUtcTicks);
            result.ownedSkins = Union(cloud.ownedSkins, local.ownedSkins);
            // "none" is always owned, so it's left implied: a cloud copy from before trails (no list) then needs no upload
            result.ownedTrails = Union(cloud.ownedTrails, local.ownedTrails);
            result.ownedTrails.Remove(PlayerProfile.NoTrailId);
            result.ownedExplosions = Union(cloud.ownedExplosions, local.ownedExplosions); // likewise "classic"
            result.ownedExplosions.Remove(PlayerProfile.DefaultExplosionId);
            result.ownedDecals = Union(cloud.ownedDecals, local.ownedDecals); // likewise "none"
            result.ownedDecals.Remove(PlayerProfile.NoDecalId);
            // a purchase granted on either copy stays granted, so a restore on another device can't pay it again
            result.grantedPurchases = Union(cloud.grantedPurchases, local.grantedPurchases);
            push = ToJson(result) != cloudJson;
            return result;
        }

        static bool Owned(ProfileData d, string id) =>
            id == PlayerProfile.DefaultSkinId || (d.ownedSkins != null && d.ownedSkins.Contains(id));

        static List<string> Union(List<string> a, List<string> b)
        {
            var all = new List<string>();
            foreach (var list in new[] { a, b })
                if (list != null)
                    foreach (string id in list)
                        if (!string.IsNullOrEmpty(id) && !all.Contains(id))
                            all.Add(id);
            return all;
        }
    }
}
