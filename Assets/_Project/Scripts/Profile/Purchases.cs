using System;
using System.Collections.Generic;
using UnityEngine;

namespace WingingIt.Profile
{
    public enum ReceiptStatus
    {
        /// <summary>Paid, and the server has checked the receipt: grant it.</summary>
        Validated,
        /// <summary>The player backed out of the store's sheet.</summary>
        Cancelled,
        /// <summary>Waiting on someone else (Ask to Buy, a slow card): the store hands it over later, through <see cref="IStoreBackend.Delivered"/>.</summary>
        Pending,
        /// <summary>The store or the receipt check said no.</summary>
        Failed,
    }

    /// <summary>What a store says about one purchase.</summary>
    public sealed class PurchaseReceipt
    {
        public string ProductId;
        /// <summary>The store's own id for this payment (App Store transaction, Play order id, Steam order id).</summary>
        public string TransactionId;
        public ReceiptStatus Status;
        public string Error;
    }

    /// <summary>
    /// One platform's checkout (Design/01-Game-Design/economy-and-monetization.md#stores-by-platform-decided-2026-11-18):
    /// Unity IAP on iOS / Android, Steam microtransactions on PC, <see cref="FakeStoreBackend"/> in the Editor. A backend
    /// reports a purchase as <see cref="ReceiptStatus.Validated"/> only after the server has checked its receipt; the
    /// game then grants it through <see cref="Purchases.Apply"/>.
    /// </summary>
    public interface IStoreBackend
    {
        /// <summary>Connected to the store, with its product list loaded.</summary>
        bool Ready { get; }
        /// <summary>The store's own price string in the player's currency, or null if it hasn't sent one.</summary>
        string PriceText(string productId);
        /// <summary>Opens the store's checkout for <paramref name="productId"/>; <paramref name="done"/> hears how it ended.</summary>
        void Buy(string productId, Action<PurchaseReceipt> done);
        /// <summary>A purchase finished outside <see cref="Buy"/> (an approved Ask to Buy, one interrupted by a crash).</summary>
        event Action<PurchaseReceipt> Delivered;
    }

    /// <summary>
    /// Selling for money, apart from any one store: what's on offer to this player here, and granting what the store
    /// hands over exactly once per transaction. Pure apart from <see cref="Backend"/>, so it's EditMode-testable.
    /// </summary>
    public static class Purchases
    {
        /// <summary>
        /// Countries where coins (which can be spent on the random prize machine) aren't sold for money. Everything can
        /// still be earned in play there.
        /// </summary>
        public static readonly string[] CoinPackBlockedRegions = { "BE" };

        public static bool CoinPacksAllowed(string region) =>
            string.IsNullOrEmpty(region) || Array.IndexOf(CoinPackBlockedRegions, region.ToUpperInvariant()) < 0;

        /// <summary>
        /// The player's country as two letters: <c>-region XX</c> on the command line (tests), else the device's region.
        /// The store's own country (App Store storefront, Play billing country, Steam IP country) replaces the device's
        /// once the real backends are in.
        /// </summary>
        public static string Region
        {
            get
            {
                if (s_region != null)
                    return s_region;
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length - 1; i++)
                    if (args[i] == "-region")
                        return s_region = args[i + 1].ToUpperInvariant();
                try
                {
                    return s_region = System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName;
                }
                catch (ArgumentException)
                {
                    return s_region = "";
                }
            }
            set => s_region = value;
        }
        static string s_region;

        static IStoreBackend s_backend;
        static bool s_backendChosen;

        /// <summary>
        /// This platform's store, or null where nothing can be bought yet. Until the Unity IAP and Steamworks backends
        /// are in, that's the <see cref="FakeStoreBackend"/> in the Editor and development builds, and nothing in release.
        /// </summary>
        public static IStoreBackend Backend
        {
            get
            {
                if (!s_backendChosen)
                {
                    s_backendChosen = true;
                    if (Application.isEditor || Debug.isDebugBuild)
                        Hook(new FakeStoreBackend());
                }
                return s_backend;
            }
            set
            {
                Hook(value);
                s_backendChosen = true;
            }
        }

        /// <summary>Purchases the store finishes on its own (outside a Buy) are granted to the current profile.</summary>
        static void Hook(IStoreBackend backend)
        {
            if (s_backend != null)
                s_backend.Delivered -= OnDelivered;
            s_backend = backend;
            if (s_backend != null)
                s_backend.Delivered += OnDelivered;
        }

        static void OnDelivered(PurchaseReceipt receipt) => Apply(PlayerProfile.Current, receipt);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_backend = null;
            s_backendChosen = false;
            s_region = null;
        }

        public enum Outcome { Granted, AlreadyGranted, NotValidated, UnknownProduct }

        /// <summary>
        /// Grants a validated receipt: the pack's coins. A transaction already granted on this profile (or on its cloud
        /// copy) pays nothing the second time.
        /// </summary>
        public static Outcome Apply(PlayerProfile profile, PurchaseReceipt receipt)
        {
            if (profile == null)
                throw new ArgumentNullException(nameof(profile));
            if (receipt == null || receipt.Status != ReceiptStatus.Validated || string.IsNullOrEmpty(receipt.TransactionId))
                return Outcome.NotValidated;
            var product = StoreProducts.Find(receipt.ProductId);
            if (product == null)
                return Outcome.UnknownProduct;
            bool granted = profile.GrantPurchase(receipt.TransactionId, product.Coins);
            Debug.Log($"[Store] {receipt.ProductId} ({receipt.TransactionId}): {(granted ? "granted" : "already granted")}");
            return granted ? Outcome.Granted : Outcome.AlreadyGranted;
        }
    }

    /// <summary>
    /// The Editor's store: every purchase goes through at once with a made-up transaction id and USD prices, so the COINS
    /// screen can be played without a real store. <see cref="NextStatus"/> makes the next purchase end
    /// another way (tests). Never used in a release build.
    /// </summary>
    public sealed class FakeStoreBackend : IStoreBackend
    {
        public bool Ready => true;
        public ReceiptStatus NextStatus = ReceiptStatus.Validated;
        public event Action<PurchaseReceipt> Delivered;

        public string PriceText(string productId) => StoreProducts.Find(productId)?.UsdText;

        public void Buy(string productId, Action<PurchaseReceipt> done)
        {
            var status = StoreProducts.Find(productId) == null ? ReceiptStatus.Failed : NextStatus;
            NextStatus = ReceiptStatus.Validated;
            var receipt = new PurchaseReceipt
            {
                ProductId = productId,
                TransactionId = status == ReceiptStatus.Validated ? "fake-" + Guid.NewGuid().ToString("N") : null,
                Status = status,
                Error = status == ReceiptStatus.Failed ? "fake store said no" : null,
            };
            Debug.Log($"[Store] fake purchase {productId}: {status}");
            done?.Invoke(receipt);
        }

        /// <summary>Hands over a purchase as if the store finished it later (an approved Ask to Buy).</summary>
        public void Deliver(PurchaseReceipt receipt) => Delivered?.Invoke(receipt);
    }
}
