using System;
using KMHPatch.Features.Sites.Dto;

namespace KMHPatch.Features.Sites
{
    public static class SiteCache
    {
        private static readonly KmhSnapshotCache<SiteSnapshot> _c = new KmhSnapshotCache<SiteSnapshot>("Site", s => s.Revision);

        public static SiteSnapshot Snapshot       => _c.Snapshot;
        public static DateTime     LastUpdatedUtc => _c.LastUpdatedUtc;
        public static bool         HasSnapshot    => _c.HasSnapshot;
        public static event Action Updated { add => _c.Updated += value; remove => _c.Updated -= value; }

        // Handlers run off the main thread and WorldObjects are main-thread only; a paused map never ticks.
        internal static void Apply(SiteSnapshot snapshot)
        {
            if (_c.Apply(snapshot)) Diagnostics.KmhMainThread.Post(() => WorldComponent_KMHSiteMarkers.TryReconcile(0f));
        }

        internal static void Clear() => _c.Clear();
    }
}
