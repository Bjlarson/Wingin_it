using System;

namespace WingingIt.Profile
{
    /// <summary>What a skin's shop tile offers the player.</summary>
    public enum ShopOffer
    {
        /// <summary>Worn now.</summary>
        Equipped,
        /// <summary>Bought: a press equips it.</summary>
        Owned,
        /// <summary>Not bought, and the player has the coins (or it's free).</summary>
        Buy,
        /// <summary>Not bought, and the player is short of coins.</summary>
        TooDear,
    }

    /// <summary>
    /// The shop's rules, apart from the screen (Design/development-plan.md#phase-9a--plane-skins-first-slice-decided-2026-11-03):
    /// pressing an owned skin equips it; a priced one takes a second press to buy (the first arms it), then is worn at
    /// once; a free one is claimed on the first. Pure, so it's EditMode-testable.
    /// </summary>
    public static class Shop
    {
        public static ShopOffer OfferFor(PlayerProfile profile, SkinCatalog.Skin skin)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (skin == null)
                throw new ArgumentNullException(nameof(skin));
            if (profile.EquippedSkin == skin.id)
                return ShopOffer.Equipped;
            if (profile.Owns(skin.id))
                return ShopOffer.Owned;
            return profile.Coins >= Math.Max(0, skin.price) ? ShopOffer.Buy : ShopOffer.TooDear;
        }

        /// <summary>
        /// A press on <paramref name="skinId"/>'s tile. <paramref name="armed"/> is the skin waiting for its confirming
        /// press (null for none): pressing it again buys it, pressing anything else re-arms or clears it. True when the
        /// profile changed (bought or equipped).
        /// </summary>
        public static bool Press(PlayerProfile profile, SkinCatalog catalog, string skinId, ref string armed)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (catalog == null)
                throw new ArgumentNullException(nameof(catalog));
            var skin = catalog.Find(skinId) ?? (skinId == PlayerProfile.DefaultSkinId ? catalog.Default : null);
            if (skin == null || (skin.firstFlightReward && !profile.Owns(skin.id)))
            {
                armed = null;
                return false;
            }
            switch (OfferFor(profile, skin))
            {
                case ShopOffer.Equipped:
                    armed = null;
                    return false;
                case ShopOffer.Owned:
                    armed = null;
                    return profile.Equip(skin.id);
                case ShopOffer.Buy:
                    if (skin.price > 0 && armed != skin.id)
                    {
                        armed = skin.id; // the price shows as CONFIRM until the next press
                        return false;
                    }
                    armed = null;
                    return catalog.TryBuy(profile, skin.id) && profile.Equip(skin.id);
                default:
                    armed = null;
                    return false;
            }
        }
    }
}
