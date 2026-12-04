using System;
using KMHPatch.Features.Roadworks.Dto;

namespace KMHPatch.Features.Roadworks
{
    public static class RoadworksCache
    {
        private static readonly KmhSnapshotCache<RoadworksSnapshot> _c = new KmhSnapshotCache<RoadworksSnapshot>("Roadworks", s => s.Revision);

        public static RoadworksSnapshot Snapshot       => _c.Snapshot;
        public static DateTime          LastUpdatedUtc => _c.LastUpdatedUtc;
        public static bool              HasSnapshot    => _c.HasSnapshot;
        public static event Action Updated { add => _c.Updated += value; remove => _c.Updated -= value; }

        // Handlers run off-main-thread; unmarshalled, this waits for a world tick that never comes on a paused map.
        internal static void Apply(RoadworksSnapshot snapshot)
        {
            if (_c.Apply(snapshot)) Diagnostics.KmhMainThread.Post(() => WorldComponent_KMHRoads.TryReconcile(0f));
        }

        internal static void Clear()
        {
            _c.Clear();
            Diagnostics.KmhMainThread.Post(WorldComponent_KMHRoads.ForgetApplied);
        }
    }
}
