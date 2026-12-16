using System;
using System.Collections.Generic;
using KMHPatch.Diagnostics;
using UnityEngine;
using UnityEngine.Networking;

namespace KMHPatch.Features.Chat
{
    // Fetched only on a click, because fetching tells that host the player's IP.
    internal static partial class ChatImageCache
    {
        // A chat log scrolls past hundreds of images; holding them all is a memory leak.
        private const int   MaxCached      = 6;
        private const float TimeoutSeconds = 15f;

        // Six ENTRIES bounds nothing once they animate: six long gifs would be most of a gigabyte. 48M px ~ 190MB.
        private const long MaxCachedPixels = 48L * 1024 * 1024;

        // The cap is the SERVER's number from the hello, clamped on arrival because it arrives over the wire.
        private const int DefaultMaxBytes =  4 * 1024 * 1024;
        private const int FloorMaxBytes   =       256 * 1024;
        private const int CeilingMaxBytes = 32 * 1024 * 1024;

        private static int _maxBytes = DefaultMaxBytes;

        public static int MaxBytes => _maxBytes;

        internal static void ResetServerMaxBytes() => _maxBytes = DefaultMaxBytes;

        public static void SetServerMaxBytes(int bytes)
        {
            _maxBytes = ClampMaxBytes(bytes);
            KmhLog.Debug($"Chat image: size cap set to {_maxBytes / 1024}KB (server said {bytes})");
        }

        internal static int ClampMaxBytes(int bytes)
        {
            if (bytes <= 0) return DefaultMaxBytes;
            if (bytes < FloorMaxBytes) return FloorMaxBytes;
            if (bytes > CeilingMaxBytes) return CeilingMaxBytes;
            return bytes;
        }

        private enum State { None, Loading, Ready, Failed }

        private sealed class Entry
        {
            public State     State;
            public Texture2D Texture;
            public KmhGif.Animation Gif;
            public bool      IsGif;          // APNG frames share the same animation container
            public string    Error = "";
            public bool      Permanent;      // the host's answer will not change, so not even a click should ask again
            public float     LastUsed;
            public float     StartedAt;      // when this animation began, so every viewer sees the same frame

            public Texture2D Current
                => Gif != null ? Gif.FrameAt(Time.realtimeSinceStartup - StartedAt) : Texture;

            public bool HasImage => Gif != null ? Gif.Frames.Count > 0 : Texture != null;

            public long Pixels
                => Gif != null ? (long)Gif.Width * Gif.Height * Gif.Frames.Count
                 : Texture != null ? (long)Texture.width * Texture.height : 0L;
        }

        private static readonly Dictionary<string, Entry> _byUrl = new Dictionary<string, Entry>(StringComparer.Ordinal);

        // One at a time: parallel downloads on a game thread are how a chat window turns into a stall.
        private static UnityWebRequest _active;
        private static string          _activeUrl;
        private static float           _startedAt;

        internal static string NotWebMedia => UI.KmhText.Get("KMH_ChatImg_NotWeb", "not a secure web link");

        private static string TooLarge(long bytes, long max)
            => UI.KmhText.Get("KMH_ChatImg_TooLarge", "too large - {0}MB, over the server's {1}MB limit", bytes / (1024 * 1024), max / (1024 * 1024));

        // A game server names these urls, so only absolute https with a host may be fetched, played or opened.
        internal static bool IsWebMedia(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            foreach (char c in url) if (c <= ' ') return false;
            try
            {
                return Uri.TryCreate(url, UriKind.Absolute, out Uri u) && u != null
                    && u.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(u.Host) && string.IsNullOrEmpty(u.UserInfo);
            }
            catch { return false; }
        }

        // A Global image must never send its private handle to a joined game server.
        internal static bool IsResolvedId(string key)
            => !string.IsNullOrEmpty(key) && !IsGlobalKey(key) && key.IndexOf("://", StringComparison.Ordinal) < 0;

