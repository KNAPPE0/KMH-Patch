using System.Collections.Generic;
using KMHPatch.UI;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Auctions
{
    // The server escrows from the treasury, so a player can only auction what they already deposited.
    public class Dialog_KMHPostAuction : Window_KMHBase
    {
        public override Vector2 InitialSize => KMHPatch.UI.DialogLayout.FitToScreen(580f, 470f);

        private readonly Treasury.TreasuryItemChoice _item;

        private string _startingBid   = "";
        private string _minIncrement  = "1";
        private string _buyout        = "0";
        private string _hours         = "24";
        private string _visibility    = KmhVisibility.Public;

        private Dialog_KMHPostAuction(Treasury.TreasuryItemChoice item)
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
                pending == 1 ? KmhText.Get("KMH_PostAuction_PendingOne", "You have 1 item pending in your treasury - save your game to finalize it before auctioning")
              : pending > 1  ? KmhText.Get("KMH_PostAuction_PendingMany", "You have {0} items pending in your treasury - save your game to finalize them before auctioning", pending)
              : KmhText.Get("KMH_PostAuction_NoItems", "Your treasury has no items to auction - deposit some to your vault first"));
            if (item == null) return false;
            Find.WindowStack.Add(new Dialog_KMHPostAuction(item));
            return true;
        }

        protected override void DrawContents(Rect rect)
        {
            float y = DialogLayout.DrawTitle(rect, KmhText.Get("KMH_PostAuction_Title", "Post auction - from your treasury"));
            DialogLayout.DrawSectionDivider(rect, ref y);

            const float labelW = 190f;

            _item.DrawRow(rect, y, labelW, KmhText.Get("KMH_PostAuction_PickTitle", "Pick item to auction"));
            y += 30f;

            y = Row(rect, y, KmhText.Get("KMH_PostListing_Quantity", "Quantity"), ref _item.Qty);
            y = Row(rect, y, KmhText.Get("KMH_PostAuction_StartingBid", "Starting bid (silver)"), ref _startingBid);
            y = Row(rect, y, KmhText.Get("KMH_PostAuction_MinRaise", "Min raise (silver)"), ref _minIncrement);
            y = Row(rect, y, KmhText.Get("KMH_PostAuction_Buyout", "Buyout (silver, 0=none)"), ref _buyout);
            y = Row(rect, y, KmhText.Get("KMH_PostAuction_Duration", "Duration (hours)"), ref _hours);

            KmhVisibility.Row(rect, y, labelW, _visibility, v => _visibility = v);
            y += 30f;

            const float btnW = 120f, btnH = 32f;
            float btnY = rect.height - btnH - 4f;
            if (IconButton.Draw(new Rect(0f, btnY, btnW, btnH), KMHTextures.Cancel, KmhText.Get("KMH_Common_Cancel", "Cancel"))) Close();
            if (IconButton.Draw(new Rect(rect.width - btnW, btnY, btnW, btnH), KMHTextures.Post, KmhText.Get("KMH_PostListing_Post", "Post"))) Submit();
        }

        private static float Row(Rect rect, float y, string label, ref string value) => DialogLayout.FormField(rect, y, 190f, label, ref value);

        private void Submit()
        {
            if (!_item.Picked) { Reject(KmhText.Get("KMH_PostListing_PickItemFirst", "Pick an item first")); return; }
            if (!int.TryParse(T(_item.Qty), out int qty) || qty <= 0)
            { Reject(KmhText.Get("KMH_PostAuction_BadQty", "Quantity: positive whole number")); return; }

            // Re-read: the vault can change between the draw and Submit.
            int have = _item.Recount();
            if (have <= 0)
            { Reject(KmhText.Get("KMH_PostListing_NoLongerHeld", "{0} is no longer in your treasury", ItemKeys.LabelForKey(_item.Key))); return; }
            if (qty > have)
            { Reject(KmhText.Get("KMH_PostAuction_OnlyHave", "You only have {0} of that to auction", have)); return; }

            if (!int.TryParse(T(_startingBid), out int start) || start <= 0)
            { Reject(KmhText.Get("KMH_PostAuction_BadStart", "Starting bid: positive whole number")); return; }
            if (!int.TryParse(T(_minIncrement), out int inc) || inc <= 0)
            { Reject(KmhText.Get("KMH_PostAuction_BadRaise", "Min raise: positive whole number")); return; }
            int buyout = 0;
            if (T(_buyout).Length > 0 && (!int.TryParse(T(_buyout), out buyout) || buyout < 0))
            { Reject(KmhText.Get("KMH_PostAuction_BadBuyout", "Buyout: 0 (none) or a positive whole number")); return; }
            if (buyout > 0 && buyout < start)
            { Reject(KmhText.Get("KMH_PostAuction_BuyoutBelowStart", "Buyout must be at least the starting bid")); return; }
            if (!int.TryParse(T(_hours), out int hours) || hours <= 0)
            { Reject(KmhText.Get("KMH_PostAuction_BadDuration", "Duration: positive whole number of hours")); return; }

            bool ok = string.IsNullOrEmpty(_item.Fingerprint)
                ? AuctionHandler.TryPost(_item.Key, "", 0, qty, start, inc, buyout, hours, _visibility)
                : AuctionHandler.TryPostPayload(_item.Fingerprint, qty, start, inc, buyout, hours, _visibility);
            if (ok) Close();
        }

        public override void PreOpen() { base.PreOpen(); _item.Watch(true); }

        public override void PostClose() { _item.Watch(false); base.PostClose(); }

        private static string T(string s) => (s ?? "").Trim();
        private static void Reject(string msg) => Notifications.KmhNotifications.Rejected(msg);
    }
}
