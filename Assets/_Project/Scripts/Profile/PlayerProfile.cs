using System;
using System.Collections.Generic;
using UnityEngine;

namespace WingingIt.Profile
{
    /// <summary>
    /// The player's saved progress as one plain record. Field names are the save format: renaming one loses it for
    /// existing players. Phase 9's cloud save stores the same record.
    /// </summary>
    [Serializable]
    public sealed class ProfileData
    {
        /// <summary>Bumped when a field's meaning changes, so a load can migrate older saves.</summary>
        public int version = PlayerProfile.SaveVersion;
        public int coins;
        /// <summary>Skin ids bought (or given). The default skin is always owned, listed or not.</summary>
        public List<string> ownedSkins = new();
        public string equippedSkin = PlayerProfile.DefaultSkinId;
        /// <summary>Bumped by every change, so the cloud sync can tell which of two copies is newer.</summary>
        public int revision;
        /// <summary>The cloud account (Unity Authentication player id) this save was last synced with; blank for a guest save.</summary>
        public string playerId = "";
        /// <summary>Total player XP ever earned; the level is worked out from it (<see cref="LevelRates"/>).</summary>
        public int xp;
        /// <summary>Smoke trail ids bought (or given). "No trail" is always owned, listed or not.</summary>
        public List<string> ownedTrails = new();
        public string equippedTrail = PlayerProfile.NoTrailId;

        public ProfileData Clone() => new()
        {
            version = version,
            coins = coins,
            ownedSkins = new List<string>(ownedSkins ?? new List<string>()),
            equippedSkin = equippedSkin,
            revision = revision,
            playerId = playerId,
            xp = xp,
            ownedTrails = new List<string>(ownedTrails ?? new List<string>()),
            equippedTrail = equippedTrail,
        };
    }

    /// <summary>
    /// Where the profile is kept on this device (<see cref="JsonFileProfileStore"/>). The cloud copy sits on top of it:
    /// <see cref="ProfileSync"/> merges the two at sign-in and pushes every change, so the game always plays from the
    /// local copy and never waits on the network.
    /// </summary>
    public interface IProfileStore
    {
        /// <summary>The saved profile, or null if nothing's saved (or the save can't be read).</summary>
        ProfileData Load();
        void Save(ProfileData data);
    }

    /// <summary>
    /// The player's coins, skins and smoke trails (see Design/development-plan.md#phase-9a--plane-skins-first-slice-decided-2026-11-03).
    /// Every change goes through <see cref="AddCoins"/>, <see cref="TryBuy"/>, <see cref="Grant"/>, <see cref="Equip"/> or
    /// their trail twins, which check it,
    /// save and raise <see cref="Changed"/>. Prices come from the caller (the skin catalog); this only keeps the books.
    /// Pure apart from the store, so it's EditMode-testable.
    /// </summary>
    public sealed class PlayerProfile
    {
        public const int SaveVersion = 1;
        /// <summary>The skin every plane wears out of the box: always owned, and what an unknown equipped id falls back to.</summary>
        public const string DefaultSkinId = "default";
        /// <summary>The trail every plane has out of the box (none at all): always owned, and the fallback for an unknown id.</summary>
        public const string NoTrailId = "none";

        static PlayerProfile s_instance;

        readonly IProfileStore _store;
        readonly ProfileData _data;

        public PlayerProfile(IProfileStore store)
        {
            _store = store;
            _data = store?.Load()?.Clone() ?? new ProfileData();
            Sanitize(_data);
        }

        /// <summary>The player's profile, loaded from the local save on first use.</summary>
        public static PlayerProfile Current => s_instance ??= new PlayerProfile(new JsonFileProfileStore(JsonFileProfileStore.DefaultPath));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_instance = null;

        /// <summary>Swaps <see cref="Current"/> (tests: a profile in memory, nothing written to disk). Null reloads the saved one.</summary>
        public static void UseForTests(PlayerProfile profile) => s_instance = profile;

        /// <summary>Raised after every change.</summary>
        public event Action Changed;

        public int Coins => _data.coins;
        public string EquippedSkin => _data.equippedSkin;
        /// <summary>The owned skin ids, the default first.</summary>
        public IReadOnlyList<string> OwnedSkins => _data.ownedSkins;
        /// <summary>How many changes this save has seen (see <see cref="ProfileData.revision"/>).</summary>
        public int Revision => _data.revision;
        /// <summary>Total player XP (see <see cref="ProfileData.xp"/>).</summary>
        public int Xp => _data.xp;
        /// <summary>The player's level, from <see cref="Xp"/> on the current <see cref="LevelRates"/>.</summary>
        public int Level => LevelRates.Current.LevelAt(_data.xp);

        public bool Owns(string skinId) => skinId == DefaultSkinId || (skinId != null && _data.ownedSkins.Contains(skinId));

        public string EquippedTrail => _data.equippedTrail;
        /// <summary>The owned trail ids, "none" first.</summary>
        public IReadOnlyList<string> OwnedTrails => _data.ownedTrails;
        public bool OwnsTrail(string trailId) => trailId == NoTrailId || (trailId != null && _data.ownedTrails.Contains(trailId));

        /// <summary>A copy of the saved record (for the cloud save or a debug view); changing it changes nothing.</summary>
        public ProfileData Snapshot() => _data.Clone();

        /// <summary>Adds earned coins (a match payout, later a coin pack). Stops at int.MaxValue rather than wrapping.</summary>
        public void AddCoins(int amount)
        {
            if (amount < 0)
                throw new ArgumentOutOfRangeException(nameof(amount), amount, "Spend coins with TryBuy");
            if (amount == 0)
                return;
            _data.coins = (int)Math.Min((long)_data.coins + amount, int.MaxValue);
            Commit();
        }

