using System;
using System.Collections.Generic;
using KMHPatch.Features.LinkedAccounts;
using KMHPatch.Features.Treasury;
using KMHPatch.UI;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Mail
{
    // The server sets the sender from the session, clamps the text and re-checks the goods, so this only gathers and sends.
    public class Dialog_KMHCompose : Window_KMHBase
    {
        public override Vector2 InitialSize => KMHPatch.UI.DialogLayout.FitToScreen(560f, 610f);

        private string _to      = "";
        private string _subject = "";
        private string _body    = "";
        private string _attach  = "";
        private readonly Dictionary<string, int> _attachItems = new Dictionary<string, int>();   // compact defName -> qty
        private readonly Dictionary<string, int> _attachGear  = new Dictionary<string, int>();   // gear fingerprint -> qty
        private readonly Dictionary<string, string> _gearLabel = new Dictionary<string, string>(); // fingerprint -> display
        private Vector2 _itemScroll;
        private Vector2 _bodyScroll;

        private Dialog_KMHCompose(string to)
        {
            _to = to ?? "";
            doCloseX                = true;
            absorbInputAroundWindow = true;
            // Mail is multiline: Enter must insert a newline, not accept-and-close the window. Ctrl+Enter sends.
            closeOnAccept           = false;
            forcePause              = false;
            draggable               = true;
        }

        public static void Open(string to = "") => Find.WindowStack.Add(new Dialog_KMHCompose(to));

        protected override void DrawContents(Rect rect)
        {
            float y = DialogLayout.DrawTitle(rect, "New mail");
            DialogLayout.DrawSectionDivider(rect, ref y);

            const string silverLabel = "Attach silver", goodsLabel = "Attach goods";
            // Measured from the longest label: a fixed 90px column cuts both of these.
            float labelW = Mathf.Clamp(Mathf.Max(Text.CalcSize(silverLabel).x, Text.CalcSize(goodsLabel).x) + 10f,
                                       90f, Mathf.Max(90f, rect.width * 0.35f));

            DialogLayout.LabelTrunc(new Rect(0f, y + 4f, labelW, 22f), "To");
            string toLabel = string.IsNullOrEmpty(_to) ? "<color=#A9AFB9>(pick a player)</color>" : LinkedAccountsCache.Format(_to);
            if (Widgets.ButtonText(new Rect(labelW, y, rect.width - labelW, 26f), toLabel))
                UI.Dialog_KMHPlayerPicker.Recipient("Send mail to", u => _to = u);
            y += 32f;

            DialogLayout.LabelTrunc(new Rect(0f, y + 4f, labelW, 22f), "Subject");
            _subject = Widgets.TextField(new Rect(labelW, y, rect.width - labelW, 26f), _subject ?? "");
            y += 32f;

            DialogLayout.LabelTrunc(new Rect(0f, y + 4f, labelW, 22f), silverLabel);
            const float hintW = 150f;
            // Floored: below ~244px this subtraction goes negative and the field draws inside-out.
            float silverW = Mathf.Max(40f, rect.width - labelW - hintW - 4f);
            _attach = Widgets.TextField(new Rect(labelW, y, silverW, 26f), _attach ?? "");
            long have = PersonalSilver(), pendingSilver = TreasuryCache.PendingSilver();
            Color oc = GUI.color; GUI.color = DialogLayout.MutedColor;
            string pendingTail = pendingSilver > 0 ? KmhText.Get("KMH_Dash_Pending", "{0} pending", SilverFmt.Format(pendingSilver)) : "";
            DialogLayout.LabelTrunc(new Rect(rect.width - hintW, y + 4f, hintW, 22f),
                have > 0 ? $"you have {SilverFmt.Format(have)}" + (pendingTail.Length > 0 ? " · " + pendingTail : "") : pendingTail, TextAnchor.MiddleRight);
            GUI.color = oc;
            y += 32f;

            DialogLayout.LabelTrunc(new Rect(0f, y + 4f, labelW, 22f), goodsLabel);
            if (Widgets.ButtonText(new Rect(labelW, y, Mathf.Min(170f, Mathf.Max(0f, rect.width - labelW)), 26f), "Add item / gear")) OpenPicker();
            y += 30f;
            Rect itemBox = new Rect(0f, y, rect.width, 58f);
            Widgets.DrawMenuSection(itemBox);
            DrawAttached(itemBox);
            y += 62f;

            DialogLayout.LabelTrunc(new Rect(0f, y, rect.width, 20f), "Message");
            y += 22f;
            float bodyH = DialogLayout.BodyHeight(rect, y) - 4f;

            // RimWorld 1.6 has no scrollable TextArea, so this one sits in a hand-made scroll view.
            Rect editorRect = new Rect(0f, y, rect.width, bodyH);
            float lineH = Text.LineHeight;
            // Measured, not estimated per character: a narrow dialog wraps onto more lines than a guess reserves.
            float editW = Mathf.Max(1f, editorRect.width - DialogLayout.ScrollbarReserveWidth);
            float textH = Text.CalcHeight(string.IsNullOrEmpty(_body) ? " " : _body, editW);
            Rect viewRect = new Rect(0f, 0f, editW, Mathf.Max(textH + lineH * 2f, bodyH));
            Widgets.BeginScrollView(editorRect, ref _bodyScroll, viewRect);
            _body = Widgets.TextArea(viewRect, _body ?? "");
            Widgets.EndScrollView();

            // Anchored to opposite edges with the hint between, so they shrink rather than overlap on a narrow dialog.
            const float btnH = 32f;
            float btnW = Mathf.Clamp((rect.width - 16f) / 3f, 64f, 120f);
            float btnY = rect.height - btnH - 4f;
            if (IconButton.Draw(new Rect(0f, btnY, btnW, btnH), KMHTextures.Cancel, "Cancel")) Close();
            if (IconButton.Draw(new Rect(rect.width - btnW, btnY, btnW, btnH), KMHTextures.Post, "Send")) Submit();

            Color prev = GUI.color;
            GUI.color = DialogLayout.MutedColor;
            DialogLayout.LabelTrunc(new Rect(btnW + 8f, btnY + 7f, Mathf.Max(0f, rect.width - btnW * 2f - 16f), DialogLayout.TextRowH),
                "Ctrl+Enter to send", TextAnchor.MiddleCenter);
            GUI.color = prev;

            HandleCtrlEnter();
        }

        // Enter stays a newline, so a stray one can never close the composer and lose a half-written letter.
        private void HandleCtrlEnter()
        {
            if (Event.current.type != EventType.KeyDown) return;
            if (Event.current.keyCode != KeyCode.Return && Event.current.keyCode != KeyCode.KeypadEnter) return;
            if (!Event.current.control && !Event.current.command) return;

            Event.current.Use();
            Submit();
        }

        private void Submit()
        {
            if (string.IsNullOrEmpty(_to)) { Reject("Pick a recipient first"); return; }

            long attach = 0;
            string a = (_attach ?? "").Trim();
            if (a.Length > 0 && (!long.TryParse(a, out attach) || attach < 0)) { Reject("Attach silver: a whole number, or leave it blank"); return; }
            if (attach > PersonalSilver()) { Reject("You don't have that much silver in your treasury to attach"); return; }

            // The server refuses mail with neither, attachments or not; saying so here saves a round trip that fails.
            if (string.IsNullOrWhiteSpace(_body) && string.IsNullOrWhiteSpace(_subject))
            { Reject("Write a subject or a message - even mail that only carries silver or items needs one"); return; }

            if (MailHandler.TrySend(_to, _subject, _body, attach,
                    _attachItems.Count > 0 ? _attachItems : null, _attachGear.Count > 0 ? _attachGear : null)) Close();
        }

        private void DrawAttached(Rect box)
        {
            List<string> items = new List<string>(_attachItems.Keys);
            List<string> gear  = new List<string>(_attachGear.Keys);
            int count = items.Count + gear.Count;
            DialogLayout.ScrollList(box, ref _itemScroll, count, 22f, (i, row) =>
            {
                Rect inner = row.ContractedBy(3f);
                if (i < items.Count)
                {
                    string def = items[i];
                    if (Widgets.ButtonText(new Rect(inner.x, inner.y, 18f, 18f), "x"))
                    {
                        _attachItems.Remove(def);
                        return;
                    }
                    DialogLayout.LabelTrunc(new Rect(row.x + 24f, row.y, Mathf.Max(0f, row.width - 28f), DialogLayout.TextRowH),
                        $"{ItemLabels.ResolveLabel(def)}  <color=#A9AFB9>x{_attachItems[def]}</color>");
                }
                else
                {
                    string fp = gear[i - items.Count];
                    if (Widgets.ButtonText(new Rect(inner.x, inner.y, 18f, 18f), "x"))
                    {
                        _attachGear.Remove(fp);
                        _gearLabel.Remove(fp);
                        return;
                    }
                    string label = _gearLabel.TryGetValue(fp, out string l) ? l : "gear";
                    DialogLayout.LabelTrunc(new Rect(row.x + 24f, row.y, Mathf.Max(0f, row.width - 28f), DialogLayout.TextRowH),
                        $"<color=#B9D0FF>{label}</color>  <color=#A9AFB9>x{_attachGear[fp]}</color>");
                }
            }, "<color=#A9AFB9>(nothing attached)</color>");
        }

        private void OpenPicker()
        {
            Dictionary<string, int> haveItems = PersonalItems();
            List<KMHPatch.Items.KmhThingPayload> haveGear = PersonalPayloads();
            if (haveItems.Count == 0 && haveGear.Count == 0) { Reject("No items or gear in your personal treasury to attach"); return; }
            KmhItemPickerService.Open(
                title:           "Attach from your treasury",
                pickActionLabel: "Choose",
                source:          haveItems,
                onPick:          AddItem,
                refreshSource:   () => PersonalItems(),
                payloads:        haveGear,
                onPickPayload:   (pl, qty) => AddGear(pl, qty),
                refreshPayloads: () => PersonalPayloads(),
                closeOnPick:     true);
        }

        private void AddGear(KMHPatch.Items.KmhThingPayload pl, int qty)
        {
            if (pl == null || string.IsNullOrEmpty(pl.Fingerprint)) return;
            _attachGear.TryGetValue(pl.Fingerprint, out int already);
            if (qty <= 0 || qty > pl.StackCount) return;
            _attachGear[pl.Fingerprint] = already + qty;
            _gearLabel[pl.Fingerprint] = KmhItemRow.PayloadLabel(pl) + KmhItemRow.PayloadSuffix(pl);
        }

        private void AddItem(string key, int qty)
        {
            _attachItems.TryGetValue(key, out int already);
            if (qty > 0 && PersonalItems().TryGetValue(key, out int remaining) && qty <= remaining)
                _attachItems[key] = already + qty;
        }

        // A guild treasury never backs a mail attachment; the last vault fetched may be the guild's, so the personal one is read.
        private static long PersonalSilver() => Math.Max(0, TreasuryCache.Personal?.SilverBalance ?? 0);

        // Only offer unassigned units. Shared treasury rows must never be edited by a mail draft.
        private Dictionary<string, int> PersonalItems()
        {
            var remaining = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var items = TreasuryCache.Personal?.Items;
            if (items != null)
                foreach (var item in items)
                {
                    _attachItems.TryGetValue(item.Key, out int used);
                    if (item.Value > used) remaining[item.Key] = item.Value - used;
                }
            return remaining;
        }

        private List<KMHPatch.Items.KmhThingPayload> PersonalPayloads()
        {
            var remaining = new List<KMHPatch.Items.KmhThingPayload>();
            var rows = TreasuryCache.Personal?.ItemPayloads;
            if (rows != null)
                foreach (var p in rows)
                {
                    if (string.IsNullOrEmpty(p?.Fingerprint)) continue;
                    _attachGear.TryGetValue(p.Fingerprint, out int used);
                    if (p.StackCount > used) remaining.Add(used == 0 ? p : p.WithDisplayCount(p.StackCount - used));
                }
            return remaining;
        }

        private static void Reject(string msg) => Notifications.KmhNotifications.Rejected(msg);
    }
}
