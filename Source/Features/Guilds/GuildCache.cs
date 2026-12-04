using System;
using KMHPatch.Features.Guilds.Dto;

namespace KMHPatch.Features.Guilds
{
    // InGuild separates "no snapshot yet" from "snapshot arrived and the caller is in no guild".
    public static class GuildCache
    {
        private static readonly KmhSnapshotCache<GuildSnapshotEnvelope> _c = new KmhSnapshotCache<GuildSnapshotEnvelope>("Guild", e => e.Revision);

        public static GuildSnapshotEnvelope Envelope       => _c.Snapshot;
        public static DateTime              LastUpdatedUtc => _c.LastUpdatedUtc;
        public static bool                  HasSnapshot    => _c.HasSnapshot;
        public static event Action Updated { add => _c.Updated += value; remove => _c.Updated -= value; }

        public static bool          InGuild => Envelope?.InGuild ?? false;
        public static GuildSnapshot Guild   => Envelope?.Guild;

        internal static void Apply(GuildSnapshotEnvelope envelope) => _c.Apply(envelope);
        internal static void Clear() => _c.Clear();
    }
}
