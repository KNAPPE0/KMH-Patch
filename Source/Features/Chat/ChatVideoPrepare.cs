using System;
using System.Collections.Generic;
using System.IO;
using KMHPatch.Diagnostics;
using KMHPatch.SubProtocol;
using UnityEngine;

namespace KMHPatch.Features.Chat
{
    // Every video link plays one way on a server that converts: the KMH server fetches it, reads what it really is and
    // makes what this game decodes; this client downloads that once and plays it from disk. The video's host never sees us.
    internal static class ChatVideoPrepare
    {
        // What each game decodes. 1.7 plays H.264 with AAC everywhere it has a decoder, VP8 without sound where it has none;
        // 1.6 on Linux plays only VP8 and Vorbis. The server keeps the same three names.
        internal const string Mp4 = "mp4-h264-aac";
        internal const string WebmVorbis = "webm-vp8-vorbis";
        internal const string WebmSilent = "webm-vp8";

        // A long clip on a busy server converts for minutes; this long with no word at all is a server that forgot us.
        private const float SilenceSeconds = 600f;
        private const int MaxThumbSide = 1024;

        internal enum Stage { Asking, Fetching, Converting, Downloading, Ready, Failed, Stopped }

        internal sealed class Entry
        {
            public string Link = "", Ref = "", Profile = Mp4, Title = "", Error = "", Ext = "mp4", File = "";
            public Stage Stage;
            public int Percent = -1, Height, AskedHeight;
            public double Seconds;
            public bool Audio = true;
            public float LastWordAt, UsedAt;
            public string Queued;
            public ChatVideoCache.Download Download, Thumb, Stopping;
            public Texture2D Picture;
        }

        private static readonly Dictionary<string, Entry> _byLink = new Dictionary<string, Entry>(StringComparer.Ordinal);
        // Each keeps a thumbnail texture for the session; past this the least recently asked-for idle ones go.
        internal const int MaxEntries = 48;
        private static bool _any, _youTube, _webm;
        // Once this game failed to decode H.264, every later video is asked for in VP8 instead.
        private static bool _h264Failed;

        public static void Configure(bool any, bool youTube, bool webm) { _any = any; _youTube = youTube; _webm = webm; }
        internal static (bool, bool, bool) SaveForTest() => (_any, _youTube, _webm);
        internal static void RestoreForTest((bool Any, bool YouTube, bool Webm) s) { _any = s.Any; _youTube = s.YouTube; _webm = s.Webm; }

        public static bool Available => _any && KmhDispatcher.IsKmhServer;
        public static bool PlaysYouTube => Available && _youTube;

        public static bool Handles(string link)
        {
            if (!Available || string.IsNullOrEmpty(link)) return false;
            if (ChatYouTube.VideoIdOf(link).Length > 0) return _youTube;
            return ChatImageCache.IsWebMedia(link);
        }

