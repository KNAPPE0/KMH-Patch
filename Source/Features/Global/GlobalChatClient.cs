using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KMHPatch.Diagnostics;
using KMHPatch.Features.Account;
using Newtonsoft.Json.Linq;

namespace KMHPatch.Features.Global
{
    internal enum GlobalChatState { Off, NeedsAccount, Connecting, Online, Reconnecting }

    internal sealed class GlobalChatEntry
    {
        public string MessageId = "";
        public string UserId = "";
        public string Username = "";
        public string Body = "";
        public string MediaKind = "";
        public string MediaUrl = "";
        // Local handle only. It is never parsed as a URL or sent over the wire.
        public string ImageKey = "";
        public int Generation;
        public string OriginServerName = "";
        // Set ("discord"/"ingame") for a server-relayed name, which proves nothing and must never render like an account.
        public string RelaySource = "";
        // "developer" from Global's own list, never from the name.
        public string AuthorBadge = "";
        public long SentAtUnix;
        // Zero from a Global that does not send ticks; Order falls back to seconds.
        public long SentAtTicks;
    }

    internal static class GlobalChatClient
    {
        public const int MaxHeld = 300;
        private const int HistoryOnConnect = 50;

        // Client-side code: Global refuses extra sessions with a bare PolicyViolation close and no error body.
        internal const string TooManySessions = "KMH-CHT-SESSIONS";
        // A chat line is far below this; past it the socket is reset rather than holding an unbounded frame.
        private const int MaxMessageBytes = 256 * 1024;

        public static GlobalChatState State { get; private set; } = GlobalChatState.Off;
        public static string LastErrorCode { get; private set; } = "";

        private static readonly object _lock = new object();
        private static readonly List<GlobalChatEntry> _messages = new List<GlobalChatEntry>();
        private static readonly Dictionary<string, GlobalChatEntry> _images = new Dictionary<string, GlobalChatEntry>(StringComparer.Ordinal);
        private static readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);

        private static CancellationTokenSource _cts;
        // Only the loop holding this may release it, so a late finally frees nothing.
        private static CancellationTokenSource _owner;

        // Bumped when the session ends, or a frame already past ReceiveAsync at sign-out lands in the next account's log.
        // Separate from KmhIdentityGeneration so a socket-only stop keeps other polls alive; that counter is folded in.
        private static int _generation;
        internal static int SessionGeneration
            => Volatile.Read(ref _generation) + KmhIdentityGeneration.Current;

        public static bool Available =>
            KmhGlobalCapabilities.Online && KmhGlobalCapabilities.GlobalChat;

        // Hidden only when the directory answered without chat; an unfinished or failed probe still offers the tab.
        public static bool Offered =>
            Available || KmhGlobalCapabilities.State != KmhGlobalCapabilities.ProbeState.Online;

        public static string StatusSuffix
        {
            get
            {
                string Muted(string s) => "  <color=#A9AFB9>" + s + "</color>";
                string connecting = UI.KmhText.Get("KMH_Comms_GlobalConnecting", "(connecting…)");
                if (!KmhGlobalCapabilities.Online)  return Muted(connecting);
                if (!Linked)                       return Muted(UI.KmhText.Get("KMH_Comms_GlobalSignIn", "(sign in)"));
                switch (State)
                {
                    case GlobalChatState.Online:       return PopulationSuffix();
                    case GlobalChatState.Reconnecting:
                        return Muted(LastErrorCode == TooManySessions
                            ? UI.KmhText.Get("KMH_Comms_GlobalTooMany", "(too many sessions)")
                            : UI.KmhText.Get("KMH_Comms_GlobalReconnecting", "(reconnecting…)"));
                    default:                           return Muted(connecting);
                }
            }
        }

