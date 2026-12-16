using KMHPatch.Diagnostics;
using KMHPatch.UI;
using KMHPatch.Features.Marketplace.Dto;
using KMHPatch.Notifications;
using KMHPatch.SubProtocol;

namespace KMHPatch.Features.Marketplace
{
    // The server answers a mutation with a fresh snapshot, so no per-call response handler is needed.
    internal static class MarketplaceHandler
    {
        public static void Register()
        {
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.MarketplaceSnapshot, OnSnapshot);
        }

        public static bool RequestSnapshot() => KmhDispatcher.Send(KmhProtocol.Kind.MarketplaceRequest, null);

        private static string QtyAboveZero => KmhText.Get("KMH_Market_QtyAboveZero", "Quantity must be greater than 0");

        private static bool Refuse(string why)
        {
            KmhNotifications.Rejected(why);
            return false;
        }

        // A refreshed board can change the remaining quantity without changing the offer.
        internal static bool SameOffer(MarketplaceListing a, MarketplaceListing b)
            => a != null && b != null && a.Id == b.Id && a.ListedUtcTicks == b.ListedUtcTicks
                && a.EffectiveMilli == b.EffectiveMilli && a.SellerUsername == b.SellerUsername
                && a.ItemDefName == b.ItemDefName && a.StuffDefName == b.StuffDefName
                && a.QualityIndex == b.QualityIndex && a.QtyStep == b.QtyStep
                && a.StateFingerprint == b.StateFingerprint && a.ExpiresUtcTicks == b.ExpiresUtcTicks;

        internal static MarketplaceListing CurrentOffer(MarketplaceListing expected)
        {
            var rows = MarketplaceCache.Snapshot?.Listings;
            if (rows != null && expected != null)
                foreach (var row in rows)
                    if (row?.Id == expected.Id) return SameOffer(expected, row) ? row : null;
            return null;
        }

        internal static bool BuySelected(MarketplaceListing expected, int qty, bool exact)
        {
            var live = CurrentOffer(expected);
            if (live == null || KmhSession.Same(live.SellerUsername, KmhSession.Me)
                || !KmhStackQuantity.Allowed(qty, live.MaxOrderUnits, System.Math.Max(1, live.QtyStep))
                || (exact && MarketplaceCache.Snapshot?.ExactQtySupported != true))
                return Refuse(KmhText.Get("KMH_Item_NotCurrent", "This listing changed. Reopen it to see the current offer."));
            string why = KmhItemDisplayService.MissingForListingCached(false, live.Id, live.ItemDefName, live.StuffDefName, live.EscrowPayloads);
            if (why != null) return Refuse(why);
            if (!exact) return TryBuy(live.Id, qty);
            return KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.MarketplaceBuy, new
            {
                listing_id = live.Id, qty, exact_qty = true, expected_price_milli = live.EffectiveMilli,
                expected_def = live.ItemDefName, expected_fingerprint = live.StateFingerprint ?? "",
                expected_listed_ticks = live.ListedUtcTicks,
            }, KmhOpId.For($"mkt.buy|{live.Id}|{qty}")), KmhText.Get("KMH_Market_Buying", "Buying ×{0} (request sent)", qty));
        }

        public static bool TryBuy(long listingId, int qty)
        {
            if (qty <= 0) return Refuse(QtyAboveZero);
            return KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.MarketplaceBuy, new { listing_id = listingId, qty },
                KmhOpId.For($"mkt.buy|{listingId}|{qty}")), KmhText.Get("KMH_Market_Buying", "Buying ×{0} (request sent)", qty));
        }

        public static bool TryCancel(long listingId)
            => KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.MarketplaceCancel, new { listing_id = listingId }),
                                          KmhText.Get("KMH_Market_CancelSent", "Cancel request sent"));

        private static string PostProblem(string item, int qty, int unitPriceMilli)
            => string.IsNullOrEmpty(item) ? KmhText.Get("KMH_TreasuryC_ItemMissing", "Item is missing")
             : qty <= 0 ? QtyAboveZero
             : unitPriceMilli <= 0 ? KmhText.Get("KMH_Market_UnitPricePositive", "Unit price must be greater than 0")
             : null;

        // expiresInHours 0 takes the server maximum; above 0 auto-cancels and refunds sooner, and negatives clamp to 0.
        public static bool TryPost(string itemDefName, int qty, int unitPriceMilli,
                                   string visibility = KmhVisibility.Public,
                                   int    expiresInHours = 0)
        {
            string problem = PostProblem(itemDefName, qty, unitPriceMilli);
            if (problem != null) return Refuse(problem);
            // The picker hands over a composed treasury key; sending the parts keeps material and quality.
            UI.ItemKeys.Split(itemDefName, out string pureDef, out string stuffDef, out int qualityIdx);
            return KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.MarketplacePost, new
            {
                item_def_name     = pureDef,
                stuff_def_name    = stuffDef,
                quality_index     = qualityIdx,
                qty               = qty,
                unit_price_milli  = unitPriceMilli,
                unit_price_silver = (int)System.Math.Round(unitPriceMilli / 1000.0),   // old-server fallback
                visibility        = visibility ?? KmhVisibility.Public,
                expires_hours     = expiresInHours < 0 ? 0 : expiresInHours,
            }, KmhOpId.For($"mkt.post|{itemDefName}|{qty}|{unitPriceMilli}")), KmhText.Get("KMH_Market_PostingListing", "Posting listing ×{0}…", qty));
        }

        public static bool TryPostPayload(string fingerprint, int qty, int unitPriceMilli,
                                          string visibility = KmhVisibility.Public, int expiresInHours = 0)
        {
            string problem = PostProblem(fingerprint, qty, unitPriceMilli);
            if (problem != null) return Refuse(problem);
            return KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.MarketplacePost, new
            {
                fingerprint       = fingerprint,
                qty               = qty,
                unit_price_milli  = unitPriceMilli,
                unit_price_silver = (int)System.Math.Round(unitPriceMilli / 1000.0),   // old-server fallback
                visibility        = visibility ?? KmhVisibility.Public,
                expires_hours     = expiresInHours < 0 ? 0 : expiresInHours,
            }, KmhOpId.For($"mkt.post|{fingerprint}|{qty}|{unitPriceMilli}")), KmhText.Get("KMH_Market_PostingListingFull", "Posting listing ×{0} (full state)…", qty));
        }

        private static void OnSnapshot(KmhEnvelope env)
        {
            MarketplaceSnapshot snapshot = env?.DataAs<MarketplaceSnapshot>();
            if (snapshot == null)
            {
                KmhLog.Warn("Marketplace snapshot envelope had no parseable payload, ignoring");
                return;
            }
            MarketplaceCache.Apply(snapshot);
        }
    }
}
