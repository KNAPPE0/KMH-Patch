using System;
using System.Threading;
using System.Threading.Tasks;
using KMHPatch.Diagnostics;

using KMHPatch.Features.Global;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace KMHPatch.Features.Account
{
    internal enum DiscordLinkState { Unknown, Loading, Ready, Linking, Pending, Reconfirm, Unavailable }

    // What the last step ended in, so the page can say it in words; never a reason to retry on its own.
    internal enum DiscordLinkOutcome { None, Linked, Unlinked, Expired, Cancelled, Declined, Unavailable, Taken, Mismatch, RateLimited, NeedsUsername, ChatRestricted }

    // Never sees a code, token or secret, and cannot state its own Discord id; Global decides everything. The link is
    // finished here, in the signed-in game, for the exact account the player was shown - never in the browser.
    internal static class KmhDiscordLinkClient
    {
        // Global's codes for the Discord link, as KmhErrorCodes names them.
        internal const string CodeUnavailable    = "KMH-DSC-770";
        internal const string CodeStateInvalid   = "KMH-DSC-771";
        internal const string CodeTaken          = "KMH-DSC-773";
        internal const string CodeRateLimited    = "KMH-DSC-774";
        internal const string CodePendingMissing = "KMH-DSC-775";
        internal const string CodeMismatch       = "KMH-DSC-776";
        internal const string CodeNeedsUsername  = "KMH-DSC-778";
        internal const string CodeNoRecentJoin   = "KMH-DSC-779";
        // Global refuses an unlink while the account is muted or banned in Global Chat.
        internal const string CodeChatMuted      = "KMH-GCH-903";
        internal const string CodeChatBanned     = "KMH-GCH-904";
        // No code from Global: unreachable, signed out, or no answer at all.
        internal const string CodeNoAnswer       = "unavailable";

        // Only while the player is at Discord; ordinary refreshes are on demand.
        private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(3);

        // Past this the state Global minted is dead, so polling on cannot change the answer.
        private static readonly TimeSpan GiveUpAfter = TimeSpan.FromMinutes(6);

        public static DiscordLinkState State { get; private set; } = DiscordLinkState.Unknown;
        public static bool   Linked      { get; private set; }
        // False means no OAuth app on Global, so no button; it must not be reported as Global being unreachable.
        public static bool   Available   { get; private set; }
        public static string DisplayName { get; private set; } = "";
        // The unique Discord username; the display name is anyone's to copy, so this is what the player checks.
        public static string Username    { get; private set; } = "";
        public static string DiscordId   { get; private set; } = "";
        public static string ErrorCode   { get; private set; } = "";
        public static DiscordLinkOutcome Outcome { get; private set; } = DiscordLinkOutcome.None;

        // What the browser half produced and the player has not yet confirmed in game.
        public static string PendingDiscordId   { get; private set; } = "";
        public static string PendingUsername    { get; private set; } = "";
        public static string PendingDisplayName { get; private set; } = "";
        public static DateTime PendingExpiresUtc { get; private set; } = DateTime.MinValue;
        public static bool HasPending => PendingDiscordId.Length > 0;

        // Only the slot: this client's retry timing is its own, not the shared interval backoff.
        private static readonly Global.KmhPollGate _gate = Global.KmhPollGate.SlotOnly();
        public static bool Busy => _gate.Busy;

        private static DateTime _nextPollUtc = DateTime.MinValue;
        private static DateTime _linkingUntilUtc = DateTime.MinValue;

        private static string Directory => GlobalHttp.BaseUrl;

        static KmhDiscordLinkClient() => KmhIdentityTeardown.Register("discord link", Reset);

        public static void Reset()
        {
            State = DiscordLinkState.Unknown;
            Linked = false; Available = false; DisplayName = ""; Username = ""; DiscordId = ""; ErrorCode = "";
            Outcome = DiscordLinkOutcome.None;
            ClearPending();
            Approvals = new System.Collections.Generic.List<ServerApproval>();
            ApprovalsLoaded = false;
            ApprovalsFailed = false;
            _linkingUntilUtc = DateTime.MinValue;
            // _nextRetryUtc deliberately survives: the no-token path calls Reset, so clearing it restores a per-frame loop.
        }

        private static void ClearPending()
        {
            PendingDiscordId = ""; PendingUsername = ""; PendingDisplayName = ""; PendingExpiresUtc = DateTime.MinValue;
        }

        // Retrying states loop back on themselves and this runs every frame, so the floor stops a request per frame.
        private static readonly TimeSpan RetryEvery = TimeSpan.FromSeconds(5);
        private static DateTime _nextRetryUtc = DateTime.MinValue;

        public static void RefreshIfNeeded()
        {
            if (State == DiscordLinkState.Unknown || State == DiscordLinkState.Unavailable)
            {
                if (DateTime.UtcNow < _nextRetryUtc) return;
                _nextRetryUtc = DateTime.UtcNow + RetryEvery;
                Refresh();
                return;
            }

            // A confirmation left too long is gone on Global, so the prompt must not outlive it.
            if (State == DiscordLinkState.Pending && PendingExpiresUtc != DateTime.MinValue && DateTime.UtcNow > PendingExpiresUtc)
            {
                ClearPending();
                State = DiscordLinkState.Ready;
                Outcome = DiscordLinkOutcome.Expired;
                return;
            }

            // The browser half finishes on its own, so nothing tells the game about it.
            if (State != DiscordLinkState.Linking) return;
            if (DateTime.UtcNow > _linkingUntilUtc) { State = DiscordLinkState.Ready; Outcome = DiscordLinkOutcome.Expired; return; }
            if (DateTime.UtcNow < _nextPollUtc) return;
            _nextPollUtc = DateTime.UtcNow + PollEvery;
            Refresh(keepLinking: true);
        }

        public static void Refresh() => Refresh(false);

        // A link finished in the browser while this window was closed waits on Global for minutes after the game's own
        // poll gave up, so the window asks again each time it opens. A link still being polled is left to that poll.
        public static void RefreshOnOpen()
        {
            if (State == DiscordLinkState.Linking || State == DiscordLinkState.Loading) return;
            Refresh();
        }

        private static void Refresh(bool keepLinking)
        {
            if (!_gate.TryEnter()) return;
            if (!keepLinking) State = DiscordLinkState.Loading;
            Task.Run(async () =>
            {
                try { await StatusAsync(keepLinking, CancellationToken.None).ConfigureAwait(false); }
                catch (Exception ex)
                {
                    KmhLog.Debug($"Discord link: status failed: {ex.GetType().Name}");
                    if (!keepLinking) State = DiscordLinkState.Unavailable;
                }
                finally
                {
                    _gate.Exit();
                    Action after = AfterStatus;
                    if (after != null) KmhMainThread.Post(after);
                }
            });
        }

        // Run on the main thread after each status answer, so a server's offer that waited for it can be shown.
        internal static Action AfterStatus;

        private static async Task StatusAsync(bool keepLinking, CancellationToken ct)
        {
            string token = KmhAccountStore.TokenFor(Directory);
            if (token.Length == 0) { Reset(); return; }

            GlobalHttp.Result r = await GlobalHttp.GetAsync("/api/v1/player/discord", token, ct).ConfigureAwait(false);
            if (!r.Ok || r.Body == null)
            {
                // A failed poll mid-flow is not a failed link - the browser half is still running.
                if (keepLinking) return;
                State = DiscordLinkState.Unavailable; ErrorCode = r.ErrorCode;
                return;
            }
            Apply(r.Body);
        }

        // Global's own start page, never Discord's: it ties the browser to this request before sending it on to Discord.
        public static void BeginLink() => Run("start", BeginAsync);

        private static async Task BeginAsync(string token, CancellationToken ct)
        {
            ErrorCode = ""; Outcome = DiscordLinkOutcome.None;
            GlobalHttp.Result r = await GlobalHttp.PostAsync("/api/v1/player/discord/link", "{}", token, ct)
                                                  .ConfigureAwait(false);
            if (!r.Ok || r.Body == null) { Failed(r); return; }

            string url = r.Body["start_url"] is JValue s && s.Type == JTokenType.String ? (string)s : "";
            if (!IsGlobalStartUrl(url, Directory)) { State = DiscordLinkState.Unavailable; Outcome = DiscordLinkOutcome.Unavailable; return; }

            ClearPending();
            State = DiscordLinkState.Linking;
            _linkingUntilUtc = DateTime.UtcNow + GiveUpAfter;
            _nextPollUtc = DateTime.UtcNow + PollEvery;

            // Opening a URL is a main-thread action, and this ran on a pool thread.
            KmhMainThread.Post(() =>
            {
                try { Application.OpenURL(url); }
                catch (Exception ex) { KmhLog.Debug($"Discord link: could not open a browser: {ex.GetType().Name}"); }
            });
        }

        // The id the player was shown goes back, so Global links exactly that account or nothing.
        public static void Confirm()
        {
            string id = PendingDiscordId;
            if (id.Length == 0) return;
            Run("confirm", async (token, ct) =>
            {
                GlobalHttp.Result r = await GlobalHttp.PostAsync("/api/v1/player/discord/confirm", ConfirmBody(id), token, ct)
                                                      .ConfigureAwait(false);
                if (!r.Ok) { Failed(r); return; }
                ClearPending();
                if (r.Body != null && r.Body["linked"] != null) Apply(r.Body);
                else await StatusAsync(false, ct).ConfigureAwait(false);
                if (Linked) { Outcome = DiscordLinkOutcome.Linked; KmhMainThread.Post(AfterLinked); }
            });
        }

        // Linked during a game: the server there asks now whether to use it, rather than at the next join.
        internal static Action AfterLinked = () => Global.KmhJoinTicketClient.PresentAgainForDiscord();

        internal static string ConfirmBody(string discordId)
            => new JObject { ["discord_id"] = discordId ?? "" }.ToString(Newtonsoft.Json.Formatting.None);

        // "That's not me": drops what the browser produced, so nobody else's Discord can be confirmed later.
        public static void Decline()
        {
            Run("decline", async (token, ct) =>
            {
                GlobalHttp.Result r = await GlobalHttp.PostAsync("/api/v1/player/discord/decline", "{}", token, ct).ConfigureAwait(false);
                if (!r.Ok && !r.Unreachable && r.ErrorCode != CodePendingMissing) { Failed(r); return; }
                ClearPending();
                State = r.Unreachable ? DiscordLinkState.Unavailable : DiscordLinkState.Ready;
                Outcome = r.Unreachable ? DiscordLinkOutcome.Unavailable : DiscordLinkOutcome.Declined;
            });
        }

        // Stops waiting here; the browser half cannot link anything without a confirmation from this game.
        public static void CancelLinking()
        {
            if (State != DiscordLinkState.Linking) return;
            _linkingUntilUtc = DateTime.MinValue;
            State = DiscordLinkState.Ready;
            Outcome = DiscordLinkOutcome.Cancelled;
        }

        public static void Unlink() => Run("unlink", async (token, ct) =>
        {
            // The server holding this session learns of it now, as it does of a link, not at the next join.
            if (await UnlinkAsync(token, ct).ConfigureAwait(false)) { Outcome = DiscordLinkOutcome.Unlinked; KmhMainThread.Post(AfterLinked); }
        });

        // Unlink first, so a new account is never linked beside the old one even for a moment.
        public static void ChangeAccount() => Run("change", async (token, ct) =>
        {
            if (Linked && !await UnlinkAsync(token, ct).ConfigureAwait(false)) return;
            await BeginAsync(token, ct).ConfigureAwait(false);
        });

        private static async Task<bool> UnlinkAsync(string token, CancellationToken ct)
        {
            GlobalHttp.Result r = await GlobalHttp.PostAsync("/api/v1/player/discord/unlink", "{}", token, ct).ConfigureAwait(false);
            if (!r.Ok || r.Body == null) { Failed(r); return false; }
            Apply(r.Body);
            return !Linked;
        }

        private static void Run(string what, Func<string, CancellationToken, Task> work)
        {
            if (!_gate.TryEnter()) return;
            Task.Run(async () =>
            {
                try
                {
                    string token = KmhAccountStore.TokenFor(Directory);
                    if (token.Length == 0) { Reset(); return; }
                    await work(token, CancellationToken.None).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    KmhLog.Debug($"Discord link: {what} failed: {ex.GetType().Name}");
                    State = DiscordLinkState.Unavailable;
                    Outcome = DiscordLinkOutcome.Unavailable;
                }
                finally { _gate.Exit(); }
            });
        }

        // Global's refusal, as words the page can show; the state stays usable so the player can start again.
        private static void Failed(GlobalHttp.Result r)
        {
            ErrorCode = r?.ErrorCode ?? "";
            Outcome = OutcomeFor(r);
            if (Outcome == DiscordLinkOutcome.Expired || Outcome == DiscordLinkOutcome.Mismatch || Outcome == DiscordLinkOutcome.Taken) ClearPending();
            State = Outcome == DiscordLinkOutcome.Unavailable ? DiscordLinkState.Unavailable
                  : HasPending ? DiscordLinkState.Pending
                  : State == DiscordLinkState.Reconfirm ? DiscordLinkState.Reconfirm : DiscordLinkState.Ready;
        }

        internal static DiscordLinkOutcome OutcomeFor(GlobalHttp.Result r)
        {
            if (r == null) return DiscordLinkOutcome.Unavailable;
            switch (r.ErrorCode ?? "")
            {
                case CodeTaken:          return DiscordLinkOutcome.Taken;
                case CodeMismatch:       return DiscordLinkOutcome.Mismatch;
                case CodePendingMissing:
                case CodeStateInvalid:   return DiscordLinkOutcome.Expired;
                case CodeRateLimited:    return DiscordLinkOutcome.RateLimited;
                case CodeNeedsUsername:  return DiscordLinkOutcome.NeedsUsername;
                case CodeChatMuted:
                case CodeChatBanned:     return DiscordLinkOutcome.ChatRestricted;
            }
            if (r.RateLimited) return DiscordLinkOutcome.RateLimited;
            return DiscordLinkOutcome.Unavailable;
        }

        // A URL from the network, handed to the shell: only the start page of the Global this client already talks to,
        // over https unless that Global is this machine.
        internal static bool IsGlobalStartUrl(string url, string globalBase)
        {
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(globalBase)) return false;
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri) || !Uri.TryCreate(globalBase, UriKind.Absolute, out Uri home)) return false;
            if (uri.Scheme != home.Scheme || !string.Equals(uri.Host, home.Host, StringComparison.OrdinalIgnoreCase) || uri.Port != home.Port) return false;
            if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) return false;
            return uri.AbsolutePath == "/discord/start" && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0;
        }

        // A link made before in-game confirmation existed is used nowhere until the player confirms it once, here.
        public static void ConfirmExisting()
        {
            string id = DiscordId;
            if (id.Length == 0 || State != DiscordLinkState.Reconfirm) return;
            Run("reconfirm", async (token, ct) =>
            {
                GlobalHttp.Result r = await GlobalHttp.PostAsync("/api/v1/player/discord/confirm", ConfirmBody(id), token, ct)
                                                      .ConfigureAwait(false);
                if (!r.Ok) { Failed(r); return; }
                if (r.Body != null && r.Body["linked"] != null) Apply(r.Body);
                else await StatusAsync(false, ct).ConfigureAwait(false);
                if (Linked && State == DiscordLinkState.Ready) { Outcome = DiscordLinkOutcome.Linked; KmhMainThread.Post(AfterLinked); }
            });
        }

        // ---- servers this player let see their Discord ----

        internal sealed class ServerApproval { public string ServerId = "", Name = ""; public long ApprovedAt; }
        public static System.Collections.Generic.List<ServerApproval> Approvals { get; private set; } = new System.Collections.Generic.List<ServerApproval>();
        public static bool ApprovalsLoaded { get; private set; }
        private static readonly Global.KmhPollGate _approvalGate = Global.KmhPollGate.SlotOnly();
        public static bool ApprovalsBusy => _approvalGate.Busy;

        public static void RefreshApprovals()
        {
            if (!_approvalGate.TryEnter()) return;
            Task.Run(async () =>
            {
                try { await LoadApprovalsAsync(CancellationToken.None).ConfigureAwait(false); }
                catch (Exception ex) { ApprovalsFailed = true; KmhLog.Debug($"Discord link: server list failed: {ex.GetType().Name}"); }
                finally { _approvalGate.Exit(); }
            });
        }

        private static async Task LoadApprovalsAsync(CancellationToken ct)
        {
            string token = KmhAccountStore.TokenFor(Directory);
            if (token.Length == 0) return;
            GlobalHttp.Result r = await GlobalHttp.GetAsync("/api/v1/player/discord/servers", token, ct).ConfigureAwait(false);
            ApprovalsFailed = !r.Ok || r.Body == null;
            if (ApprovalsFailed) return;
            Approvals = ReadApprovals(r.Body);
            ApprovalsLoaded = true;
        }

        // The last list request got no answer, so an empty list says nothing about which servers can see the Discord.
        public static bool ApprovalsFailed { get; private set; }

        internal enum ApprovalsView { Checking, Failed, None, Listed }

        internal static ApprovalsView ViewOfApprovals(bool loaded, bool failed, int count)
            => !loaded ? (failed ? ApprovalsView.Failed : ApprovalsView.Checking) : count == 0 ? ApprovalsView.None : ApprovalsView.Listed;

        internal static System.Collections.Generic.List<ServerApproval> ReadApprovals(JObject body)
        {
            var list = new System.Collections.Generic.List<ServerApproval>();
            if (!(body?["servers"] is JArray rows)) return list;
            foreach (JToken row in rows)
            {
                if (!(row is JObject o) || !(o["server_id"] is JValue id) || id.Type != JTokenType.String) continue;
                string serverId = (string)id;
                if (serverId.Length == 0 || serverId.Length > 64) continue;
                string name = o["server_name"] is JValue n && n.Type == JTokenType.String ? (string)n
                            : o["name"] is JValue m && m.Type == JTokenType.String ? (string)m : "";
                long at = o["approved_at"] is JValue a && a.Type == JTokenType.Integer ? (long)a : 0;
                list.Add(new ServerApproval { ServerId = serverId, Name = Sanitize(name), ApprovedAt = at });
                if (list.Count >= 200) break;
            }
            return list;
        }

        // Asked before this client consents on a server, so the server can only ever learn the id from Global. Error is ""
        // once approved; Already says it was approved before, so a refusal later withdraws only an approval made here.
        public static async Task<(string Error, bool Already)> ApproveServerAsync(string serverId, CancellationToken ct)
        {
            string token = KmhAccountStore.TokenFor(Directory);
            if (token.Length == 0 || string.IsNullOrEmpty(serverId)) return (CodeNoAnswer, false);
            GlobalHttp.Result list = await GlobalHttp.GetAsync("/api/v1/player/discord/servers", token, ct).ConfigureAwait(false);
            GlobalHttp.Result r = await GlobalHttp.PostAsync("/api/v1/player/discord/servers/approve", ServerBody(serverId), token, ct)
                                                  .ConfigureAwait(false);
            if (r.Ok && r.Body != null) { Approvals = ReadApprovals(r.Body); ApprovalsLoaded = true; ApprovalsFailed = false; }
            return ApprovalOutcome(serverId, list, r);
        }

        // Approved only when Global's own answer names this server. A list that did not load proves nothing about before,
        // so the approval counts as made here and a refusal withdraws it.
        internal static (string Error, bool Already) ApprovalOutcome(string serverId, GlobalHttp.Result list, GlobalHttp.Result approve)
        {
            bool Names(GlobalHttp.Result x) => x != null && x.Ok && x.Body != null
                && ReadApprovals(x.Body).Exists(a => string.Equals(a.ServerId, serverId, StringComparison.OrdinalIgnoreCase));
            if (approve == null || !approve.Ok) return (string.IsNullOrEmpty(approve?.ErrorCode) ? CodeNoAnswer : approve.ErrorCode, false);
            if (!Names(approve)) return (CodeNoAnswer, false);
            return ("", Names(list));
        }

        // "" once withdrawn; Global answers with the list that is left.
        public static async Task<string> RevokeApprovalAsync(string serverId, CancellationToken ct)
        {
            string token = KmhAccountStore.TokenFor(Directory);
            if (token.Length == 0 || string.IsNullOrEmpty(serverId)) return CodeNoAnswer;
            GlobalHttp.Result r = await GlobalHttp.PostAsync("/api/v1/player/discord/servers/revoke", ServerBody(serverId), token, ct)
                                                  .ConfigureAwait(false);
            if (r.Ok && r.Body != null) { Approvals = ReadApprovals(r.Body); ApprovalsLoaded = true; ApprovalsFailed = false; }
            return r.Ok ? "" : string.IsNullOrEmpty(r.ErrorCode) ? CodeNoAnswer : r.ErrorCode;
        }

        public static void RevokeServer(string serverId)
        {
            if (string.IsNullOrEmpty(serverId) || !_approvalGate.TryEnter()) return;
            Task.Run(async () =>
            {
                try
                {
                    string error = await RevokeApprovalAsync(serverId, CancellationToken.None).ConfigureAwait(false);
                    if (error.Length > 0) { ErrorCode = error; Outcome = DiscordLinkOutcome.Unavailable; }
                }
                catch (Exception ex) { KmhLog.Debug($"Discord link: revoke failed: {ex.GetType().Name}"); }
                finally { _approvalGate.Exit(); }
            });
        }

        internal static string ServerBody(string serverId)
            => new JObject { ["server_id"] = serverId ?? "" }.ToString(Newtonsoft.Json.Formatting.None);

        // Read back from what Global returned, never from what was asked for. An answer while the player is still at
        // Discord keeps Linking, or the first one before they finish ends the polling for good.
        internal static void Apply(JObject body)
        {
            Linked = (bool?)body["linked"] ?? false;
            // Absent means an older Global without the field; it still has the endpoints, so the button stays.
            Available = ((bool?)body["available"] ?? true) && OffersV2(KmhGlobalCapabilities.State, KmhGlobalCapabilities.DiscordLinkV2);
            DisplayName = Sanitize((string)body["display_name"] ?? "");
            Username = SanitizeUsername(body["username"] as JValue);
            DiscordId = Snowflake(body["discord_id"] as JValue);
            ErrorCode = "";

            JObject pending = body["pending"] as JObject;
            string pid = Snowflake(pending?["discord_id"] as JValue);
            if (pending != null && pid.Length > 0)
            {
                PendingDiscordId = pid;
                PendingUsername = SanitizeUsername(pending["username"] as JValue);
                PendingDisplayName = Sanitize((string)(pending["display_name"] as JValue) ?? "");
                PendingExpiresUtc = ExpiresUtc(pending["expires_at"] as JValue);
                State = DiscordLinkState.Pending;
                _linkingUntilUtc = DateTime.MinValue;
                return;
            }
            ClearPending();
            // Global reports such a link as not linked, with its account named for the one confirmation it needs.
            if (body["needs_reconfirm"] is JValue nr && nr.Type == JTokenType.Boolean && (bool)nr && DiscordId.Length > 0)
            {
                Linked = false;
                State = DiscordLinkState.Reconfirm;
                _linkingUntilUtc = DateTime.MinValue;
                return;
            }
            State = !Linked && State == DiscordLinkState.Linking && DateTime.UtcNow < _linkingUntilUtc
                  ? DiscordLinkState.Linking : DiscordLinkState.Ready;
            if (Linked) _linkingUntilUtc = DateTime.MinValue;
        }

        // A Global from before in-game confirmation links in the browser alone, so this client offers no button there; a probe
        // not yet answered counts as yes.
        internal static bool OffersV2(KmhGlobalCapabilities.ProbeState state, bool v2)
            => state != KmhGlobalCapabilities.ProbeState.Online || v2;

        // Linked and used: an old link still waiting for its one in-game confirmation is not one.
        public static bool LinkedAndConfirmed => Linked && State == DiscordLinkState.Ready;

        internal static void LinkingForTest() { State = DiscordLinkState.Linking; _linkingUntilUtc = DateTime.UtcNow + GiveUpAfter; }

        // Widgets.Label parses rich text, and an older Global may not have stripped it.
        internal static string Sanitize(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            var sb = new System.Text.StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                if (char.IsControl(c) || c == '<' || c == '>') continue;
                sb.Append(c);
                if (sb.Length >= 48) break;
            }
            return sb.ToString().Trim();
        }

        // Kept exactly as received, old-style name#1234 included; a name that is not printable is dropped, so it shows as unknown.
        internal static string SanitizeUsername(JValue v)
        {
            string raw = v != null && v.Type == JTokenType.String ? (string)v : "";
            if (string.IsNullOrWhiteSpace(raw) || raw.Length > 64) return "";
            foreach (char c in raw)
            {
                System.Globalization.UnicodeCategory cat = char.GetUnicodeCategory(c);
                if (char.IsControl(c) || cat == System.Globalization.UnicodeCategory.Format || cat == System.Globalization.UnicodeCategory.PrivateUse
                    || cat == System.Globalization.UnicodeCategory.OtherNotAssigned || cat == System.Globalization.UnicodeCategory.LineSeparator
                    || cat == System.Globalization.UnicodeCategory.ParagraphSeparator) return "";
            }
            return raw.Trim();
        }

        internal static string Snowflake(JValue v)
        {
            string raw = v == null ? "" : v.Type == JTokenType.String ? (string)v : v.Type == JTokenType.Integer ? v.ToString() : "";
            if (string.IsNullOrEmpty(raw) || raw.Length > 20) return "";
            foreach (char c in raw) if (c < '0' || c > '9') return "";
            return ulong.TryParse(raw, out ulong id) && id != 0 ? raw : "";
        }

        private static DateTime ExpiresUtc(JValue v)
        {
            if (v == null) return DateTime.MinValue;
            if (v.Type == JTokenType.Integer)
                try { return DateTimeOffset.FromUnixTimeSeconds((long)v).UtcDateTime; } catch { return DateTime.MinValue; }
            if (v.Type == JTokenType.Date) return ((DateTime)v).ToUniversalTime();
            return v.Type == JTokenType.String && DateTime.TryParse((string)v, null, System.Globalization.DateTimeStyles.AdjustToUniversal
                                                                     | System.Globalization.DateTimeStyles.AssumeUniversal, out DateTime d)
                ? d : DateTime.MinValue;
        }
    }
}