        // For an animation this returns a DIFFERENT texture as time passes, so ask every frame.
        public static bool IsReady(string url, out Texture2D tex)
        {
            tex = null;
            if (string.IsNullOrEmpty(url)) return false;
            if (IsResolvedId(url)) AdoptResolved(url);
            if (!_byUrl.TryGetValue(url, out Entry e) || e.State != State.Ready || !e.HasImage) return false;
            if (IsGlobalKey(url) && Global.GlobalChatClient.ImageMessageId(url).Length == 0) return false;
            e.LastUsed = Time.realtimeSinceStartup;
            tex = e.Current;
            return tex != null;
        }

        public static bool TrySize(string url, out int w, out int h)
        {
            w = h = 0;
            if (string.IsNullOrEmpty(url) || !_byUrl.TryGetValue(url, out Entry e) || e.State != State.Ready) return false;
            if (e.Gif != null) { w = e.Gif.Width; h = e.Gif.Height; }
            else if (e.Texture != null) { w = e.Texture.width; h = e.Texture.height; }
            return w > 0 && h > 0;
        }

        public static bool IsAnimated(string url)
            => !string.IsNullOrEmpty(url) && _byUrl.TryGetValue(url, out Entry e) && e.Gif != null && e.Gif.IsAnimated;

        public static bool IsGif(string key)
            => !string.IsNullOrEmpty(key) && _byUrl.TryGetValue(key, out Entry e) && e.State == State.Ready && e.IsGif;

        // A resolved id is loading while the server sends it and again while its bytes decode here.
        public static bool IsLoading(string url)
            => !string.IsNullOrEmpty(url)
               && ((_byUrl.TryGetValue(url, out Entry e) && e.State == State.Loading)
                   || (IsResolvedId(url) && ChatMediaClient.IsLoading(url)));

        public static string FailureFor(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            if (_byUrl.TryGetValue(url, out Entry e) && e.State == State.Failed) return e.Error;
            return IsResolvedId(url) ? ChatMediaClient.FailureFor(url) : null;
        }

        // Once only: the client keeps the bytes, and every draw asks, so a decode in flight or a failed one is not started again.
        internal static void AdoptResolved(string id)
        {
            if (_byUrl.TryGetValue(id, out Entry have) && have.State != State.None) return;
            if (!ChatMediaClient.TryTake(id, out byte[] bytes, out string mime) || bytes == null) return;

            _byUrl[id] = new Entry { State = State.Loading, LastUsed = Time.realtimeSinceStartup };
            KmhLog.Debug($"Chat media {id}: adopting {bytes.Length} bytes ({mime})");
            StoreImage(id, bytes);
        }

        // A host that answered 404 answers 404 again, and auto-load would hammer a dead link every frame.
        public static bool CanRetry(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            if (_byUrl.TryGetValue(url, out Entry e)) return e.State == State.Failed && !e.Permanent;
            return IsResolvedId(url) && ChatMediaClient.FailureFor(url) != null;
        }

        public static void Retry(string url)
        {
            if (!CanRetry(url)) return;
            if (IsGlobalKey(url)) { _byUrl.Remove(url); QueueGlobalImage(url); return; }
            if (IsResolvedId(url))
            {
                // A failed texture upload can reuse the verified bytes without another transfer.
                _byUrl.Remove(url);
                AdoptResolved(url);
                if (!_byUrl.ContainsKey(url)) ChatMediaClient.Retry(url);
                return;
            }
            _byUrl[url].State = State.None;
            _byUrl[url].Error = "";
            if (_active == null) Begin(url);
        }

        // Idempotent, and a FAILED entry stays failed: only Retry clears one, or a drawn row becomes a request loop.
        public static void Request(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            if (IsGlobalKey(url)) { QueueGlobalImage(url); return; }
            // A resolver id is asked for over KMH's own connection; nothing here contacts the media's host.
            if (IsResolvedId(url)) { ChatMediaClient.Request(url); return; }
            if (_byUrl.TryGetValue(url, out Entry existing))
            {
                if (existing.State != State.None) return;
            }
            else _byUrl[url] = new Entry { State = State.None, LastUsed = Time.realtimeSinceStartup };

            if (_active != null) return;   // queued behind the one in flight; the next Tick picks it up
            Begin(url);
        }