        /// <summary>
        /// Adds earned XP and, in the same save, the coins for any levels it brought (<see cref="LevelRates.Award"/>).
        /// Both stop at int.MaxValue rather than wrapping.
        /// </summary>
        public void AddXp(int xp, int levelCoins = 0)
        {
            if (xp < 0)
                throw new ArgumentOutOfRangeException(nameof(xp), xp, "XP is never taken away");
            if (levelCoins < 0)
                throw new ArgumentOutOfRangeException(nameof(levelCoins), levelCoins, "Spend coins with TryBuy");
            if (xp == 0 && levelCoins == 0)
                return;
            _data.xp = (int)Math.Min((long)_data.xp + xp, int.MaxValue);
            _data.coins = (int)Math.Min((long)_data.coins + levelCoins, int.MaxValue);
            Commit();
        }

        /// <summary>
        /// Buys a skin: false (and nothing changes) if it's already owned or the player can't afford it. Free skins
        /// (price 0) are claimed this way too. Doesn't equip it.
        /// </summary>
        public bool TryBuy(string skinId, int price)
        {
            if (string.IsNullOrEmpty(skinId))
                throw new ArgumentException("No skin id", nameof(skinId));
            if (price < 0)
                throw new ArgumentOutOfRangeException(nameof(price), price, "A price can't be negative");
            if (Owns(skinId) || _data.coins < price)
                return false;
            _data.coins -= price;
            _data.ownedSkins.Add(skinId);
            Commit();
            return true;
        }

        /// <summary>Gives a skin for free (a reward): false (and nothing changes) if it's already owned. Doesn't equip it.</summary>
        public bool Grant(string skinId) => TryBuy(skinId, 0);

        /// <summary>Buys a smoke trail, as <see cref="TryBuy"/> does a skin. Doesn't equip it.</summary>
        public bool TryBuyTrail(string trailId, int price)
        {
            if (string.IsNullOrEmpty(trailId))
                throw new ArgumentException("No trail id", nameof(trailId));
            if (price < 0)
                throw new ArgumentOutOfRangeException(nameof(price), price, "A price can't be negative");
            if (OwnsTrail(trailId) || _data.coins < price)
                return false;
            _data.coins -= price;
            _data.ownedTrails.Add(trailId);
            Commit();
            return true;
        }

        /// <summary>Flies an owned trail: false (and nothing changes) for one the player doesn't own.</summary>
        public bool EquipTrail(string trailId)
        {
            if (!OwnsTrail(trailId))
                return false;
            if (_data.equippedTrail != trailId)
            {
                _data.equippedTrail = trailId;
                Commit();
            }
            return true;
        }

        /// <summary>Wears an owned skin: false (and nothing changes) for one the player doesn't own.</summary>
        public bool Equip(string skinId)
        {
            if (!Owns(skinId))
                return false;
            if (_data.equippedSkin != skinId)
            {
                _data.equippedSkin = skinId;
                Commit();
            }
            return true;
        }

        /// <summary>
        /// Replaces the whole record with one the cloud sync merged (<see cref="ProfileSync"/>): repaired, saved locally
        /// as is (the revision isn't bumped) and announced through <see cref="Changed"/>.
        /// </summary>
        public void ApplySynced(ProfileData data)
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data));
            var d = data.Clone();
            Sanitize(d);
            _data.coins = d.coins;
            _data.ownedSkins = d.ownedSkins;
            _data.equippedSkin = d.equippedSkin;
            _data.revision = d.revision;
            _data.playerId = d.playerId;
            _data.xp = d.xp;
            _data.ownedTrails = d.ownedTrails;
            _data.equippedTrail = d.equippedTrail;
            Save();
            Changed?.Invoke();
        }

        void Commit()
        {
            _data.revision++;
            Save();
            Changed?.Invoke();
        }

        void Save()
        {
            try
            {
                _store?.Save(_data.Clone());
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
            {
                // a full or read-only disk shouldn't stop play: the change holds for this session and the next save retries
                Debug.LogWarning($"[Profile] Couldn't save the profile ({e.Message})");
            }
        }

        /// <summary>
        /// Repairs a hand-edited or damaged save: no negative coins or XP, no blank or repeated ids, an owned skin and trail
        /// equipped.
        /// </summary>
        static void Sanitize(ProfileData d)
        {
            d.version = SaveVersion;
            d.coins = Math.Max(0, d.coins);
            d.xp = Math.Max(0, d.xp);
            d.revision = Math.Max(0, d.revision);
            d.playerId ??= "";
            var owned = Owned(DefaultSkinId, d.ownedSkins);
            d.ownedSkins = owned;
            if (string.IsNullOrEmpty(d.equippedSkin) || !owned.Contains(d.equippedSkin))
                d.equippedSkin = DefaultSkinId;
            d.ownedTrails = Owned(NoTrailId, d.ownedTrails);
            if (string.IsNullOrEmpty(d.equippedTrail) || !d.ownedTrails.Contains(d.equippedTrail))
                d.equippedTrail = NoTrailId;
        }

        /// <summary><paramref name="first"/>, then the other ids in <paramref name="ids"/>, minus blanks and repeats.</summary>
        static List<string> Owned(string first, List<string> ids)
        {
            var owned = new List<string> { first };
            foreach (string id in ids ?? new List<string>())
                if (!string.IsNullOrEmpty(id) && !owned.Contains(id))
                    owned.Add(id);
            return owned;
        }
    }
}