        // The Comms header's badge for Global Chat: the server's snapshot badge says nothing about this connection.
        public static (string Text, bool Good) Badge
        {
            get
            {
                if (!KmhGlobalCapabilities.Online) return (UI.KmhText.Get("KMH_GChat_BadgeUnreachable", "○ Global Chat unreachable"), false);
                if (!Linked) return (UI.KmhText.Get("KMH_GChat_BadgeSignIn", "○ Global Chat · sign in"), false);
                switch (State)
                {
                    case GlobalChatState.Online:       return (UI.KmhText.Get("KMH_GChat_BadgeLive", "● Global Chat connected"), true);
                    case GlobalChatState.Reconnecting: return (LastErrorCode == TooManySessions
                                                           ? UI.KmhText.Get("KMH_GChat_BadgeTooMany", "◐ Global Chat · too many sessions")
                                                           : UI.KmhText.Get("KMH_GChat_BadgeReconnecting", "◐ Global Chat reconnecting…"), false);
                    default:                           return (UI.KmhText.Get("KMH_GChat_BadgeConnecting", "○ Global Chat connecting…"), false);
                }
            }
        }

        public static bool Linked => KmhAccountStore.HasToken(GlobalHttp.BaseUrl);

        // People in Global Chat now, as Global counts them (one per account, no relays or bots); -1 until it says.
        public static int Population { get; private set; } = -1;
        private static long _populationAskedTicks;
        private static int _populationBusy;
        private static bool _populationUnsupported;
        internal static readonly TimeSpan PopulationEvery = TimeSpan.FromSeconds(60);

        // Asked by whatever shows the number, at most once a minute, so nobody looking costs nothing.
        public static void RefreshPopulation()
        {
            if (_populationUnsupported || !KmhGlobalCapabilities.Online) return;
            long now = DateTime.UtcNow.Ticks;
            if (now - Interlocked.Read(ref _populationAskedTicks) < PopulationEvery.Ticks) return;
            if (Interlocked.CompareExchange(ref _populationBusy, 1, 0) != 0) return;
            Interlocked.Exchange(ref _populationAskedTicks, now);
            Task.Run(async () =>
            {
                try
                {
                    GlobalHttp.Result r = await GlobalHttp.GetAsync("/api/v1/chat/global/population", CancellationToken.None).ConfigureAwait(false);
                    if (r.Ok && r.Body?["players"] is JToken n && n.Type == JTokenType.Integer) Population = Math.Max(0, (int)n);
                    else if (r.Status == 404) _populationUnsupported = true;   // an older Global: the number is simply not shown
                }
                catch (Exception) { }
                finally { Interlocked.Exchange(ref _populationBusy, 0); }
            });
        }

        // " · 3 online" beside Global Chat; nothing until Global has answered.
        public static string PopulationSuffix()
        {
            RefreshPopulation();
            int n = Population;
            return n < 0 ? "" : "  <color=#A9AFB9>· " + UI.KmhText.Get("KMH_GChat_Online", "{0} online", n) + "</color>";
        }

        public static List<GlobalChatEntry> Snapshot()
        {
            lock (_lock) return new List<GlobalChatEntry>(_messages);
        }

        internal static TimeSpan BackoffFor(int attempt) => KmhRealtimeBackoff.For(attempt);

        internal static Action<GlobalChatEntry> Arrived;

        // Only a launch's first history load is primed (no toasts); later loads are catch-up after an outage and are news.
        internal static bool PrimingHistory { get; private set; }
        private static bool _primed;

        internal static bool Accept(GlobalChatEntry entry) => Accept(entry, SessionGeneration);

