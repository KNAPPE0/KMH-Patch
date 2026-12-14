using System;
using System.Collections.Generic;
using KMHPatch.SubProtocol;

namespace KMHPatch.Features.Chat
{
    internal static class ChatVideoServer
    {
        internal sealed class Answer
        {
            public string Video = "", Title = "", Error = "";
            public bool Done;
        }

        private static readonly Dictionary<string, Answer> Waiting = new Dictionary<string, Answer>(StringComparer.Ordinal);
        private static bool _offered;

        public static bool Available => _offered && KmhDispatcher.IsKmhServer;

        public static void Configure(bool offered) => _offered = offered;

        public static void Register()
        {
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.VideoResolved, OnResolved);
        }

        public static Answer Resolve(string watchUrl, int height)
        {
            var answer = new Answer();
            Waiting[watchUrl] = answer;
            if (!KmhDispatcher.Send(KmhProtocol.Kind.VideoResolve, new { watch_url = watchUrl, height }))
            {
                answer.Error = "could not ask the server";
                answer.Done = true;
                Waiting.Remove(watchUrl);
            }
            return answer;
        }

        public static void Forget(string watchUrl) => Waiting.Remove(watchUrl ?? "");

        public static void Clear()
        {
            Waiting.Clear();
            _offered = false;
        }

        private static void OnResolved(KmhEnvelope env)
        {
            string watchUrl = env.GetString("watch_url") ?? "";
            if (!Waiting.TryGetValue(watchUrl, out Answer answer)) return;
            Waiting.Remove(watchUrl);

            // The title is whatever the video's uploader wrote, and both are drawn under the chat line.
            string reason = UI.KmhDisplayText.Inert(UI.KmhServerText.Localize(env.GetString("reason") ?? ""), 160);
            string video = env.GetString("video") ?? "";
            int port = env.GetInt("port", 0);
            answer.Title = UI.KmhDisplayText.Inert(env.GetString("title") ?? "", 120);

            if (reason.Length > 0 || video.Length == 0 || port <= 0)
            {
                answer.Error = reason.Length > 0 ? reason : "the server had nothing to play";
            }
            else
            {
                answer.Video = StreamUrl(VideoHost(SubProtocol.KmhApiClient.ConnectedHost, TCPNetwork.Network.Ip), port, video);
                if (answer.Video.Length == 0) answer.Error = "the server sent an address this client will not use";
            }
            answer.Done = true;
        }

        // Video rides the API port, so it goes where the API link goes (PublicApiHost or the player's override), else the RWT address.
        internal static string VideoHost(string apiHost, string rwtHost) => string.IsNullOrEmpty(apiHost) ? rwtHost : apiHost;

        // The host is the one already connected to, never one the answer names.
        internal static string StreamUrl(string host, int port, string token, string ext = "mp4")
        {
            if (string.IsNullOrWhiteSpace(host) || port <= 0 || string.IsNullOrEmpty(token)) return "";
            if (ext != "mp4" && ext != "webm" && ext != "jpg") return "";
            foreach (char c in token)
                if (!char.IsLetterOrDigit(c)) return "";
            return $"http://{UrlHost(host)}:{port}/{token}.{ext}";
        }

        // An IPv6 literal needs brackets, and its zone ("%eth0") its "%" encoded.
        internal static string UrlHost(string host)
        {
            string h = host.Trim();
            if (h.StartsWith("[", StringComparison.Ordinal) && h.EndsWith("]", StringComparison.Ordinal)) h = h.Substring(1, h.Length - 2);
            if (h.IndexOf(':') < 0) return h;
            int zone = h.IndexOf('%');
            if (zone >= 0) h = h.Substring(0, zone) + "%25" + Uri.EscapeDataString(h.Substring(zone + 1));
            return "[" + h + "]";
        }
    }
}
