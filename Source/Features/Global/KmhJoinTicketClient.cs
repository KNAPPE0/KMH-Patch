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
        // The literal address the socket reached, read from the socket itself: what a typed name or a tunnel resolved to.
        public static string Reached { get; private set; } = "";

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
                    UI.KmhServerText.Localize(UI.KmhDisplayText.InertLine(reason.Length > 0 ? reason : "?", 200))));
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
            Reached = RwtCompat.ReachedEndpoint();
            string token = KmhAccountStore.TokenFor(GlobalHttp.BaseUrl);
            if (token.Length == 0)
            {
                Problem = SignedOut;
                _nextTryUtc = DateTime.MaxValue;
                TellServer(session, serverId, SignedOut);
                return;
            }
            if (Interlocked.Exchange(ref _runningFor, session) == session) return;
            string dialled = Dialled, reached = Reached;

            Task.Run(async () =>
            {
                try { await RunAsync(serverId, dialled, reached, session, token).ConfigureAwait(false); }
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
        private static async Task<GlobalHttp.Result> RequestTicketAsync(string serverId, string dialled, string reached, string token)
        {
            // Bound to the endpoint actually dialled, so a server claiming another's id gets nothing to replay there.
            string json = RequestBody(serverId, await LanLiteralAsync(dialled).ConfigureAwait(false), reached);
            // Bound to the running Steam account so a credential copied onto another account cannot mint a ticket.
            ulong steam = Account.KmhSteamPersona.SteamId64();
            string path = "/api/v1/player/join-ticket" + (steam > 0 ? "?steam_id=" + steam : "");
            return await GlobalHttp.PostAsync(path, json, token, CancellationToken.None).ConfigureAwait(false);
        }

        internal static Func<string, Task<JObject>> FreshTicketForTest;
        internal static Action<JObject> SendAgainForTest;
        // Set while a later ticket of this session is out, so its refusal cannot undo the first verdict.
        private static bool _again;

        // A Discord linked or unlinked during a game reaches the server only in a ticket: a fresh one tells it now, not at
        // the next join. A busy or unreachable Global is asked again a few times, at the pace it asks for, while this session lasts.
        public static bool PresentAgainForDiscord()
        {
            int session = KmhDispatcher.SessionGeneration;
            string server = ApprovableServer(session);
            if (server.Length == 0 || server != KmhDispatcher.ServerId) return false;
            if (Interlocked.CompareExchange(ref _runningFor, session, -1) != -1) return false;
            string dialled = Dialled, reached = Reached;
            Task.Run(async () =>
            {
                try
                {
                    for (int attempt = 1; ; attempt++)
                    {
                        if (KmhDispatcher.SessionGeneration != session) return;
                        (JObject ticket, TimeSpan retryIn) = FreshTicketForTest != null
                            ? (await FreshTicketForTest(server).ConfigureAwait(false), TimeSpan.Zero)
                            : await FreshTicketAsync(server, dialled, reached).ConfigureAwait(false);
                        if (ticket != null) { KmhMainThread.Post(() => SendAgain(session, server, ticket)); return; }
                        TimeSpan wait = DiscordRetryWait(attempt, retryIn);
                        if (wait <= TimeSpan.Zero)
                        {
                            if (retryIn > TimeSpan.Zero) KmhLog.Info("Global: this server learns of the Discord change at your next join (Global stayed unavailable).");
                            return;
                        }
                        await Task.Delay(wait).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) { KmhLog.Debug($"Global: no fresh join ticket after the Discord link ({ex.GetType().Name})"); }
                finally { Interlocked.CompareExchange(ref _runningFor, -1, session); }
            });
            return true;
        }

        internal const int DiscordRefreshAttempts = 5;
        private static readonly TimeSpan MaxDiscordRetryWait = TimeSpan.FromMinutes(10);

        // Zero ends it: a refusal that waiting does not change (signed out, wrong address), or the attempts are spent.
        // Global's own Retry-After is kept, never shortened; a timeout or a 5xx backs off 15 s, 30 s, 60 s, 120 s.
        internal static TimeSpan DiscordRetryWait(int attempt, TimeSpan retryIn)
        {
            if (attempt >= DiscordRefreshAttempts || retryIn <= TimeSpan.Zero) return TimeSpan.Zero;
            TimeSpan backoff = TimeSpan.FromSeconds(15 * Math.Pow(2, attempt - 1));
            TimeSpan wait = retryIn > backoff ? retryIn : backoff;
            return wait > MaxDiscordRetryWait ? TimeSpan.Zero : wait;
        }

        // retryIn > 0 only for a failure that may pass: rate limited (Global's wait), unreachable or a server error.
        private static async Task<(JObject Ticket, TimeSpan RetryIn)> FreshTicketAsync(string serverId, string dialled, string reached)
        {
            string token = KmhAccountStore.TokenFor(GlobalHttp.BaseUrl);
            if (token.Length == 0) return (null, TimeSpan.Zero);
            GlobalHttp.Result r = await RequestTicketAsync(serverId, dialled, reached, token).ConfigureAwait(false);
            if (r.Ok && r.Body != null) return (r.Body, TimeSpan.Zero);
            KmhLog.Debug($"Global: no fresh join ticket after the Discord link ({RefusalCode(r)})");
            if (r.RateLimited) return (null, r.RetryAfter > TimeSpan.Zero ? r.RetryAfter : TimeSpan.FromSeconds(30));
            if (r.Unreachable || r.Status >= 500) return (null, TimeSpan.FromSeconds(1));
            return (null, TimeSpan.Zero);
        }

        // The server's stored form of the key this game holds, never the key: it issues a fresh one when this is not current.
        internal static string HeldResumeHash(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] h = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes("kmh.resume.v1:" + key));
                var sb = new System.Text.StringBuilder(64);
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        // Only to the session and server that verified the first, and only a v2 ticket bound to this session.
        internal static bool SendAgain(int session, string server, JObject ticket)
        {
            if (ApprovableServer(session) != server || KmhDispatcher.ServerId != server || !IsV2TicketFor(ticket, server, SessionNonce)) return false;
            _again = true;
            if (SendAgainForTest != null) SendAgainForTest(ticket);
            else KmhDispatcher.Send(KmhProtocol.Kind.JoinTicket,
                                    new { ticket, unverified = "", resume_held = HeldResumeHash(KmhAccountStore.ResumeKeyFor(server)) });
            return true;
        }

        private static async Task RunAsync(string serverId, string dialled, string reached, int session, string token)
        {
            GlobalHttp.Result r = await RequestTicketAsync(serverId, dialled, reached, token).ConfigureAwait(false);
            if (!r.Ok || r.Body == null)
            {
                string code = RefusalCode(r);
                (bool tell, TimeSpan wait) next = AfterRefusal(r);
                bool dead = TokenIsDead(r);
                KmhLog.Debug($"Global: no join ticket ({code})");
                KmhMainThread.Post(() =>
                {
                    // Signed out in those words, not "unconfirmed" on every join until Account & links happens to open.
                    bool forgot = dead && KmhAccountClient.ForgetRefusedToken(token, r.ErrorCode);
                    if (!StillSameSession(session, serverId, _session, _serverId)) return;
                    if (forgot)
                    {
                        Problem = SignedOut;
                        _nextTryUtc = DateTime.MaxValue;
                        TellServer(session, serverId, SignedOut);
                        return;
                    }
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
                KmhDispatcher.Send(KmhProtocol.Kind.JoinTicket,
                                   new { ticket = r.Body, unverified = "", resume_held = HeldResumeHash(KmhAccountStore.ResumeKeyFor(serverId)) });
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

        // 401 here means Global no longer takes the credential (idle 30 days, 180 days old, or signed out everywhere).
        internal static bool TokenIsDead(GlobalHttp.Result r) => r != null && r.Status == 401;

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
                    string at = UI.KmhDisplayText.Inert(string.IsNullOrEmpty(dialled) ? "?" : dialled, 200);
                    // A server that keeps its address private has none to point to: its owner is the one to ask, never the browser.
                    if (string.IsNullOrEmpty(publicEndpoint))
                        return IsLocalAddress(dialled)
                            ? UI.KmhText.Get("KMH_Join_LocalAddressPrivate",
                                "You connected through a local address ({0}) that Colony Nexus could not match to this server. Connect through the address its owner gave you.", at)
                            : UI.KmhText.Get("KMH_Join_OtherAddressPrivate",
                                "You connected through {0}, and Colony Nexus could not match that address to this server, which keeps its address private. Ask its owner which address to use.", at);
                    string pub = UI.KmhDisplayText.Inert(publicEndpoint, 200);
                    return IsLocalAddress(dialled)
                        ? UI.KmhText.Get("KMH_Join_LocalAddress",
                            "You connected through a local address ({0}). Global can only confirm your identity when you connect through the server's public address ({1}).", at, pub)
                        : UI.KmhText.Get("KMH_Join_OtherAddress",
                            "You connected through {0}, which is not the address this server registered with Colony Nexus Global ({1}), so Global cannot confirm your identity on this connection. Connect through {1} instead.", at, pub);
                case Unreachable:
                    return UI.KmhText.Get("KMH_Join_Unreachable",
                        "Colony Nexus Global could not be reached, so your identity on this server is not confirmed yet. Colony Nexus tries again on its own.");
                case ServerRefused:
                    return UI.KmhText.Get("KMH_Join_ServerRefused",
                        "This server did not accept your Colony Nexus Global ticket ({0}). Colony Nexus tries again on its own.",
                        UI.KmhServerText.Localize(UI.KmhDisplayText.Inert(string.IsNullOrEmpty(serverRefusal) ? "?" : serverRefusal, 200)));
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
            && ticket["version"] is JValue v && v.Type == JTokenType.Integer && ((long)v == 2 || (long)v == 3)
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
        internal static string RequestBody(string serverId, string dialled) => RequestBody(serverId, dialled, "");

        internal static string RequestBody(string serverId, string dialled, string reached)
            => RequestBody(serverId, dialled, reached, KmhCapabilities.Has(KmhCapabilities.JoinTicketV2),
                           KmhCapabilities.Has(KmhCapabilities.JoinTicketV3), SessionNonce);

        internal static string RequestBody(string serverId, string dialled, bool v2, string sessionNonce)
            => RequestBody(serverId, dialled, "", v2, false, sessionNonce);

        // v3 only where the server checks the reached address itself; Global decides whether it must.
        internal static string RequestBody(string serverId, string dialled, string reached, bool v2, bool v3, string sessionNonce)
        {
            var body = new JObject { ["server_id"] = serverId, ["dialled"] = dialled ?? "" };
            if (!string.IsNullOrEmpty(reached)) body["reached"] = reached;
            if ((v2 || v3) && !string.IsNullOrEmpty(sessionNonce))
            {
                // v2 always: an older Global ignores accept_v3 and signs v2, which a server that checks addresses still takes.
                body["version"] = 2;
                if (v3) body["accept_v3"] = true;
                body["session_nonce"] = sessionNonce;
            }
            return body.ToString(Newtonsoft.Json.Formatting.None);
        }

        internal static bool StillSameSession(int askedIn, string askedFor, int nowIn, string nowFor)
            => askedIn == nowIn && string.Equals(askedFor, nowFor, StringComparison.Ordinal);
    }
}