        private static bool Accept(GlobalChatEntry entry, int generation)
        {
            if (entry == null || string.IsNullOrEmpty(entry.MessageId)) return false;
            GlobalChatEntry dropped = null;
            lock (_lock)
            {
                if (generation != SessionGeneration || !_seen.Add(entry.MessageId)) return false;
                entry.Generation = generation;
                if (!string.IsNullOrEmpty(entry.ImageKey)) _images[entry.ImageKey] = entry;
                _messages.Add(entry);
                _messages.Sort((a, b) => Order(a).CompareTo(Order(b)));
                if (_messages.Count > MaxHeld)
                {
                    dropped = _messages[0];
                    _seen.Remove(dropped.MessageId);
                    if (!string.IsNullOrEmpty(dropped.ImageKey)) _images.Remove(dropped.ImageKey);
                    _messages.RemoveAt(0);
                }
            }

            // Outside the lock: the chat layer takes its own, and holding both invites a deadlock.
            if (ReferenceEquals(dropped, entry)) return true;
            if (dropped != null) { try { Withdrawn?.Invoke(dropped); } catch (Exception) { } }
            try { Arrived?.Invoke(entry); } catch (Exception) { }
            return true;
        }

        internal static bool Retained(GlobalChatEntry entry)
        {
            lock (_lock) return entry != null && entry.Generation == SessionGeneration && _messages.Contains(entry);
        }

        // Resolve an opaque handle only while this player's live log still contains its original message.
        internal static string ImageMessageId(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            lock (_lock)
                return _images.TryGetValue(key, out var entry) && entry.Generation == SessionGeneration ? entry.MessageId : "";
        }

        internal static Action<GlobalChatEntry> Withdrawn;

        // The id stays seen, so a replayed history cannot bring a withdrawn message back.
        internal static int Withdraw(string messageId = null, string fromUserId = null)
        {
            if (string.IsNullOrEmpty(messageId) && string.IsNullOrEmpty(fromUserId)) return 0;
            List<GlobalChatEntry> gone = new List<GlobalChatEntry>();
            lock (_lock)
            {
                for (int i = _messages.Count - 1; i >= 0; i--)
                {
                    GlobalChatEntry m = _messages[i];
                    bool hit = !string.IsNullOrEmpty(messageId)
                        ? string.Equals(m.MessageId, messageId, StringComparison.Ordinal)
                        : Features.Chat.GlobalChatBridge.AsAccount(m) && string.Equals(m.UserId, fromUserId, StringComparison.Ordinal);
                    if (!hit) continue;
                    gone.Add(m);
                    if (!string.IsNullOrEmpty(m.ImageKey)) _images.Remove(m.ImageKey);
                    _messages.RemoveAt(i);
                }
            }
            foreach (GlobalChatEntry e in gone) { try { Withdrawn?.Invoke(e); } catch (Exception) { } }
            return gone.Count;
        }

        // Every chat surface calls this, not Start: chat is reachable without the main menu, before the probe answers.
        public static void EnsureRunning()
        {
            KmhGlobalCapabilities.EnsureProbed();
            if (!Available) return;
            Features.Chat.GlobalChatBridge.Install();
            RegisterTeardown();
            if (Linked) Start();
        }

        internal static void EnsureRunningForTest() => RegisterTeardown();

        private static int _teardownRegistered;

        // Registered where the feature is switched on, so a cache that exists has already said how to forget it.
        private static void RegisterTeardown()
        {
            if (Interlocked.CompareExchange(ref _teardownRegistered, 1, 0) != 0) return;
            KmhIdentityTeardown.Register("global chat", Forget);
            KmhIdentityTeardown.Register("chat log", Features.Chat.ChatCache.ForgetGlobalChannels);
        }

        // The socket belongs to one account on one directory; left running it fed another account's log.
        public static void Forget()
        {
            Stop();
            Interlocked.Increment(ref _generation);
            lock (_lock) { _messages.Clear(); _images.Clear(); _seen.Clear(); _primed = false; }
            if (KmhMainThread.OffMainThread) KmhMainThread.Post(Features.Chat.ChatImageCache.ForgetGlobalImages);
            else Features.Chat.ChatImageCache.ForgetGlobalImages();
            State = GlobalChatState.Off;
            LastErrorCode = "";
        }

