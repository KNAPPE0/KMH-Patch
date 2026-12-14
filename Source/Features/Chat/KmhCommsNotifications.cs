using KMHPatch.Features.Chat.Dto;
using KMHPatch.Features.LinkedAccounts;
using KMHPatch.Notifications;
using KMHPatch.UI;
using RimWorld;
using Verse;
using Verse.Sound;

namespace KMHPatch.Features.Chat
{
    public enum CommsNotifyLevel { Silent = 0, Toast = 1, ToastSound = 2 }

    internal static class KmhCommsNotifications
    {
        public static void Register() => ChatCache.MessageArrived += OnMessage;

        private static void OnMessage(ChatMessage m)
        {
            KMHPatchSettings s = KMHPatchMod.Settings;
            if (m == null || s == null) return;
            string me = ChatMentions.SelfIn(m.Channel);
            if (KmhSession.Same(m.FromUsername, me)) return;
            if (s.ChatNotificationsMuted) return;
            if (Comms.CommsFocus.IsViewing(m.Channel)) return;

            // Being named cuts through a silenced channel; the global mute still wins, since it means "leave me alone".
            bool atMe = ChatMentions.MentionsMe(m.Body, me);
            CommsNotifyLevel level = LevelFor(m.Channel, s);
            if (atMe && level == CommsNotifyLevel.Silent) level = CommsNotifyLevel.Toast;
            if (level == CommsNotifyLevel.Silent) return;

            // The overlay already shows the line; a toast would only double it.
            bool shown = false;
            if (ToastWanted(atMe, ChatOverlay.WillShow(m.Channel)))
            {
                bool global    = ChatChannels.IsGlobal(m.Channel);
                string who     = global ? GlobalWho(m) : ServerWho(m);
                string preview = ChatOverlay.OneLine(m.Body, 80);
                string mark    = atMe ? "@ " : "";
                string line    = $"{mark}{Label(m.Channel)}{who}: {preview}";
                // Global speaks as Colony Nexus; everything else came through this server and wears its name. The log gets
                // only the channel, never the words.
                shown = KmhNotifications.Chat(line, global, $"{mark}{Label(m.Channel)}message shown", urgent: atMe,
                                              channel: global ? null : m.Channel);
            }
            else shown = true;

            // Fires on the network thread; audio is main-thread only. A held-back toast holds back its sound too.
            if (level == CommsNotifyLevel.ToastSound && shown)
                Diagnostics.KmhMainThread.Post(() =>
                {
                    try { SoundDef snd = SoundDefOf.LetterArrive; if (snd != null) snd.PlayOneShotOnCamera(); } catch { }
                });
        }

        internal static bool ToastWanted(bool atMe, bool overlayShows) => atMe || !overlayShows;

        // Polled, so there is no line to quote: a cross-server DM names its sender and how many arrived.
        internal static void OnGlobalDm(string peerId, string shownName, int arrived)
        {
            KMHPatchSettings s = KMHPatchMod.Settings;
            if (s == null || s.ChatNotificationsMuted || arrived <= 0 || string.IsNullOrEmpty(peerId)) return;
            string channel = ChatChannels.GlobalDm(peerId);
            if (Comms.CommsFocus.IsViewing(channel)) return;
            CommsNotifyLevel level = (CommsNotifyLevel)(s.ChatNotifyDm < 0 ? 0 : s.ChatNotifyDm > 2 ? 2 : s.ChatNotifyDm);
            if (level == CommsNotifyLevel.Silent) return;
            string line = UI.KmhText.Get("KMH_Dm_GlobalToast", "DM · {0}: {1} new", UI.KmhDisplayText.Inert(shownName ?? "", 48), arrived);
            bool shown = KmhNotifications.Chat(line, true, "DM · cross-server message shown", channel: channel);
            if (level == CommsNotifyLevel.ToastSound && shown)
                Diagnostics.KmhMainThread.Post(() =>
                {
                    try { SoundDef snd = SoundDefOf.LetterArrive; if (snd != null) snd.PlayOneShotOnCamera(); } catch { }
                });
        }

        // A Global name is a Colony Nexus account: no server badge or recasing, and a relayed or Discord name says so.
        internal static string GlobalWho(ChatMessage m)
        {
            string name = UI.KmhDisplayText.Inert(m.FromUsername ?? "");
            if (m.FromDiscord) return (m.UnverifiedSender ? "[D?] " : "[D] ") + name;
            return m.SenderVerified ? name : "[relayed] " + name;
        }

        // The marks its chat row wears: a Discord name says so, and one nobody proved never gets a staff badge.
        internal static string ServerWho(ChatMessage m)
        {
            if (!m.FromDiscord) return LinkedAccountsCache.Format(m.FromUsername);
            return m.UnverifiedSender ? "[D?] " + UI.KmhDisplayText.Inert(m.FromUsername ?? "") : "[D] " + LinkedAccountsCache.Format(m.FromUsername);
        }

        internal static CommsNotifyLevel LevelFor(string channel, KMHPatchSettings s)
        {
            int raw = ChatChannels.IsDm(channel)     ? s.ChatNotifyDm
                    : ChatChannels.IsGuild(channel)  ? s.ChatNotifyGuild
                    : ChatChannels.IsGlobal(channel) ? s.ChatNotifyGlobal
                    :                                  s.ChatNotifyServer;
            return (CommsNotifyLevel)(raw < 0 ? 0 : raw > 2 ? 2 : raw);
        }

        internal static string Label(string channel)
            => ChatChannels.IsDm(channel)     ? "DM · "
             : ChatChannels.IsGuild(channel)  ? "Guild · "
             : ChatChannels.IsGlobal(channel) ? "Global · "
             :                                  "Chat · ";
    }
}
