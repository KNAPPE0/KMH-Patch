using System;
using System.Threading;
using System.Threading.Tasks;
using KMHPatch.Diagnostics;
using KMHPatch.Features.Account;
using KMHPatch.SubProtocol;
using Newtonsoft.Json.Linq;

namespace KMHPatch.Features.Global
{
    // The one round trip is to Global, not through the server it is addressed to.
    internal static class KmhJoinTicketClient
    {
        // The session a request is running for, so a new connection is never shut out by one still in flight.
        private static int _runningFor = -1;

        public static bool Verified;

        // SignedOut, Global's refusal code, or ServerRefused; empty while nothing has failed.
        public static string Problem { get; private set; } = "";
        public static string ServerRefusal { get; private set; } = "";
        public static string Dialled { get; private set; } = "";

        public const string SignedOut        = "signed_out";
        public const string Unreachable      = "unreachable";
        public const string ServerRefused    = "server";
        public const string EndpointMismatch = "KMH-SRV-321";

        private static int _session = -1;
        private static string _serverId = "";
        private static bool _ticketSent;
        // The server a v2 ticket of this session was sent to, then the one that verified it: the only one ever approved.
        private static string _sentV2For = "";
        public static string VerifiedV2ServerId { get; private set; } = "";
        private static int _failures;
        private static DateTime _nextTryUtc = DateTime.MaxValue;

        public static void Register()
            => KmhDispatcher.RegisterHandler(KmhProtocol.Kind.JoinVerified, OnVerified);

        private static void OnVerified(KmhEnvelope env)
        {
            bool ok = env?.GetBool("ok") ?? false;
            string reason = env?.GetString("reason") ?? "";
            bool refused = !ok && (env?.GetBool("refused") ?? false);
            string resume = ok ? env?.GetString("resume") ?? "" : "";
            KmhMainThread.Post(() => ApplyVerdict(ok, refused, reason, resume));
        }

        internal static void ApplyVerdict(bool ok, bool refused, string reason, string resume)
        {
            // Final: the server is closing this connection because the sign-in was not confirmed.
            if (refused)
            {
                KMHPatch.Notifications.KmhNotifications.AfterLeaving(UI.KmhText.Get("KMH_Join_SignInRefused",
                    "This server did not admit you: {0}.",
                    UI.KmhDisplayText.InertLine(reason.Length > 0 ? reason : "?", 200)));
                return;
            }
            // An older server answers a no-ticket notice as a failed ticket; only a ticket actually sent has a verdict.
            if (!_ticketSent) return;
            // A later ticket of an admitted session that is refused leaves the session as the first one verified it.
            bool again = _again;
            _again = false;
            if (again && !ok) { KmhLog.Debug($"Global: the server did not take a fresh join ticket - {reason}"); return; }
            Verified = ok;
            VerifiedV2ServerId = ok ? _sentV2For : "";
            if (ok)
            {
                Problem = ""; ServerRefusal = ""; _failures = 0; _nextTryUtc = DateTime.MaxValue;
                if (resume.Length > 0) KmhAccountStore.SetResumeKey(_serverId, resume);
                return;
            }
            Problem = ServerRefused;
            ServerRefusal = reason;
            Failed();
            if (reason.Length > 0) KmhLog.Debug($"Global: this server did not verify the join ticket - {reason}");
        }

