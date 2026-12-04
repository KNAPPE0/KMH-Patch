using System;
using System.Collections.Generic;
using System.Reflection;
using KMHPatch.Diagnostics;

namespace KMHPatch.Features.Mods
{
    internal enum WorkshopItemState
    {
        // Steam is not running, or this build exposes no SteamUGC - Subscribe cannot be offered at all.
        Unavailable,
        NotSubscribed,
        Queued,
        Downloading,
        // On disk, but Steam holds a newer version it has not downloaded: playing on the old one can fail the join.
        NeedsUpdate,
        // Subscribed and on disk. RimWorld only picks a new mod up on restart, so this is still not "ready to play".
        Installed,
    }

    internal static class KmhWorkshop
    {
        // EItemState, from Steamworks. Mirrored rather than reflected: they are protocol constants, not members.
        private const uint Subscribed = 1, Installed = 4, NeedsUpdate = 8, Downloading = 16, DownloadPending = 32;

        public static bool Available => UgcType != null && Account.KmhSteamPersona.SteamIsRunning;

        private static Type _ugc;
        private static bool _ugcLooked;

        private static Type UgcType
        {
            get
            {
                if (_ugcLooked) return _ugc;
                _ugcLooked = true;
                _ugc = Account.KmhSteamInterop.Find("Steamworks.SteamUGC");
                if (_ugc == null) KmhLog.Debug("Workshop: this build exposes no SteamUGC; Subscribe is not offered.");
                return _ugc;
            }
        }

        public static bool IsWorkshopId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length < 6 || id.Length > 20) return false;
            foreach (char c in id) if (c < '0' || c > '9') return false;
            return true;
        }

        // Steam's own answer, not a cached guess: a player who subscribes outside the game must not still be told to.
        public static WorkshopItemState StateOf(string id)
            => Call(id, "GetItemState", "reading the state of", false, h => new[] { h }, out object flags, out _)
                ? FromFlags(Convert.ToUInt32(flags)) : WorkshopItemState.Unavailable;

        internal static WorkshopItemState FromFlags(uint flags)
        {
            if ((flags & (Downloading | DownloadPending)) != 0) return WorkshopItemState.Downloading;
            // Installed|NeedsUpdate is an old copy on disk; reading it as Installed would tell a player they were ready.
            if ((flags & Installed) != 0) return (flags & NeedsUpdate) != 0 ? WorkshopItemState.NeedsUpdate : WorkshopItemState.Installed;
            // Subscribed without Installed is Steam having accepted the subscription and not yet fetched it.
            if ((flags & Subscribed) != 0) return WorkshopItemState.Queued;
            return WorkshopItemState.NotSubscribed;
        }

        public static bool RequestDownload(string id)
            => Call(id, "DownloadItem", "asking Steam to download", true, h => new object[] { h, true }, out object ok, out _) && Convert.ToBoolean(ok);

        public static bool DownloadInfo(string id, out ulong done, out ulong total)
        {
            done = 0; total = 0;
            if (!Call(id, "GetItemDownloadInfo", "reading download progress of", false, h => new object[] { h, 0UL, 0UL }, out object ok, out object[] args)
                || !Convert.ToBoolean(ok)) return false;
            done = Convert.ToUInt64(args[1]);
            total = Convert.ToUInt64(args[2]);
            return true;
        }

        public static bool Subscribe(string id)
        {
            if (!Call(id, "SubscribeItem", "subscribing to", true, h => new[] { h }, out _, out _)) return false;
            // Subscribing only queues the download; requesting it makes Steam start now, not at the next restart.
            Call(id, "DownloadItem", "asking Steam to download", false, h => new object[] { h, true }, out _, out _);
            KmhLog.Info($"Workshop: subscribed to {id}.");
            return true;
        }

        // RimWorld lists only subscribed items, so it drops this one at the next start; Steam removes the files later.
        public static bool Unsubscribe(string id)
        {
            if (!Call(id, "UnsubscribeItem", "unsubscribing from", true, h => new[] { h }, out _, out _)) return false;
            KmhLog.Info($"Workshop: unsubscribed from {id}.");
            return true;
        }

        // One SteamUGC call on an item; false when Steam, the item id or the method is missing, or the call threw (loud: a Warn, else Debug).
        private static bool Call(string id, string method, string doing, bool loud, Func<object, object[]> argsFor, out object result, out object[] args)
        {
            result = null; args = null;
            if (!Available || !IsWorkshopId(id)) return false;
            try
            {
                object handle = FileId(id);
                if (handle == null) return false;
                MethodInfo m = UgcType.GetMethod(method, BindingFlags.Public | BindingFlags.Static);
                if (m == null) { KmhLog.WarnOnce("workshop-" + method, $"Workshop: this Steamworks build has no {method}."); return false; }
                args = argsFor(handle);
                result = m.Invoke(null, args);
                return true;
            }
            catch (Exception ex)
            {
                if (loud) KmhLog.Warn($"Workshop: {doing} {id} failed: {ex.Message}");
                else KmhLog.Debug($"Workshop: {doing} {id} failed ({ex.GetType().Name}).");
                return false;
            }
        }

        private static Type _fileIdType;
        private static bool _fileIdLooked;

        private static object FileId(string id)
        {
            if (!_fileIdLooked)
            {
                _fileIdLooked = true;
                _fileIdType = Account.KmhSteamInterop.Find("Steamworks.PublishedFileId_t");
            }
            if (_fileIdType == null) return null;
            return ulong.TryParse(id, out ulong raw) ? Activator.CreateInstance(_fileIdType, raw) : null;
        }

        internal static void ResetForTest() { _ugc = null; _ugcLooked = false; _fileIdType = null; _fileIdLooked = false; }
    }
}
