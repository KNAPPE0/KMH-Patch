using System.Collections.Generic;
using KMHPatch.UI;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Marketplace
{
    public class Dialog_KMHPostListing : Window_KMHBase
    {
        public override Vector2 InitialSize => KMHPatch.UI.DialogLayout.FitToScreen(580f, 440f);

        private readonly Treasury.TreasuryItemChoice _item;

        private string _unitPriceSilver = "";
        private string _visibility     = KmhVisibility.Public;
        // Auto-cancel after this many hours; 0 / blank = the longest the server allows (it has no "never").
        private string _expiresHours   = "0";

        private Dialog_KMHPostListing(Treasury.TreasuryItemChoice item)
        {
            _item = item;
            doCloseX                = true;
            absorbInputAroundWindow = true;
            forcePause              = false;
            draggable               = true;
        }

        public static bool Open()
        {
            Treasury.TreasuryItemChoice item = Treasury.TreasuryItemChoice.FromVault(pending =>
                pending == 1 ? KmhText.Get("KMH_PostListing_PendingOne", "You have 1 item pending in your treasury - save your game to finalize it before listing")
              : pending > 1  ? KmhText.Get("KMH_PostListing_PendingMany", "You have {0} items pending in your treasury - save your game to finalize them before listing", pending)
              : KmhText.Get("KMH_PostListing_NoItems", "Your treasury has no items to list - deposit some to your vault first"));
            if (item == null) return false;
            Find.WindowStack.Add(new Dialog_KMHPostListing(item));
            return true;
        }

        protected override void DrawContents(Rect rect)
        {
            float y = DialogLayout.DrawTitle(rect, KmhText.Get("KMH_PostListing_Title", "Post listing - from your treasury"));
            DialogLayout.DrawSectionDivider(rect, ref y);

            const float labelW = 180f;

            _item.DrawRow(rect, y, labelW, KmhText.Get("KMH_PostListing_PickTitle", "Pick item to list"));
            y += 30f;

            y = DrawTextRow(rect, y, KmhText.Get("KMH_PostListing_Quantity", "Quantity"), ref _item.Qty);
            y = DrawTextRow(rect, y, KmhText.Get("KMH_PostListing_UnitPrice", "Unit price (silver, e.g. 0.55)"), ref _unitPriceSilver);
            y = DrawTextRow(rect, y, KmhText.Get("KMH_PostListing_ExpiresHours", "Expires in (hours, 0 = longest allowed)"), ref _expiresHours);

            KmhVisibility.Row(rect, y, labelW, _visibility, v => _visibility = v);
            y += 30f;

            // Estimated payout after the server tax (guild sale tax / world events can shift it - hence "~").
            if (int.TryParse((_item.Qty ?? "").Trim(), out int pvQty) && pvQty > 0
                && TryParseMilli(_unitPriceSilver, out int pvMilli)
                && MarketplaceCache.HasSnapshot)
            {
                int pct = System.Math.Max(0, MarketplaceCache.Snapshot?.ServerTaxPercent ?? 0);
                (long gross, long net) = Payout(pvMilli, pvQty, pct);
                DialogLayout.LabelTrunc(new Rect(0f, y, rect.width, 20f),
                    "<color=#A9AFB9>" + KmhText.Get("KMH_PostListing_Payout", "If it fully sells: buyer pays {0}, you receive ~{1} after the {2}% server tax.",
                        "<b>" + SilverFmt.Format(gross) + "</b>", "<b>" + SilverFmt.Format(net) + "</b>", pct) + "</color>");
                y += 24f;
            }

            const float btnW = 120f;
            const float btnH = 32f;
            float btnY = rect.height - btnH - 4f;

            if (IconButton.Draw(new Rect(0f, btnY, btnW, btnH), KMHTextures.Cancel, KmhText.Get("KMH_Common_Cancel", "Cancel")))
            {
                Close();
            }
            if (IconButton.Draw(new Rect(rect.width - btnW, btnY, btnW, btnH), KMHTextures.Post, KmhText.Get("KMH_PostListing_Post", "Post")))
            {
                Submit();
            }
        }

        // The label wraps and the row grows with it: "Expires in (hours, 0 = longest allowed)" does not fit 180px.
        private static float DrawTextRow(Rect rect, float y, string label, ref string value) => DialogLayout.FormField(rect, y, 180f, label, ref value, wrapLabel: true);

        private void Submit()
        {
            if (!_item.Picked)
            {
                Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostListing_PickItemFirst", "Pick an item first"));
                return;
            }
            if (!int.TryParse((_item.Qty ?? "").Trim(), out int qty) || qty <= 0)
            {
                Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostListing_BadQty", "Quantity: enter a positive whole number"));
                return;
            }
            // Re-read: the vault can change between the draw and Post.
            int have = _item.Recount();
            if (have <= 0)
            {
                Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostListing_NoLongerHeld", "{0} is no longer in your treasury",
                    ItemKeys.LabelForKey(_item.Key)));
                return;
            }
            if (qty > have)
            {
                Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostListing_OnlyHave", "You only have {0} of that to list", have));
                return;
            }
            if (!TryParseMilli(_unitPriceSilver, out int priceMilli, out bool ambiguous))
            {
                Notifications.KmhNotifications.Rejected(ambiguous ? KmhNumberInput.AmbiguousText()
                    : KmhText.Get("KMH_PostListing_BadPrice", "Unit price: enter a positive amount (e.g. 0.55 or 12)"));
                return;
            }
            // Blank, "0" and omitted all mean the server maximum; a negative is rejected rather than silently zeroed.
            string expRaw = (_expiresHours ?? "").Trim();
            int expHours = 0;
            if (expRaw.Length > 0)
            {
                if (!int.TryParse(expRaw, out expHours) || expHours < 0)
                {
                    Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_PostListing_BadExpires",
                        "Expires in: enter 0 (the longest allowed) or a positive whole number of hours"));
                    return;
                }
            }
            bool ok = string.IsNullOrEmpty(_item.Fingerprint)
                ? MarketplaceHandler.TryPost(_item.Key, qty, priceMilli, _visibility, expHours)
                : MarketplaceHandler.TryPostPayload(_item.Fingerprint, qty, priceMilli, _visibility, expHours);
            if (ok) Close();
        }

        public override void PreOpen() { base.PreOpen(); _item.Watch(true); }

        public override void PostClose() { _item.Watch(false); base.PostClose(); }

        // decimal, not double: 0.55 is exact in decimal, so the typed price cannot drift on the way to the wire.
        // The server's own arithmetic: the buyer pays whole silver rounded up (at least 1), the tax is rounded on that.
        internal static (long Gross, long Net) Payout(int unitMilli, int qty, int taxPercent)
        {
            long gross = System.Math.Max(1L, ((long)System.Math.Max(0, unitMilli) * System.Math.Max(0, qty) + 999) / 1000);
            long tax = System.Math.Min(gross, System.Math.Max(0L, (long)System.Math.Round(gross * (System.Math.Max(0, taxPercent) / 100.0))));
            return (gross, gross - tax);
        }

        private static bool TryParseMilli(string s, out int milli) => TryParseMilli(s, out milli, out _);

        private static bool TryParseMilli(string s, out int milli, out bool ambiguous)
        {
            milli = 0;
            if (!KmhNumberInput.TryParse(s, out decimal silver, out ambiguous)) return false;
            return Extensibility.KmhSilver.TryToMilli(silver, out milli);
        }
    }
}