        // The server is told which kind of unverified this is, so it never asks a signed-in player to sign in.
        public static void PresentAsync(string serverId)
        {
            if (string.IsNullOrEmpty(serverId)) return;
            int session = KmhDispatcher.SessionGeneration;
            if (session != _session || !string.Equals(serverId, _serverId, StringComparison.Ordinal)) BeginSession(session, serverId);
            // Every later hello of the session asks again; a ticket sent and not refused already answers them all.
            else if (_ticketSent && Problem.Length == 0) return;
            // Read now, from the connection itself: the server id is only what the far end claimed to be.
            Dialled = Catalog.CatalogPushGuard.CurrentEndpoint();
            string token = KmhAccountStore.TokenFor(GlobalHttp.BaseUrl);
            if (token.Length == 0)
            {
                Problem = SignedOut;
                _nextTryUtc = DateTime.MaxValue;
                TellServer(session, serverId, SignedOut);
                return;
            }
            if (Interlocked.Exchange(ref _runningFor, session) == session) return;
            string dialled = Dialled;

            Task.Run(async () =>
            {
                try { await RunAsync(serverId, dialled, session, token).ConfigureAwait(false); }
                catch (Exception ex)
                {
                    KmhLog.Debug($"Global: join ticket request failed ({ex.GetType().Name})");
                    KmhMainThread.Post(() =>
                    {
                        if (session != _session) return;
                        Problem = Unreachable;
                        Failed();
                        // A server holding the join for a sign-in hears now, not at its timeout.
                        TellServer(session, serverId, ServerClass(Unreachable, dialled));
                    });
                }
                finally { Interlocked.CompareExchange(ref _runningFor, -1, session); }
            });
        }

        // Every ticket of a session is asked for here, so a later one is bound exactly like the first.
        private static async Task<GlobalHttp.Result> RequestTicketAsync(string serverId, string dialled, string token)
        {
            // Bound to the endpoint actually dialled, so a server claiming another's id gets nothing to replay there.
            string json = RequestBody(serverId, await LanLiteralAsync(dialled).ConfigureAwait(false));
            // Bound to the running Steam account so a credential copied onto another account cannot mint a ticket.
            ulong steam = Account.KmhSteamPersona.SteamId64();
            string path = "/api/v1/player/join-ticket" + (steam > 0 ? "?steam_id=" + steam : "");
            return await GlobalHttp.PostAsync(path, json, token, CancellationToken.None).ConfigureAwait(false);
        }

        internal static Func<string, Task<JObject>> FreshTicketForTest;
        internal static Action<JObject> SendAgainForTest;
        // Set while a later ticket of this session is out, so its refusal cannot undo the first verdict.
        private static bool _again;

        // A Discord linked during a game reaches the server only in a ticket: a fresh one lets it ask now, not at the next join.
        public static bool PresentAgainForDiscord()
        {
            int session = KmhDispatcher.SessionGeneration;
            string server = ApprovableServer(session);
            if (server.Length == 0 || server != KmhDispatcher.ServerId) return false;
            if (Interlocked.CompareExchange(ref _runningFor, session, -1) != -1) return false;
            string dialled = Dialled;
            Task.Run(async () =>
            {
                try
                {
                    JObject ticket = await (FreshTicketForTest ?? (s => FreshTicketAsync(s, dialled)))(server).ConfigureAwait(false);
                    if (ticket != null) KmhMainThread.Post(() => SendAgain(session, server, ticket));
                }
                catch (Exception ex) { KmhLog.Debug($"Global: no fresh join ticket after the Discord link ({ex.GetType().Name})"); }
                finally { Interlocked.CompareExchange(ref _runningFor, -1, session); }
            });
            return true;
        }

        private static async Task<JObject> FreshTicketAsync(string serverId, string dialled)
        {
            string token = KmhAccountStore.TokenFor(GlobalHttp.BaseUrl);
            if (token.Length == 0) return null;
            GlobalHttp.Result r = await RequestTicketAsync(serverId, dialled, token).ConfigureAwait(false);
            if (r.Ok && r.Body != null) return r.Body;
            KmhLog.Debug($"Global: no fresh join ticket after the Discord link ({RefusalCode(r)})");
            return null;
        }

        // Only to the session and server that verified the first, and only a v2 ticket bound to this session.
        internal static bool SendAgain(int session, string server, JObject ticket)
        {
            if (ApprovableServer(session) != server || KmhDispatcher.ServerId != server || !IsV2TicketFor(ticket, server, SessionNonce)) return false;
            _again = true;
            if (SendAgainForTest != null) SendAgainForTest(ticket);
            else KmhDispatcher.Send(KmhProtocol.Kind.JoinTicket, new { ticket, unverified = "" });
            return true;
        }

