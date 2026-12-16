using System;
using System.Text.RegularExpressions;
using KMHPatch.Diagnostics;
using KMHPatch.Features.Chat.Dto;
using KMHPatch.Features.Global;

namespace KMHPatch.Features.Chat
{
    internal static class GlobalChatBridge
    {
        public static void Install()
        {
            GlobalChatClient.Arrived = Deliver;
            GlobalChatClient.Withdrawn = Remove;
        }

        internal static void DropSender(string playerGlobalId)
        {
            if (string.IsNullOrEmpty(playerGlobalId)) return;
            GlobalChatClient.Withdraw(fromUserId: playerGlobalId);
        }

        private static void Remove(GlobalChatEntry entry)
        {
            if (entry == null) return;
            long id = IdFor(entry);
            KmhMainThread.Post(() =>
            {
                ChatImageCache.ForgetGlobalImage(entry.ImageKey);
                if (entry.Generation == GlobalChatClient.SessionGeneration)
                    ChatCache.RemoveWhere(ChatChannels.Global, m => m.Id == id);
            });
        }

        internal static bool ShouldNotify(bool primingHistory) => !primingHistory;

        private static void Deliver(GlobalChatEntry entry)
        {
            if (entry == null) return;
            // Read now, not in the posted action: by then the load has finished and backlog would look live.
            bool notify = ShouldNotify(GlobalChatClient.PrimingHistory);
            KmhMainThread.Post(() =>
            {
                if (GlobalChatClient.Retained(entry)) ChatCache.Append(ToMessage(entry), notify);
            });
        }

        // Ticks, not seconds plus a hash: hashed ids collide, and ChatCache drops a collision as a duplicate.
        internal static long IdFor(GlobalChatEntry entry)
        {
            long ticks = GlobalChatClient.Order(entry);
            // An older Global sends seconds only: spread same-second messages widely, since a collision loses one.
            if (entry.SentAtTicks > 0) return ticks;
            unchecked
            {
                int h = 17;
                foreach (char c in entry.MessageId ?? "") h = h * 31 + c;
                return ticks + (uint)h % TimeSpan.TicksPerSecond;
            }
        }

        // Only vetted file sources may become playable metadata. The joined server enforces its own policy too.
        private static readonly Regex VideoHost = new Regex(
            @"\A(?:cdn\.discordapp\.com|media\.discordapp\.net|images-ext-[1-9][0-9]?\.discordapp\.net|media\.tenor\.com|(?:i|media[0-4]?)\.giphy\.com|i\.imgur\.com)\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static bool IsPreviewVideo(string url)
        {
            if (string.IsNullOrEmpty(url) || url.Length > 2048 || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
            foreach (char c in url)
                if (c < 33 || c > 126 || c == '\\' || c == '#' || c == '\'' || c == '<' || c == '>' || c == '"') return false;
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri u) || !u.IsWellFormedOriginalString()
                || u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || u.UserInfo.Length != 0
                || u.HostNameType != UriHostNameType.Dns || !VideoHost.IsMatch(u.Host)) return false;
            int slash = url.IndexOf('/', 8);
            if (slash < 0) return false;
            string authority = url.Substring(8, slash - 8);
            return (authority.Equals(u.Host, StringComparison.OrdinalIgnoreCase)
                    || authority.Equals(u.Host + ":443", StringComparison.OrdinalIgnoreCase))
                   && ChatVideoLink.FirstVideoFileUrl(url) == url;
        }

        internal static ChatMessage ToMessage(GlobalChatEntry entry)
        {
            string image = entry.MediaKind == "image" ? entry.ImageKey ?? "" : "";
            bool video = entry.MediaKind == "video" && IsPreviewVideo(entry.MediaUrl);
            return new ChatMessage
            {
                GlobalImageKey = image,
                ImageUrl     = video ? entry.MediaUrl : image,
                IsVideo      = video,
                SuppressBodyPreviews = entry.MediaKind == "none",
                Id           = IdFor(entry),
                Channel      = ChatChannels.Global,
                FromUsername = entry.Username ?? "",
                Body         = entry.Body ?? "",
                SentUtcTicks = DateTimeOffset.FromUnixTimeSeconds(entry.SentAtUnix).UtcDateTime.Ticks,
                // A Discord relay takes the "discord" origin, which drives the marker saying the name is self-chosen.
                Origin       = OriginFor(entry),
                // Only an account speaking as itself is verified, in game or through the Discord it linked; any other relay is a display name.
                SenderVerified = AsAccount(entry),
                SenderDeveloper = AsAccount(entry) && entry.AuthorBadge == "developer",
                // Blank for relays: a relayed line carries the server owner's id, not the sender's.
                SenderGlobalId = AsAccount(entry) ? entry.UserId ?? "" : "",
                RelayedBy      = IsDiscord(entry) ? entry.OriginServerName ?? "" : "",
            };
        }

        internal const string DiscordLinked = "discord_linked";

        internal static bool AsAccount(GlobalChatEntry e) => string.IsNullOrEmpty(e.RelaySource) || e.RelaySource == DiscordLinked;

        private static bool IsDiscord(GlobalChatEntry e) => e.RelaySource == "discord" || e.RelaySource == DiscordLinked;

        private static string OriginFor(GlobalChatEntry entry)
        {
            if (IsDiscord(entry)) return "discord";
            return string.IsNullOrEmpty(entry.OriginServerName) ? "global" : entry.OriginServerName;
        }
    }
}
