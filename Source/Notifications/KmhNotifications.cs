using KMHPatch.Diagnostics;
using RimWorld;
using Verse;

namespace KMHPatch.Notifications
{
    // Everything is mirrored to KmhLog, so a dismissed flash still leaves a record of a server-driven event.
    public static class KmhNotifications
    {
        // Set during the self-test, whose real handlers must not put its made-up chats and letters on a player's screen.
        internal static bool Muted;

        // Marshalled: handlers run on the network thread, and Messages.Message mutates a list the main thread draws from.
        public static void Flash(string message, MessageTypeDef type = null) => Flash(message, type, message);

        private static void Flash(string message, MessageTypeDef type, string logged)
        {
            if (string.IsNullOrEmpty(message) || Muted) return;

            string prefixed = $"[Colony Nexus] {message}";
            KmhMainThread.Post(() => Messages.Message(prefixed, type ?? MessageTypeDefOf.NeutralEvent, historical: true));
            KmhLog.Info($"Flash: {logged}");
        }

        // A chat line is shown in full but logged as `logged`, so what players say stays out of the log, reports and shared logs.
        // channel: a guild, DM or server conversation, each held to one toast per window like Global Chat.
        internal static bool Chat(string line, bool global, string logged, bool urgent = false, string channel = null)
        {
            System.DateTime now = System.DateTime.UtcNow;
            string shown = urgent ? line : channel != null ? ChannelToast(channel, line, now) : global ? GlobalToast(line, now) : line;
            if (shown == null) { KmhLog.Debug($"Flash held: {logged}"); return false; }
            if (global) Flash(shown, MessageTypeDefOf.NeutralEvent, logged);
            else FromServer(shown, null, logged);
            return true;
        }

        // A busy Global Chat would bury the game in toasts: one per window, the lines it held back counted on the next.
        internal const double GlobalToastSeconds = 10.0;
        private static System.DateTime _globalToastAt = System.DateTime.MinValue;
        private static int _globalHeld;

        internal static string GlobalToast(string line, System.DateTime now)
        {
            lock (_coalesce)
            {
                if ((now - _globalToastAt).TotalSeconds < GlobalToastSeconds) { _globalHeld++; return null; }
                _globalToastAt = now;
                int held = _globalHeld;
                _globalHeld = 0;
                return held == 0 ? line : line + "  " + UI.KmhText.Get("KMH_GChat_MoreHeld", "(+{0} more in Global Chat)", held);
            }
        }

        internal static void ResetGlobalToastForTest() { lock (_coalesce) { _globalToastAt = System.DateTime.MinValue; _globalHeld = 0; _channelToasts.Clear(); } }

        private static readonly System.Collections.Generic.Dictionary<string, (System.DateTime At, int Held)> _channelToasts
            = new System.Collections.Generic.Dictionary<string, (System.DateTime, int)>(System.StringComparer.Ordinal);

        internal static string ChannelToast(string channel, string line, System.DateTime now)
        {
            string key = channel ?? "";
            lock (_coalesce)
            {
                bool had = _channelToasts.TryGetValue(key, out var t);
                if (had && (now - t.At).TotalSeconds < GlobalToastSeconds) { _channelToasts[key] = (t.At, t.Held + 1); return null; }
                // Bounded: a quiet channel's entry is only a timestamp, so the stale ones go when the map grows.
                if (!had && _channelToasts.Count >= 256)
                {
                    var stale = new System.Collections.Generic.List<string>();
                    foreach (var kv in _channelToasts) if ((now - kv.Value.At).TotalSeconds >= GlobalToastSeconds) stale.Add(kv.Key);
                    foreach (string k in stale) _channelToasts.Remove(k);
                }
                _channelToasts[key] = (now, 0);
                int held = had ? t.Held : 0;
                return held == 0 ? line : line + "  " + UI.KmhText.Get("KMH_Chat_MoreHeld", "(+{0} more)", held);
            }
        }