        private static void Begin(string url)
        {
            // UnityWebRequest reads file: urls from disk, and a UNC one reaches out to another machine.
            if (!IsWebMedia(url)) { Fail(url, NotWebMedia, permanent: true); return; }
            Send(url);
        }

        private static void Send(string url)
        {
            try
            {
                // Raw bytes, not UnityWebRequestTexture: that decodes PNG/JPG only and hands back nothing for a gif.
                _active = UnityWebRequest.Get(url);
                _active.timeout = (int)TimeoutSeconds;
                _activeUrl = url;
                _startedAt = Time.realtimeSinceStartup;
                _byUrl[url].State = State.Loading;
                _active.SendWebRequest();
            }
            catch (Exception ex)
            {
                ReleaseActive();
                Fail(url, ex.Message);
            }
        }

        // Polled once per frame from the KMH pump. No coroutine: RimWorld gives a mod no MonoBehaviour for one.
        public static void Tick()
        {
            if (_trimAfter < float.PositiveInfinity && Time.realtimeSinceStartup > _trimAfter) Evict();
            ChatMediaClient.Tick();
            PumpGifs();
            PumpGlobalImages();

            if (_active == null)
            {
                StartNextPending();
                return;
            }

            if (!_active.isDone)
            {
                // Cut off mid-flight: checking after isDone holds the whole file in memory before rejecting it.
                if (_active.downloadedBytes > (ulong)_maxBytes)
                {
                    Fail(_activeUrl, TooLarge((long)_active.downloadedBytes, _maxBytes), true);
                    ReleaseActive();
                    return;
                }
                // The request's own timeout is the primary guard; this catches the case where it never fires.
                if (Time.realtimeSinceStartup - _startedAt > TimeoutSeconds * 2f)
                {
                    Fail(_activeUrl, UI.KmhText.Get("KMH_ChatImg_TimedOut", "timed out"));
                    ReleaseActive();
                }
                return;
            }

            try
            {
                long   status      = _active.responseCode;
                string contentType  = ContentTypeOf(_active);
                byte[] bytes        = _active.downloadHandler?.data;
                int    size         = bytes?.Length ?? 0;

                // Guarded, not just gated inside Debug: naming the format sniffs the bytes on every picture.
                if (KmhLog.DebugEnabled)
                    KmhLog.Debug($"Chat image: {HostOf(_activeUrl)} -> HTTP {status}, type={contentType}, {size} bytes, "
                               + $"format={DescribeFormat(bytes)}");

                if (_active.result != UnityWebRequest.Result.Success)
                {
                    // 415 in particular is Discord's proxy refusing a conversion - a server-side answer, not a network one.
                    Fail(_activeUrl, HttpFailure(status, _active.error), IsPermanentStatus(status));
                }
                else if (size > _maxBytes)
                {
                    Fail(_activeUrl, TooLarge(size, _maxBytes), true);
                }
                else if (bytes == null || size == 0)
                {
                    Fail(_activeUrl, UI.KmhText.Get("KMH_ChatImg_Empty", "empty response"));
                }
                else if (LooksLikeHtml(bytes, contentType))
                {
                    Fail(_activeUrl, UI.KmhText.Get("KMH_ChatImg_WebPage", "that link is a web page, not an image file"), true);
                }
                else
                {
                    string unsupported = UnsupportedFormat(bytes);
                    if (unsupported != null) Fail(_activeUrl, unsupported, true);
                    else StoreImage(_activeUrl, bytes);
                }
            }
            catch (Exception ex) { Fail(_activeUrl, ex.Message); }
            finally { ReleaseActive(); }
        }

