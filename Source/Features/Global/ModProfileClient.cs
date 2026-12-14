using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using KMHPatch.Diagnostics;

namespace KMHPatch.Features.Global
{
    internal static class ModProfileClient
    {
        // Written by the fetch thread and read by the UI: each field is one reference or flag, published last-first.
        internal sealed class Entry
        {
            public volatile bool Pending;
            public long Revision = -1;
            public volatile ModProfileDto Profile;
            public volatile ModComparison Comparison;
            public volatile string ErrorCode = "";
            // Global did not answer (unreachable, 5xx, rate limited): no verdict on the list either way.
            public volatile bool Transient;
            public int Failures;
            public DateTime RetryAtUtc;
            public DateTime CreatedUtc = DateTime.UtcNow;
        }

        // A 4,096-mod list is megabytes parsed: the list view stops prefetching here, and a selected server evicts the oldest.
        internal const int MaxCachedProfiles = 128;

        // A failed fetch is not an unpublished list: callers that compare lists wait for a real answer instead.
        internal static bool Unanswered(Entry e) => e != null && !e.Pending && e.Profile == null && e.Transient;

        internal static bool IsTransient(GlobalHttp.Result r) => r == null || r.Unreachable || r.RateLimited;

        // Backed off so a server whose profile route is down is not polled every frame.
        internal static TimeSpan RetryDelay(int failures)
            => failures <= 1 ? TimeSpan.FromSeconds(10) : failures == 2 ? TimeSpan.FromSeconds(30)
             : TimeSpan.FromSeconds(Math.Min(300, 60 * Math.Pow(2, Math.Min(failures - 3, 3))));

        private static readonly object _lock = new object();
        private static readonly Dictionary<string, Entry> _byServer = new Dictionary<string, Entry>(StringComparer.Ordinal);

        // Under _lock. A pending fetch is never dropped: its finally still counts down the list's fetch slots.
        private static bool EvictOldest()
        {
            string oldest = null;
            DateTime at = DateTime.MaxValue;
            foreach (KeyValuePair<string, Entry> kv in _byServer)
                if (!kv.Value.Pending && kv.Value.CreatedUtc < at) { at = kv.Value.CreatedUtc; oldest = kv.Key; }
            return oldest != null && _byServer.Remove(oldest);
        }

        public static Entry Peek(string serverId)
        {
            if (string.IsNullOrEmpty(serverId)) return null;
            lock (_lock) return _byServer.TryGetValue(serverId, out Entry e) ? e : null;
        }

        // Capped by concurrent fetches, not a lifetime count, which left rows past the first dozen on "Checking" forever.
        internal const int MaxListFetches = 4;
        private static int _listFetches;

        public static void EnsureFetchedForList(ServerCardDto card)
        {
            if (card == null || string.IsNullOrEmpty(card.ServerId)) return;
            if (ModPolicyNames.EnforcesNothing(card.ModPolicy)) return;
            lock (_lock)
            {
                bool isKnown = _byServer.TryGetValue(card.ServerId, out Entry known);
                if (isKnown && !Due(known, card)) return;
                if (_listFetches >= MaxListFetches) return;
                // Refused rather than evicting, so a long list never churns fetches against Global.
                if (!isKnown && _byServer.Count >= MaxCachedProfiles) return;
            }
            EnsureFetched(card, fromList: true);
        }

        // A failure waits out its backoff even if the revision moves, or two callers alternate fetches.
        internal static bool Due(Entry e, ServerCardDto card, DateTime nowUtc)
            => !e.Pending && (e.Profile == null ? nowUtc >= e.RetryAtUtc : e.Revision != card.ManifestRevision);

        private static bool Due(Entry e, ServerCardDto card) => Due(e, card, DateTime.UtcNow);

        internal static int CarriedFailures(Entry prior) => prior != null && prior.Profile == null ? prior.Failures : 0;

        // Called from the details pane every frame, so everything past the first call is a dictionary lookup.
        public static void EnsureFetched(ServerCardDto card) => EnsureFetched(card, fromList: false);

        private static void EnsureFetched(ServerCardDto card, bool fromList)
        {
            if (card == null || string.IsNullOrEmpty(card.ServerId)) return;
            if (ModPolicyNames.EnforcesNothing(card.ModPolicy)) return;

            Entry entry;
            int failures = 0;
            lock (_lock)
            {
                if (_byServer.TryGetValue(card.ServerId, out entry))
                {
                    if (!Due(entry, card)) return;
                    failures = CarriedFailures(entry);
                }
                else if (_byServer.Count >= MaxCachedProfiles && !EvictOldest()) return;
                entry = new Entry { Pending = true, Revision = card.ManifestRevision, Failures = failures };
                _byServer[card.ServerId] = entry;
                if (fromList) _listFetches++;
            }

            string id = card.ServerId, rwt = card.RwtVersion ?? "";
            Task.Run(async () =>
            {
                try { await FetchAsync(id, rwt, entry, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception ex)
                {
                    entry.ErrorCode = "KMH-NET-001";
                    entry.Transient = true;
                    KmhLog.Debug($"Global: mod profile fetch failed: {ex.Message}");
                }
                finally
                {
                    if (entry.Profile == null) { entry.Failures++; entry.RetryAtUtc = DateTime.UtcNow + RetryDelay(entry.Failures); }
                    entry.Pending = false;
                    if (fromList) lock (_lock) if (_listFetches > 0) _listFetches--;
                }
            });
        }

        private static async Task FetchAsync(string serverId, string rwtVersion, Entry entry, CancellationToken ct)
        {
            GlobalHttp.Result r = await GlobalHttp.GetLargeAsync(
                "/api/v1/directory/servers/" + Uri.EscapeDataString(serverId) + "/mod-profile", ModProfileDto.MaxResponseBytes, ct).ConfigureAwait(false);

            if (!r.Ok) { entry.ErrorCode = r.ErrorCode ?? ""; entry.Transient = IsTransient(r); return; }

            ModProfileDto profile = ModProfileDto.Parse(r.Body);
            if (profile == null) { entry.ErrorCode = "KMH-SEC-503"; return; }
            // Another server's list is never this one's answer, whatever routed it here.
            if (!string.IsNullOrEmpty(profile.ServerId) && !string.Equals(profile.ServerId, serverId, StringComparison.Ordinal))
            { entry.ErrorCode = "KMH-SEC-503"; return; }
            profile.RwtVersion = rwtVersion;

            // Comparison first: a reader that sees the profile must also see its comparison.
            entry.Comparison = ModComparison.Compare(profile, KmhLocalMods.ActiveNames());
            entry.ErrorCode = "";
            entry.Profile = profile;
        }

        public static void Invalidate()
        {
            lock (_lock) _byServer.Clear();
        }

        internal static void SeedForTest(string serverId, Entry entry)
        {
            lock (_lock) _byServer[serverId] = entry;
        }

        internal static void ResetForTest()
        {
            lock (_lock) { _byServer.Clear(); _listFetches = 0; }
        }

        internal static int ListFetchesForTest { get { lock (_lock) return _listFetches; } }
    }
}
