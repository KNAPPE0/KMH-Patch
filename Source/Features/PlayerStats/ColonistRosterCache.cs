using System;
using System.Collections.Generic;
using KMHPatch.Features.PlayerStats.Dto;

namespace KMHPatch.Features.PlayerStats
{
    public static class ColonistRosterCache
    {
        private static readonly KmhSnapshotCache<ColonistRosterSnapshot> _c = new KmhSnapshotCache<ColonistRosterSnapshot>("Colonist roster");

        public static ColonistRosterSnapshot Snapshot       => _c.Snapshot;
        public static DateTime               LastUpdatedUtc => _c.LastUpdatedUtc;
        public static bool                   HasSnapshot    => _c.HasSnapshot;
        public static event Action Updated { add => _c.Updated += value; remove => _c.Updated -= value; }

        public static List<ColonistEntry> Colonists => Snapshot?.Colonists ?? new List<ColonistEntry>();

        internal static void Apply(ColonistRosterSnapshot s) => _c.Apply(s);
        internal static void Clear() => _c.Clear();
    }
}