        // Repeats of one key collapse into a cumulative line rather than stacking a message per click.
        private static readonly System.Collections.Generic.Dictionary<string, (System.DateTime last, int count)> _coalesce
            = new System.Collections.Generic.Dictionary<string, (System.DateTime, int)>();
        public static void FlashCoalesced(string key, string firstMessage, System.Func<int, string> summary,
                                          MessageTypeDef type = null, double windowSeconds = 8.0)
        {
            if (Muted) return;
            System.DateTime now = System.DateTime.UtcNow;
            int count;
            lock (_coalesce)   // reached from network threads; the window state is shared
            {
                if (!_coalesce.TryGetValue(key, out var s) || (now - s.last).TotalSeconds > windowSeconds)
                {
                    _coalesce[key] = (now, 1);
                    Flash(firstMessage, type);
                    return;
                }
                count = s.count + 1;
                _coalesce[key] = (now, count);
            }
            string text = summary?.Invoke(count) ?? firstMessage;
            KmhMainThread.Post(() => Messages.Message($"[Colony Nexus] {text}", type ?? MessageTypeDefOf.NeutralEvent, historical: false));
            KmhLog.Info($"Flash (coalesced x{count}): {text}");
        }

        public static void Letter(string label, string body, LetterDef def = null) => Letter(() => "Colony Nexus", label, body, def, true);

        // A server's own words wear its name, never Colony Nexus's; null names the current server, read on the main thread.
        // Only the title is logged: the body can hold other players' words, such as a mail subject.
        public static void ServerLetter(string label, string body, LetterDef def = null, string server = null)
            => Letter(() => server ?? SubProtocol.KmhServerLabel.Current(), label, body, def, false);

        public static void FromServer(string message, MessageTypeDef type = null) => FromServer(message, type, message);

        private static void FromServer(string message, MessageTypeDef type, string logged)
        {
            if (string.IsNullOrEmpty(message) || Muted) return;
            KmhMainThread.Post(() => Messages.Message($"[{SubProtocol.KmhServerLabel.Current()}] {message}", type ?? MessageTypeDefOf.NeutralEvent, historical: true));
            KmhLog.Info($"Server notice: {logged}");
        }

        private static void Letter(System.Func<string> source, string label, string body, LetterDef def, bool logBody)
        {
            if (string.IsNullOrEmpty(label) || string.IsNullOrEmpty(body) || Muted) return;

            // Check and send on the main thread; there is no game (so no letter stack) on RWT's new-colony pages.
            KmhMainThread.Post(() =>
            {
                string prefix = $"[{source()}] ";
                LetterStack stack = Current.Game?.letterStack;
                if (stack == null) Messages.Message($"{prefix}{label}: {body}", MessageTypeDefOf.NeutralEvent, historical: true);
                else stack.ReceiveLetter(prefix + label, body, def ?? LetterDefOf.NeutralEvent);
            });
            KmhLog.Info(logBody ? $"Letter: {label} - {body}" : $"Letter: {label}");
        }

        public static void Positive(string message) => Flash(message, MessageTypeDefOf.PositiveEvent);
        public static void Negative(string message) => Flash(message, MessageTypeDefOf.NegativeEvent);
        public static void Rejected(string message) => Flash(message, MessageTypeDefOf.RejectInput);
        public static void Neutral (string message) => Flash(message, MessageTypeDefOf.NeutralEvent);

        // A letter, not a flash: charged-but-undelivered value must survive the player dismissing a toast.
        public static void Alert(string label, string body)
        {
            KmhLog.Error($"{label}: {body}");
            Letter(label, body, LetterDefOf.NegativeEvent);
        }

        // A toast raised on the way out is lost with the game it was raised in, so this one waits for the main menu.
        private static volatile string _leaveNotice;
        internal static string LastLeaveNotice { get; private set; }
        internal static bool LeaveNoticePending => _leaveNotice != null;
        internal static void ClearLeaveNoticeForTest() => _leaveNotice = null;

        public static void AfterLeaving(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            LastLeaveNotice = message;
            KmhLog.Info($"Leave notice: {message}");
            if (!Muted) _leaveNotice = message;
        }

        // Called by the main menu every frame: one field read until there is something to say.
        internal static void ShowLeaveNotice()
        {
            string text = _leaveNotice;
            if (text == null || Find.WindowStack == null) return;
            _leaveNotice = null;
            Find.WindowStack.Add(new Dialog_MessageBox(text, null, null, null, null, UI.KmhText.Get("KMH_Leave_Title", "Why you are back at the main menu")));
        }

        public static void NotConnected() => Rejected(UI.KmhText.Get("KMH_NotConnected", "Not connected to a Colony Nexus server. Join one from Browse servers on the main menu."));

        // Every request says what happened to it: the progress line (if any) when it left, "not connected" when it could not.
        public static bool AfterSend(bool sent, string progress = null)
        {
            if (!sent) NotConnected();
            else if (progress != null) Neutral(progress);
            return sent;
        }
    }
}
