using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KMHPatch.SubProtocol;

namespace KMHPatch.Diagnostics
{
    internal static class KmhClientTransportSelfTest
    {
        private const string Kind = "kmh.selftest.client";

        public static List<(string, bool, string)> Run()
        {
            var r = new List<(string, bool, string)>();
            void Check(string name, Func<(bool ok, string detail)> probe)
            {
                try { (bool ok, string detail) = probe(); r.Add((name, ok, detail)); }
                catch (Exception ex) { r.Add((name, false, $"threw: {ex.GetType().Name}: {ex.Message}")); }
            }

            Check("Client transport: a send returns at once while the server is not reading", () =>
            {
                var (reader, writer) = Pair();
                int failures = 0;
                var q = new KmhSendQueue(writer.GetStream(), false, 64 * 1024, 64 * 1024, _ => Interlocked.Increment(ref failures));
                try
                {
                    byte[] body = Body(Noise(60_000));
                    var sw = Stopwatch.StartNew();
                    int queued = 0;
                    for (int i = 0; i < 200; i++) if (q.Enqueue(Kind, body)) queued++;
                    long ms = sw.ElapsedMilliseconds;
                    bool ok = queued == 200 && ms < 1000 && failures == 0;
                    return (ok, $"{queued} messages ({queued * body.Length / 1024} KB) handed over in {ms} ms with nobody reading");
                }
                finally { q.Close(); Close(reader, writer); }
            });

            Check("Client transport: messages arrive in the order sent, and a backlog shares writes", () =>
            {
                var (reader, writer) = Pair();
                var q = new KmhSendQueue(writer.GetStream(), false, 64 * 1024, 64 * 1024, null);
                try
                {
                    const int large = 12, small = 200;
                    long writesBefore = KmhClientTransportStats.Get("socket_writes");
                    for (int i = 0; i < large; i++) q.Enqueue(Kind, Body(Envelope(new { seq = i, pad = new string('y', 60_000) })));
                    for (int i = 0; i < small; i++) q.Enqueue(Kind, Body(Envelope(new { seq = large + i })));
                    NetworkStream s = reader.GetStream();
                    for (int i = 0; i < large + small; i++)
                    {
                        KmhEnvelope got = Read(s);
                        if (got == null) return (false, $"message {i} never arrived");
                        if (got.GetInt("seq", -1) != i) return (false, $"message {i} carried seq {got.GetInt("seq", -1)}");
                    }
                    q.WaitDrained(TimeSpan.FromSeconds(2));
                    long writes = KmhClientTransportStats.Get("socket_writes") - writesBefore;
                    return (writes < (large + small) / 2, $"{large + small} messages in order, in {writes} socket write(s)");
                }
                finally { q.Close(); Close(reader, writer); }
            });

            // A catalog packed past an older server's 64 KB unpack limit drops the link.
            Check("Client transport: packed into one frame only up to what the server unpacks", () =>
            {
                byte[] catalog = Body(Envelope(new { rows = Rows(4000) }));
                if (catalog.Length <= 64 * 1024) return (false, "the fixture is not past one frame");
                int toOlder = FramesFor(catalog, deflate: true, inflateBytes: 64 * 1024, out bool olderWhole);
                int toNewer = FramesFor(catalog, deflate: true, inflateBytes: 2 * 1024 * 1024, out bool newerWhole);
                bool ok = toOlder > 1 && olderWhole && toNewer == 1 && newerWhole;
                return (ok, $"{catalog.Length / 1024} KB to a server that unpacks 64 KB: {toOlder} frame(s), whole again: {olderWhole}; "
                          + $"to one that unpacks 2 MB: {toNewer} frame(s), whole: {newerWhole}");
            });

            Check("Client transport: an incompressible message past one frame goes as fragments the server can join", () =>
            {
                byte[] big = Body(Envelope(new { blob = Noise(300_000) }));
                int frames = FramesFor(big, deflate: true, inflateBytes: 2 * 1024 * 1024, out bool whole);
                return (frames > 1 && whole, $"{big.Length / 1024} KB as {frames} frame(s), joined back byte for byte: {whole}");
            });

            Check("Client transport: this client unpacks what it tells the server, and refuses a frame that expands past it", () =>
            {
                var (reader, writer) = Pair();
                try
                {
                    byte[] catalog = Body(Envelope(new { rows = Rows(4000) }));
                    byte[] bomb = new byte[KmhApiClient.MaxInflateBytes + 1];
                    NetworkStream w = writer.GetStream();
                    WriteRaw(w, KmhFrameCodec.Frame(KmhFrameCodec.Deflate(catalog), true));
                    WriteRaw(w, KmhFrameCodec.Frame(KmhFrameCodec.Deflate(bomb), true));
                    NetworkStream s = reader.GetStream();
                    KmhEnvelope first = KmhApiClient.ReadFrameForTest(s, CancellationToken.None).GetAwaiter().GetResult();
                    KmhEnvelope second = KmhApiClient.ReadFrameForTest(s, CancellationToken.None).GetAwaiter().GetResult();
                    bool ok = first != null && first.Kind == Kind && second == null;
                    return (ok, $"{catalog.Length / 1024} KB from one frame: {(first != null ? "read" : "REFUSED")}; "
                              + $"{bomb.Length / 1024} KB of zeroes: {(second == null ? "refused" : "INFLATED")}");
                }
                finally { Close(reader, writer); }
            });

            Check("Client transport: a server that never reads ends the link instead of growing the queue", () =>
            {
                var (reader, writer) = Pair();
                int failures = 0;
                var q = new KmhSendQueue(writer.GetStream(), false, 64 * 1024, 64 * 1024, _ => Interlocked.Increment(ref failures));
                try
                {
                    byte[] body = Body(Noise(60_000));
                    int accepted = 0;
                    bool refused = false;
                    for (int i = 0; i < 1000 && !refused; i++) { if (q.Enqueue(Kind, body)) accepted++; else refused = true; }
                    Thread.Sleep(50);
                    bool ok = refused && q.IsDead && Volatile.Read(ref failures) == 1 && !q.Enqueue(Kind, body);
                    return (ok, $"{accepted} accepted ({accepted * (long)body.Length / 1024} KB), then refused: {refused}; "
                              + $"link ended: {q.IsDead}, told once: {failures == 1}");
                }
                finally { q.Close(); Close(reader, writer); }
            });

            Check("Client transport: the hello settles the server's frame and unpack limits", () =>
            {
                var older = KmhApiClient.LimitsForTest(0, 0);
                var smaller = KmhApiClient.LimitsForTest(32, 0);
                var newer = KmhApiClient.LimitsForTest(64, 2048);
                var greedy = KmhApiClient.LimitsForTest(1024, 999_999);
                bool ok = older == (64 * 1024, 64 * 1024) && smaller == (32 * 1024, 32 * 1024)
                       && newer == (64 * 1024, 2048 * 1024) && greedy == (64 * 1024, (int)KmhFragments.MaxTransferBytes);
                return (ok, $"silent {older}, 32 KB frame {smaller}, 2 MB unpack {newer}, past every cap {greedy}");
            });

            Check("Client transport: a wait that finishes is reported, and one that does not times out", () =>
            {
                var done = new TaskCompletionSource<bool>();
                Task<bool> waiting = KmhApiClient.FinishesWithin(done.Task, 60_000, CancellationToken.None);
                done.SetResult(true);
                bool finished = waiting.Wait(5000) && waiting.Result;
                bool timedOut = !KmhApiClient.FinishesWithin(new TaskCompletionSource<bool>().Task, 30, CancellationToken.None)
                                             .GetAwaiter().GetResult();
                return (finished && timedOut, $"finished: {finished}; never finishing timed out: {timedOut}");
            });

            Check("Client transport: a large transfer is joined on the link's own thread", () =>
            {
                string wire = Envelope(new { rows = Rows(3000) });
                List<KmhEnvelope> parts = KmhFragments.Split(Kind, wire, 64 * 1024);
                if (parts == null || parts.Count < 2) return (false, "the fixture did not split");
                var assembler = new KmhFragments.Assembler();
                var handed = new List<KmhEnvelope>();
                Task.Run(() =>
                {
                    foreach (KmhEnvelope p in parts)
                    {
                        KmhEnvelope next = KmhApiClient.ForGameThread(assembler, KmhEnvelope.TryParse(p.Serialize()));
                        if (next != null) handed.Add(next);
                    }
                    KmhEnvelope pong = KmhApiClient.ForGameThread(assembler, new KmhEnvelope("kmh.pong", null));
                    if (pong != null) handed.Add(pong);
                }).GetAwaiter().GetResult();
                bool ok = handed.Count == 1 && handed[0].Kind == Kind && handed[0].Serialize() == KmhEnvelope.TryParse(wire).Serialize()
                          && assembler.OpenTransfers == 0;
                return (ok, $"{parts.Count} fragments and a heartbeat in; the game's thread is handed {handed.Count} message(s): "
                          + string.Join(", ", handed.ConvertAll(e => e.Kind).ToArray()));
            });

            // Mutations: drop the open-time size check (wide stays open), or the received == declared check (allocates).
            Check("Client transport: a transfer declaring more than its chunks can carry, or shorter than declared, is refused without allocating its size", () =>
            {
                System.Reflection.MethodInfo m = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
                if (m == null) return (false, KmhSelfTestResult.SkipPrefix + "this runtime cannot count allocations");
                var Alloc = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), m);
                KmhEnvelope Frag(string tid, int i, int n, long len) => new KmhEnvelope(KmhFragments.Kind,
                    new { tid, kind = "k", i, n, len, hash = "x", data = Convert.ToBase64String(new byte[8]) });
                var wide = new KmhFragments.Assembler();
                KmhEnvelope wideGot = wide.Accept(Frag("wide", 0, 2, KmhFragments.MaxTransferBytes));
                bool wideRefused = wideGot == null && wide.OpenTransfers == 0;
                // Warmed first and declared large: a 1.7 runtime's first-call overhead (~90 KB) must not hide or fake the buffer.
                var warm = new KmhFragments.Assembler();
                warm.Accept(Frag("warm", 0, 2, 2 * KmhFragments.RawChunkBytes)); warm.Accept(Frag("warm", 1, 2, 2 * KmhFragments.RawChunkBytes));
                const int n = 32;
                long declared = (long)n * KmhFragments.RawChunkBytes;
                var parts = new KmhEnvelope[n];
                for (int i = 0; i < n; i++) parts[i] = Frag("short", i, n, declared);
                var shortOne = new KmhFragments.Assembler();
                long before = Alloc();
                KmhEnvelope shortGot = null;
                foreach (KmhEnvelope p in parts) shortGot = shortOne.Accept(p) ?? shortGot;
                long allocated = Alloc() - before;
                bool ok = wideRefused && shortGot == null && shortOne.OpenTransfers == 0 && allocated < declared / 4;
                return (ok, $"8 MiB over 2 chunks refused at open: {wideRefused}; short transfer declaring {declared} bytes allocated {allocated} (want < {declared / 4})");
            });