        // By magic number: Discord serves webp as .png, and nothing here decodes webp or video.
        private static string UnsupportedFormat(byte[] b)
        {
            if (b == null || b.Length < 12) return null;

            if (IsWebp(b))
            {
                // Animated and static webp differ: Discord's proxy answers 415 when asked for a gif of an animated one.
                return IsAnimatedWebp(b)
                    ? UI.KmhText.Get("KMH_ChatImg_WebpAnimated", "animated WebP - RimWorld has no decoder for it, and Discord's proxy cannot convert one to GIF")
                    : UI.KmhText.Get("KMH_ChatImg_WebpStatic", "WebP - RimWorld has no decoder for it; the server can ask Discord's proxy for a PNG instead");
            }

            // ....ftyp - an ISO media container (mp4/mov)
            if (b[4] == 0x66 && b[5] == 0x74 && b[6] == 0x79 && b[7] == 0x70)
                return UI.KmhText.Get("KMH_ChatImg_IsVideo", "this is a video, not an image");

            // 1A 45 DF A3 - Matroska / WebM
            if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3)
                return UI.KmhText.Get("KMH_ChatImg_IsVideo", "this is a video, not an image");

            return null;
        }

        // RIFF....WEBP
        private static bool IsWebp(byte[] b)
            => b != null && b.Length >= 12
               && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46
               && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50;

        // An animated webp carries per-frame ANMF chunks.
        internal static bool IsAnimatedWebp(byte[] b)
        {
            if (!IsWebp(b)) return false;
            int limit = Math.Min(b.Length - 4, 512 * 1024);   // the first ANMF is near the front; do not scan a whole file
            for (int i = 12; i < limit; i++)
                if (b[i] == 0x41 && b[i + 1] == 0x4E && b[i + 2] == 0x4D && b[i + 3] == 0x46) return true;   // "ANMF"
            return false;
        }

