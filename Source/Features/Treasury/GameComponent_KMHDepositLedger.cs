using System;
using System.Collections.Generic;
using KMHPatch.Diagnostics;
using KMHPatch.Features.Treasury.Dto;
using KMHPatch.SubProtocol;
using Verse;

namespace KMHPatch.Features.Treasury
{
    // Item-loss guard: a deposit stays PENDING server-side until its goods-removal is durably saved here.
    public class GameComponent_KMHDepositLedger : GameComponent
    {
        private const int    MaxLedger        = 256;
        private const double HeartbeatSeconds = 5.0;

        private List<string> _durable = new List<string>();
        private readonly HashSet<string> _sessionAdded = new HashSet<string>();

        // Folded into a save not yet seen on disk: RimWorld's SaveGame logs a failed write and returns as if it worked,
        // so these are never confirmed nor reported committed until the written file is known to hold them.
        private readonly HashSet<string> _unverified = new HashSet<string>();

        private bool     _reconciledThisSession;
        private DateTime _lastHeartbeatUtc = DateTime.MinValue;
        private int      _lastSeenPending  = -1;

        // Past the server's 120 s ReconcileGraceSeconds, so a deposit made just before a drop gets reconciled again.
        internal const double ReconcileAgainSeconds = 150.0;
        private DateTime _lastReconcileUtc = DateTime.MinValue;
        internal int ReconcilesForTest { get; private set; }

        // Scribed with the goods-removal it commits, so the server can spot a save-scum and reverse later deposits.
        private long     _epoch;

        // The colony _epoch counts saves of; a save from before ledger ids gets one at its next save.
        private string   _ledgerId;

        public GameComponent_KMHDepositLedger(Game game) { _ledgerId = NewLedgerId(); }

        internal static string NewLedgerId() => Guid.NewGuid().ToString("N");
        internal string LedgerId => _ledgerId ?? "";

        public static GameComponent_KMHDepositLedger Instance => Current.Game?.GetComponent<GameComponent_KMHDepositLedger>();

        public override void ExposeData()
        {
            base.ExposeData();
            if (Scribe.mode == LoadSaveMode.Saving) BeginSave();
            Scribe_Collections.Look(ref _durable, "kmhDepositLedger", LookMode.Value);
            Scribe_Values.Look(ref _epoch, "kmhDepositEpoch", 0L);
            Scribe_Values.Look(ref _ledgerId, "kmhDepositLedgerId");
            if (_durable == null) _durable = new List<string>();
        }

        // Folded during the write so txn ids and their goods-removal persist - and roll back - together; the epoch is
        // bumped first, so the written value is this save's generation and older saves load a lower one.
        internal void BeginSave()
        {
            foreach (string t in _sessionAdded)
                if (!_durable.Contains(t)) { _durable.Add(t); _unverified.Add(t); }
            _sessionAdded.Clear();
            while (_durable.Count > MaxLedger) { _unverified.Remove(_durable[0]); _durable.RemoveAt(0); }
            _epoch++;
            if (string.IsNullOrEmpty(_ledgerId)) _ledgerId = NewLedgerId();
        }

        internal long Epoch => _epoch;

        // Called once the file a save wrote has been read back; an unseen save leaves its deposits pending, never guessed.
        internal bool HasUnverified => _unverified.Count > 0;

        public void SaveLanded(bool landed, string source)
        {
            if (_unverified.Count == 0) return;
            if (!landed)
            {
                KmhLog.Warn($"[KMH Treasury] A save did not reach the disk ({source}); {_unverified.Count} deposit(s) stay pending until one does.");
                return;
            }
            var ids = new List<string>(_unverified);
            _unverified.Clear();
            // Offline, the next reconcile reports them as committed instead.
            if (KmhDispatcher.IsKmhServer) SendConfirm(ids, source);
        }

        // One read of the file just written: this generation's epoch and ledger id must both be in it. A file that is not
        // plain XML (a save-compressing mod) can only be judged by having been written after the save began.
        internal static bool Landed(string path, long epoch, string ledgerId, DateTime startedUtc)
        {
            try
            {
                var file = new System.IO.FileInfo(path);
                if (!file.Exists || file.LastWriteTimeUtc < startedUtc.AddSeconds(-2)) return false;
                if (!LooksLikeXml(path)) return true;
                return FileHolds(path, $"<kmhDepositEpoch>{epoch}</kmhDepositEpoch>", $"<kmhDepositLedgerId>{ledgerId}</kmhDepositLedgerId>");
            }
            catch (Exception ex) { KmhLog.Warn($"[KMH Treasury] Could not read back the save ({ex.GetType().Name}); its deposits stay pending."); return false; }
        }