            Check("Held replies: a reply naming its content is kept as it arrived; \"unchanged\" replays it with the new revision; a copy not held asks again", () =>
            {
                const string board = "kmh.selftest.held.snapshot", ask = "kmh.selftest.held.request";
                var dispatched = new List<KmhEnvelope>();
                if (!KmhDispatcher.IsRegistered(board)) KmhDispatcher.RegisterHandler(board, e => { });
                KmhHeldReplies.ForgetForTest(board);
                bool suppressed = KmhDispatcher.SuppressSendForTest;
                KmhDispatcher.SuppressSendForTest = true;
                try
                {
                    KmhEnvelope Reply(string h, int revision, string rows)
                        => KmhEnvelope.TryParse("{\"kind\":\"" + board + "\",\"v\":3" + (h == null ? "" : ",\"h\":\"" + h + "\"")
                                                + ",\"data\":{\"revision\":" + revision + ",\"rows\":" + rows + "}}");
                    KmhEnvelope Unchanged(string h, long? revision)
                        => KmhEnvelope.TryParse("{\"kind\":\"" + KmhProtocol.Kind.Unchanged + "\",\"v\":3,\"data\":{\"kind\":\"" + board + "\",\"h\":\"" + h + "\""
                                                + (revision.HasValue ? ",\"revision\":" + revision.Value : "") + "}}");
                    string h1 = new string('a', 32), h2 = new string('b', 32);
                    bool unnamedPasses = KmhHeldReplies.Through(Reply(null, 4, "[0]"))?.GetLong("revision") == 4 && KmhHeldReplies.CountFor(board) == 0;
                    KmhEnvelope first = Reply(h1, 5, "[1,2]");
                    bool passes = ReferenceEquals(KmhHeldReplies.Through(first), first) && KmhHeldReplies.CountFor(board) == 1;
                    KmhEnvelope replay = KmhHeldReplies.Through(Unchanged(h1, 9));
                    bool replayed = replay != null && replay.Kind == board && replay.GetLong("revision") == 9 && replay.Hash == h1
                                 && string.Join(",", replay.GetIntArray("rows")) == "1,2" && !ReferenceEquals(replay, first);
                    KmhEnvelope keepsOwn = KmhHeldReplies.Through(Unchanged(h1, null));
                    bool ownRevision = keepsOwn?.GetLong("revision") == 5;
                    string named = (string)KmhHeldReplies.HaveFor(ask, new { probe = 1 })?[board];
                    KmhHeldReplies.Through(Reply(h2, 6, "[3]"));
                    string bothNamed = (string)KmhHeldReplies.HaveFor(ask, new { probe = 2 })?[board];
                    KmhHeldReplies.Through(Unchanged(h1, 10));
                    string afterOlder = (string)KmhHeldReplies.HaveFor(ask, new { probe = 3 })?[board];

                    KmhMainThread.PumpForTest();
                    int sentBefore = KmhDispatcher.SuppressedSendCount;
                    KmhEnvelope miss = KmhHeldReplies.Through(Unchanged(new string('c', 32), 11));
                    bool dropped = miss == null && KmhHeldReplies.CountFor(board) == 0;
                    KmhMainThread.PumpForTest();
                    int asked = KmhDispatcher.SuppressedSendCount - sentBefore;
                    string afterMiss = (string)KmhHeldReplies.HaveFor(ask, null)?[board];

                    for (int i = 0; i < KmhHeldReplies.PerKind + 2; i++) KmhHeldReplies.Through(Reply(i.ToString("x32"), 20 + i, "[" + i + "]"));
                    string capped = (string)KmhHeldReplies.HaveFor(ask, null)?[board];
                    string newestFirst = string.Join(" ", new[] { 5, 4, 3, 2 }.Select(i => i.ToString("x32")).ToArray());
                    KmhHeldReplies.ForgetForTest(board);
                    KmhEnvelope huge = KmhEnvelope.TryParse("{\"kind\":\"" + board + "\",\"v\":3,\"h\":\"" + h1 + "\",\"data\":{\"pad\":\""
                                                            + new string('x', KmhHeldReplies.MaxHeldChars / 2 + 1) + "\"}}");
                    KmhHeldReplies.Through(huge);
                    bool hugeSkipped = KmhHeldReplies.CountFor(board) == 0;

                    bool ok = unnamedPasses && passes && replayed && ownRevision && named == h1 && bothNamed == h2 + " " + h1 && afterOlder == h1 + " " + h2
                           && dropped && asked == 1 && afterMiss == "" && capped == newestFirst && hugeSkipped;
                    return (ok, $"unnamed passes, not kept={unnamedPasses}; named kept={passes}; replayed with revision 9={replayed}, without one keeps its own={ownRevision}; "
                              + $"named [{named}] then [{bothNamed}], after replaying the older [{afterOlder}]; unknown copy dropped all={dropped}, asked again {asked} time(s), "
                              + $"then names [{afterMiss}]; {KmhHeldReplies.PerKind + 2} held -> [{capped}] (newest {KmhHeldReplies.PerKind} expected); "
                              + $"one past half the budget skipped={hugeSkipped}");
                }
                finally
                {
                    KmhHeldReplies.ForgetForTest(board);
                    KmhDispatcher.SuppressSendForTest = suppressed;
                }
            });

