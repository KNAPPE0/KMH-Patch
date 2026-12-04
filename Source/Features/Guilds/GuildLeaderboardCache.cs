using System;
using KMHPatch.Features.Guilds.Dto;

namespace KMHPatch.Features.Guilds
{
    public static class GuildLeaderboardCache
    {
        private static readonly KmhSnapshotCache<GuildLeaderboardSnapshot> _c = new KmhSnapshotCache<GuildLeaderboardSnapshot>("Guild leaderboard");

        public static GuildLeaderboardSnapshot Snapshot       => _c.Snapshot;
        public static DateTime                 LastUpdatedUtc => _c.LastUpdatedUtc;
        public static bool                     HasSnapshot    => _c.HasSnapshot;
        public static event Action Updated { add => _c.Updated += value; remove => _c.Updated -= value; }

        internal static void Apply(GuildLeaderboardSnapshot snapshot) => _c.Apply(snapshot ?? new GuildLeaderboardSnapshot());
        internal static void Clear() => _c.Clear();
    }
}