        private static bool LooksLikeXml(string path)
        {
            using (var fs = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
            {
                int b;
                while ((b = fs.ReadByte()) >= 0) if (b != 0xEF && b != 0xBB && b != 0xBF && !char.IsWhiteSpace((char)b)) return b == '<';
                return false;
            }
        }

        // Streamed in 1 MB blocks with an overlap, so a save of any size is read once and never held whole.
        internal static bool FileHolds(string path, params string[] needles)
        {
            var want = new List<byte[]>();
            int keep = 0;
            foreach (string n in needles) { byte[] b = System.Text.Encoding.ASCII.GetBytes(n); want.Add(b); keep = Math.Max(keep, b.Length - 1); }
            var found = new bool[want.Count];
            int left = want.Count;
            byte[] buf = new byte[(1 << 20) + keep];
            using (var fs = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite, 1 << 16))
            {
                int carry = 0, n;
                while ((n = fs.Read(buf, carry, buf.Length - carry)) > 0)
                {
                    int len = carry + n;
                    for (int i = 0; i < want.Count; i++)
                        if (!found[i] && IndexOf(buf, len, want[i]) >= 0) { found[i] = true; left--; }
                    if (left == 0) return true;
                    carry = Math.Min(keep, len);
                    Buffer.BlockCopy(buf, len - carry, buf, 0, carry);
                }
            }
            return false;
        }

