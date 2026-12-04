using System;
using System.Collections.Generic;
using KMHPatch.Features.PlayerStats.Dto;

namespace KMHPatch.Features.PlayerStats
{
    public static class ColonistProfileCache
    {
        // Replaced, never edited in place: a disconnect clears it off the main thread while the UI reads it.
        private static volatile Dictionary<string, ColonistProfile> _byUser = New();

        public static event Action Updated;

        private static Dictionary<string, ColonistProfile> New() => new Dictionary<string, ColonistProfile>(StringComparer.OrdinalIgnoreCase);

        internal static void Apply(string username, ColonistProfile detail)
        {
            if (string.IsNullOrEmpty(username)) return;
            var next = new Dictionary<string, ColonistProfile>(_byUser, StringComparer.OrdinalIgnoreCase) { [username] = detail };   // null: no colonist
            _byUser = next;
            KmhCacheEvents.Raise(Updated, "Colonist profile");
        }

        public static bool Has(string username) => !string.IsNullOrEmpty(username) && _byUser.ContainsKey(username);

        public static ColonistProfile Get(string username)
            => !string.IsNullOrEmpty(username) && _byUser.TryGetValue(username, out ColonistProfile d) ? d : null;

        internal static void Clear() => _byUser = New();
    }
}
