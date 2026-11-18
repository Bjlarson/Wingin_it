using System;
using System.Collections.Generic;

namespace WingingIt.Profile
{
    public enum Rarity { Common, Rare, Epic }

    /// <summary>One cosmetic the prize machine can give.</summary>
    public sealed class Prize
    {
        public Locker.Slot Slot;
        public string Id;
        public string Name;
        public int Price;
        public Rarity Rarity;
    }

    /// <summary>
    /// The prize machine's rules (decided 2026-11-17, Design/01-Game-Design/economy-and-monetization.md#spending-prize-machine):
    /// one spin costs <see cref="SpinPrice"/> coins and gives one random cosmetic the player doesn't own yet (no
    /// duplicates, so every spin is a new item and the machine runs dry once they own everything). Rarity comes from the
    /// item's shop price (<see cref="RarityOf"/>); the odds of each tier are fixed weights shared out among the tiers that
    /// still have something to win, and are shown on screen (<see cref="Odds"/>). Pure, so it's EditMode-testable.
    /// </summary>
    public static class PrizeMachine
    {
        public const int SpinPrice = 150;
        public const int CommonMaxPrice = 300, RareMaxPrice = 700;
        public const double CommonWeight = 70, RareWeight = 25, EpicWeight = 5;

        public static Rarity RarityOf(int price) =>
            price <= CommonMaxPrice ? Rarity.Common : price <= RareMaxPrice ? Rarity.Rare : Rarity.Epic;

        static double WeightOf(Rarity r) => r == Rarity.Common ? CommonWeight : r == Rarity.Rare ? RareWeight : EpicWeight;

        /// <summary>
        /// Everything the player could still win: priced cosmetics they don't own, in every slot. Free items, the
        /// out-of-the-box ones and the first-flight reward skin are never prizes.
        /// </summary>
        public static List<Prize> Pool(PlayerProfile profile, SkinCatalog skins, DecalCatalog decals, TrailCatalog trails, ExplosionCatalog blasts)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            var pool = new List<Prize>();
            if (skins != null)
                foreach (var s in skins.Skins)
                    if (s.price > 0 && !s.firstFlightReward && !profile.Owns(s.id))
                        pool.Add(Make(Locker.Slot.Skin, s.id, s.displayName, s.price));
            if (decals != null)
                foreach (var d in decals.Decals)
                    if (d.price > 0 && !profile.OwnsDecal(d.id))
                        pool.Add(Make(Locker.Slot.Decal, d.id, d.displayName, d.price));
            if (trails != null)
                foreach (var t in trails.Trails)
                    if (t.price > 0 && !profile.OwnsTrail(t.id))
                        pool.Add(Make(Locker.Slot.Trail, t.id, t.displayName, t.price));
            if (blasts != null)
                foreach (var b in blasts.Explosions)
                    if (b.price > 0 && !profile.OwnsExplosion(b.id))
                        pool.Add(Make(Locker.Slot.Blast, b.id, b.displayName, b.price));
            return pool;
        }

        public static List<Prize> Pool(PlayerProfile profile) =>
            Pool(profile, SkinCatalog.Current, DecalCatalog.Current, TrailCatalog.Current, ExplosionCatalog.Current);

        static Prize Make(Locker.Slot slot, string id, string name, int price) =>
            new() { Slot = slot, Id = id, Name = string.IsNullOrEmpty(name) ? id : name, Price = price, Rarity = RarityOf(price) };

        /// <summary>
        /// The chance of each tier on the next spin, in percent (0 for a tier with nothing left to win; the rest share
        /// out 100 by their weights).
        /// </summary>
        public static Dictionary<Rarity, double> Odds(IReadOnlyList<Prize> pool)
        {
            var count = new Dictionary<Rarity, int>();
            foreach (var p in pool)
                count[p.Rarity] = count.TryGetValue(p.Rarity, out int n) ? n + 1 : 1;
            double total = 0;
            foreach (var kv in count)
                total += WeightOf(kv.Key);
            var odds = new Dictionary<Rarity, double>();
            foreach (Rarity r in Enum.GetValues(typeof(Rarity)))
                odds[r] = total > 0 && count.ContainsKey(r) ? WeightOf(r) / total * 100.0 : 0.0;
            return odds;
        }

        public enum SpinResult { Won, TooFewCoins, NothingLeft }

        /// <summary>
        /// Pays <see cref="SpinPrice"/> and gives a random prize, wearing it at once like a shop buy. <paramref name="roll"/>
        /// returns a number in [0, 1) (tests pass a fixed one). Nothing changes unless it returns Won.
        /// </summary>
        public static SpinResult Spin(PlayerProfile profile, IReadOnlyList<Prize> pool, Func<double> roll, out Prize prize)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            prize = null;
            if (pool == null || pool.Count == 0)
                return SpinResult.NothingLeft;
            if (profile.Coins < SpinPrice)
                return SpinResult.TooFewCoins;

            var odds = Odds(pool);
            double r = Math.Min(Math.Max(roll(), 0.0), 0.999999) * 100.0, acc = 0;
            var tier = Rarity.Common;
            foreach (Rarity t in Enum.GetValues(typeof(Rarity)))
            {
                if (odds[t] <= 0)
                    continue;
                tier = t;
                acc += odds[t];
                if (r < acc)
                    break;
            }
            var inTier = new List<Prize>();
            foreach (var p in pool)
                if (p.Rarity == tier)
                    inTier.Add(p);
            prize = inTier[Math.Min((int)(Math.Min(Math.Max(roll(), 0.0), 0.999999) * inTier.Count), inTier.Count - 1)];

            if (!profile.TrySpend(SpinPrice))
            {
                prize = null;
                return SpinResult.TooFewCoins;
            }
            Grant(profile, prize);
            return SpinResult.Won;
        }

        static void Grant(PlayerProfile profile, Prize p)
        {
            switch (p.Slot)
            {
                case Locker.Slot.Decal: profile.TryBuyDecal(p.Id, 0); profile.EquipDecal(p.Id); break;
                case Locker.Slot.Trail: profile.TryBuyTrail(p.Id, 0); profile.EquipTrail(p.Id); break;
                case Locker.Slot.Blast: profile.TryBuyExplosion(p.Id, 0); profile.EquipExplosion(p.Id); break;
                default: profile.Grant(p.Id); profile.Equip(p.Id); break;
            }
        }
    }
}
