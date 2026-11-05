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

        public ProfileData Clone() => new()
        {
            version = version,
            coins = coins,
            ownedSkins = new List<string>(ownedSkins ?? new List<string>()),
            equippedSkin = equippedSkin,
        };
    }

    /// <summary>
    /// Where the profile is kept: a local JSON file for now (<see cref="JsonFileProfileStore"/>), the Phase 9 cloud
    /// save later. The shop and skin code only see <see cref="PlayerProfile"/>, so swapping stores touches neither.
    /// </summary>
    public interface IProfileStore
    {
        /// <summary>The saved profile, or null if nothing's saved (or the save can't be read).</summary>
        ProfileData Load();
        void Save(ProfileData data);
    }

    /// <summary>
    /// The player's coins and skins (see Design/development-plan.md#phase-9a--plane-skins-first-slice-decided-2026-11-03).
    /// Every change goes through <see cref="AddCoins"/>, <see cref="TryBuy"/>, <see cref="Grant"/> or <see cref="Equip"/>, which check it,
    /// save and raise <see cref="Changed"/>. Prices come from the caller (the skin catalog); this only keeps the books.
    /// Pure apart from the store, so it's EditMode-testable.
    /// </summary>
    public sealed class PlayerProfile
    {
        public const int SaveVersion = 1;
        /// <summary>The skin every plane wears out of the box: always owned, and what an unknown equipped id falls back to.</summary>
        public const string DefaultSkinId = "default";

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

        public bool Owns(string skinId) => skinId == DefaultSkinId || (skinId != null && _data.ownedSkins.Contains(skinId));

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

        void Commit()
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
            Changed?.Invoke();
        }

        /// <summary>Repairs a hand-edited or damaged save: no negative coins, no blank or repeated ids, an owned skin equipped.</summary>
        static void Sanitize(ProfileData d)
        {
            d.version = SaveVersion;
            d.coins = Math.Max(0, d.coins);
            var owned = new List<string> { DefaultSkinId };
            foreach (string id in d.ownedSkins ?? new List<string>())
                if (!string.IsNullOrEmpty(id) && !owned.Contains(id))
                    owned.Add(id);
            d.ownedSkins = owned;
            if (string.IsNullOrEmpty(d.equippedSkin) || !owned.Contains(d.equippedSkin))
                d.equippedSkin = DefaultSkinId;
        }
    }
}
