using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using KMHPatch.Features.Account;

namespace KMHPatch.Features.Global
{
    internal static partial class GlobalHttp
    {
        // Authenticated binary replies are never redirected, even to another Global directory.
        private static readonly HttpClient MediaHttp = KmhHttps.Client(TimeSpan.FromSeconds(40), redirects: false);
        internal const int MaxChatImageBytes = 8 * 1024 * 1024;

        internal static bool ValidChatMediaId(string id)
        {
            if (id == null || id.Length != 32) return false;
            foreach (char c in id) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false;
            return true;
        }

        // The endpoint takes only a server-minted message id. Body text, game-server URLs and media IDs never reach it.
        internal static async Task<(int Status, byte[] Bytes)> GetChatImageAsync(string key, int max, CancellationToken ct)
        {
            string directory = BaseUrl;
            int generation = GlobalChatClient.SessionGeneration;
            string id = GlobalChatClient.ImageMessageId(key);
            if (!ValidChatMediaId(id) || !Uri.TryCreate(directory, UriKind.Absolute, out var root)
                || root.Scheme != Uri.UriSchemeHttps || root.UserInfo.Length != 0 || root.Query.Length != 0
                || root.Fragment.Length != 0 || max <= 0) return (403, null);
            max = Math.Min(max, MaxChatImageBytes);
            string token = KmhAccountStore.TokenFor(directory);
            if (token.Length == 0) return (401, null);
            bool Current() => generation == GlobalChatClient.SessionGeneration && directory == BaseUrl
                              && GlobalChatClient.ImageMessageId(key) == id;
            try
            {
                var responder = SuppressForTest ? RespondForTest : null;
                if (SuppressForTest && responder == null) { Interlocked.Increment(ref SuppressedCallCount); return (0, null); }
                using var request = new HttpRequestMessage(HttpMethod.Get, directory.TrimEnd('/') + "/api/v1/chat/media/" + id);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timer.CancelAfter(TimeSpan.FromSeconds(40));
                if (!Current() || ct.IsCancellationRequested) return (403, null);
                using HttpResponseMessage response = responder != null
                    ? responder(request)
                    : await MediaHttp.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timer.Token).ConfigureAwait(false);
                if (!Current()) return (403, null);
                int status = (int)response.StatusCode;
                if (status != 200) return (status, null);
                var body = response.Content;
                string mime = body?.Headers.ContentType?.MediaType?.ToLowerInvariant();
                if (mime != "image/png" && mime != "image/gif" && mime != "image/jpeg") return (415, null);
                long? declared = body.Headers.ContentLength;
                if (declared > max) return (413, null);
                // Some Mono streams ignore cancellation after the headers arrive. Close the response on timeout.
                using var stop = timer.Token.Register(() => { try { response.Dispose(); } catch (Exception) { } });
                using Stream stream = await body.ReadAsStreamAsync().ConfigureAwait(false);
                using var output = new MemoryStream(declared > 0 ? (int)declared.Value : 0);
                var buffer = new byte[16 * 1024];
                int n;
                while ((n = await stream.ReadAsync(buffer, 0, buffer.Length, timer.Token).ConfigureAwait(false)) > 0)
                {
                    if (output.Length + n > max) return (413, null);
                    output.Write(buffer, 0, n);
                }
                timer.Token.ThrowIfCancellationRequested();
                if (!Current()) return (403, null);
                if (output.Length == 0 || (declared.HasValue && output.Length != declared.Value)) return (0, null);
                return (200, output.ToArray());
            }
            catch (Exception) { return (0, null); } // Never echo credentials, addresses or signed URLs to diagnostics.
        }
    }
}
