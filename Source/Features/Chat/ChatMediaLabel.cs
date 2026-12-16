using System;

namespace KMHPatch.Features.Chat
{
    internal static class ChatMediaLabel
    {
        internal static string Kind(string url)
            => LooksLikeGif(url) ? "GIF" : Image;

        internal static string KindOf(string url, bool animated)
            => animated ? (LooksLikeGif(url) ? "GIF" : UI.KmhText.Get("KMH_ChatP_AnimatedImage", "animated image"))
                        : ChatImageCache.IsGif(url) ? "GIF" : Image;

        private static string Image => UI.KmhText.Get("KMH_ChatP_Image", "image");

        internal static string Badge(string url) => LooksLikeGif(url) ? "GIF" : "ANIM";

        private static bool LooksLikeGif(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            // Decoded data wins over the extension. Global keys have no suffix and an APNG can use a GIF URL.
            if (ChatImageCache.IsGif(url)) return true;
            if (ChatImageCache.IsAnimated(url)) return false;
            int q = url.IndexOf('?');
            int end = q >= 0 ? q : url.Length;
            int fragment = url.IndexOf('#', 0, end);
            if (fragment >= 0) end = fragment;
            return end >= 4 && string.Compare(url, end - 4, ".gif", 0, 4, StringComparison.OrdinalIgnoreCase) == 0;
        }

        // Below this a url does no harm, so it is left alone; the signed Discord links run past 200 characters.
        private const int LongUrlChars = 80;

        // A Global image has a private lookup key in place of a source URL. Only compact actual
        // Discord attachment links in its public text. Captions, share pages and other links survive.
        // The original body remains available on hover and through Copy message.
        internal static string GlobalAttachments(string body, out bool compacted)
        {
            compacted = false;
            if (string.IsNullOrEmpty(body) || body.IndexOf("/attachments/", StringComparison.Ordinal) < 0)
                return body ?? "";

            System.Text.StringBuilder result = null;
            int copied = 0;
            for (int i = 0; i < body.Length;)
            {
                if (char.IsWhiteSpace(body[i])) { i++; continue; }
                int start = i;
                while (i < body.Length && !char.IsWhiteSpace(body[i])) i++;
                if (i - start < 24) continue;
                string token = body.Substring(start, i - start);
                if (token.Length < LongUrlChars && !IsSigned(token)) continue;
                if (!Uri.TryCreate(token, UriKind.Absolute, out Uri uri) || uri.Scheme != Uri.UriSchemeHttps
                    || !uri.IsDefaultPort || uri.UserInfo.Length > 0 || !uri.IsWellFormedOriginalString()
                    || (uri.Host != "cdn.discordapp.com" && uri.Host != "media.discordapp.net")
                    || !uri.AbsolutePath.StartsWith("/attachments/", StringComparison.Ordinal)
                    || !IsMediaPath(uri.AbsolutePath)) continue;

                if (result == null) result = new System.Text.StringBuilder(body.Length);
                result.Append(body, copied, start - copied).Append('[').Append(UI.KmhDisplayText.Inert(LabelFor(uri))).Append(']');
                copied = i;
            }
            if (result == null) return body;
            compacted = true;
            return result.Append(body, copied, body.Length - copied).ToString();
        }

        internal static string DisplayBody(string body, string mediaUrl, out bool compacted)
        {
            compacted = false;
            string text = (body ?? "").Trim();
            if (text.Length == 0 || string.IsNullOrEmpty(mediaUrl)) return body ?? "";

            if (text.IndexOf(' ') >= 0 || text.IndexOf('\n') >= 0) return body ?? "";
            if (!text.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return body ?? "";

            if (text.Length < LongUrlChars && !IsSigned(text)) return body ?? "";
            if (!Uri.TryCreate(text, UriKind.Absolute, out Uri uri) || !IsMediaPath(uri.AbsolutePath)
                || !SameSource(uri, mediaUrl)) return body ?? "";

            compacted = true;
            return LabelFor(uri);
        }

        // "file.gif · media.discordapp.net": a recognisable file name and the host a click would contact.
        internal static string Label(string url)
            => Uri.TryCreate(url, UriKind.Absolute, out Uri uri) ? LabelFor(uri) : "media";

        private static string LabelFor(Uri uri)
        {
            string path = uri.AbsolutePath;
            if (path.EndsWith("/", StringComparison.Ordinal)) path = path.TrimEnd('/');
            string file = path.Substring(path.LastIndexOf('/') + 1);
            if (file.Length > 40) file = file.Substring(0, 37) + "...";
            return file.IndexOf('.') > 0 ? $"{file} · {uri.Host}" : uri.Host;
        }

        // Host and path only: the vetted url can differ from the body's by a ?format= hint the server appended.
        internal static bool SameMedia(string a, string b)
            => Uri.TryCreate(a, UriKind.Absolute, out Uri uri) && SameSource(uri, b);

        private static bool SameSource(Uri a, string b)
            => Uri.TryCreate(b, UriKind.Absolute, out Uri other)
            && string.Equals(a.Host, other.Host, StringComparison.OrdinalIgnoreCase)
            && string.Equals(a.AbsolutePath, other.AbsolutePath, StringComparison.Ordinal);

        private static readonly string[] MediaExtensions =
            { ".png", ".jpg", ".jpeg", ".gif", ".apng", ".webp", ".bmp", ".mp4", ".webm", ".mov", ".mkv", ".avi", ".m4v" };

        internal static bool IsDirectMediaFile(string url)
            => Uri.TryCreate(url, UriKind.Absolute, out Uri uri) && IsMediaPath(uri.AbsolutePath);

        private static bool IsMediaPath(string path)
        {
            foreach (string ext in MediaExtensions)
                if (path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool IsSigned(string url)
            => url.IndexOf("hm=", StringComparison.OrdinalIgnoreCase) >= 0
            && url.IndexOf("ex=", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
