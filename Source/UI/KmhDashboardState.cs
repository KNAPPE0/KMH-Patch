using System;
using System.Collections.Generic;

namespace KMHPatch.UI
{
    // Merge, never replace: a hello that omits a field must not blank the tab's feature buttons.
    internal static class KmhDashboardState
    {
        private static readonly HashSet<string> _disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static bool _haveCapabilities;
        private static bool _confirmedThisConnection;

        // Survives a re-handshake, so feature buttons do not vanish mid-session.
        public static bool KmhConfirmed => _confirmedThisConnection;

        public static void MarkConfirmed() => _confirmedThisConnection = true;
        public static void ClearConfirmed() => _confirmedThisConnection = false;

        public static void ResetForNewConnection()
        {
            _confirmedThisConnection = false;
            _haveCapabilities = false;
            _disabled.Clear();
        }

        // present=false means the hello omitted the field -> keep the last-known-good set instead of wiping it.
        public static void ApplyDisabled(string csv, bool present)
        {
            if (!present) return;
            _disabled.Clear();
            if (!string.IsNullOrEmpty(csv))
                foreach (string s in csv.Split(','))
                    if (s.Trim().Length > 0) _disabled.Add(s.Trim());
            _haveCapabilities = true;
        }

        public static bool IsEnabled(string feature) => !_disabled.Contains(feature);

        // False until this connection's hello has said what is switched off; until then nothing is known to be on.
        public static bool HaveDisabledList => _haveCapabilities;

        internal static string DisabledList()
        {
            var list = new List<string>(_disabled);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return string.Join(",", list.ToArray());
        }

        // Lets a self-test drive the real gates and then put this session's switches back exactly as they were.
        internal static (string[] Disabled, bool Have, bool Confirmed) SaveForTest()
        {
            string[] disabled = new string[_disabled.Count];
            _disabled.CopyTo(disabled);
            return (disabled, _haveCapabilities, _confirmedThisConnection);
        }

        internal static void RestoreForTest((string[] Disabled, bool Have, bool Confirmed) saved)
        {
            _disabled.Clear();
            if (saved.Disabled != null) foreach (string d in saved.Disabled) _disabled.Add(d);
            _haveCapabilities = saved.Have;
            _confirmedThisConnection = saved.Confirmed;
        }
    }
}
