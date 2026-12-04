using System;
using KMHPatch.Features.WantBoard.Dto;

namespace KMHPatch.Features.WantBoard
{
    public static class WantCache
    {
        private static readonly KmhSnapshotCache<WantSnapshot> _c = new KmhSnapshotCache<WantSnapshot>("Want", s => s.Revision);

        public static WantSnapshot Snapshot       => _c.Snapshot;
        public static DateTime     LastUpdatedUtc => _c.LastUpdatedUtc;
        public static bool         HasSnapshot    => _c.HasSnapshot;
        public static event Action Updated { add => _c.Updated += value; remove => _c.Updated -= value; }

        internal static void Apply(WantSnapshot snapshot) => _c.Apply(snapshot);
        internal static void Clear() => _c.Clear();
    }
}