        private static async Task RunAsync(string serverId, string dialled, int session, string token)
        {
            GlobalHttp.Result r = await RequestTicketAsync(serverId, dialled, token).ConfigureAwait(false);
            if (!r.Ok || r.Body == null)
            {
                string code = RefusalCode(r);
                (bool tell, TimeSpan wait) next = AfterRefusal(r);
                KmhLog.Debug($"Global: no join ticket ({code})");
                KmhMainThread.Post(() =>
                {
                    if (!StillSameSession(session, serverId, _session, _serverId)) return;
                    Problem = code;
                    Failed(next.wait);
                    if (next.tell) TellServer(session, serverId, ServerClass(code, dialled));
                });
                return;
            }

            // Sent as-is (reshaping breaks the signature); dropped if the session moved on, or the next server gets it.
            KmhMainThread.Post(() =>
            {
                if (!StillSameSession(session, serverId, KmhDispatcher.SessionGeneration, KmhDispatcher.ServerId)) return;
                _ticketSent = true;
                _sentV2For = IsV2TicketFor(r.Body, serverId, SessionNonce) ? serverId : "";
                KmhDispatcher.Send(KmhProtocol.Kind.JoinTicket, new { ticket = r.Body, unverified = "" });
            });
        }

        public static void Tick()
        {
            if (Verified || !KmhDispatcher.IsKmhServer || string.IsNullOrEmpty(_serverId)) return;
            if (Volatile.Read(ref _runningFor) != -1 || _session != KmhDispatcher.SessionGeneration) return;
            if (!RetryDue(Problem, KmhAccountStore.TokenFor(GlobalHttp.BaseUrl).Length > 0, DateTime.UtcNow, _nextTryUtc)) return;
            _nextTryUtc = DateTime.MaxValue;
            PresentAsync(_serverId);
        }

        internal static bool RetryDue(string problem, bool hasToken, DateTime nowUtc, DateTime nextTryUtc)
        {
            if (problem == SignedOut) return hasToken;
            if (string.IsNullOrEmpty(problem) || !hasToken) return false;
            return nowUtc >= nextTryUtc;
        }

        internal static TimeSpan Backoff(int failures)
        {
            int n = Math.Max(1, Math.Min(failures, 7));
            double s = Math.Min(600, 15 * Math.Pow(2, n - 1));
            return TimeSpan.FromSeconds(s);
        }

        // Global's per-address limit is no verdict: players sharing an address wait as told while the server holds the join.
        internal static (bool tell, TimeSpan wait) AfterRefusal(GlobalHttp.Result r)
            => r != null && r.RateLimited ? (false, r.RetryAfter) : (true, TimeSpan.Zero);

        private static void Failed(TimeSpan wait = default)
        {
            _failures++;
            _nextTryUtc = DateTime.UtcNow + (wait > TimeSpan.Zero ? wait : Backoff(_failures));
        }

        internal static string RefusalCode(GlobalHttp.Result r)
        {
            if (r == null || r.Unreachable) return Unreachable;
            if (!string.IsNullOrEmpty(r.ErrorCode)) return r.ErrorCode;
            return "http." + r.Status;
        }

        // What the server is told: only which kind of unverified this is, never the addresses or Global's answer.
        internal static string ServerClass(string problem, string dialled)
        {
            if (problem == SignedOut) return SignedOut;
            if (problem == EndpointMismatch) return IsLocalAddress(dialled) ? "local_address" : "other_address";
            return "unconfirmed";
        }

        // Queued even on the main thread: run inside the hello, it went before the ack and was dropped.
        // The key goes only to the server that issued it, and only where that server may admit on its own record.
        private static void TellServer(int session, string serverId, string unverified)
            => KmhMainThread.Later(() =>
            {
                if (!StillSameSession(session, serverId, KmhDispatcher.SessionGeneration, KmhDispatcher.ServerId)) return;
                string resume = unverified == "local_address" || unverified == "unconfirmed" ? KmhAccountStore.ResumeKeyFor(serverId) : "";
                KmhDispatcher.Send(KmhProtocol.Kind.JoinTicket, new { ticket = (object)null, unverified, resume });
            });