            Check("Held replies: requests name their reply kind's copies, and every transport replays before the game thread sees it", () =>
            {
                string market = KmhHeldReplies.ReplyKindOf(KmhProtocol.Kind.MarketplaceRequest), moderation = KmhHeldReplies.ReplyKindOf(KmhProtocol.Kind.ChatModerationReq);
                string colonist = KmhHeldReplies.ReplyKindOf(KmhProtocol.Kind.ColonistRequest), buy = KmhHeldReplies.ReplyKindOf(KmhProtocol.Kind.MarketplaceBuy);
                bool kinds = market == KmhProtocol.Kind.MarketplaceSnapshot && moderation == KmhProtocol.Kind.ChatModeration && colonist == null && buy == null
                          && KmhHeldReplies.HaveFor(KmhProtocol.Kind.MarketplaceBuy, null) == null;
                var unwired = new List<string>();
                foreach ((string type, string method, string call) in new[]
                         {
                             ("KMHPatch.SubProtocol.KmhDispatcher", "Transmit", "HaveFor"),
                             ("KMHPatch.SubProtocol.KmhApiClient", "ServeOnce", "Through"),
                             ("KMHPatch.Patches.Patch_PM_Chat_KmhIntercept", "Prefix", "Through"),
                             ("KMHPatch.SubProtocol.KmhDispatcher", "ResetSession", "Reset"),
                         })
                    if (!KmhIlReader.MethodsCalledBy(type, method).Any(m => m.DeclaringType == typeof(KmhHeldReplies) && m.Name == call))
                        unwired.Add(type.Substring(type.LastIndexOf('.') + 1) + "." + method + " -> " + call);

                // Timed on this machine: what one replay of a large board costs, against a full reply's own parse.
                string rows = "[" + string.Join(",", Enumerable.Range(0, 3000).Select(i => "{\"id\":" + i + ",\"seller\":\"seller_" + (i % 200) + "\",\"item\":\"Steel\",\"qty\":" + (i % 90) + "}").ToArray()) + "]";
                const string board = "kmh.selftest.held.snapshot";
                if (!KmhDispatcher.IsRegistered(board)) KmhDispatcher.RegisterHandler(board, e => { });
                string text = "{\"kind\":\"" + board + "\",\"v\":3,\"h\":\"" + new string('d', 32) + "\",\"data\":{\"revision\":1,\"rows\":" + rows + "}}";
                try
                {
                    double Median(int runs, int ops, Action body)
                    {
                        body();
                        var each = new double[runs];
                        for (int r = 0; r < runs; r++)
                        {
                            var sw = Stopwatch.StartNew();
                            for (int i = 0; i < ops; i++) body();
                            each[r] = sw.Elapsed.TotalMilliseconds * 1_000_000 / ops;
                        }
                        Array.Sort(each);
                        return each[runs / 2];
                    }
                    KmhEnvelope parsed = KmhEnvelope.TryParse(text);
                    byte[] raw = Encoding.UTF8.GetBytes(text), packed = KmhFrameCodec.Deflate(raw);
                    double parseNs = Median(7, 3, () => KmhEnvelope.TryParse(text));
                    double inflateNs = Median(7, 3, () => KmhFrameCodec.Inflate(packed, 8 * 1024 * 1024));
                    double joinNs = Median(7, 3, () =>
                    {
                        List<KmhEnvelope> parts = KmhFragments.Split(board, text, KmhDispatcher.MaxChatEnvelopeBytes);
                        var asm = new KmhFragments.Assembler();
                        foreach (KmhEnvelope p in parts) asm.Accept(KmhEnvelope.TryParse(p.Serialize()));
                    });
                    double holdNs = Median(7, 1000, () => KmhHeldReplies.Through(parsed));
                    string unchanged = "{\"kind\":\"" + KmhProtocol.Kind.Unchanged + "\",\"v\":3,\"data\":{\"kind\":\"" + board + "\",\"h\":\"" + new string('d', 32) + "\",\"revision\":2}}";
                    KmhEnvelope back = null;
                    double replayNs = Median(7, 3, () => back = KmhHeldReplies.Through(KmhEnvelope.TryParse(unchanged)));
                    bool ok = kinds && unwired.Count == 0 && back?.GetLong("revision") == 2;
                    string timed = $"timed: {text.Length:N0}-char board ({raw.Length:N0} B, {packed.Length:N0} B deflated, "
                                 + $"{(raw.Length + KmhDispatcher.MaxChatEnvelopeBytes - 1) / KmhDispatcher.MaxChatEnvelopeBytes} chat fragments): "
                                 + $"parse {parseNs / 1000:0.0} us, inflate {inflateNs / 1000:0.0} us, chat fragments joined {joinNs / 1000:0.0} us; "
                                 + $"holding a copy {holdNs:0} ns; replay from a {unchanged.Length}-char answer {replayNs / 1000:0.0} us";
                    KmhLog.Info("Held replies " + timed);
                    return (ok, $"marketplace request names {market}; moderation {moderation}; colonist {colonist ?? "nothing"}; a buy {buy ?? "nothing"}"
                              + (unwired.Count > 0 ? "; NOT WIRED: " + string.Join(", ", unwired.ToArray()) : "; all four sites wired") + "; " + timed);
                }
                finally { KmhHeldReplies.ForgetForTest(board); }
            });

