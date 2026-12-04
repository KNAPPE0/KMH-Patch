using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace KMHPatch.SubProtocol
{
    // Replies that name their content are kept as received; an "unchanged" answer replays one exactly as it arrived.
    internal static class KmhHeldReplies
    {
        // Several per kind: one kind can carry different content (personal and guild vaults, chat channels).
        internal const int PerKind = 4;
        internal const int MaxHeldChars = 8 * 1024 * 1024;

        private static readonly object _lock = new object();
        private static readonly Dictionary<string, List<Held>> _held = new Dictionary<string, List<Held>>(StringComparer.Ordinal);
        private static long _heldChars;

        private struct Held { public string Hash, Text; }

        // Runs where a whole envelope first exists, before it is queued for the game thread.
        internal static KmhEnvelope Through(KmhEnvelope env)
        {
            if (env == null) return null;
            if (env.Kind == KmhProtocol.Kind.Unchanged)
                return Replay(env.GetString("kind"), env.GetString("h"), env.Data?["revision"]?.Type == JTokenType.Integer ? env.GetLong("revision") : (long?)null);
            if (!string.IsNullOrEmpty(env.Hash)) Hold(env.Kind, env.Hash, env.Text);
            return env;
        }

        // The server's hash leaves out the board's revision, so the copy takes the one this answer carries.
        internal static KmhEnvelope Replay(string kind, string hash, long? revision)
        {
            string text = null;
            if (!string.IsNullOrEmpty(kind) && !string.IsNullOrEmpty(hash))
                lock (_lock)
                    if (_held.TryGetValue(kind, out List<Held> list))
                        foreach (Held h in list) if (h.Hash == hash) { text = h.Text; break; }
            KmhEnvelope env = text == null ? null : KmhEnvelope.TryParse(text);
            if (env == null || env.Kind != kind || env.Hash != hash) { Missed(kind); return null; }
            if (revision.HasValue && env.Data != null) env.Data["revision"] = revision.Value;
            Hold(kind, hash, text);
            KmhClientTransportStats.UnchangedReplayed(text.Length);
            return env;
        }

        private static void Hold(string kind, string hash, string text)
        {
            if (string.IsNullOrEmpty(kind) || text == null || text.Length > MaxHeldChars / 2) return;
            lock (_lock)
            {
                if (!_held.TryGetValue(kind, out List<Held> list)) _held[kind] = list = new List<Held>(PerKind);
                for (int i = list.Count - 1; i >= 0; i--)
                    if (list[i].Hash == hash) { _heldChars -= list[i].Text.Length; list.RemoveAt(i); }
                list.Insert(0, new Held { Hash = hash, Text = text });
                _heldChars += text.Length;
                while (list.Count > PerKind) DropLast(list);
                while (_heldChars > MaxHeldChars && DropOldest(list)) { }
            }
        }

        private static void DropLast(List<Held> list)
        {
            _heldChars -= list[list.Count - 1].Text.Length;
            list.RemoveAt(list.Count - 1);
        }

        // Another kind's oldest copy goes first; the copy just held goes last of all.
        private static bool DropOldest(List<Held> keep)
        {
            foreach (List<Held> list in _held.Values)
                if (list != keep && list.Count > 0) { DropLast(list); return true; }
            if (keep.Count > 1) { DropLast(keep); return true; }
            return false;
        }

        // Null for a send that is not a request; otherwise its reply kind and every copy of it held, newest first.
        internal static JObject HaveFor(string requestKind, object data)
        {
            string reply = ReplyKindOf(requestKind);
            if (reply == null) return null;
            var hashes = new List<string>(PerKind);
            lock (_lock)
            {
                if (_held.TryGetValue(reply, out List<Held> list))
                    foreach (Held h in list) hashes.Add(h.Hash);
                _lastAsk[reply] = new Ask { Kind = requestKind, Data = data };
            }
            return new JObject { [reply] = string.Join(" ", hashes) };
        }

        private sealed class Ask { public string Kind; public object Data; }
        private static readonly Dictionary<string, Ask> _lastAsk = new Dictionary<string, Ask>(StringComparer.Ordinal);

        // A copy the client no longer holds: that kind's copies go, and its last request is asked again, now for a full reply.
        private static void Missed(string kind)
        {
            KmhClientTransportStats.UnchangedMissed();
            Ask ask = null;
            lock (_lock)
            {
                if (kind == null) return;
                if (_held.TryGetValue(kind, out List<Held> list)) while (list.Count > 0) DropLast(list);
                _lastAsk.TryGetValue(kind, out ask);
            }
            if (ask == null) return;
            int generation = KmhDispatcher.SessionGeneration;
            Diagnostics.KmhMainThread.Post(() => { if (generation == KmhDispatcher.SessionGeneration) KmhDispatcher.Send(ask.Kind, ask.Data); });
        }

        // "kmh.x.request" is answered by "kmh.x" or "kmh.x.snapshot", whichever this client handles.
        internal static string ReplyKindOf(string requestKind)
        {
            const string Suffix = ".request";
            if (requestKind == null || !requestKind.EndsWith(Suffix, StringComparison.Ordinal)) return null;
            string stem = requestKind.Substring(0, requestKind.Length - Suffix.Length);
            if (KmhDispatcher.IsRegistered(stem)) return stem;
            string snapshot = stem + ".snapshot";
            return KmhDispatcher.IsRegistered(snapshot) ? snapshot : null;
        }

        internal static int CountFor(string kind) { lock (_lock) return _held.TryGetValue(kind, out List<Held> l) ? l.Count : 0; }

        internal static void ForgetForTest(string kind)
        {
            lock (_lock)
            {
                if (_held.TryGetValue(kind, out List<Held> list)) while (list.Count > 0) DropLast(list);
                _held.Remove(kind);
                _lastAsk.Remove(kind);
            }
        }

        internal static void Reset()
        {
            lock (_lock) { _held.Clear(); _lastAsk.Clear(); _heldChars = 0; }
        }
    }
}