        private static int IndexOf(byte[] hay, int len, byte[] needle)
        {
            for (int i = 0; i + needle.Length <= len; i++)
            {
                if (hay[i] != needle[0]) continue;
                int j = 1;
                while (j < needle.Length && hay[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }

        public void RecordDeposit(string txnId)
        {
            if (string.IsNullOrEmpty(txnId)) return;
            _sessionAdded.Add(txnId);
            KmhLog.Debug($"[KMH Treasury] Deposit pending until save txn={txnId}");
        }

        public void OnSnapshotApplied() => SelfHeal("snapshot");

        private readonly HashSet<string> _pendingSeen = new HashSet<string>();

        // Only ids this game's save holds count: an unsaved deposit the server reversed also leaves the list.
        internal int NoteFinalized(List<PendingDeposit> pending)
        {
            bool same = (pending?.Count ?? 0) == _pendingSeen.Count;
            if (same && pending != null)
                foreach (PendingDeposit p in pending)
                    if (p == null || p.TxnId == null || !_pendingSeen.Contains(p.TxnId)) { same = false; break; }
            if (same) return 0;
            var current = new HashSet<string>();
            if (pending != null) foreach (PendingDeposit p in pending) if (!string.IsNullOrEmpty(p?.TxnId)) current.Add(p.TxnId);
            int finalized = 0;
            foreach (string id in _pendingSeen) if (!current.Contains(id) && _durable.Contains(id)) finalized++;
            _pendingSeen.Clear();
            _pendingSeen.UnionWith(current);
            return finalized;
        }

        public override void GameComponentUpdate()
        {
            if (!KmhDispatcher.IsKmhServer) { _reconciledThisSession = false; return; }

            if (!_reconciledThisSession) { _reconciledThisSession = true; SendReconcile(DateTime.UtcNow); }

            DateTime now = DateTime.UtcNow;
            if ((now - _lastHeartbeatUtc).TotalSeconds >= HeartbeatSeconds)
            {
                _lastHeartbeatUtc = now;
                SelfHeal("heartbeat");
            }
        }

        private void SelfHeal(string source) => SelfHeal(source, TreasuryCache.Personal?.PendingDeposits, DateTime.UtcNow);

        // Rollback-safe by construction: it only ever re-confirms txns already in the durable set.
        internal void SelfHeal(string source, List<PendingDeposit> pending, DateTime now)
        {
            int count = pending?.Count ?? 0;
            int finalized = NoteFinalized(pending);
            if (finalized > 0)
                Notifications.KmhNotifications.Positive(UI.KmhText.Get("KMH_Treasury_Finalized", "{0} pending deposit(s) reached your save and are final: now spendable in your Treasury.", finalized));

            if (count != _lastSeenPending)
            {
                if (count == 0 && _lastSeenPending > 0) KmhLog.Debug("[KMH Treasury] Pending deposits cleared - server finalized them.");
                _lastSeenPending = count;
            }
            if (count == 0) return;

            List<string> confirmable = new List<string>();
            foreach (PendingDeposit p in pending)
            {
                if (p == null || string.IsNullOrEmpty(p.TxnId)) continue;
                if (_durable.Contains(p.TxnId)) { if (!_unverified.Contains(p.TxnId)) confirmable.Add(p.TxnId); continue; }
                // Donations started elsewhere (chat) have no local goods-removal to guard, so adopt them.
                if (p.Kind == PendingDeposit.KindGuildDonate && !_sessionAdded.Contains(p.TxnId))
                    RecordDeposit(p.TxnId);
            }

            // Pending there but neither saved nor made here: this game loaded an older save, so the server returns it.
            if (HasUnknownPending(pending, _durable, _sessionAdded) && (now - _lastReconcileUtc).TotalSeconds >= ReconcileAgainSeconds)
            {
                KmhLog.Debug($"[KMH Treasury] A deposit pending on the server is not in this game; reconciling again ({source}).");
                SendReconcile(now);
            }

            if (confirmable.Count == 0)
            {
                KmhLog.Debug($"[KMH Treasury] {count} deposit(s) pending on server, none durably saved locally yet - save to finalize (self-heal={source}).");
                return;
            }
            KmhLog.Debug($"[KMH Treasury] Self-heal ({source}): {count} pending on server, re-confirming {confirmable.Count} durably-saved.");
            SendConfirm(confirmable, $"self-heal:{source}");
        }

        internal static bool HasUnknownPending(IEnumerable<PendingDeposit> pending, ICollection<string> durable, ICollection<string> sessionAdded)
        {
            if (pending == null) return false;
            foreach (PendingDeposit p in pending)
                if (p != null && !string.IsNullOrEmpty(p.TxnId) && !durable.Contains(p.TxnId) && !sessionAdded.Contains(p.TxnId)) return true;
            return false;
        }

        private void SendReconcile(DateTime now)
        {
            _lastReconcileUtc = now;
            ReconcilesForTest++;
            try
            {
                ReconcileSets(out List<string> committed, out List<string> unsaved);
                bool ok = KmhDispatcher.Send(KmhProtocol.Kind.TreasuryDepositReconcile, new { committed, pending = unsaved, epoch = _epoch, ledger = LedgerId });
                KmhLog.Debug($"[KMH Treasury] Session reconcile of {committed.Count} durable + {unsaved.Count} unsaved txn(s) at gen {_epoch}: {(ok ? "sent" : "FAILED to send")}.");
            }
            catch (Exception ex) { KmhLog.Warn($"Deposit reconcile send threw: {ex.Message}"); }
        }

        // Committed means seen on disk. Goods gone but not yet seen saved go as unsaved: the server keeps those pending,
        // so neither a racing reconnect nor a failed save reverts a real deposit, and none is committed on a guess.
        internal void ReconcileSets(out List<string> committed, out List<string> unsaved)
        {
            committed = _durable.FindAll(t => !_unverified.Contains(t));
            unsaved = new List<string>(_sessionAdded);
            foreach (string t in _unverified) if (!unsaved.Contains(t)) unsaved.Add(t);
        }

        internal List<string> ConfirmedForTest { get; } = new List<string>();

        private bool SendConfirm(List<string> ids, string source)
        {
            ConfirmedForTest.AddRange(ids ?? new List<string>());
            if (ids == null || ids.Count == 0) { KmhLog.Debug($"[KMH Treasury] Confirm skipped ({source}): no durable txns."); return false; }
            try
            {
                bool ok = KmhDispatcher.Send(KmhProtocol.Kind.TreasuryDepositConfirm, new { txn_ids = ids, epoch = _epoch, ledger = LedgerId });
                KmhLog.Debug($"[KMH Treasury] Finalize confirm for {ids.Count} deposit txn(s) at gen {_epoch} ({source}): {(ok ? "sent" : "FAILED to send")}.");
                return ok;
            }
            catch (Exception ex) { KmhLog.Warn($"Deposit confirm send threw: {ex.Message}"); return false; }
        }
    }
}
