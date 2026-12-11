using System;
using System.Threading;
using System.Threading.Tasks;
using KMHPatch.Diagnostics;
using KMHPatch.Features.Account;
using KMHPatch.Features.Global;
using KMHPatch.SubProtocol;
using Newtonsoft.Json.Linq;

namespace KMHPatch.Features.Friends
{
    // Online status for friends, which the player may turn off, and the session report every Colony Nexus server needs, which
    // they may not. Only the player token proves which account this is. Failures are silent; the next tick retries.
    internal static class KmhPresenceReporter
    {
        // Global treats a player as offline after three missed reports, so report comfortably inside that.
        internal static readonly TimeSpan ReportEvery = TimeSpan.FromSeconds(60);

        private static DateTime _nextReportUtc = DateTime.MinValue;
        // Whether anything is published on Global that turning presence off would have to go and clear.
        private static bool _published;
        private static string _lastReported = "";
        private static int _inFlight;

        // Global's last challenge and the server it was for; the next report from there answers it with this game's clocks.
        internal sealed class Challenge
        {
            public readonly string Value, ServerId;
            public Challenge(string value, string serverId) { Value = value ?? ""; ServerId = serverId ?? ""; }
        }
        private static volatile Challenge _challenge;
        private static volatile bool _answered;

        private static string Directory => GlobalHttp.BaseUrl;
        private static string Token => KmhAccountStore.TokenFor(Directory);

        static KmhPresenceReporter() => KmhIdentityTeardown.Register("presence", Reset);

        public static void Reset()
        {
            _nextReportUtc = DateTime.MinValue;
            _published = false;
            _lastReported = "";
            _challenge = null;
            _answered = false;
        }

        // The session changed: report now rather than up to a minute later, or a friend sees the wrong server.
        public static void Invalidate()
        {
            _nextReportUtc = DateTime.MinValue;
            _challenge = null;
            _answered = false;
        }

        public static void Tick()
        {
            try
            {
                if (Volatile.Read(ref _inFlight) != 0) return;
                if (Token.Length == 0) return;
                bool social = KMHPatchMod.SettingsOrDefault.GlobalPresenceEnabled;
                if (!social && _published) { StopOnce(); return; }
                string serverId = KmhDispatcher.IsKmhServer ? KmhDispatcher.ServerId ?? "" : "";
                if (!social && serverId.Length == 0) return;
                // The first answer goes as soon as the world is up.
                bool firstAnswer = !_answered && _challenge is Challenge c && c.ServerId == serverId && serverId.Length > 0
                                && GameClocks(out _, out _);
                if (DateTime.UtcNow < _nextReportUtc && !firstAnswer) return;

                _nextReportUtc = DateTime.UtcNow.Add(ReportEvery);
                Report(serverId, social);
            }
            catch (Exception ex) { KmhLog.Debug($"Presence: tick failed ({ex.GetType().Name})."); }
        }

        private static void Report(string serverId, bool social = true)
        {
            if (Interlocked.CompareExchange(ref _inFlight, 1, 0) != 0) return;
            if (social) { _lastReported = serverId; _published = true; }
            long seq = social ? KmhFriendsClient.NextRead() : 0;
            // Read here, on the caller's thread (the game's own from Tick), once a report: two fields, and no save is forced.
            bool clocks = GameClocks(out int ticks, out float played);
            JObject body = Body(serverId, _challenge, clocks, ticks, played, social);
            if (body["proof"] != null) _answered = true;
            Task.Run(async () =>
            {
                try
                {
                    GlobalHttp.Result r = await GlobalHttp.PostAsync("/api/v1/player/presence",
                        body.ToString(Newtonsoft.Json.Formatting.None), Token, CancellationToken.None).ConfigureAwait(false);
                    // The answer is this player's friends lists: the request badge and toast come from here.
                    if (r != null && r.Ok)
                    {
                        string next = r.Body?["challenge"]?.Type == JTokenType.String ? (string)r.Body["challenge"] : "";
                        _challenge = next.Length > 0 && next.Length <= 128 && serverId.Length > 0 ? new Challenge(next, serverId) : null;
                        if (social) KmhFriendsClient.ApplyPresence(r.Body, seq);
                    }
                }
                catch (Exception ex) { KmhLog.Debug($"Presence: report failed: {ex.Message}"); }
                finally { Interlocked.Exchange(ref _inFlight, 0); }
            });
        }

        // A proof only answers a challenge Global gave for this same server, and only with a game loaded. Not social: friends
        // see nothing, and the session is still reported.
        internal static JObject Body(string serverId, Challenge challenge, bool clocks, int ticks, float played, bool social = true)
        {
            var body = new JObject();
            if (serverId.Length == 0) return body;
            body["server_id"] = serverId;
            if (!social) body["social"] = false;
            if (clocks && challenge != null && challenge.Value.Length > 0 && challenge.ServerId == serverId)
                body["proof"] = new JObject { ["challenge"] = challenge.Value, ["ticks"] = ticks, ["played"] = (double)played };
            return body;
        }

        private static bool GameClocks(out int ticks, out float played)
        {
            ticks = 0; played = 0;
            if (Verse.Current.ProgramState != Verse.ProgramState.Playing || Verse.Current.Game == null) return false;
            Verse.TickManager tm = Verse.Find.TickManager;
            Verse.GameInfo info = Verse.Find.GameInfo;
            if (tm == null || info == null) return false;
            ticks = tm.TicksGame;
            played = info.RealPlayTimeInteracting;
            return true;
        }

        internal static bool ReportForTest(string serverId)
        {
            bool published = _published;
            string last = _lastReported;
            Report(serverId ?? "");
            DateTime until = DateTime.UtcNow.AddSeconds(10);
            while (Volatile.Read(ref _inFlight) != 0 && DateTime.UtcNow < until) Thread.Sleep(5);
            _published = published;
            _lastReported = last;
            return Volatile.Read(ref _inFlight) == 0;
        }

        // Turning online status off clears what was already published rather than letting it age out over three minutes.
        private static void StopOnce()
        {
            if (!_published) return;
            if (Interlocked.CompareExchange(ref _inFlight, 1, 0) != 0) return;
            _published = false;
            _lastReported = "";
            Task.Run(async () =>
            {
                try
                {
                    await GlobalHttp.DeleteAsync("/api/v1/player/presence", Token, CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch (Exception ex) { KmhLog.Debug($"Presence: clear failed: {ex.Message}"); }
                finally { Interlocked.Exchange(ref _inFlight, 0); }
            });
        }

        internal static string LastReportedForTest => _lastReported;
        internal static bool PublishedForTest => _published;
    }
}