            Check("Chat transport: fragments join where they arrive, off the game thread, and a session reset drops a half-joined transfer", () =>
            {
                string wire = Envelope(new { rows = Rows(3000) });
                List<KmhEnvelope> parts = KmhFragments.Split(Kind, wire, KmhDispatcher.MaxChatEnvelopeBytes);
                if (parts == null || parts.Count < 2) return (false, "the fixture did not split");
                var texts = parts.ConvertAll(p => p.Serialize());
                KmhFragments.Clear();
                bool offMain = false;
                KmhEnvelope afterReset = null, whole = null;
                double joinMs = 0;
                Task.Run(() =>
                {
                    offMain = KmhMainThread.OffMainThread;
                    for (int i = 0; i < texts.Count - 1; i++) KmhFragments.AcceptFromChat(KmhEnvelope.TryParse(texts[i]));
                }).GetAwaiter().GetResult();
                int halfJoined = KmhFragments.OpenChatTransfersForTest;
                KmhFragments.Clear();
                Task.Run(() => afterReset = KmhFragments.AcceptFromChat(KmhEnvelope.TryParse(texts[texts.Count - 1]))).GetAwaiter().GetResult();
                KmhFragments.Clear();
                Task.Run(() =>
                {
                    var sw = Stopwatch.StartNew();
                    foreach (string t in texts) { KmhEnvelope next = KmhFragments.AcceptFromChat(KmhEnvelope.TryParse(t)); if (next != null) whole = next; }
                    joinMs = sw.Elapsed.TotalMilliseconds;
                }).GetAwaiter().GetResult();
                bool joined = whole != null && whole.Kind == Kind && whole.Serialize() == KmhEnvelope.TryParse(wire).Serialize() && KmhFragments.OpenChatTransfersForTest == 0;
                bool wired = KmhIlReader.MethodsCalledBy("KMHPatch.Patches.Patch_PM_Chat_KmhIntercept", "Prefix")
                                       .Any(m => m.DeclaringType == typeof(KmhFragments) && m.Name == "AcceptFromChat");
                string timed = $"timed: {wire.Length:N0} chars in {texts.Count} chat fragments joined in {joinMs:0.0} ms, now on RWT's network thread";
                KmhLog.Info("Chat fragments " + timed);
                bool ok = offMain && halfJoined == 1 && afterReset == null && joined && wired;
                return (ok, $"fed off the game thread={offMain}; half-joined before the reset={halfJoined}, completed by its last fragment after it={afterReset != null}; "
                          + $"joined whole={joined}; the intercept joins chat fragments itself={wired}; {timed}");
            });

