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
                onPick:          (key, qty) => { Key = key; Fingerprint = ""; Available = LiveCount(key); Qty = qty.ToString(); },
                refreshSource:   () => TreasuryCache.Personal?.Items,
                payloads:        _payloads,
                onPickPayload:   (pl, qty) => { Key = pl.DisplayLabel; Fingerprint = pl.Fingerprint; Available = pl.StackCount; Qty = qty.ToString(); },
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

        private void OnUpdated() { if (Picked) Recount(); }

        public int Recount() => Available = CurrentAvailable();

        private int CurrentAvailable()
        {
            if (string.IsNullOrEmpty(Fingerprint)) return LiveCount(Key);
            List<KmhThingPayload> live = TreasuryCache.Personal?.ItemPayloads;
            if (live == null) return Available;   // no snapshot cached: never read null as "empty"
            foreach (KmhThingPayload p in live)
                if (p != null && p.Fingerprint == Fingerprint) return p.StackCount;
            return 0;                             // that exact stack is gone (withdrawn, sold, or merged by compaction)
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