        // A LAN name (box.lan, localhost) as the literal address it reached: Global accepts a local address only as a literal.
        internal static async Task<string> LanLiteralAsync(string dialled, Func<string, Task<System.Net.IPAddress[]>> resolve = null)
        {
            string e = (dialled ?? "").Trim();
            int colon = e.LastIndexOf(':');
            if (colon <= 0 || colon == e.Length - 1) return dialled;
            string host = e.Substring(0, colon).Trim('[', ']'), port = e.Substring(colon + 1);
            if (System.Net.IPAddress.TryParse(host, out _)) return dialled;
            System.Net.IPAddress[] found;
            try
            {
                Task<System.Net.IPAddress[]> lookup = (resolve ?? System.Net.Dns.GetHostAddressesAsync)(host);
                found = await Task.WhenAny(lookup, Task.Delay(3000)).ConfigureAwait(false) == lookup ? await lookup.ConfigureAwait(false) : null;
            }
            catch (Exception) { found = null; }
            foreach (System.Net.IPAddress ip in found ?? Array.Empty<System.Net.IPAddress>())
            {
                System.Net.IPAddress a = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
                string literal = a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "[" + a + "]" : a.ToString();
                if (IsLocalAddress(literal + ":" + port)) return literal + ":" + port;
            }
            return dialled;
        }

        internal static string ProblemText(string problem, string serverRefusal, string dialled, string publicEndpoint)
        {
            switch (problem ?? "")
            {
                case "":
                    return "";
                case SignedOut:
                    return UI.KmhText.Get("KMH_Join_SignedOut",
                        "You are not signed in to Colony Nexus Global. Link Steam under Account & links - Colony Nexus then confirms you on this server without a reconnect.");
                case EndpointMismatch:
                    string pub = string.IsNullOrEmpty(publicEndpoint)
                        ? UI.KmhText.Get("KMH_Join_PublicUnknown", "the address the server browser lists")
                        : UI.KmhDisplayText.Inert(publicEndpoint, 200);
                    string at = UI.KmhDisplayText.Inert(string.IsNullOrEmpty(dialled) ? "?" : dialled, 200);
                    return IsLocalAddress(dialled)
                        ? UI.KmhText.Get("KMH_Join_LocalAddress",
                            "You connected through a local address ({0}). Global can only confirm your identity when you connect through the server's public address ({1}).", at, pub)
                        : UI.KmhText.Get("KMH_Join_OtherAddress",
                            "You connected through {0}, which is not the address this server registered with Colony Nexus Global ({1}), so Global cannot confirm your identity on this connection.", at, pub);
                case Unreachable:
                    return UI.KmhText.Get("KMH_Join_Unreachable",
                        "Colony Nexus Global could not be reached, so your identity on this server is not confirmed yet. Colony Nexus tries again on its own.");
                case ServerRefused:
                    return UI.KmhText.Get("KMH_Join_ServerRefused",
                        "This server did not accept your Colony Nexus Global ticket ({0}). Colony Nexus tries again on its own.",
                        UI.KmhDisplayText.Inert(string.IsNullOrEmpty(serverRefusal) ? "?" : serverRefusal, 200));
                default:
                    return UI.KmhText.Get("KMH_Join_Refused",
                        "You are signed in, but Colony Nexus Global did not confirm your identity on this server ({0}). Colony Nexus tries again on its own.",
                        UI.KmhDisplayText.Inert(problem, 64));
            }
        }

        public static string CurrentProblemText()
        {
            if (Verified) return "";
            string pub = KmhDirectoryClient.CardById(KmhDispatcher.ServerId)?.JoinEndpoint ?? "";
            return ProblemText(Problem, ServerRefusal, Dialled, pub);
        }