        // A share link answers with a page, which a texture loader reports as an unreadable image.
        internal static bool LooksLikeHtml(byte[] b, string contentType)
        {
            if (!string.IsNullOrEmpty(contentType)
                && contentType.IndexOf("text/html", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (b == null || b.Length < 5) return false;

            int i = 0;
            while (i < b.Length && i < 16 && (b[i] == 0x20 || b[i] == 0x09 || b[i] == 0x0A || b[i] == 0x0D || b[i] == 0xEF || b[i] == 0xBB || b[i] == 0xBF)) i++;
            if (i + 5 > b.Length || b[i] != (byte)'<') return false;

            string head = System.Text.Encoding.ASCII.GetString(b, i, Math.Min(64, b.Length - i)).ToLowerInvariant();
            return head.StartsWith("<!doctype") || head.StartsWith("<html") || head.StartsWith("<head") || head.StartsWith("<?xml");
        }

        internal static string HttpFailure(long status, string unityError)
        {
            switch (status)
            {
                case 415: return UI.KmhText.Get("KMH_ChatImg_Http415", "the host refused that format (HTTP 415) - the server asked it for a conversion it cannot do");
                case 403: return UI.KmhText.Get("KMH_ChatImg_Http403", "the host refused the request (HTTP 403) - it blocks direct fetches");
                case 404: return UI.KmhText.Get("KMH_ChatImg_Http404", "the host no longer has that image (HTTP 404)");
                case 429: return UI.KmhText.Get("KMH_ChatImg_Http429", "the host is rate-limiting this (HTTP 429) - try again shortly");
            }
            if (status >= 500) return UI.KmhText.Get("KMH_ChatImg_Http5xx", "the host had an error (HTTP {0})", status);
            if (status >= 400) return UI.KmhText.Get("KMH_ChatImg_Http4xx", "the host refused the request (HTTP {0})", status);
            return string.IsNullOrEmpty(unityError) ? UI.KmhText.Get("KMH_ChatImg_RequestFailed", "request failed") : unityError;
        }

        // For the log only.
        internal static string DescribeFormat(byte[] b)
        {
            if (b == null || b.Length < 12) return "too short";
            if (KmhGif.LooksLikeGif(b)) return "gif";
            if (IsWebp(b)) return IsAnimatedWebp(b) ? "webp/animated" : "webp/static";
            if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return KmhApng.LooksLikeApng(b) ? "png/animated" : "png";
            if (b[0] == 0xFF && b[1] == 0xD8) return "jpeg";
            if (b[4] == 0x66 && b[5] == 0x74 && b[6] == 0x79 && b[7] == 0x70) return "mp4/mov";
            if (b[0] == 0x1A && b[1] == 0x45 && b[2] == 0xDF && b[3] == 0xA3) return "webm";
            if (LooksLikeHtml(b, null)) return "html";
            return "unrecognised";
        }

        private static string ContentTypeOf(UnityWebRequest req)
        {
            try { return req?.GetResponseHeader("Content-Type") ?? ""; } catch { return ""; }
        }

        // The actual bytes identify the format even when the URL is an opaque handle.
        private static void StoreImage(string key, byte[] bytes)
        {
            if (KmhGif.LooksLikeGif(bytes)) QueueGif(key, bytes);
            else if (KmhApng.LooksLikeApng(bytes)) StoreApng(key, bytes);
            else StoreStill(key, bytes);
        }

        // Decoding a large gif inline freezes the game for a second.
        internal const int GifFramesPerTick = 2;
        private static readonly Queue<(string Url, byte[] Bytes)> _gifsToDecode = new Queue<(string, byte[])>();
        private static readonly System.Collections.Concurrent.ConcurrentQueue<(string Url, Entry Owner, KmhGif.RawAnimation Raw)> _gifsDecoded
            = new System.Collections.Concurrent.ConcurrentQueue<(string, Entry, KmhGif.RawAnimation)>();
        private static bool _gifDecoding;
        private static (string Url, KmhGif.RawAnimation Raw, KmhGif.Animation Built, int Next)? _gifUploading;

        // One decode at a time and one upload, so memory holds at most two animations.
        private static void QueueGif(string url, byte[] bytes)
        {
            _gifsToDecode.Enqueue((url, bytes));
            StartGifDecode();
        }

        private static void StartGifDecode()
        {
            if (_gifDecoding || _gifsToDecode.Count == 0) return;
            while (_gifsToDecode.Count != 0)
            {
                (string url, byte[] bytes) = _gifsToDecode.Dequeue();
                if (!_byUrl.TryGetValue(url, out Entry owner)) continue;
                _gifDecoding = true;
                System.Threading.Tasks.Task.Run(() => _gifsDecoded.Enqueue((url, owner, KmhGif.DecodeForUpload(bytes))));
                return;
            }
        }

        private static void PumpGifs()
        {
            if (_gifUploading == null && _gifsDecoded.TryDequeue(out var done))
            {
                _gifDecoding = false;
                StartGifDecode();
                if (!_byUrl.TryGetValue(done.Url, out Entry owner) || !ReferenceEquals(owner, done.Owner)) return;
                if (done.Raw == null || done.Raw.Frames.Count == 0) Fail(done.Url, UI.KmhText.Get("KMH_ChatImg_BadGif", "could not decode this gif"), true);
                else _gifUploading = (done.Url, done.Raw, new KmhGif.Animation { Width = done.Raw.Width, Height = done.Raw.Height }, 0);
            }
            if (_gifUploading == null) return;

            var (url, raw, built, next) = _gifUploading.Value;
            try
            {
                for (int i = 0; i < GifFramesPerTick && next < raw.Frames.Count; i++, next++)
                {
                    KmhGif.RawFrame f = raw.Frames[next];
                    built.AddFrame(f.Pixels, f.DelaySeconds);
                    f.Pixels = null;
                }
            }
            catch (Exception ex)
            {
                // A device error on one frame must not block every later image.
                _gifUploading = null;
                built.Dispose();
                UploadFailed(url, ex);
                return;
            }
            if (next < raw.Frames.Count) { _gifUploading = (url, raw, built, next); return; }

            _gifUploading = null;
            if (!_byUrl.ContainsKey(url)) { built.Dispose(); return; }
            KmhLog.Debug($"Chat image: decoded gif {built.Width}x{built.Height}, {built.Frames.Count} frame(s), "
                       + $"{(built.IsAnimated ? "animated" : "single frame")}");
            StoreAnimation(url, built, isGif: true);
        }

        private static void UploadFailed(string url, Exception ex)
        {
            KmhLog.Debug($"Chat image: texture upload failed ({ex.GetType().Name})");
            Fail(url, UI.KmhText.Get("KMH_ChatImg_CouldNotLoad", "could not load"));
        }

        private static void StoreApng(string url, byte[] bytes)
        {
            KmhGif.Animation anim = KmhApng.Decode(bytes);
            if (anim == null || anim.Frames.Count == 0) { StoreStill(url, bytes); return; }
            KmhLog.Debug($"Chat image: decoded animated png {anim.Width}x{anim.Height}, {anim.Frames.Count} frame(s)");
            StoreAnimation(url, anim, isGif: false);
        }

        private static void StoreAnimation(string url, KmhGif.Animation anim, bool isGif)
        {
            Entry e = _byUrl[url];
            if (e.Gif != null && !ReferenceEquals(e.Gif, anim)) e.Gif.Dispose();
            e.State = State.Ready; e.Gif = anim; e.IsGif = isGif;
            e.StartedAt = Time.realtimeSinceStartup;
            e.LastUsed  = e.StartedAt;
            Evict();
        }

        // A 12-megapixel photo fits; a header claiming more is refused before Unity allocates for it.
        internal const int  MaxStillSide   = 8192;
        internal const long MaxStillPixels = 4096L * 4096;

        internal static string StillRefusal(byte[] bytes)
        {
            if (!KmhImageHeader.TryReadSize(bytes, out int w, out int h)) return UI.KmhText.Get("KMH_ChatImg_NoSize", "not a readable image - its size could not be read");
            if (w > MaxStillSide || h > MaxStillSide || (long)w * h > MaxStillPixels)
                return UI.KmhText.Get("KMH_ChatImg_TooBigToShow", "too large to show - {0}x{1}, over the {2}px side and {3}M pixel limit",
                                      w, h, MaxStillSide, MaxStillPixels / 1000000);
            return null;
        }

        private static void StoreStill(string url, byte[] bytes)
        {
            string refused = StillRefusal(bytes);
            if (refused != null) { Fail(url, refused, true); return; }
            Texture2D tex = null;
            try
            {
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(bytes))
                {
                    try { UnityEngine.Object.Destroy(tex); } catch { }
                    Fail(url, UI.KmhText.Get("KMH_ChatImg_NotReadable", "not a readable image"), true);
                    return;
                }
            }
            catch (Exception ex)
            {
                if (tex != null) try { UnityEngine.Object.Destroy(tex); } catch { }
                UploadFailed(url, ex);
                return;
            }
            // Never read back, so the CPU copy is let go; 1.7 ignores LoadImage's own non-readable flag.
            try { tex.Apply(false, true); } catch (Exception) { }
            Entry e = _byUrl[url];
            e.State = State.Ready; e.Texture = tex; e.LastUsed = Time.realtimeSinceStartup;
            Evict();
        }

        private static void StartNextPending()
        {
            foreach (var kv in _byUrl)
                if (kv.Value.State == State.None) { Begin(kv.Key); return; }
        }

        private static void Fail(string url, string why, bool permanent = false)
        {
            if (string.IsNullOrEmpty(url)) return;
            if (!_byUrl.TryGetValue(url, out Entry e)) { e = new Entry(); _byUrl[url] = e; }
            e.State = State.Failed;
            e.Permanent = permanent;
            e.Error = string.IsNullOrEmpty(why) ? UI.KmhText.Get("KMH_ChatImg_CouldNotLoad", "could not load") : why;
            KmhLog.Debug($"Chat image: {HostOf(url)} - {e.Error}");
        }

        // A timeout, a 429 or a 5xx can come good; the rest are the host's settled answer about this url.
        internal static bool IsPermanentStatus(long status)
        {
            if (status == 429 || status >= 500) return false;
            return status == 400 || status == 401 || status == 403 || status == 404
                || status == 410 || status == 415 || status == 451;
        }

        private static void ReleaseActive()
        {
            try { _active?.Dispose(); } catch { }
            _active = null; _activeUrl = null;
        }

        // Drawn within this many seconds counts as on screen; every visible row refreshes LastUsed.
        internal const float InUseSeconds = 2f;
        private static float _trimAfter = float.PositiveInfinity;

        // Check again once the oldest row could have scrolled away, even if no more images arrive.
        private static void Evict()
        {
            float now = Time.realtimeSinceStartup;
            while (true)
            {
                string oldest = PickEvictable(_byUrl, now, out bool overBudget, out float retryAfter);
                _trimAfter = overBudget ? retryAfter : float.PositiveInfinity;
                if (!overBudget || oldest == null) return;
                Destroy(_byUrl[oldest]);
                _byUrl.Remove(oldest);
            }
        }

        private static string PickEvictable(Dictionary<string, Entry> entries, float now, out bool overBudget, out float retryAfter)
        {
            int count = 0;
            long pixels = 0;
            string oldest = null; float best = float.MaxValue;
            foreach (var kv in entries)
            {
                if (kv.Value.State != State.Ready) continue;
                count++;
                pixels += kv.Value.Pixels;
                if (kv.Value.LastUsed < best) { best = kv.Value.LastUsed; oldest = kv.Key; }
            }
            overBudget = count > MaxCached || pixels > MaxCachedPixels;
            retryAfter = best + InUseSeconds;
            return now > retryAfter ? oldest : null;
        }

        internal static int GifsQueuedForTest => _gifsToDecode.Count;
        internal static void ForgetForTest(string url) => _byUrl.Remove(url ?? "");

        internal static string PickEvictableForTest(IEnumerable<(string Key, bool Ready, float LastUsed)> rows, float now)
        {
            var map = new Dictionary<string, Entry>();
            foreach ((string key, bool ready, float used) in rows) map[key] = new Entry { State = ready ? State.Ready : State.None, LastUsed = used };
            return PickEvictable(map, now, out _, out _);
        }

        // A gif holds one texture PER FRAME: dropping the reference alone would leak every one of them.
        private static void Destroy(Entry e)
        {
            if (e == null) return;
            if (e.Texture != null)
            {
                try { UnityEngine.Object.Destroy(e.Texture); } catch { }
                e.Texture = null;
            }
            if (e.Gif != null) { e.Gif.Dispose(); e.Gif = null; }
        }

        public static void Clear()
        {
            // ResetSession runs on the network thread; textures and these queues are main-thread only.
            if (KmhMainThread.OffMainThread) { KmhMainThread.Post(Clear); return; }
            _trimAfter = float.PositiveInfinity;
            ForgetGlobalImages();
            _gifsToDecode.Clear();
            if (_gifUploading != null) { _gifUploading.Value.Built.Dispose(); _gifUploading = null; }
            foreach (var kv in _byUrl) Destroy(kv.Value);
            _byUrl.Clear();
            ReleaseActive();
        }

        public static string HostOf(string url)
        {
            if (IsGlobalKey(url)) return UI.KmhText.Get("KMH_Comms_GlobalChat", "Global Chat");
            // Resolved media never leaves the KMH connection, so naming a third-party host would be a lie.
            if (IsResolvedId(url)) return UI.KmhText.Get("KMH_ChatImg_ThisServer", "this server");
            try { return new Uri(url).Host; } catch { return UI.KmhText.Get("KMH_ChatImg_ExternalHost", "an external host"); }
        }
    }
}