            // Both transports hand dispatch whole envelopes, so a fragment that reaches it is dropped, never joined on the game thread.
            Check("Dispatch: a fragment handed to the game thread is never joined there", () =>
            {
                string wire = Envelope(new { rows = Rows(3000) });
                List<KmhEnvelope> parts = KmhFragments.Split(Kind, wire, KmhDispatcher.MaxChatEnvelopeBytes);
                if (parts == null || parts.Count < 2) return (false, "the fixture did not split");
                int handled = 0, fromFragments;
                bool wasKmh = KmhDispatcher.IsKmhServer;
                KmhDispatcher.RegisterHandler(Kind, _ => handled++);
                try
                {
                    KmhDispatcher.IsKmhServer = true;
                    foreach (KmhEnvelope p in parts) { KmhEnvelope frag = KmhEnvelope.TryParse(p.Serialize()); KmhMainThread.Post(() => KmhDispatcher.Receive(frag)); }
                    KmhMainThread.PumpForTest();
                    fromFragments = handled;
                    KmhEnvelope whole = KmhEnvelope.TryParse(wire);
                    KmhMainThread.Post(() => KmhDispatcher.Receive(whole));
                    KmhMainThread.PumpForTest();
                }
                finally
                {
                    KmhDispatcher.IsKmhServer = wasKmh;
                    KmhDispatcher.UnregisterForTest(Kind);
                }
                return (fromFragments == 0 && handled == 1,
                        $"{parts.Count} fragments handed to dispatch reached the handler {fromFragments} time(s); the whole envelope {handled - fromFragments} time(s)");
            });

            Check("Main thread: a burst is spread over frames, in order", () =>
            {
                KmhMainThread.PumpForTest();
                var order = new List<int>();
                for (int i = 0; i < 40; i++) { int n = i; KmhMainThread.EnqueueForTest(() => { order.Add(n); Thread.Sleep(1); }); }
                long budget = Ticks(KmhMainThread.FrameBudgetMs);
                int first = KmhMainThread.Drain(budget);
                int frames = 1;
                while (KmhMainThread.Backlog > 0 && frames < 100) { KmhMainThread.Drain(budget); frames++; }
                bool inOrder = order.Count == 40;
                for (int i = 0; inOrder && i < 40; i++) inOrder = order[i] == i;
                return (first > 0 && first < 40 && inOrder, $"first frame ran {first} of 40 (about 1 ms each); all done over {frames} frames, in order: {inOrder}");
            });

            Check("Main thread: behind, a frame gets the catch-up budget and no more", () =>
            {
                KmhMainThread.PumpForTest();
                bool slow = true;
                int n = KmhMainThread.CatchUpAbove + 100;
                for (int i = 0; i < n; i++) KmhMainThread.EnqueueForTest(() => { if (slow) Busy(1.0); });
                var sw = Stopwatch.StartNew();
                int ran = KmhMainThread.Drain(Ticks(KmhMainThread.FrameBudgetMs), Ticks(KmhMainThread.CatchUpBudgetMs), KmhMainThread.MaxActionsPerFrame);
                double ms = sw.Elapsed.TotalMilliseconds;
                slow = false;
                KmhMainThread.PumpForTest();
                bool ok = ms >= KmhMainThread.CatchUpBudgetMs * 0.9 && ms < KmhMainThread.CatchUpBudgetMs + 5;
                return (ok, $"{n} waiting (1 ms each); one frame ran {ran} in {ms:0.0} ms - budget {KmhMainThread.FrameBudgetMs} ms, catch-up cap {KmhMainThread.CatchUpBudgetMs} ms");
            });

