using System;
using System.Collections.Generic;
using KMHPatch.Features.LinkedAccounts.Dto;

namespace KMHPatch.Features.LinkedAccounts
{
    // Every dialog rendering a username calls Format(), so linked players look the same everywhere.
    public static class LinkedAccountsCache
    {
        // RWT usernames are case-preserving but compared case-insensitively, and the server's casing may differ.
        private static Dictionary<string, string> _links
            = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static DateTime LastUpdatedUtc { get; private set; } = DateTime.MinValue;

        public static bool HasSnapshot { get; private set; } = false;

        public static event Action Updated;

        public static bool IsLinked(string username)
        {
            return !string.IsNullOrEmpty(username)
                && _links.TryGetValue(username, out string d)
                && !string.IsNullOrEmpty(d);
        }

        public static string DiscordNameFor(string username)
        {
            if (string.IsNullOrEmpty(username)) return null;
            return _links.TryGetValue(username, out string d) ? d : null;
        }

        // DM channel ids are lowercased by construction, so a name parsed back out of one needs its casing from the roster.
        public static string Canonical(string username)
        {
            if (string.IsNullOrEmpty(username)) return username;
            try { if (PlayerStats.PlayerStatsCache.Find(username) is { } e) return e.Username; }
            catch { }
            return username;   // roster not loaded yet: show the name as given rather than nothing
        }

        // Everything a drawn name depends on besides itself; another cache's update leaves it, and every name, alone.
        internal static (object, object, int, (int, bool, string, string, string, string, string), string) NamesKey
            => (_links, PlayerStats.PlayerStatsCache.Entries, Identity.KmhStaff.Version, UI.KmhTheme.ChatKey, UI.KmhTheme.ServerDiscord);

        // Called for every name in every visible row each frame, so the result is kept until one of its inputs changes.
        public static string Format(string username)
        {
            if (string.IsNullOrEmpty(username)) return "<color=#A9AFB9>(unknown)</color>";
            var key = NamesKey;
            lock (_formatted)
            {
                if (!key.Equals(_formattedFor)) { _formatted.Clear(); _formattedFor = key; }
                if (_formatted.TryGetValue(username, out string done)) return done;
            }
            string shown = FormatNow(username);
            lock (_formatted)
            {
                if (!key.Equals(_formattedFor)) return shown;
                if (_formatted.Count >= 4096) _formatted.Clear();
                _formatted[username] = shown;
            }
            return shown;
        }

        private static readonly Dictionary<string, string> _formatted = new Dictionary<string, string>(StringComparer.Ordinal);
        private static (object, object, int, (int, bool, string, string, string, string, string), string) _formattedFor;

        private static string FormatNow(string username)
        {
            username = Canonical(username);
            // Here rather than at each render site, so "who is staff" is answerable everywhere instead of only in chat.
            string badge = Identity.KmhStaff.Tag(username);
            // Lookups take the name as it is; only the drawn copy is made inert, since every caller draws markup.
            string shown = UI.KmhDisplayText.Inert(username);
            // From the theme, not a literal, or recolouring the Discord mark gives two blues for one idea on one screen.
            string name = IsLinked(username)
                        ? $"<color={UI.KmhTheme.Hex(UI.KmhTheme.DiscordSrc)}>{shown}</color>"
                        : shown;
            return badge + name;
        }

        internal static void Apply(LinkedAccountsSnapshot snapshot)
        {
            // Replaced wholesale: the server sends the full map on every push, never deltas. A Discord name is the other
            // player's text and is only ever drawn or searched, so it is made inert once, here.
            var links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (snapshot?.Links != null)
                foreach (KeyValuePair<string, string> kv in snapshot.Links)
                    if (!string.IsNullOrEmpty(kv.Key)) links[kv.Key] = UI.KmhDisplayText.InertLine(kv.Value, 64);
            _links = links;

            LastUpdatedUtc = DateTime.UtcNow;
            HasSnapshot    = true;

            KmhCacheEvents.Raise(Updated, "Linked accounts");
        }

        internal static void Clear()
        {
            _links         = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            LastUpdatedUtc = DateTime.MinValue;
            HasSnapshot    = false;
        }
    }
}