        public static void Start()
        {
            if (!Available) { State = GlobalChatState.Off; return; }
            if (!Linked) { State = GlobalChatState.NeedsAccount; return; }
            CancellationTokenSource mine = new CancellationTokenSource();
            if (!TryOwn(ref _owner, mine)) { mine.Dispose(); return; }
            CancellationTokenSource previous;
            lock (_lock) { previous = _cts; _cts = mine; }
            try { previous?.Cancel(); } catch (Exception) { }
            CancellationToken ct = mine.Token;
            int gen = SessionGeneration;
            State = GlobalChatState.Connecting;
            // Disposed by the owning loop, not Stop: disposing while the loop holds its token throws on the next read.
            Task.Run(async () =>
            {
                try { await RunAsync(ct, gen).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { KmhLog.Debug($"Global chat: loop ended: {ex.GetType().Name}"); }
                finally
                {
                    if (Release(ref _owner, mine)) State = GlobalChatState.Off;
                    mine.Dispose();
                }
            });
        }

        internal static bool TryOwn(ref CancellationTokenSource slot, CancellationTokenSource mine) => Interlocked.CompareExchange(ref slot, mine, null) == null;
        internal static bool Release(ref CancellationTokenSource slot, CancellationTokenSource mine) => Interlocked.CompareExchange(ref slot, null, mine) == mine;

        public static void Stop()
        {
            Interlocked.Increment(ref _generation);
            // Taken under the same lock that Start sets it under, or a Stop racing a Start cancels the wrong one.
            CancellationTokenSource cts;
            lock (_lock) { cts = _cts; _cts = null; }
            try { cts?.Cancel(); } catch (Exception) { }
        }

        private static async Task RunAsync(CancellationToken ct, int gen)
        {
            int attempt = 0;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await LoadHistoryAsync(ct, gen).ConfigureAwait(false);
                    // Only a connection that carried data resets backoff: a session-limit refusal is a clean close.
                    if (await StreamAsync(ct, gen).ConfigureAwait(false)) attempt = 0;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    KmhLog.Debug($"Global chat: {ex.GetType().Name}; reconnecting.");
                }

                if (ct.IsCancellationRequested) return;
                State = GlobalChatState.Reconnecting;
                try { await Task.Delay(BackoffFor(attempt++), ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }

        private static async Task LoadHistoryAsync(CancellationToken ct, int gen)
        {
            string token = KmhAccountStore.TokenFor(GlobalHttp.BaseUrl);
            if (token.Length == 0) return;

            GlobalHttp.Result r = await GlobalHttp.GetAsync(
                $"/api/v1/chat/global?limit={HistoryOnConnect}", token, ct).ConfigureAwait(false);
            if (!r.Ok || r.Body == null) { LastErrorCode = r.ErrorCode; return; }

            if (!(r.Body["messages"] is JArray arr)) return;

            List<GlobalChatEntry> batch = new List<GlobalChatEntry>();
            foreach (JToken t in arr) batch.Add(Parse(t as JObject));
            AcceptHistory(batch, gen);
        }

        // Shared by the real loader and the suite so a test cannot prove a priming rule the real load skips.
        internal static void AcceptHistory(IEnumerable<GlobalChatEntry> batch)
            => AcceptHistory(batch, SessionGeneration);

        internal static void AcceptHistory(IEnumerable<GlobalChatEntry> batch, int generation)
        {
            if (batch == null || generation != SessionGeneration) return;

            // Set only around a load that returned, or a failed first attempt primes on nothing and the backlog toasts.
            PrimingHistory = !_primed;
            try { foreach (GlobalChatEntry e in batch) Accept(e, generation); }
            finally { PrimingHistory = false; _primed = true; }
        }

        private static async Task<bool> StreamAsync(CancellationToken ct, int gen)
        {
            string token = KmhAccountStore.TokenFor(GlobalHttp.BaseUrl);
            if (token.Length == 0) return false;

            string url = GlobalHttp.BaseUrl.TrimEnd('/').Replace("https://", "wss://").Replace("http://", "ws://")
                       + "/api/v1/chat/global/stream";

            // It carries the account token, so it checks the certificate itself or stays closed;
            // the history load above still keeps chat current.
            ClientWebSocket checkedSocket = KmhDirectoryStream.NewSocket(url);
            if (checkedSocket == null) return false;
            using (ClientWebSocket socket = checkedSocket)
            {
                socket.Options.SetRequestHeader("Authorization", "Bearer " + token);
                await socket.ConnectAsync(new Uri(url), ct).ConfigureAwait(false);
                State = GlobalChatState.Online;
                LastErrorCode = "";

                bool carried = false;
                byte[] buffer = new byte[16 * 1024];
                using (var frame = new System.IO.MemoryStream())
                while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
                {
                    var (kind, text) = await KmhSocketText.NextAsync(socket, buffer, frame, MaxMessageBytes, ct).ConfigureAwait(false);
                    // Global's session-limit refusal: show why and let the backoff escalate.
                    if (kind == SocketRead.Refused) { LastErrorCode = TooManySessions; return false; }
                    if (kind == SocketRead.Closed) break;
                    if (kind == SocketRead.TooLarge) return carried;
                    if (text.Length == 0) continue;
                    carried = true;

                    try
                    {
                        JObject env = JObject.Parse(text);
                        // A frame received before a sign-out must not land in the next account's log.
                        if (gen != SessionGeneration) return carried;
                        string type = (string)env["type"];
                        if (type == "message") Accept(Parse(env["message"] as JObject), gen);
                        else if (type == "deleted") Withdraw((string)env["message_id"]);
                    }
                    catch (Exception) { }   // a malformed frame is one lost message, never a dropped connection
                }
                return carried;
            }
        }

        // Ticks are the only order between two messages sent within the same second; older Globals send seconds.
        internal static long Order(GlobalChatEntry e)
            => e.SentAtTicks > 0 ? e.SentAtTicks
             : DateTimeOffset.FromUnixTimeSeconds(e.SentAtUnix).UtcTicks;

        internal static GlobalChatEntry Parse(JObject o)
        {
            if (o == null) return null;
            string messageId = (string)o["message_id"] ?? "";
            string kind = o["media_kind"]?.Type == JTokenType.String ? (string)o["media_kind"] : "";
            return new GlobalChatEntry
            {
                MessageId        = messageId,
                MediaKind        = kind,
                MediaUrl         = kind == "video" && o["media_url"]?.Type == JTokenType.String ? (string)o["media_url"] : "",
                ImageKey         = kind == "image" && GlobalHttp.ValidChatMediaId(messageId)
                                   ? Features.Chat.ChatImageCache.GlobalPrefix + Guid.NewGuid().ToString("N") : "",
                UserId           = (string)o["player_global_id"] ?? "",
                Username         = (string)o["username"] ?? "",
                Body             = (string)o["body"] ?? "",
                OriginServerName = (string)o["origin_server_name"] ?? "",
                RelaySource      = (string)o["relay_source"] ?? "",
                AuthorBadge      = o["author_badge"]?.Type == JTokenType.String ? (string)o["author_badge"] : "",
                SentAtUnix       = (long?)o["sent_at"] ?? 0,
                SentAtTicks      = (long?)o["sent_at_ticks"] ?? 0,
            };
        }

        // Empty means sendable; otherwise the caller keeps the draft, since a silent drop reads as delivered.
        public static string WhyCannotSend()
        {
            if (!KmhGlobalCapabilities.Online)   return UI.KmhText.Get("KMH_GChat_GlobalDown", "Colony Nexus Global is unreachable right now, so Global Chat cannot send.");
            if (!KmhGlobalCapabilities.GlobalChat) return UI.KmhText.Get("KMH_GChat_NotOffered", "This directory does not offer Global Chat.");
            if (!Linked)                         return UI.KmhText.Get("KMH_GChat_Link", "Link your Colony Nexus account to use Global Chat.");
            if (LastErrorCode == TooManySessions)
                return UI.KmhText.Get("KMH_Chat_TooManySessions",
                    "This Colony Nexus account already has the maximum number of Global Chat sessions open. "
                  + "Close one of your other copies of RimWorld.");
            return "";
        }

        public static bool Send(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return false;
            if (!Available || !Linked) return false;
            string text = body.Trim();
            // Empty from the main menu is valid: Global posts it with no origin server.
            string origin = SubProtocol.KmhDispatcher.ServerId ?? "";

            Task.Run(async () =>
            {
                try
                {
                    string token = KmhAccountStore.TokenFor(GlobalHttp.BaseUrl);
                    if (token.Length == 0) return;
                    string json = Newtonsoft.Json.JsonConvert.SerializeObject(
                        new SendBody { body = text, origin_server_id = string.IsNullOrEmpty(origin) ? null : origin });
                    GlobalHttp.Result r = await GlobalHttp.PostAsync("/api/v1/chat/global", json, token,
                                                                    CancellationToken.None).ConfigureAwait(false);
                    Answered(text, r);
                }
                catch (Exception ex) { KmhLog.Debug($"Global chat: send failed: {ex.GetType().Name}"); Failed(text, Unreachable); }
            });
            return true;
        }

        // What Global answered a send: anything but a yes is reported and the words go back to the box.
        internal static void Answered(string text, GlobalHttp.Result r)
        {
            if (r == null || r.Ok) return;
            LastErrorCode = r.ErrorCode;
            Failed(text, r.ErrorCode);
        }

        internal const string Unreachable = "KMH-NET-001";
        private static string _failedDraft = "";

        // The post is accepted optimistically, so a refusal has to reach the player here or nowhere, and the words come back.
        internal static void Failed(string text, string code)
        {
            string why = Explain(string.IsNullOrEmpty(code) ? Unreachable : code);
            lock (_lock) _failedDraft = text ?? "";
            KmhLog.Info($"Global chat: a message was not posted ({(string.IsNullOrEmpty(code) ? Unreachable : code)}).");
            KmhMainThread.Post(() => Notifications.KmhNotifications.Rejected(why));
        }

        internal static string TakeFailedDraft()
        {
            lock (_lock) { string d = _failedDraft; _failedDraft = ""; return d; }
        }

        public static string Explain(string code)
        {
            switch (code)
            {
                case "KMH-GCH-901": return UI.KmhText.Get("KMH_GChat_Empty", "Global Chat refused an empty message.");
                case "KMH-GCH-902": return UI.KmhText.Get("KMH_GChat_NeedsName", "Choose a Colony Nexus username before posting to Global Chat.");
                case "KMH-GCH-903": return UI.KmhText.Get("KMH_GChat_Muted", "You are muted in Global Chat.");
                case "KMH-GCH-904": return UI.KmhText.Get("KMH_GChat_Banned", "You are banned from Global Chat.");
                case "KMH-GCH-905": return UI.KmhText.Get("KMH_GChat_Slow", "Slow down - too many messages. Your message is back in the box.");
                case "KMH-GCH-907": return UI.KmhText.Get("KMH_GChat_Words", "That message was not posted: it contains words Global Chat does not allow.");
                case "KMH-LNK-705": return UI.KmhText.Get("KMH_GChat_Link", "Link your Colony Nexus account to use Global Chat.");
                case Unreachable:   return UI.KmhText.Get("KMH_GChat_Unreachable", "That message was not sent: Colony Nexus Global could not be reached. It is back in the box; try again in a moment.");
                default:            return code.Length > 0 ? UI.KmhText.Get("KMH_GChat_Refused", "Global Chat refused that message ({0}). It is back in the box.", code) : "";
            }
        }

        private sealed class SendBody
        {
            public string body;
            public string origin_server_id;
        }

        internal static void ResetForTest()
        {
            Stop();
            lock (_lock) { _messages.Clear(); _images.Clear(); _seen.Clear(); }
            PrimingHistory = false;
            _primed = false;
            State = GlobalChatState.Off;
            LastErrorCode = "";
        }
    }
}