            Check("Main thread: no frame runs more than the per-frame cap of actions", () =>
            {
                KmhMainThread.PumpForTest();
                int n = KmhMainThread.MaxActionsPerFrame + 500;
                long cappedBefore = Stat("main_thread_frames_capped");
                for (int i = 0; i < n; i++) KmhMainThread.EnqueueForTest(() => { });
                long minute = Ticks(60_000);
                int ran = KmhMainThread.Drain(minute, minute, KmhMainThread.MaxActionsPerFrame);
                int left = KmhMainThread.Backlog;
                KmhMainThread.PumpForTest();
                bool ok = ran == KmhMainThread.MaxActionsPerFrame && left == 500 && Stat("main_thread_frames_capped") == cappedBefore + 1;
                return (ok, $"{n} cheap actions; one frame ran {ran}, left {left}");
            });

            Check("Main thread: only the newest queued snapshot of a kind is applied", () =>
            {
                KmhMainThread.PumpForTest();
                var seen = new List<string>();
                long before = Stat("main_thread_coalesced");
                for (int i = 1; i <= 5; i++) { int n = i; KmhMainThread.EnqueueLatestForTest("probe.a", -1, () => seen.Add("a" + n)); }
                KmhMainThread.EnqueueLatestForTest("probe.b", -1, () => seen.Add("b1"));
                KmhMainThread.EnqueueForTest(() => seen.Add("x1"));
                KmhMainThread.EnqueueForTest(() => seen.Add("x2"));
                KmhMainThread.PumpForTest();
                KmhMainThread.EnqueueLatestForTest("probe.a", -1, () => seen.Add("a6"));
                KmhMainThread.PumpForTest();
                string got = string.Join(",", seen.ToArray());
                long skipped = Stat("main_thread_coalesced") - before;
                bool ok = got == "a5,b1,x1,x2,a6" && skipped == 4;
                return (ok, $"applied {got}; {skipped} outdated skipped");
            });

            Check("Main thread: a late snapshot with a lower revision never displaces a newer one", () =>
            {
                KmhMainThread.PumpForTest();
                var seen = new List<string>();
                KmhMainThread.EnqueueLatestForTest("probe.r", 20, () => seen.Add("r20"));
                KmhMainThread.EnqueueLatestForTest("probe.r", 19, () => seen.Add("r19"));
                KmhMainThread.PumpForTest();
                KmhMainThread.EnqueueLatestForTest("probe.r", 21, () => seen.Add("r21"));
                KmhMainThread.EnqueueLatestForTest("probe.r", 19, () => seen.Add("r19b"));
                KmhMainThread.EnqueueLatestForTest("probe.r", 22, () => seen.Add("r22"));
                KmhMainThread.PumpForTest();
                string got = string.Join(",", seen.ToArray());
                // r19 still runs after r20 and the cache's revision guard refuses it; r21 and r19b are outdated by r22.
                bool ok = got == "r20,r19,r22";
                return (ok, $"applied {got}");
            });

            Check("Main thread: which server messages may be coalesced, and under what key", () =>
            {
                KmhEnvelope Env(string kind, string json) => KmhEnvelope.TryParse("{\"kind\":\"" + kind + "\",\"v\":1,\"data\":" + json + "}");
                string personal = KmhApiClient.LatestKey(7, Env(KmhProtocol.Kind.TreasurySnapshot, "{\"owner_key\":\"\",\"revision\":3}"));
                string guild = KmhApiClient.LatestKey(7, Env(KmhProtocol.Kind.TreasurySnapshot, "{\"owner_key\":\"Guild A\",\"revision\":3}"));
                string market7 = KmhApiClient.LatestKey(7, Env(KmhProtocol.Kind.MarketplaceSnapshot, "{}"));
                string market8 = KmhApiClient.LatestKey(8, Env(KmhProtocol.Kind.MarketplaceSnapshot, "{}"));
                string enforcement = KmhApiClient.LatestKey(7, Env(KmhProtocol.Kind.EnforcementSnapshot, "{}"));
                string chat = KmhApiClient.LatestKey(7, Env(KmhProtocol.Kind.ChatSnapshot, "{\"channel\":\"global\"}"));
                string invitables = KmhApiClient.LatestKey(7, Env(KmhProtocol.Kind.GuildInvitablesSnapshot, "{}"));
                bool ok = personal != null && guild != null && personal != guild && market7 != null && market7 != market8
                          && enforcement == null && chat == null && invitables == null;
                return (ok, $"vaults apart: {personal != guild}; links apart: {market7 != market8}; enforcement {enforcement ?? "never"}, chat {chat ?? "never"}, invitables {invitables ?? "never"}");
            });

            Check("Main thread: a failing action is counted and named, and the queue carries on", () =>
            {
                KmhMainThread.PumpForTest();
                long before = KmhMainThread.Failures;
                Action<string> real = KmhMainThread.Reporter;
                KmhMainThread.Reporter = _ => { };
                bool after = false;
                try
                {
                    KmhMainThread.EnqueueForTest(ThrowForTest);
                    KmhMainThread.EnqueueForTest(() => after = true);
                    KmhMainThread.PumpForTest();
                }
                finally { KmhMainThread.Reporter = real; }
                string last = KmhMainThread.LastFailure ?? "";
                bool ok = KmhMainThread.Failures == before + 1 && after && last.Contains("ThrowForTest") && last.Contains("probe failure")
                          && Stat("main_thread_failures") == KmhMainThread.Failures;
                return (ok, $"failures +{KmhMainThread.Failures - before}, next ran: {after}, last: {last}");
            });

