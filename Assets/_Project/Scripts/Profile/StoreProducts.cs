using System;
using System.Collections.Generic;
using System.Globalization;

namespace WingingIt.Profile
{
    /// <summary>One coin pack sold for real money. Its <see cref="Id"/> is the product id set up in every store's console.</summary>
    public sealed class StoreProduct
    {
        public string Id;
        public int Coins;
        /// <summary>Extra coins over the smallest pack's rate, in percent (0 for the smallest pack).</summary>
        public int BonusPercent;
        /// <summary>
        /// The US price in cents. App Store and Google Play take their price from their consoles (this is the tier to pick
        /// there); Steam takes it from our server, which reads it from here.
        /// </summary>
        public int UsdCents;

        /// <summary>"$4.99": the fallback when the store hasn't sent its own local price.</summary>
        public string UsdText => (UsdCents / 100.0).ToString("$0.00", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// What's sold for money (decided 2026-11-18, Design/01-Game-Design/economy-and-monetization.md#stores-by-platform-decided-2026-11-18):
    /// coin packs only, all consumable. Cosmetics are bought with coins in the shop, never with money directly, so
    /// dollar prices show only on the COINS screen. Pure, so it's EditMode-testable.
    /// </summary>
    public static class StoreProducts
    {
        /// <summary>The coin packs: US price in cents, coins. The "gentle ladder": bigger packs give up to ~50% more per dollar.</summary>
        public static readonly (int cents, int coins)[] Packs = { (99, 300), (499, 1800), (999, 4000), (1999, 9000) };

        public static string PackId(int coins) => "coins_" + coins.ToString(CultureInfo.InvariantCulture);

        public static List<StoreProduct> CoinPacks()
        {
            var list = new List<StoreProduct>();
            double baseRate = (double)Packs[0].coins / Packs[0].cents;
            foreach (var (cents, coins) in Packs)
                list.Add(new StoreProduct
                {
                    Id = PackId(coins), Coins = coins, UsdCents = cents,
                    BonusPercent = (int)Math.Round((coins / (cents * baseRate) - 1.0) * 100.0),
                });
            return list;
        }

        /// <summary>The pack <paramref name="productId"/>, or null.</summary>
        public static StoreProduct Find(string productId)
        {
            foreach (var p in CoinPacks())
                if (p.Id == productId)
                    return p;
            return null;
        }
    }
}