        public static void Register()
        {
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.VideoPrepared, OnPrepared);
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.VideoProgress, OnProgress);
        }

        public static void Clear()
        {
            foreach (Entry e in _byLink.Values) Release(e);
            _byLink.Clear();
            _any = _youTube = _webm = false;
        }

        private static void Release(Entry e)
        {
            ChatVideoCache.Cancel(e.Download);
            ChatVideoCache.Cancel(e.Thumb);
            if (e.Picture != null) { try { UnityEngine.Object.Destroy(e.Picture); } catch { } e.Picture = null; }
        }

        // 1.6 plays VP8 in Unity's own decoder, so a Windows without H.264 (an N edition) falls back to it with sound.
        internal static string ProfileFor(bool coreClr, bool linux, bool h264Failed, bool serverWebm)
        {
            if (coreClr) return h264Failed && serverWebm ? WebmSilent : Mp4;
            return (linux || h264Failed) && serverWebm ? WebmVorbis : Mp4;
        }

        // The file is the server's own H.264 on this disk, so on 1.6 any failure to play it means no decoder; 1.7 says so.
        internal static bool FallsBackToVp8(bool coreClr, string failure)
            => failure != null && (coreClr ? IsH264Unavailable(failure) : failure != ChatVideoPlayer.NotPlayable);

        private static string Profile()
        {
            bool linux = false;
            try { linux = System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Linux); }
            catch { try { linux = Application.platform == RuntimePlatform.LinuxPlayer; } catch { } }
            return ProfileFor(Compat.KmhGameVersion.IsCoreClr, linux, _h264Failed, _webm);
        }

        // RimWorld 1.7's own decoder says so when this machine has no H.264 path (no Vulkan Video decode, no OS decoder).
        internal static bool IsH264Unavailable(string failure)
        {
            string f = (failure ?? "").ToLowerInvariant();
            return f.Contains("vulkan video") || f.Contains("h264") || f.Contains("h.264");
        }

        // The server's own identity rule, so a re-signed Discord link finds the copy already on disk.
        internal static string IdentityOf(string link)
        {
            string yt = ChatYouTube.VideoIdOf(link);
            if (yt.Length > 0) return "yt:" + yt;
            if (!Uri.TryCreate(link ?? "", UriKind.Absolute, out Uri u) || u == null) return link ?? "";
            string host = u.Host.ToLowerInvariant();
            if (host == "cdn.discordapp.com" || host == "media.discordapp.net") return "discord:" + u.AbsolutePath;
            return u.GetLeftPart(UriPartial.Query);
        }

        public static void RequestPlay(string link, string mediaRef, bool retry = false, int? fallbackHeight = null)
        {
            if (!Handles(link) || ChatVideoPlayer.IsActive(link)) return;
            if (_byLink.TryGetValue(link, out Entry busy) && (InFlight(busy) || ChatYouTube.StillStopping(busy.Stopping))) return;
            ChatVideoPlayer.ClearFailure(link);

            // A codec fallback belongs to the original request, even if the quality setting changed meanwhile.
            string profile = Profile();
            int height = fallbackHeight.HasValue
                ? ChatYouTube.HeightWithin(fallbackHeight.Value, ChatYouTube.ServerMaxHeight)
                : ChatYouTube.WantedHeight();
            string file = ChatVideoCache.PathForMedia(IdentityOf(link), profile, height);
            if (busy != null)
            {
                // The file key includes server, profile and requested height. Actual source height can be lower.
                if (busy.Stage == Stage.Ready && busy.File == file && ChatVideoCache.Ready(file))
                {
                    if (!retry)
                    {
                        busy.UsedAt = Time.realtimeSinceStartup;
                        ChatVideoCache.Touch(file);
                        PlayFile(busy);
                        return;
                    }
                    // An explicit retry replaces only this failed rendition.
                    try { File.Delete(file); } catch { }
                }
                Release(busy);
            }

            var e = new Entry
            {
                Link = link, Ref = mediaRef ?? "", Profile = profile, AskedHeight = height,
                Ext = profile == Mp4 ? "mp4" : "webm", Audio = profile != WebmSilent, File = file,
                Title = busy?.Title ?? "", Seconds = busy?.Seconds ?? 0d, UsedAt = Time.realtimeSinceStartup,
            };
            if (busy == null) MakeRoom();
            _byLink[link] = e;

            // Played before on this server: the copy on disk is the answer, and the server is not asked again.
            if (ChatVideoCache.Ready(e.File))
            {
                ChatVideoCache.Touch(e.File);
                e.Stage = Stage.Ready;
                LoadPicture(e, ChatVideoCache.ThumbOf(e.File));
                PlayFile(e);
                return;
            }

            e.Stage = Stage.Asking;
            e.LastWordAt = Time.realtimeSinceStartup;
            KmhLog.Info($"Chat video: asking the server to prepare {ChatImageCache.HostOf(link)} ({profile}, {height}p)");
            if (!KmhDispatcher.Send(KmhProtocol.Kind.VideoPrepare, new { link, @ref = e.Ref, profile, height }))
                Fail(e, UI.KmhText.Get("KMH_VideoPrep_CouldNotAsk", "could not ask the server"));
        }

        public static void Retry(string link, string mediaRef) => RequestPlay(link, mediaRef, retry: true);

        public static void Stop(string link)
        {
            if (!_byLink.TryGetValue(link ?? "", out Entry e) || !InFlight(e)) return;
            if (e.Download != null) { ChatVideoCache.Cancel(e.Download); e.Stopping = e.Download; e.Download = null; }
            e.Queued = null;
            e.Stage = Stage.Stopped;
            e.Error = "";
        }

        private static void MakeRoom()
        {
            while (_byLink.Count >= MaxEntries)
            {
                Entry oldest = null;
                foreach (Entry x in _byLink.Values)
                    if (!InFlight(x) && x.Queued == null && !ChatYouTube.StillStopping(x.Stopping) && !ChatVideoPlayer.IsActive(x.Link)
                        && (oldest == null || x.UsedAt < oldest.UsedAt)) oldest = x;
                if (oldest == null) return;
                Release(oldest);
                _byLink.Remove(oldest.Link);
            }
        }

        internal static int CountForTest => _byLink.Count;

        internal static void AddForTest(string link, float usedAt)
        {
            MakeRoom();
            _byLink[link] = new Entry { Link = link, Stage = Stage.Ready, UsedAt = usedAt };
        }

        internal static void ForgetForTest(string link) { if (_byLink.TryGetValue(link ?? "", out Entry e)) { Release(e); _byLink.Remove(link); } }

        private static bool InFlight(Entry e)
            => e.Stage == Stage.Asking || e.Stage == Stage.Fetching || e.Stage == Stage.Converting || e.Stage == Stage.Downloading;

        public static bool Started(string link) => _byLink.ContainsKey(link ?? "");

        public static Texture2D PictureFor(string link)
            => _byLink.TryGetValue(link ?? "", out Entry e) ? e.Picture : null;

        public static double SecondsFor(string link)
            => _byLink.TryGetValue(link ?? "", out Entry e) ? e.Seconds : 0d;

        public static string TitleFor(string link)
            => _byLink.TryGetValue(link ?? "", out Entry e) ? e.Title : "";

        public static bool CanStop(string link)
            => _byLink.TryGetValue(link ?? "", out Entry e) && (e.Stage == Stage.Downloading);

        internal static bool Busy(string link)
            => _byLink.TryGetValue(link ?? "", out Entry e) && InFlight(e);

        internal static float ProgressFor(string link)
        {
            if (!_byLink.TryGetValue(link ?? "", out Entry e)) return -1f;
            if (e.Stage == Stage.Downloading) return e.Download?.Progress ?? -1f;
            return (e.Stage == Stage.Fetching || e.Stage == Stage.Converting) && e.Percent >= 0
                ? e.Percent / 100f : -1f;
        }

        public static bool Failed(string link)
            => _byLink.TryGetValue(link ?? "", out Entry e) && e.Stage == Stage.Failed;

        // One line for every state, the same in every channel and window.
        public static string StatusFor(string link)
        {
            if (!_byLink.TryGetValue(link ?? "", out Entry e)) return null;
            string length = e.Seconds > 0 ? " · " + ChatVideoPlayer.FormatTime(e.Seconds) : "";
            switch (e.Stage)
            {
                case Stage.Asking:      return UI.KmhText.Get("KMH_VideoPrep_Asking", "Asking the server for it…");
                case Stage.Fetching:
                    return e.Percent >= 0 ? UI.KmhText.Get("KMH_VideoPrep_FetchingPct", "The server is fetching it… {0}%", e.Percent)
                                          : UI.KmhText.Get("KMH_VideoPrep_Fetching", "The server is fetching it…");
                case Stage.Converting:
                    return (e.Percent >= 0 ? UI.KmhText.Get("KMH_VideoPrep_ConvertingPct", "The server is converting it for your game… {0}%", e.Percent)
                                           : UI.KmhText.Get("KMH_VideoPrep_Converting", "The server is converting it for your game…")) + length;
                case Stage.Downloading:
                    if (e.Queued != null) return UI.KmhText.Get("KMH_VideoPrep_Queued", "Waiting for another download to finish…{0}", length);
                    return ChatVideoCache.DownloadStatus(e.Download, length);
                case Stage.Failed:      return UI.KmhText.Get("KMH_VideoPrep_CantPlay", "Can't play here: {0}", e.Error);
                case Stage.Stopped:     return UI.KmhText.Get("KMH_VideoPrep_Stopped", "Stopped - click to play");
                default:
                    string sound = e.Audio ? "" : " · " + UI.KmhText.Get("KMH_VideoPrep_NoSound", "no sound");
                    return UI.KmhText.Get("KMH_VideoPrep_ClickToPlay", "Click to play") + length + sound;
            }
        }

        private static void Fail(Entry e, string why)
        {
            e.Stage = Stage.Failed;
            e.Error = ChatVideoPlayer.Shorten(why);
            KmhLog.Warn($"Chat video: {ChatImageCache.HostOf(e.Link)} will not play here - {e.Error}");
        }

        private static void OnProgress(KmhEnvelope env)
        {
            if (!_byLink.TryGetValue(env.GetString("link") ?? "", out Entry e) || !InFlight(e) || e.Stage == Stage.Downloading) return;
            string stage = env.GetString("stage") ?? "";
            e.Stage = stage == "converting" ? Stage.Converting : Stage.Fetching;
            e.Percent = Mathf.Clamp(env.GetInt("percent", -1), -1, 100);
            e.LastWordAt = Time.realtimeSinceStartup;
        }

        private static void OnPrepared(KmhEnvelope env)
        {
            if (!_byLink.TryGetValue(env.GetString("link") ?? "", out Entry e) || !InFlight(e) || e.Stage == Stage.Downloading) return;
            e.LastWordAt = Time.realtimeSinceStartup;

            string reason = env.GetString("reason") ?? "";
            string video = env.GetString("video") ?? "";
            int port = env.GetInt("port", 0);
            string title = UI.KmhDisplayText.Inert(env.GetString("title") ?? "", 120);
            if (title.Length > 0) e.Title = title;
            if (reason.Length > 0 || video.Length == 0 || port <= 0)
            {
                Fail(e, reason.Length > 0 ? UI.KmhServerText.Localize(reason) : UI.KmhText.Get("KMH_VideoPrep_NothingSent", "the server had nothing to play"));
                return;
            }

            // Only what was asked for is accepted: a file this game cannot decode is never downloaded.
            string ext = env.GetString("ext") ?? "";
            if (ext != e.Ext) { Fail(e, UI.KmhText.Get("KMH_VideoPrep_WrongFormat", "the server sent a format this game does not play")); return; }

            e.Seconds = Math.Min(Math.Max(0L, env.GetLong("ms", 0)), 86_400_000L) / 1000d;
            e.Height = env.GetInt("height", 0);
            e.Audio = env.GetBool("audio");

            string host = ChatVideoServer.VideoHost(KmhApiClient.ConnectedHost, TCPNetwork.Network.Ip);
            string videoUrl = ChatVideoServer.StreamUrl(host, port, video, ext);
            if (videoUrl.Length == 0) { Fail(e, UI.KmhText.Get("KMH_VideoPrep_BadAddress", "the server sent an address this client will not use")); return; }

            string thumb = env.GetString("thumb") ?? "";
            string thumbUrl = thumb.Length > 0 ? ChatVideoServer.StreamUrl(host, port, thumb, "jpg") : "";
            if (thumbUrl.Length > 0 && e.Picture == null)
                e.Thumb = ChatVideoCache.BeginFile(thumbUrl, ChatVideoCache.ThumbOf(e.File), 2L * 1024 * 1024);

            e.Stage = Stage.Downloading;
            e.Percent = -1;
            e.Queued = videoUrl;
        }

        internal static bool Downloading()
        {
            foreach (Entry e in _byLink.Values)
                if (e.Download != null || ChatYouTube.StillStopping(e.Stopping)) return true;
            return false;
        }

        // No coroutine: RimWorld gives a mod no MonoBehaviour to run one on.
        public static void Tick()
        {
            if (_byLink.Count == 0) return;
            float now = Time.realtimeSinceStartup;
            Entry fallback = null, queued = null;
            foreach (Entry e in _byLink.Values)
            {
                if (e.Queued != null && queued == null) queued = e;
                if (e.Thumb != null && ChatVideoCache.Poll(e.Thumb))
                {
                    ChatVideoCache.Download t = e.Thumb;
                    e.Thumb = null;
                    if (t.Error.Length == 0) LoadPicture(e, t.File);
                }

                if ((e.Stage == Stage.Asking || e.Stage == Stage.Fetching || e.Stage == Stage.Converting) && now - e.LastWordAt > SilenceSeconds)
                    Fail(e, UI.KmhText.Get("KMH_VideoPrep_Silent", "the server stopped answering - try again"));

                if (e.Download != null && ChatVideoCache.Poll(e.Download))
                {
                    ChatVideoCache.Download got = e.Download;
                    e.Download = null;
                    if (got.Error.Length > 0) Fail(e, got.Error);
                    else
                    {
                        e.Stage = Stage.Ready;
                        KmhLog.Info($"Chat video: {ChatImageCache.HostOf(e.Link)} is on disk ({e.Profile}), playing from there");
                        PlayFile(e);
                    }
                }

                // No H.264 decoder: the same video once more in VP8, and every later one asked for in VP8.
                if (e.Stage == Stage.Ready && e.Profile == Mp4 && _webm
                    && FallsBackToVp8(Compat.KmhGameVersion.IsCoreClr, ChatVideoPlayer.FailureFor(e.Link)))
                    fallback = e;
            }

            if (queued != null)
                queued.Download = ChatVideoCache.StartQueued(ref queued.Queued, queued.File,
                    Math.Max(queued.Height, queued.AskedHeight), (int)Math.Ceiling(queued.Seconds) + 5);

            if (fallback != null && ChatVideoPlayer.FailureFor(fallback.Link) != null && Handles(fallback.Link))
            {
                KmhLog.Warn("Chat video: this game cannot decode H.264 here - asking the server for VP8"
                          + (Compat.KmhGameVersion.IsCoreClr ? " (picture only)" : "") + " from now on");
                _h264Failed = true;
                RequestPlay(fallback.Link, fallback.Ref, fallbackHeight: fallback.AskedHeight);
            }
        }

        private static void PlayFile(Entry e)
        {
            // The server already applied its length limit when it converted, so the player is not handed a second one.
            ChatVideoPlayer.Play(e.Link, ChatVideoCache.PlayableUrl(e.File), 0);
        }

        // From this server's own relay, still checked: it is drawn on every screen that shows the line.
        private static void LoadPicture(Entry e, string file)
        {
            if (e.Picture != null || !ChatVideoCache.Ready(file)) return;
            try
            {
                byte[] bytes = File.ReadAllBytes(file);
                if (!KmhImageHeader.TryReadSize(bytes, out int w, out int h) || w <= 0 || h <= 0 || w > MaxThumbSide || h > MaxThumbSide) return;
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(bytes)) { UnityEngine.Object.Destroy(tex); return; }
                try { tex.Apply(false, true); } catch { }
                e.Picture = tex;
            }
            catch (Exception ex) { KmhLog.Warn($"Chat video: thumbnail unreadable - {ex.Message}"); }
        }
    }
}
