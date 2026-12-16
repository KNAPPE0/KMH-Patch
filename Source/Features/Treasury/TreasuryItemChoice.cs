using System;
using System.Collections.Generic;
using KMHPatch.Items;
using KMHPatch.UI;
using UnityEngine;

namespace KMHPatch.Features.Treasury
{
    // The vault item a post form offers; counts are read live so the drawn and the validated number never differ.
    internal sealed class TreasuryItemChoice
    {
        private readonly Dictionary<string, int> _atOpen;
        private readonly List<KmhThingPayload> _payloads;
        private bool _watching;
        private int _step = 1;

        public string Key = "";
        public string Fingerprint = "";
        public int Available;
        public string Qty = "";

        private TreasuryItemChoice(Dictionary<string, int> items, List<KmhThingPayload> payloads)
        {
            _atOpen   = items ?? new Dictionary<string, int>();
            _payloads = payloads ?? new List<KmhThingPayload>();
        }

        // Null, with the refusal shown, while the vault holds nothing that could be posted yet.
        public static TreasuryItemChoice FromVault(Func<int, string> refusalForPending)
        {
            Dto.TreasurySnapshot snap = TreasuryCache.Personal;
            bool hasSimple  = snap?.Items != null && snap.Items.Count > 0;
            bool hasPayload = snap?.ItemPayloads != null && snap.ItemPayloads.Count > 0;
            if (!hasSimple && !hasPayload)
            {
                Notifications.KmhNotifications.Rejected(refusalForPending(TreasuryCache.PendingItemUnits()));
                return null;
            }
            return new TreasuryItemChoice(
                hasSimple ? new Dictionary<string, int>(snap.Items, StringComparer.OrdinalIgnoreCase) : null,
                hasPayload ? new List<KmhThingPayload>(snap.ItemPayloads) : null);
        }

        public bool Picked => !string.IsNullOrEmpty(Key);

        public void DrawRow(Rect rect, float y, float labelW, string pickTitle)
        {
            string shown = !Picked
                ? "<color=#A9AFB9>" + KmhText.Get("KMH_PostListing_PickFromTreasury", "(pick from treasury)") + "</color>"
                : ItemKeys.LabelForKey(Key) + "  <color=#A9AFB9>" + KmhText.Get("KMH_PostListing_Available", "(available x{0})", Available) + "</color>";
            if (!DialogLayout.FormButton(rect, y, labelW, KmhText.Get("KMH_Market_ColItem", "Item"), shown)) return;
            KmhItemPickerService.Open(
                title:           pickTitle,
                pickActionLabel: KmhText.Get("KMH_PostListing_Select", "Select"),
                source:          _atOpen,
                onPick:          (key, qty) => { Key = key; Fingerprint = ""; _step = 1; Available = LiveCount(key); Qty = qty.ToString(); },
                refreshSource:   () => TreasuryCache.Personal?.Items,
                payloads:        _payloads,
                onPickPayload:   (pl, qty) => { Key = KmhItemRow.PayloadLabel(pl); Fingerprint = pl.Fingerprint; ReadStock(pl); Qty = qty.ToString(); },
                refreshPayloads: () => TreasuryCache.Personal?.ItemPayloads,
                closeOnPick:     true);
        }

        // A deposit, sale or compaction can land while the form sits open.
        public void Watch(bool on)
        {
            if (on == _watching) return;
            if (on) TreasuryCache.Updated += OnUpdated; else TreasuryCache.Updated -= OnUpdated;
            _watching = on;
        }

        // The form lets players edit the quantity after picking. Recheck both limits from the same stack.
        public bool CanPost(int qty, Func<int, string> shortage)
        {
            Recount();
            if (KmhStackQuantity.Allowed(qty, Available, _step)) return true;
            string reason = Available <= 0
                ? KmhText.Get("KMH_PostListing_NoLongerHeld", "{0} is no longer in your treasury", ItemKeys.LabelForKey(Key))
                : qty > Available ? shortage(Available)
                : KmhText.Get("KMH_Trade_Increments", "Whole stacks of {0} only", _step.ToString("N0"));
            Notifications.KmhNotifications.Rejected(reason);
            return false;
        }

        private void OnUpdated() { if (Picked) Recount(); }

        private void ReadStock(KmhThingPayload payload)
        {
            Available = payload.StackCount;
            _step = Math.Max(1, payload.Facts?.QtyStep ?? 1);
        }

        private void Recount()
        {
            if (string.IsNullOrEmpty(Fingerprint)) { Available = LiveCount(Key); return; }
            List<KmhThingPayload> live = TreasuryCache.Personal?.ItemPayloads;
            if (live == null) return;   // no snapshot cached: keep the last count and step together
            foreach (KmhThingPayload p in live)
                if (p != null && p.Fingerprint == Fingerprint) { ReadStock(p); return; }
            Available = 0;   // that exact stack is gone (withdrawn, sold, or merged by compaction)
        }

        // The opening copy is a fallback only when no snapshot exists, so null is never mistaken for an empty vault.
        private int LiveCount(string key)
        {
            Dictionary<string, int> live = TreasuryCache.Personal?.Items;
            if (live != null) return live.TryGetValue(key, out int n) ? n : 0;
            return _atOpen.TryGetValue(key, out int copy) ? copy : 0;
        }
    }
}
