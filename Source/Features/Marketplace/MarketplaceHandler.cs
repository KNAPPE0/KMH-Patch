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
