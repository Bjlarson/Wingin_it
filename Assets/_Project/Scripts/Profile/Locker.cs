using System;
using System.Collections.Generic;

namespace WingingIt.Profile
{
    /// <summary>
    /// The hangar's LOADOUT section (Design/06-UI-UX/front-end-menus.md#hangar-decided-2026-11-05): what the player owns
    /// in each cosmetic slot, in catalog (shop) order with the out-of-the-box choice first, so equipping never shows
    /// things they'd have to buy. Pure, so it's EditMode-testable.
    /// </summary>
    public static class Locker
    {
        /// <summary>The cosmetic slots, in the order the hangar's tabs show them.</summary>
        public enum Slot { Skin, Decal, Trail, Blast }

        public static List<SkinCatalog.Skin> Skins(PlayerProfile profile, SkinCatalog catalog) =>
            Owned(profile, catalog?.Skins, s => profile.Owns(s.id));

        public static List<DecalCatalog.Decal> Decals(PlayerProfile profile, DecalCatalog catalog) =>
            Owned(profile, catalog?.Decals, d => profile.OwnsDecal(d.id));

        public static List<TrailCatalog.Trail> Trails(PlayerProfile profile, TrailCatalog catalog) =>
            Owned(profile, catalog?.Trails, t => profile.OwnsTrail(t.id));

        public static List<ExplosionCatalog.Explosion> Blasts(PlayerProfile profile, ExplosionCatalog catalog) =>
            Owned(profile, catalog?.Explosions, b => profile.OwnsExplosion(b.id));

        /// <summary>How many of the slot's catalog items the player owns, and how many there are (the "4 / 13" on a tab).</summary>
        public static (int owned, int total) Count<T>(PlayerProfile profile, IReadOnlyList<T> all, Func<T, bool> owns)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            int owned = 0;
            if (all != null)
                foreach (var item in all)
                    if (item != null && owns(item))
                        owned++;
            return (owned, all?.Count ?? 0);
        }

        static List<T> Owned<T>(PlayerProfile profile, IReadOnlyList<T> all, Func<T, bool> owns)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            var list = new List<T>();
            if (all != null)
                foreach (var item in all)
                    if (item != null && owns(item))
                        list.Add(item);
            return list;
        }
    }
}
