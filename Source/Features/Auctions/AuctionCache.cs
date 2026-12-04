using System;
using KMHPatch.Features.Auctions.Dto;

namespace KMHPatch.Features.Auctions
{
    public static class AuctionCache
    {
        private static readonly KmhSnapshotCache<AuctionSnapshot> _c = new KmhSnapshotCache<AuctionSnapshot>("Auction", s => s.Revision, Inert);

        public static AuctionSnapshot Snapshot       => _c.Snapshot;
        public static DateTime        LastUpdatedUtc => _c.LastUpdatedUtc;
        public static bool            HasSnapshot    => _c.HasSnapshot;
        public static event Action Updated { add => _c.Updated += value; remove => _c.Updated -= value; }

        internal static void Apply(AuctionSnapshot snapshot) => _c.Apply(snapshot);
        internal static void Clear() => _c.Clear();

        // The note carries the seller's own item label, and boards draw it as rich text.
        private static AuctionSnapshot Inert(AuctionSnapshot s)
        {
            if (s.Auctions != null)
                foreach (AuctionDto a in s.Auctions)
                    if (a != null) a.StateNote = UI.KmhDisplayText.InertLine(a.StateNote, 96);
            return s;
        }
    }
}
