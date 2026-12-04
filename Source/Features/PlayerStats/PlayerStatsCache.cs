using System;
using System.Collections.Generic;
using KMHPatch.Features.PlayerStats.Dto;

namespace KMHPatch.Features.PlayerStats
{
    // Cleared on ResetSession so a previous server's data is never shown.
    public static class PlayerStatsCache
    {
        // Replaced wholesale each snapshot - read through the property, never cache the reference.
        public static List<PlayerLeaderboardEntry> Entries { get; private set; }
            = new List<PlayerLeaderboardEntry>();

        public static DateTime LastUpdatedUtc { get; private set; } = DateTime.MinValue;

        public static event Action Updated;

        internal static void Apply(PlayerStatsSnapshot snapshot)
        {
            // Nulls dropped once here, or every view that ranks the list has to guard each row on every frame.
            Entries        = snapshot?.Entries?.FindAll(e => e != null) ?? new List<PlayerLeaderboardEntry>();
            LastUpdatedUtc = DateTime.UtcNow;

            KmhCacheEvents.Raise(Updated, "Player stats");
        }

        internal static void Clear()
        {
            Entries        = new List<PlayerLeaderboardEntry>();
            LastUpdatedUtc = DateTime.MinValue;
        }

        // Names are looked up per drawn row; the index follows the list reference, and the first match wins as a scan's would.
        internal static PlayerLeaderboardEntry Find(string username)
        {
            if (string.IsNullOrEmpty(username)) return null;
            List<PlayerLeaderboardEntry> all = Entries;
            if (all == null) return null;
            lock (_indexGate)
            {
                if (!ReferenceEquals(all, _indexedFor))
                {
                    _index.Clear();
                    foreach (PlayerLeaderboardEntry e in all)
                        if (e?.Username != null && !_index.ContainsKey(e.Username)) _index[e.Username] = e;
                    _indexedFor = all;
                }
                return _index.TryGetValue(username, out PlayerLeaderboardEntry hit) ? hit : null;
            }
        }

        private static readonly object _indexGate = new object();
        private static readonly Dictionary<string, PlayerLeaderboardEntry> _index
            = new Dictionary<string, PlayerLeaderboardEntry>(StringComparer.OrdinalIgnoreCase);
        private static List<PlayerLeaderboardEntry> _indexedFor;
    }
}
