using System;
using KMHPatch.Features.Marketplace.Dto;

namespace KMHPatch.Features.Marketplace
{
    public static class MarketplaceCache
    {
        private static readonly KmhSnapshotCache<MarketplaceSnapshot> _c = new KmhSnapshotCache<MarketplaceSnapshot>("Marketplace", s => s.Revision, Inert);

        public static MarketplaceSnapshot Snapshot       => _c.Snapshot;
        public static DateTime            LastUpdatedUtc => _c.LastUpdatedUtc;
        public static bool                HasSnapshot    => _c.HasSnapshot;
        public static event Action Updated { add => _c.Updated += value; remove => _c.Updated -= value; }

        internal static void Apply(MarketplaceSnapshot snapshot) => _c.Apply(snapshot);
        internal static void Clear() => _c.Clear();

        // The note carries the seller's own item label, and the board draws it as rich text.
        private static MarketplaceSnapshot Inert(MarketplaceSnapshot s)
        {
            if (s.Listings != null)
                foreach (MarketplaceListing l in s.Listings)
                    if (l != null) l.StateNote = UI.KmhDisplayText.InertLine(l.StateNote, 96);
            return s;
        }
    }
}