            Check("Main thread: a logger that fails while reporting a failure cannot loop", () =>
            {
                KmhMainThread.PumpForTest();
                KmhMainThread.ResetFailuresForTest();
                int reports = 0;
                Action<string> real = KmhMainThread.Reporter;
                KmhMainThread.Reporter = _ => { reports++; KmhMainThread.EnqueueForTest(ThrowForTest); throw new InvalidOperationException("logger broke"); };
                int left;
                try
                {
                    KmhMainThread.EnqueueForTest(ThrowForTest);
                    long minute = Ticks(60_000);
                    for (int frame = 0; frame < 300 && KmhMainThread.Backlog > 0; frame++) KmhMainThread.Drain(minute, minute, 1);
                    left = KmhMainThread.Backlog;
                }
                finally { KmhMainThread.Reporter = real; }
                long minute2 = Ticks(60_000);
                for (int frame = 0; frame < 1000 && KmhMainThread.Backlog > 0; frame++) KmhMainThread.Drain(minute2, minute2, 1);
                int stuck = KmhMainThread.Backlog;
                KmhMainThread.ClearForTest();
                bool ok = left == 0 && stuck == 0 && reports == 5;
                return (ok, $"{reports} report(s), {left} still queued after the chain, {stuck} after the real logger took over");
            });

            Check("Main thread: a report that fails on the game thread is counted, not reported again", () =>
            {
                KmhMainThread.PumpForTest();
                KmhMainThread.ResetFailuresForTest();
                int reports = 0;
                Action<string> real = KmhMainThread.Reporter;
                // What KmhLog.Warn does on the game thread: runs the log call inline, where it can throw too.
                KmhMainThread.Reporter = _ => { reports++; KmhMainThread.RunInlineForTest(ThrowForTest); };
                try { KmhMainThread.RunInlineForTest(ThrowForTest); }
                finally { KmhMainThread.Reporter = real; }
                bool ok = reports == 1 && KmhMainThread.Failures == 2;
                return (ok, $"{reports} report(s) for {KmhMainThread.Failures} failure(s)");
            });

            Check("Main thread: falling hopelessly behind starts a new session once, instead of freezing", () =>
            {
                KmhMainThread.PumpForTest();
                KmhMainThread.ResetOverloadForTest();
                int resets = 0;
                Action realReset = KmhMainThread.OnOverload;
                Action<string> realReport = KmhMainThread.Reporter;
                KmhMainThread.OnOverload = () => resets++;
                KmhMainThread.Reporter = _ => { };
                bool quiet, tripped, cooled;
                long overloads = Stat("main_thread_overloads");
                try
                {
                    quiet = !KmhMainThread.CheckOverload();
                    for (int i = 0; i < KmhMainThread.OverloadBacklog; i++) KmhMainThread.EnqueueForTest(() => { });
                    tripped = KmhMainThread.CheckOverload();
                    cooled = !KmhMainThread.CheckOverload();
                    KmhMainThread.PumpForTest();
                }
                finally
                {
                    KmhMainThread.OnOverload = realReset;
                    KmhMainThread.Reporter = realReport;
                    KmhMainThread.ResetOverloadForTest();
                }
                bool ok = quiet && tripped && cooled && resets == 1 && Stat("main_thread_overloads") == overloads + 1;
                return (ok, $"idle tripped: {!quiet}; {KmhMainThread.OverloadBacklog} waiting tripped: {tripped}; again within the cooldown: {!cooled}; resets {resets}");
            });

            // A wait counts only from when the game thread came back, or every boot reads as "behind - reconnecting".
            Check("Main thread: a load that held the game thread is not a queue losing ground", () =>
            {
                long f = Stopwatch.Frequency;
                long enqueued = 1000 * f, resumed = enqueued + 27 * f, now = resumed + f / 2;
                double afterLoad = KmhMainThread.EffectiveAgeMs(enqueued, now, resumed);
                double steady = KmhMainThread.EffectiveAgeMs(enqueued, enqueued + 25 * f, enqueued - f);
                double unknown = KmhMainThread.EffectiveAgeMs(enqueued, enqueued + 25 * f, 0);
                bool ok = afterLoad < KmhMainThread.OverloadAgeSeconds * 1000.0
                       && steady >= KmhMainThread.OverloadAgeSeconds * 1000.0 && unknown >= KmhMainThread.OverloadAgeSeconds * 1000.0;
                return (ok, $"after a 27 s load {afterLoad:0} ms; while pumping {steady:0} ms; no resume known {unknown:0} ms");
            });

            Check("Performance: percentiles and the 1% low are read from the frames measured", () =>
            {
                KmhPerfSampler.ResetForTest();
                for (int i = 0; i < 99; i++) KmhPerfSampler.Frame(0.010f);
                KmhPerfSampler.Frame(0.100f);
                KmhPerfSampler.Snapshot s = KmhPerfSampler.Build();
                KmhPerfSampler.ResetForTest();
                bool ok = Math.Abs(s.FrameMsP50 - 10f) < 0.01f && Math.Abs(s.FrameMsWorst - 100f) < 0.01f
                       && Math.Abs(s.FrameMsP99 - 10f) < 0.01f && s.FpsAvg > 90f && s.FpsAvg < 92f && s.FramesSampled == 100
                       && Math.Abs(s.FpsLow1 - 10f) < 0.01f;
                return (ok, $"typical {s.FrameMsP50} ms, 99% {s.FrameMsP99} ms, worst {s.FrameMsWorst} ms, "
                          + $"average {s.FpsAvg:0.0} fps, slowest 1% {s.FpsLow1:0.0} fps");
            });

