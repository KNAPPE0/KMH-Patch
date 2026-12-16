using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using KMHPatch.Features.Global;
using UnityEngine;

namespace KMHPatch.Features.Chat
{
    internal static partial class ChatImageCache
    {
        // Queue only local handles. No token, signed URL or downloaded body waits here.
        internal const string GlobalPrefix = "global-image:";
        internal static bool IsGlobalKey(string key) => key != null && key.StartsWith(GlobalPrefix, StringComparison.Ordinal);
        private const int MaxPendingGlobal = 8;
        private static readonly Queue<string> GlobalQueue = new Queue<string>();
        private static string _globalKey;
        private static CancellationTokenSource _globalStop;
        private static Task<(int Status, byte[] Bytes)> _globalRequest;

        private static void QueueGlobalImage(string key)
        {
            if (_byUrl.ContainsKey(key)) return;
            if (GlobalQueue.Count >= MaxPendingGlobal)
            {
                // Auto-load asks again on the next visible frame. An explicit click needs feedback.
                if (KMHPatchMod.Settings?.AutoLoadChatImages == true) return;
                Fail(key, UI.KmhText.Get("KMH_ChatImg_GlobalBusy", "other images are still loading"));
                return;
            }
            if (GlobalChatClient.ImageMessageId(key).Length == 0) return;
            _byUrl[key] = new Entry { State = State.Loading, LastUsed = Time.realtimeSinceStartup };
            GlobalQueue.Enqueue(key);
        }

        // One bounded request at a time. HTTP never runs on Unity's thread, and the usual frame pump owns textures.
        private static void PumpGlobalImages()
        {
            if (_globalRequest != null)
            {
                if (!_globalRequest.IsCompleted) return;
                string key = _globalKey;
                var pending = _globalRequest;
                ReleaseGlobalRequest();
                if (!_byUrl.ContainsKey(key)) return;
                if (GlobalChatClient.ImageMessageId(key).Length == 0) { _byUrl.Remove(key); return; }
                try
                {
                    var (status, bytes) = pending.GetAwaiter().GetResult();
                    if (status == 413 || (bytes != null && bytes.Length > GlobalHttp.MaxChatImageBytes))
                        Fail(key, UI.KmhText.Get("KMH_ChatImg_GlobalSize", "the image exceeds the download limit"), true);
                    else if (status == 415)
                        Fail(key, UI.KmhText.Get("KMH_ChatImg_GlobalFormat", "Global Chat could not prepare this image"), true);
                    else if (status != 200 || bytes == null)
                        Fail(key, HttpFailure(status, null), IsPermanentStatus(status));
                    else StoreImage(key, bytes);
                }
                catch (Exception) { Fail(key, UI.KmhText.Get("KMH_ChatImg_CouldNotLoad", "could not load")); }
                return;
            }

            // Let the GIF worker catch up before buffering more potentially large animations.
            if (_gifsToDecode.Count != 0) return;
            while (GlobalQueue.Count > 0)
            {
                string key = GlobalQueue.Dequeue();
                if (!_byUrl.ContainsKey(key)) continue;
                if (GlobalChatClient.ImageMessageId(key).Length == 0) { _byUrl.Remove(key); continue; }
                _globalKey = key;
                _globalStop = new CancellationTokenSource();
                CancellationToken ct = _globalStop.Token;
                // Global images belong to the account, so the joined game server's own image limit does not apply.
                int cap = GlobalHttp.MaxChatImageBytes;
                _globalRequest = Task.Run(() => GlobalHttp.GetChatImageAsync(key, cap, ct));
                break;
            }
        }

        private static void ReleaseGlobalRequest()
        {
            if (_globalStop == null) return;
            if (!_globalRequest.IsCompleted) _globalStop.Cancel();
            _globalStop.Dispose();
            _globalStop = null;
            _globalKey = null;
            _globalRequest = null;
        }

        internal static void ForgetGlobalImage(string key)
        {
            if (!IsGlobalKey(key)) return;
            if (key == _globalKey) ReleaseGlobalRequest();
            if (!_byUrl.TryGetValue(key, out Entry entry)) return;
            for (int i = GlobalQueue.Count; i > 0; --i)
            {
                string pending = GlobalQueue.Dequeue();
                if (pending != key) GlobalQueue.Enqueue(pending);
            }
            for (int i = _gifsToDecode.Count; i > 0; --i)
            {
                var pending = _gifsToDecode.Dequeue();
                if (pending.Url != key) _gifsToDecode.Enqueue(pending);
            }
            if (_gifUploading != null && _gifUploading.Value.Url == key)
            {
                _gifUploading.Value.Built.Dispose();
                _gifUploading = null;
            }
            Destroy(entry);
            _byUrl.Remove(key);
        }

        internal static void ForgetGlobalImages()
        {
            ReleaseGlobalRequest();
            GlobalQueue.Clear();
            foreach (string key in new List<string>(_byUrl.Keys)) if (IsGlobalKey(key)) ForgetGlobalImage(key);
        }
    }
}
