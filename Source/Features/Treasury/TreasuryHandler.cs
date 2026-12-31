using System.Linq;
using KMHPatch.Diagnostics;
using KMHPatch.Features.Treasury.Dto;
using KMHPatch.Notifications;
using KMHPatch.SubProtocol;
using KMHPatch.UI;
using RimWorld.Planet;
using Verse;

namespace KMHPatch.Features.Treasury
{
    // Real goods: deposits remove locally before telling the server; withdrawals land only after it confirms.
    internal static class TreasuryHandler
    {
        public static void Register()
        {
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.TreasurySnapshot, OnSnapshot);
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.TreasuryGrant,    OnGrant);
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.TreasuryDepositApproval, OnDepositApproval);
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.TreasuryAccess,   OnAccess);
        }

        public static bool RequestSnapshot()
            => KmhDispatcher.Send(KmhProtocol.Kind.TreasuryRequest, null);

        // Display only: the server re-checks every move, so a stale or edited copy buys nothing.
        public static int  AccessFeeSilver { get; private set; }
        public static bool AccessOpen      { get; private set; }
        public static long AccessExpiresAtUnix { get; private set; }
        public static int  AccessLeaseMinutes  { get; private set; }

        private static void OnAccess(KmhEnvelope env)
        {
            AccessFeeSilver     = env?.GetInt("fee", 0) ?? 0;
            AccessOpen          = env?.GetBool("ok", false) ?? false;
            AccessExpiresAtUnix = env?.GetLong("expires_at", 0) ?? 0;
            AccessLeaseMinutes  = env?.GetInt("lease_minutes", 0) ?? 0;
            KmhOpId.Settled(OpenActionKey);
        }

        // A retry inside the hold window reuses the id, so the server's guard suppresses the second debit.
        internal const string OpenActionKey = "treasury.open";

        public static bool OpenAccess()
            => KmhDispatcher.Send(KmhProtocol.Kind.TreasuryOpen, null, KmhOpId.For(OpenActionKey));

        // Ties goods-removal to the server's pending deposit; a disconnect between them would credit goods still held.
        private static string NewTxn() => System.Guid.NewGuid().ToString("N");

        private class DepositIntent { public string Kind, ItemDefName; public int Amount, Qty; public bool Complex; }
        private static readonly System.Collections.Generic.Dictionary<string, DepositIntent> _pending
            = new System.Collections.Generic.Dictionary<string, DepositIntent>();

        public static bool TryDepositSilver(int amount)
        {
            if (amount <= 0) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_AmountPositive", "Amount must be greater than 0")); return false; }
            Caravan caravan = CaravanReader.GetSelectedCaravan();
            Map     map     = caravan == null ? ColonyGoods.DepositMap() : null;
            string  src     = Src(caravan != null);
            int have = caravan != null ? ColonyGoods.CountSilver(caravan) : ColonyGoods.CountSilverOnMap(map);
            if (have < amount) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_OnlyHasSilver", "Your {0} only has {1} silver", src, have)); return false; }
            return SendPreflight(new DepositIntent { Kind = PendingDeposit.KindSilver, Amount = amount },
                new System.Collections.Generic.Dictionary<string, object> { { "kind", PendingDeposit.KindSilver }, { "amount", amount } },
                KmhText.Get("KMH_TreasuryC_AskSilver", "Requesting approval to deposit {0} silver…", amount));
        }

        private static string Src(bool caravan)
            => caravan ? KmhText.Get("KMH_TreasuryC_SrcCaravan", "caravan") : KmhText.Get("KMH_TreasuryC_SrcColony", "colony");

        public static bool TryDepositItem(string itemDefName, int qty)
        {
            if (string.IsNullOrEmpty(itemDefName)) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_ItemMissing", "Item is missing")); return false; }
            if (qty <= 0) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_QtyPositive", "Quantity must be greater than 0")); return false; }
            ItemKeys.Split(itemDefName, out string pureDef, out _, out _);
            Verse.ThingDef def = ColonyGoods.Def(pureDef);
            if (def == null) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_UnknownItem", "Unknown item")); return false; }
            Caravan caravan = CaravanReader.GetSelectedCaravan();
            Map     map     = caravan == null ? ColonyGoods.DepositMap() : null;
            string  src     = Src(caravan != null);
            int have = caravan != null ? ColonyGoods.CountKey(caravan, itemDefName) : ColonyGoods.CountOnMapKey(map, itemDefName);
            if (have < qty) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_OnlyHasItem", "Your {0} only has {1} {2}", src, have, ItemKeys.LabelForKey(itemDefName))); return false; }
            bool complex = !Items.KmhThingCapture.IsSimple(def);
            return SendPreflight(new DepositIntent { Kind = PendingDeposit.KindItem, ItemDefName = itemDefName, Qty = qty, Complex = complex },
                new System.Collections.Generic.Dictionary<string, object>
                    { { "kind", PendingDeposit.KindItem }, { "item_def_name", itemDefName }, { "qty", qty }, { "is_payload", complex } },
                KmhText.Get("KMH_TreasuryC_AskItem", "Requesting approval to deposit ×{0} {1}…", qty, ItemKeys.LabelForKey(itemDefName)));
        }

        // Approvals belong to the connection that was asked. A reply that outlives its session must not remove goods.
        internal static void ClearInFlight() => _pending.Clear();

        private static bool SendPreflight(DepositIntent intent, System.Collections.Generic.Dictionary<string, object> fields, string flash)
        {
            string reqId = NewTxn();
            fields["req_id"] = reqId;
            _pending[reqId] = intent;
            bool sent = KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.TreasuryDepositPreflight, EconomyCtx.With(fields)), flash);
            if (!sent) _pending.Remove(reqId);
            return sent;
        }

        // Approval is the point local goods are removed; a rejection has removed nothing and needs no recovery.
        private static void OnDepositApproval(KmhEnvelope env)
        {
            string reqId = env?.GetString("req_id") ?? "";
            if (string.IsNullOrEmpty(reqId) || !_pending.TryGetValue(reqId, out DepositIntent intent)) return;
            _pending.Remove(reqId);
            if (!(env?.GetBool("ok", false) ?? false))
            {
                // Declined as complex: retry as a payload. The !Complex guard is what stops this looping.
                if (intent.Kind == PendingDeposit.KindItem && !intent.Complex && (env?.GetBool("needs_payload", false) ?? false))
                {
                    intent.Complex = true;
                    SendPreflight(intent,
                        new System.Collections.Generic.Dictionary<string, object>
                            { { "kind", PendingDeposit.KindItem }, { "item_def_name", intent.ItemDefName }, { "qty", intent.Qty }, { "is_payload", true } },
                        KmhText.Get("KMH_TreasuryC_Resending", "Re-sending ×{0} {1} with full item state…", intent.Qty, ItemKeys.LabelForKey(intent.ItemDefName)));
                    return;
                }
                KmhNotifications.Rejected(KmhDisplayText.Inert(KmhServerText.Localize(env?.GetString("reason")
                    ?? KmhText.Get("KMH_TreasuryC_DepositNotAllowed", "Deposit not allowed right now.")), 300));
                return;
            }
            string token = env?.GetString("token") ?? "";
            if (intent.Kind == PendingDeposit.KindSilver) CompleteSilver(intent.Amount, token);
            else CompleteItem(intent, token);
        }

        private static void CompleteSilver(int amount, string token)
        {
            Caravan caravan = CaravanReader.GetSelectedCaravan();
            Map     map     = caravan == null ? ColonyGoods.DepositMap() : null;
            string  src     = Src(caravan != null);
            bool removed = caravan != null ? ColonyGoods.TryRemoveSilver(caravan, amount) : ColonyGoods.TryRemoveSilverOnMap(map, amount);
            if (!removed) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_CouldNotTakeSilver", "Could not take the silver from your {0}", src)); return; }
            string txn = NewTxn();
            bool sent = KmhDispatcher.Send(KmhProtocol.Kind.TreasuryDepositSilver,
                EconomyCtx.With(new System.Collections.Generic.Dictionary<string, object> { { "amount", amount }, { "txn_id", txn }, { "deposit_token", token } }));
            if (sent)
            {
                RecordAndRefresh(txn);
                KmhNotifications.FlashCoalesced("deposit", KmhText.Get("KMH_TreasuryC_DepositedSilver", "Deposited {0} silver - save your game to finalize", amount),
                    PendingMany, RimWorld.MessageTypeDefOf.PositiveEvent);
            }
            else Returned(ColonyGoods.LandSilver(amount), KmhText.Get("KMH_TreasuryC_SilverAmount", "{0} silver", amount),
                          KmhText.Get("KMH_TreasuryC_SilverReturned", "Not connected - silver returned"));
        }

        private static string PendingMany(int n) => KmhText.Get("KMH_TreasuryC_PendingMany", "{0} deposits pending - save your game to finalize", n);

        private static void CompleteItem(DepositIntent intent, string token)
        {
            string itemDefName = intent.ItemDefName; int qty = intent.Qty;
            Caravan caravan = CaravanReader.GetSelectedCaravan();
            Map     map     = caravan == null ? ColonyGoods.DepositMap() : null;
            string  src     = Src(caravan != null);
            if (intent.Complex)
            {
                if (!ColonyGoods.RemoveKeyCapturing(caravan, map, itemDefName, qty, out var payloads, out string why) || payloads.Count == 0)
                { KmhNotifications.Rejected(why ?? KmhText.Get("KMH_TreasuryC_CouldNotTakeItems", "Could not take the items from your {0}", src)); return; }
                string txnP = NewTxn();
                bool sentP = KmhDispatcher.Send(KmhProtocol.Kind.TreasuryDepositItem,
                    EconomyCtx.With(new System.Collections.Generic.Dictionary<string, object>
                        { { "item_def_name", itemDefName }, { "qty", qty }, { "payloads", payloads }, { "txn_id", txnP }, { "deposit_token", token } }));
                if (sentP)
                {
                    RecordAndRefresh(txnP);
                    KmhNotifications.FlashCoalesced("deposit", KmhText.Get("KMH_TreasuryC_DepositedItemFull", "Deposited ×{0} {1} (full state kept) - save your game to finalize", qty, ItemKeys.LabelForKey(itemDefName)),
                        PendingMany, RimWorld.MessageTypeDefOf.PositiveEvent);
                }
                else Returned(ColonyGoods.DeliverPayloads(payloads, out _, out _), $"×{qty} {ItemKeys.LabelForKey(itemDefName)}",
                              KmhText.Get("KMH_TreasuryC_ItemsReturned", "Not connected - items returned"));
                return;
            }
            bool removed = caravan != null ? ColonyGoods.TryRemoveKey(caravan, itemDefName, qty) : ColonyGoods.TryRemoveOnMapKey(map, itemDefName, qty);
            if (!removed) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_CouldNotTakeItems", "Could not take the items from your {0}", src)); return; }
            string txn = NewTxn();
            bool sent = KmhDispatcher.Send(KmhProtocol.Kind.TreasuryDepositItem,
                EconomyCtx.With(new System.Collections.Generic.Dictionary<string, object> { { "item_def_name", itemDefName }, { "qty", qty }, { "txn_id", txn }, { "deposit_token", token } }));
            if (sent)
            {
                RecordAndRefresh(txn);
                KmhNotifications.FlashCoalesced("deposit", KmhText.Get("KMH_TreasuryC_DepositedItem", "Deposited ×{0} {1} - save your game to finalize", qty, ItemKeys.LabelForKey(itemDefName)),
                    PendingMany, RimWorld.MessageTypeDefOf.PositiveEvent);
            }
            else Returned(ColonyGoods.LandKey(itemDefName, qty), $"×{qty} {ItemKeys.LabelForKey(itemDefName)}",
                          KmhText.Get("KMH_TreasuryC_ItemsReturned", "Not connected - items returned"));
        }

        // Send failed, so the goods go back; a part-way return is said as one, so the owner restores only what is missing.
        private static void Returned(ColonyGoods.PayloadDelivery back, string desc, string returned)
        {
            if (back == ColonyGoods.PayloadDelivery.Delivered) KmhNotifications.Rejected(returned);
            else if (back == ColonyGoods.PayloadDelivery.Partial)
                KmhNotifications.Alert(KmhText.Get("KMH_TreasuryC_PartlyReturnedTitle", "Deposit partly returned"),
                    KmhText.Get("KMH_TreasuryC_PartlyReturnedBody", "Colony Nexus took {0} for a deposit, the server didn't receive it, and only part of it could be returned to " +
                    "your colony. Take a screenshot and tell the server owner what is missing.", desc));
            else ReturnFailed(desc);
        }

        // Send failed AND the goods wouldn't go back: rare, but the value is gone, so alert loudly.
        private static void ReturnFailed(string desc)
        {
            KmhNotifications.Alert(KmhText.Get("KMH_TreasuryC_NotReturnedTitle", "Deposit not returned"),
                KmhText.Get("KMH_TreasuryC_NotReturnedBody", "Colony Nexus took {0} for a deposit, the server didn't receive it, and it couldn't be returned to your " +
                "colony. Take a screenshot and tell the server owner.", desc));
        }

        private static void RecordAndRefresh(string txn)
        {
            GameComponent_KMHDepositLedger.Instance?.RecordDeposit(txn);
            // Vanilla wealth still counts the departed goods for ~83s, so the storyteller would read them twice.
            Features.Wealth.KmhWealthLedger.NudgeMapRecount();
            RequestSnapshot();
        }

        // The server's cap, checked before it takes anything; one delivery lands no more.
        internal const int MaxSilverPerWithdrawal = 500_000;

        // Lets "Withdraw all" empty a large vault in deliveries this game can land.
        internal static int MostSilverPerWithdrawal
            => System.Math.Min(MaxSilverPerWithdrawal, ColonyGoods.MostPerDelivery(null));

        // No caravan needed: the grant goes to the selected caravan, else it drops on the home map.
        public static bool TryWithdrawSilver(int amount)
        {
            if (amount <= 0) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_AmountPositive", "Amount must be greater than 0")); return false; }
            if (amount > MostSilverPerWithdrawal)
            {
                KmhNotifications.Rejected(KmhText.Get("KMH_Treasury_WithdrawTooLarge",
                    "Withdraw at most {0} silver at a time - one delivery can't carry more.", MostSilverPerWithdrawal));
                return false;
            }
            return KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.TreasuryWithdrawSilver,
                EconomyCtx.With(new System.Collections.Generic.Dictionary<string, object> { { "amount", amount } }),
                KmhOpId.For($"treasury.withdraw_silver|{amount}")));
        }

        public static bool TryWithdrawItem(string itemDefName, int qty)
        {
            if (string.IsNullOrEmpty(itemDefName)) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_ItemMissing", "Item is missing")); return false; }
            if (qty <= 0) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_QtyPositive", "Quantity must be greater than 0")); return false; }
            int most = ColonyGoods.MostPerDelivery(itemDefName);
            if (most > 0 && qty > most)
            {
                KmhNotifications.Rejected(KmhText.Get("KMH_Treasury_WithdrawItemsTooMany",
                    "Withdraw at most {0} of that at a time - one delivery can't carry more.", most));
                return false;
            }
            return KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.TreasuryWithdrawItem,
                EconomyCtx.With(new System.Collections.Generic.Dictionary<string, object> { { "item_def_name", itemDefName }, { "qty", qty } }),
                KmhOpId.For($"treasury.withdraw_item|{itemDefName}|{qty}")));
        }

        public static bool TryWithdrawPayload(string fingerprint, int qty, string defName = null)
        {
            if (string.IsNullOrEmpty(fingerprint)) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_ItemMissing", "Item is missing")); return false; }
            if (qty <= 0) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_QtyPositive", "Quantity must be greater than 0")); return false; }
            var fields = new System.Collections.Generic.Dictionary<string, object> { { "fingerprint", fingerprint }, { "qty", qty } };
            if (!string.IsNullOrEmpty(defName)) fields["stack_limit_hint"] = ColonyGoods.Def(defName)?.stackLimit ?? 1;
            return KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.TreasuryWithdrawItem,
                EconomyCtx.With(fields),
                KmhOpId.For($"treasury.withdraw_item|{fingerprint}|{qty}")));
        }

        public static bool TryDiscard(string itemDefName, string fingerprint, int qty)
        {
            if (qty <= 0) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_QtyPositive", "Quantity must be greater than 0")); return false; }
            string item = string.IsNullOrEmpty(fingerprint) ? itemDefName : fingerprint;
            if (string.IsNullOrEmpty(item)) { KmhNotifications.Rejected(KmhText.Get("KMH_TreasuryC_ItemMissing", "Item is missing")); return false; }
            return KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.TreasuryDiscardItem,
                EconomyCtx.With(new System.Collections.Generic.Dictionary<string, object>
                    { { "item_def_name", itemDefName ?? "" }, { "fingerprint", fingerprint ?? "" }, { "qty", qty } }),
                KmhOpId.For($"treasury.discard_item|{item}|{qty}")));
        }

        // Deferred to the main thread: handlers run on the network thread and spawning mutates game state.
        private static void OnGrant(KmhEnvelope env)
        {
            if (env == null) return;
            string kind = env.GetString("kind");

            // Dedupe and record both wait for the deferred delivery: a replay arrives mid-load with no Game to ask.
            string deliveryId = env.GetString("delivery_id") ?? "";

            if (kind == "item_payloads")
            {
                var req = env.DataAs<Dto.TreasuryGrantPayloads>();
                if (req?.Payloads == null || req.Payloads.Count == 0) return;
                long total = 0; foreach (var p in req.Payloads) total += System.Math.Max(1, p?.StackCount ?? 0);
                LongEventHandler.ExecuteWhenFinished(() =>
                {
                    if (Delivery.GameComponent_KMHDeliveryReceipts.HeldAlready(deliveryId)) return;
                    string desc = KmhText.Get("KMH_TreasuryC_ItemsCount", "×{0} item(s)", total);
                    if (ColonyGoods.PayloadsTooLarge(req.Payloads)) { Delivery.KmhGrantNotice.TooLarge(desc, deliveryId); return; }
                    // Asked BEFORE anything is built, so a map appearing mid-delivery cannot turn a hold into a failure.
                    if (!ColonyGoods.CanDeliverNow()) { Delivery.KmhPendingDelivery.HoldPayloads(req.Payloads, desc, deliveryId); return; }
                    ColonyGoods.PayloadDelivery landed = ColonyGoods.DeliverPayloads(req.Payloads, out string blocked, out string failed);
                    // Nothing placed: left owed, so it lands on a later join once this game has the content.
                    if (landed == ColonyGoods.PayloadDelivery.Blocked) { Delivery.KmhGrantNotice.Blocked(desc, blocked, deliveryId); return; }
                    Delivery.KmhGrantDecision.Report(landed, desc, deliveryId, failed,
                        () => Received(desc, new KMH.Sdk.Client.Events.KmhGrantReceivedEvent { Kind = "item_payloads", Quantity = (int)System.Math.Min(int.MaxValue, total) }),
                        () => Delivery.KmhGrantNotice.NotPlaced(desc));
                });
                return;
            }

            int    amount  = env.GetInt("amount", 0);
            string defName = env.GetString("def_name");
            if (amount <= 0) return;

            LongEventHandler.ExecuteWhenFinished(() =>
            {
                if (Delivery.GameComponent_KMHDeliveryReceipts.HeldAlready(deliveryId)) return;
                if (kind == "item")
                {
                    // The key restores material and quality, and a removed mod's def is refused before anything is placed.
                    string desc = $"×{amount} {ItemKeys.LabelForKey(defName)}";
                    string blocked = ColonyGoods.WhyCannotDeliverKey(defName);
                    if (blocked != null) { Delivery.KmhGrantNotice.Blocked(desc, blocked, deliveryId); return; }
                    if (amount > ColonyGoods.MostPerDelivery(defName)) { Delivery.KmhGrantNotice.TooLarge(desc, deliveryId); return; }
                    if (!ColonyGoods.CanDeliverNow()) { Delivery.KmhPendingDelivery.HoldItemKey(defName, amount, desc, deliveryId); return; }
                    Delivery.KmhGrantDecision.Report(ColonyGoods.LandKey(defName, amount), desc, deliveryId, null,
                        () => Received(desc, new KMH.Sdk.Client.Events.KmhGrantReceivedEvent { Kind = "item", ItemDefName = defName, Quantity = amount }),
                        () => Delivery.KmhGrantNotice.NotPlaced(desc));
                }
                else
                {
                    string desc = KmhText.Get("KMH_TreasuryC_SilverAmount", "{0} silver", amount);
                    if (amount > ColonyGoods.MostPerDelivery(null)) { Delivery.KmhGrantNotice.TooLarge(desc, deliveryId); return; }
                    if (!ColonyGoods.CanDeliverNow()) { Delivery.KmhPendingDelivery.HoldSilver(amount, desc, deliveryId); return; }
                    Delivery.KmhGrantDecision.Report(ColonyGoods.LandSilver(amount), desc, deliveryId, null,
                        () => Received(desc, new KMH.Sdk.Client.Events.KmhGrantReceivedEvent { Kind = "silver", Silver = amount }),
                        () => Delivery.KmhGrantNotice.NotPlaced(desc));
                }
            });
        }

        private static void Received(string desc, KMH.Sdk.Client.Events.KmhGrantReceivedEvent e)
        {
            KmhNotifications.Positive(KmhText.Get("KMH_TreasuryC_Received", "Received {0}", desc));
            Extensibility.KmhClientEventBus.Instance.RaiseGrantReceived(e);
        }

        private static void OnSnapshot(KmhEnvelope env)
        {
            TreasurySnapshot snapshot = env?.DataAs<TreasurySnapshot>();
            if (snapshot == null)
            {
                KmhLog.Warn("Treasury snapshot envelope had no parseable payload, ignoring");
                return;
            }
            TreasuryCache.Apply(snapshot);
            GameComponent_KMHDepositLedger.Instance?.OnSnapshotApplied();
        }
    }
}
