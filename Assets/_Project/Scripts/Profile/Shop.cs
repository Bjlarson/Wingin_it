using System;

namespace WingingIt.Profile
{
    /// <summary>What a skin's or trail's shop tile offers the player.</summary>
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
            return Offer(profile, profile.EquippedSkin == skin.id, profile.Owns(skin.id), skin.price);
        }

        public static ShopOffer OfferFor(PlayerProfile profile, TrailCatalog.Trail trail)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (trail == null)
                throw new ArgumentNullException(nameof(trail));
            return Offer(profile, profile.EquippedTrail == trail.id, profile.OwnsTrail(trail.id), trail.price);
        }

        public static ShopOffer OfferFor(PlayerProfile profile, ExplosionCatalog.Explosion blast)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (blast == null)
                throw new ArgumentNullException(nameof(blast));
            return Offer(profile, profile.EquippedExplosion == blast.id, profile.OwnsExplosion(blast.id), blast.price);
        }

        public static ShopOffer OfferFor(PlayerProfile profile, DecalCatalog.Decal decal)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (decal == null)
                throw new ArgumentNullException(nameof(decal));
            return Offer(profile, profile.EquippedDecal == decal.id, profile.OwnsDecal(decal.id), decal.price);
        }

        static ShopOffer Offer(PlayerProfile profile, bool equipped, bool owned, int price) =>
            equipped ? ShopOffer.Equipped
            : owned ? ShopOffer.Owned
            : profile.Coins >= Math.Max(0, price) ? ShopOffer.Buy
            : ShopOffer.TooDear;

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
            return Press(OfferFor(profile, skin), skin.id, skin.price, ref armed,
                () => profile.Equip(skin.id), () => catalog.TryBuy(profile, skin.id));
        }

        /// <summary>A press on <paramref name="trailId"/>'s tile: the same rules as a skin's (<see cref="Press(PlayerProfile, SkinCatalog, string, ref string)"/>).</summary>
        public static bool PressTrail(PlayerProfile profile, TrailCatalog catalog, string trailId, ref string armed)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (catalog == null)
                throw new ArgumentNullException(nameof(catalog));
            var trail = catalog.Find(trailId) ?? (trailId == PlayerProfile.NoTrailId ? catalog.None : null);
            if (trail == null)
            {
                armed = null;
                return false;
            }
            return Press(OfferFor(profile, trail), trail.id, trail.price, ref armed,
                () => profile.EquipTrail(trail.id), () => catalog.TryBuy(profile, trail.id));
        }

        /// <summary>A press on <paramref name="blastId"/>'s tile: the same rules as a skin's (<see cref="Press(PlayerProfile, SkinCatalog, string, ref string)"/>).</summary>
        public static bool PressExplosion(PlayerProfile profile, ExplosionCatalog catalog, string blastId, ref string armed)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (catalog == null)
                throw new ArgumentNullException(nameof(catalog));
            var blast = catalog.Find(blastId) ?? (blastId == PlayerProfile.DefaultExplosionId ? catalog.Default : null);
            if (blast == null)
            {
                armed = null;
                return false;
            }
            return Press(OfferFor(profile, blast), blast.id, blast.price, ref armed,
                () => profile.EquipExplosion(blast.id), () => catalog.TryBuy(profile, blast.id));
        }

        /// <summary>A press on <paramref name="decalId"/>'s tile: the same rules as a skin's (<see cref="Press(PlayerProfile, SkinCatalog, string, ref string)"/>).</summary>
        public static bool PressDecal(PlayerProfile profile, DecalCatalog catalog, string decalId, ref string armed)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (catalog == null)
                throw new ArgumentNullException(nameof(catalog));
            var decal = catalog.Find(decalId) ?? (decalId == PlayerProfile.NoDecalId ? catalog.None : null);
            if (decal == null)
            {
                armed = null;
                return false;
            }
            return Press(OfferFor(profile, decal), decal.id, decal.price, ref armed,
                () => profile.EquipDecal(decal.id), () => catalog.TryBuy(profile, decal.id));
        }

        static bool Press(ShopOffer offer, string id, int price, ref string armed, Func<bool> equip, Func<bool> buy)
        {
            switch (offer)
            {
                case ShopOffer.Owned:
                    armed = null;
                    return equip();
                case ShopOffer.Buy:
                    if (price > 0 && armed != id)
                    {
                        armed = id; // the price shows as CONFIRM until the next press
                        return false;
                    }
                    armed = null;
                    return buy() && equip();
                default: // already worn, or too dear
                    armed = null;
                    return false;
            }
        }
    }
}