        // Display only, and literal: loopback, private, link-local and carrier-grade NAT ranges, and local names.
        internal static bool IsLocalAddress(string endpoint)
        {
            string host = (endpoint ?? "").Trim();
            int colon = host.LastIndexOf(':');
            if (colon > 0 && host.IndexOf(':') == colon) host = host.Substring(0, colon);
            else if (host.StartsWith("[", StringComparison.Ordinal) && host.IndexOf(']') > 0) host = host.Substring(1, host.IndexOf(']') - 1);
            host = host.Trim('[', ']');
            if (host.Length == 0) return false;
            if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".lan", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".home", StringComparison.OrdinalIgnoreCase)) return true;
            if (!System.Net.IPAddress.TryParse(host, out System.Net.IPAddress ip)) return false;
            if (System.Net.IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            {
                byte[] v6 = ip.GetAddressBytes();
                return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (v6[0] & 0xFE) == 0xFC;
            }
            byte[] b = ip.GetAddressBytes();
            return b[0] == 10 || b[0] == 127
                || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 169 && b[1] == 254)
                || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
        }

        private static void BeginSession(int session, string serverId)
        {
            _session = session; _serverId = serverId ?? "";
            Verified = false; Problem = ""; ServerRefusal = ""; Dialled = "";
            _ticketSent = false; _failures = 0; _nextTryUtc = DateTime.MaxValue;
            _sentV2For = ""; VerifiedV2ServerId = ""; _again = false;
        }

        // Read from the ticket Global signed, not from the request: a v1 ticket, or one for another server or session, is none.
        internal static bool IsV2TicketFor(JObject ticket, string serverId, string sessionNonce)
            => ticket != null && !string.IsNullOrEmpty(serverId) && !string.IsNullOrEmpty(sessionNonce)
            && ticket["version"] is JValue v && v.Type == JTokenType.Integer && (long)v == 2
            && ticket["server_id"] is JValue s && s.Type == JTokenType.String && (string)s == serverId
            && ticket["session_nonce"] is JValue n && n.Type == JTokenType.String && (string)n == sessionNonce;

        // The server this session may approve at Global, or empty: verified now, by a v2 ticket of this very session.
        public static string ApprovableServer(int session) => Verified && session == _session ? VerifiedV2ServerId : "";

        internal static bool TicketSentForTest { get => _ticketSent; set => _ticketSent = value; }
        internal static (int, bool, string) SaveForTest() => (_session, Verified, VerifiedV2ServerId);
        internal static void RestoreForTest((int Session, bool Verified, string Server) s)
        {
            _session = s.Session; Verified = s.Verified; VerifiedV2ServerId = s.Server ?? "";
        }

        internal static void ForgetSession()
        {
            SessionNonce = "";
            BeginSession(-1, "");
            Volatile.Write(ref _runningFor, -1);
        }

        // The nonce from this session's hello; empty on a server that sends none, which then gets a v1 ticket.
        public static string SessionNonce = "";

        // Version 2 only where the server says it verifies one and gave this session a nonce to bind it to.
        internal static string RequestBody(string serverId, string dialled)
            => RequestBody(serverId, dialled, KmhCapabilities.Has(KmhCapabilities.JoinTicketV2), SessionNonce);

        internal static string RequestBody(string serverId, string dialled, bool v2, string sessionNonce)
        {
            var body = new JObject { ["server_id"] = serverId, ["dialled"] = dialled ?? "" };
            if (v2 && !string.IsNullOrEmpty(sessionNonce))
            {
                body["version"] = 2;
                body["session_nonce"] = sessionNonce;
            }
            return body.ToString(Newtonsoft.Json.Formatting.None);
        }

        internal static bool StillSameSession(int askedIn, string askedFor, int nowIn, string nowFor)
            => askedIn == nowIn && string.Equals(askedFor, nowFor, StringComparison.Ordinal);
    }
}