            Check("Performance: KMH's per-frame steps are averaged and the busiest named first", () =>
            {
                KmhPerfSampler.ResetForTest();
                string[] names = { "quiet", "busy" };
                long ms = Stopwatch.Frequency / 1000;
                for (int i = 0; i < 10; i++) KmhPerfSampler.Steps(names, new[] { ms / 10, 2 * ms });
                KmhPerfSampler.Snapshot s = KmhPerfSampler.Build();
                KmhPerfSampler.ResetForTest();
                bool ok = s.Steps.Count == 2 && s.Steps[0].Step == "busy" && Math.Abs(s.Steps[0].AvgMs - 2.0) < 0.05
                       && Math.Abs(s.KmhMsPerFrame - 2.1) < 0.05;
                return (ok, $"{s.Steps.Count} steps, busiest {(s.Steps.Count > 0 ? s.Steps[0].Step : "-")}, total {s.KmhMsPerFrame:0.00} ms");
            });

            Check("Performance: the readout says paused or no game rather than a number that means nothing", () =>
            {
                KmhPerfSampler.ResetForTest();
                for (int i = 0; i < 30; i++) KmhPerfSampler.Frame(0.016f);
                var none = UI.KmhPerfOverlay.PanelLines(KmhPerfSampler.Build(), new List<KeyValuePair<string, long>>(), 0);
                string line = UI.KmhPerfOverlay.Line(KmhPerfSampler.Build(), 0, 0);
                KmhPerfSampler.ResetForTest();
                bool ok = none.Exists(l => l.Contains("no game")) && !line.Contains("TPS") && line.Contains("fps");
                return (ok, line);
            });

            return r;
        }

        private static void ThrowForTest() => throw new InvalidOperationException("probe failure");

        private static long Ticks(double ms) => (long)(ms * Stopwatch.Frequency / 1000.0);

        private static void Busy(double ms)
        {
            long until = Stopwatch.GetTimestamp() + Ticks(ms);
            while (Stopwatch.GetTimestamp() < until) { }
        }

        private static long Stat(string name)
        {
            foreach (KeyValuePair<string, long> kv in KmhClientTransportStats.Snapshot()) if (kv.Key == name) return kv.Value;
            return -1;
        }

        private static int FramesFor(byte[] body, bool deflate, int inflateBytes, out bool whole)
        {
            whole = false;
            var (reader, writer) = Pair();
            var q = new KmhSendQueue(writer.GetStream(), deflate, 64 * 1024, inflateBytes, null);
            try
            {
                q.Enqueue(Kind, body);
                NetworkStream s = reader.GetStream();
                var assembler = new KmhFragments.Assembler();
                int frames = 0;
                while (frames < 600)
                {
                    KmhEnvelope got = KmhApiClient.ReadFrameForTest(s, CancellationToken.None).GetAwaiter().GetResult();
                    if (got == null) return frames;
                    frames++;
                    if (KmhFragments.IsFragment(got.Kind)) got = assembler.Accept(got);
                    if (got == null) continue;
                    whole = got.Kind == Kind && got.Serialize() == KmhEnvelope.TryParse(Encoding.UTF8.GetString(body)).Serialize();
                    return frames;
                }
                return frames;
            }
            finally { q.Close(); Close(reader, writer); }
        }

        private static string Envelope(object data) => new KmhEnvelope(Kind, data).Serialize();
        private static byte[] Body(string wire) => Encoding.UTF8.GetBytes(wire);
        private static byte[] Body(KmhEnvelope env) => Encoding.UTF8.GetBytes(env.Serialize());

        // Base64 of random bytes: valid JSON text that deflate barely shrinks.
        private static KmhEnvelope Noise(int chars)
        {
            byte[] random = new byte[chars * 3 / 4];
            new Random(42).NextBytes(random);
            return new KmhEnvelope(Kind, new { noise = Convert.ToBase64String(random) });
        }

        private static List<object> Rows(int n)
        {
            var rows = new List<object>(n);
            for (int i = 0; i < n; i++)
                rows.Add(new { id = i, defName = "Steel", stuff = (string)null, qty = i % 97, seller = "player_" + (i % 13), price = "12.50" });
            return rows;
        }

        private static KmhEnvelope Read(NetworkStream s)
        {
            Task<KmhEnvelope> read = KmhApiClient.ReadFrameForTest(s, CancellationToken.None);
            return read.Wait(5000) ? read.Result : null;
        }

        private static void WriteRaw(NetworkStream s, byte[] frame) => s.Write(frame, 0, frame.Length);

        private static (TcpClient Reader, TcpClient Writer) Pair()
        {
            TcpListener l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            TcpClient reader = new TcpClient { ReceiveBufferSize = 64 * 1024 };
            reader.Connect(IPAddress.Loopback, ((IPEndPoint)l.LocalEndpoint).Port);
            TcpClient writer = l.AcceptTcpClient();
            l.Stop();
            writer.SendBufferSize = 64 * 1024;
            writer.NoDelay = true;
            return (reader, writer);
        }

        private static void Close(params TcpClient[] clients)
        {
            foreach (TcpClient c in clients) { try { c.Close(); } catch { } }
        }
    }
}
