using System;
using KMHPatch.Features.Seasons.Dto;

namespace KMHPatch.Features.Seasons
{
    public static class SeasonArchiveCache
    {
        private static readonly KmhSnapshotCache<SeasonArchiveSnapshot> _c = new KmhSnapshotCache<SeasonArchiveSnapshot>("Season archive");

        public static SeasonArchiveSnapshot Snapshot       => _c.Snapshot;
        public static DateTime              LastUpdatedUtc => _c.LastUpdatedUtc;
        public static bool                  HasSnapshot    => _c.HasSnapshot;
        public static event Action Updated { add => _c.Updated += value; remove => _c.Updated -= value; }

        internal static void Apply(SeasonArchiveSnapshot s) => _c.Apply(s);
        internal static void Clear() => _c.Clear();
    }
}
