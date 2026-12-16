using System;
using System.Collections.Generic;
using KMHPatch.Items;
using UnityEngine;
using Verse;

namespace KMHPatch.UI
{
    internal static class KmhStackQuantity
    {
        // Match a saved stack by identity, never by the visible label or position in a refreshed list.
        internal static KmhThingPayload CurrentStack(IList<KmhThingPayload> rows, KmhThingPayload expected)
        {
            if (rows == null || string.IsNullOrEmpty(expected?.Fingerprint)) return null;
            foreach (var live in rows)
                if (live != null && live.Fingerprint == expected.Fingerprint && live.DefName == expected.DefName
                    && live.StuffDefName == expected.StuffDefName && live.Quality == expected.Quality
                    && (live.Facts?.QtyStep ?? 1) == (expected.Facts?.QtyStep ?? 1))
                    return live;
            return null;
        }

        // All arithmetic is integral except the thumb position. Even a large balance keeps
        // the exact typed value until the player moves a control.
        internal static bool Allowed(int value, int available, int step)
            => value > 0 && value <= available && step > 0 && value % step == 0;

        // What one request may take: the row, bounded by a server's per-request limit (0 = none stated).
        internal static int Pickable(int available, int limit) => limit > 0 ? Math.Min(Math.Max(0, available), limit) : Math.Max(0, available);

        internal static int Adjust(int value, int available, int step, int direction, int multiplier)
        {
            if (step <= 0 || available < step) return 0;
            long index = Math.Max(0, value) / step;
            if (direction < 0 && value % step != 0) index++;
            index += (long)direction * Math.Max(1, multiplier);
            return (int)(Math.Max(1L, Math.Min(available / step, index)) * step);
        }

        internal static int FromThumb(float fraction, int available, int step)
        {
            if (step <= 0 || available < step) return 0;
            int slots = available / step;
            double at = Math.Max(0d, Math.Min(1d, fraction));
            return (1 + (int)Math.Round(at * (slots - 1), MidpointRounding.AwayFromZero)) * step;
        }
    }

    // General prompts have an informational hint. A stack selection has an actual available count.
    public class Dialog_KMHAmountInput : Window_KMHBase
    {
        public override Vector2 InitialSize => _available == null ? DialogLayout.FitToScreen(380f, 180f)
            : DialogLayout.FitToScreen(490f, string.IsNullOrEmpty(_notice) ? 302f : 354f);

        private readonly string       _title;
        private readonly string       _confirmLabel;
        private readonly string       _unitLabel;
        private readonly int          _maxHint;
        private readonly Action<int>  _onConfirm;

        private string _input = "";
        private Func<int> _available;
        private Func<int, bool> _submit;
        private Func<int, string> _preview;
        private string _notice;
        private int _step;
        private int _limit;
        private bool _submitted;

        internal static Dialog_KMHAmountInput ForStack(string title, string action, Func<int> available,
            Func<int, bool> submit, int step = 1, Func<int, string> preview = null, string notice = null, int limit = 0)
        {
            step = Math.Max(1, step);
            return new Dialog_KMHAmountInput(title, action, "", 0, null, step.ToString())
            {
                _available = available, _submit = submit, _preview = preview, _notice = notice, _step = step, _limit = Math.Max(0, limit)
            };
        }

        public Dialog_KMHAmountInput(
            string title,
            string confirmLabel,
            string unitLabel,
            int    maxHint,
            Action<int> onConfirm,
            string initial = "")
        {
            _title        = title;
            _confirmLabel = confirmLabel;
            _unitLabel    = unitLabel ?? "";
            _maxHint      = maxHint;
            _onConfirm    = onConfirm;
            _input        = initial ?? "";

            doCloseX                = true;
            absorbInputAroundWindow = true;
            forcePause              = false;
            draggable               = false;
        }

        protected override void DrawContents(Rect rect)
        {
            // Wraps to a second line: cut to one, "Buy … from <seller>" lost the seller.
            Text.Font = GameFont.Medium;
            float titleH = Text.CalcHeight(_title ?? "", rect.width);
            if (titleH <= Text.LineHeight * 2f + 2f) Widgets.Label(new Rect(0f, 0f, rect.width, titleH), _title);
            else { titleH = Text.LineHeight; DialogLayout.LabelTrunc(new Rect(0f, 0f, rect.width, titleH), _title); }
            Text.Font = GameFont.Small;
            float y = Mathf.Max(28f, titleH) + 4f;

            if (_available != null)
            {
                DrawStack(rect, y);
                return;
            }
            string hint = HintFor(_maxHint, _unitLabel);
            if (hint.Length > 0)
            {
                Color old = GUI.color;
                GUI.color = DialogLayout.MutedColor;
                y += DialogLayout.LabelWrapped(0f, y, rect.width, hint) + 4f;
                GUI.color = old;
            }

            Rect inputRect = new Rect(0f, y, rect.width, 28f);
            _input = Widgets.TextField(inputRect, _input ?? "");

            const float btnW = 110f;
            const float btnH = 30f;
            GrowToFit(inputRect.yMax + 8f + btnH + 4f, rect.height);
            float btnY = rect.height - btnH - 4f;

            if (Widgets.ButtonText(new Rect(0f, btnY, btnW, btnH), KmhText.Get("KMH_Common_Cancel", "Cancel")))
            {
                Close();
            }
            if (Widgets.ButtonText(new Rect(rect.width - btnW, btnY, btnW, btnH), _confirmLabel))
            {
                Confirm();
            }
        }

        private void SelectAmount(int value)
        {
            _input = value.ToString();
            GUI.FocusControl(null);
        }

        private void DrawStack(Rect rect, float y)
        {
            int stock = Math.Max(0, _available());
            int pickable = KmhStackQuantity.Pickable(stock, _limit);
            int max = pickable / _step * _step;
            bool active = max >= _step && !_submitted;
            // "Available" stays the row's true count; the server's limit is said separately, and is the reason when it blocks.
            bool limitBlocks = !active && !_submitted && stock >= _step && _limit > 0;
            string available = active ? KmhText.Get("KMH_Amount_Available", "Available: {0}", stock.ToString("N0"))
                : limitBlocks ? KmhText.Get("KMH_Amount_LimitBelowLot", "This server allows at most {0} per withdrawal, less than one lot of {1}.",
                    _limit.ToString("N0"), _step.ToString("N0"))
                : KmhText.Get("KMH_Trade_Unavailable", "This stack is no longer available.");
            if (active && _step > 1) available += "   ·   " + KmhText.Get("KMH_Trade_Increments", "Whole stacks of {0} only", _step);
            if (active && pickable < stock) available += "   ·   " + KmhText.Get("KMH_Amount_PerRequest", "At most {0} per withdrawal", _limit.ToString("N0"));
            if (limitBlocks) y += DialogLayout.LabelWrapped(0f, y, rect.width, available) + 4f;
            else { DialogLayout.LabelTrunc(new Rect(0f, y, rect.width, 24f), available); y += 28f; }

            float w = Mathf.Min(48f, rect.width * 0.15f);
            float x = rect.width - w;
            float inset = 2 * (w + 4f);
            _input = Widgets.TextField(new Rect(inset, y, rect.width - 2 * inset, 30f), _input);
            int.TryParse(_input, out int value);
            if (Widgets.ButtonText(new Rect(0, y, w, 30f), "<<", active: active) && active) SelectAmount(_step);
            if (Widgets.ButtonText(new Rect(w + 4, y, w, 30f), "<", active: active) && active)
                SelectAmount(KmhStackQuantity.Adjust(value, max, _step, -1, GenUI.CurrentAdjustmentMultiplier()));
            if (Widgets.ButtonText(new Rect(x - w - 4, y, w, 30f), ">", active: active) && active)
                SelectAmount(KmhStackQuantity.Adjust(value, max, _step, 1, GenUI.CurrentAdjustmentMultiplier()));
            if (Widgets.ButtonText(new Rect(x, y, w, 30f), ">>", active: active) && active) SelectAmount(max);
            y += 34f;

            if (max > _step)
            {
                Rect track = new Rect(3, y, rect.width - 6f, 28f);
                float from = (float)Math.Max(0d, Math.Min(1d, ((double)value - _step) / (max - _step)));
                float to = Widgets.HorizontalSlider(track, from, 0f, 1f, middleAlignment: true);
                if (to != from) SelectAmount(KmhStackQuantity.FromThumb(to, max, _step));
                y += 32f;
            }

            bool valid = active && int.TryParse(_input, out value) && KmhStackQuantity.Allowed(value, pickable, _step);
            string summary = !active ? "" : !valid ? KmhText.Get("KMH_Trade_Invalid", "Choose an available whole quantity.")
                : _preview != null ? _preview(value) : KmhText.Get("KMH_Trade_Selected", "Selected {0} of {1}", value.ToString("N0"), stock.ToString("N0"));
            if (summary.Length > 0) y += DialogLayout.LabelWrapped(0, y, rect.width, summary) + 4f;
            // A hover tooltip on the thumb covers the live price and stock warning during a drag.
            if (valid && max > _step)
            {
                Color old = GUI.color;
                GUI.color = DialogLayout.MutedColor;
                y += DialogLayout.LabelWrapped(0, y, rect.width, KmhText.Get("KMH_Trade_Drag",
                    "Drag to choose a quantity. Use the arrows or type an exact amount.")) + 4f;
                GUI.color = old;
            }
            if (!string.IsNullOrEmpty(_notice)) y += DialogLayout.LabelWrapped(0, y, rect.width, _notice) + 4f;
            GrowToFit(y + 42, rect.height);
            float btnY = Math.Max(y + 4, rect.height - 36f);
            float btnW = Mathf.Min(160, rect.width / 2 - 4);
            if (Widgets.ButtonText(new Rect(0, btnY, btnW, 32), KmhText.Get("KMH_Common_Cancel", "Cancel"))) { Close(); return; }
            Color previous = GUI.color;
            if (!valid) GUI.color = DialogLayout.MutedColor;
            bool confirm = Widgets.ButtonText(new Rect(rect.width - btnW, btnY, btnW, 32), _confirmLabel, active: valid);
            GUI.color = previous;
            if (confirm && valid) Confirm();
        }

        // The unit says what to type ("silver (min 500)"), so it shows with or without a known maximum.
        internal static string HintFor(int maxHint, string unitLabel)
        {
            string unit = (unitLabel ?? "").Trim();
            if (maxHint > 0) return unit.Length == 0 ? KmhText.Get("KMH_Amount_Available", "Available: {0}", maxHint)
                                                     : KmhText.Get("KMH_Amount_AvailableUnit", "Available: {0} {1}", maxHint, unit);
            return unit.Length == 0 ? "" : KmhText.Get("KMH_Amount_In", "Amount in {0}", unit);
        }

        // Grown, never shrunk, so a wrapped title or hint cannot push the field under the buttons and the size settles.
        private void GrowToFit(float need, float have)
        {
            if (need <= have + 1f) return;
            float grow = Mathf.Min(need - have, Mathf.Max(0f, Verse.UI.screenHeight - windowRect.height - 8f));
            if (grow <= 0f) return;
            windowRect.height += grow;
            windowRect.y = Mathf.Clamp(windowRect.y - grow / 2f, 0f, Mathf.Max(0f, Verse.UI.screenHeight - windowRect.height));
        }

        protected override bool OnAccept() { Confirm(); return true; }

        private void Confirm()
        {
            if (_submitted) return;
            if (!int.TryParse((_input ?? "").Trim(), out int amount) || amount <= 0)
            {
                Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_Amount_BadNumber", "Enter a positive whole number"));
                return;
            }
            if (_available != null)
            {
                if (!KmhStackQuantity.Allowed(amount, KmhStackQuantity.Pickable(_available(), _limit), _step))
                {
                    Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_Trade_Invalid", "Choose an available whole quantity."));
                    return;
                }
                _submitted = true;
                if (_submit(amount)) Close();
                else _submitted = false;
                return;
            }
            try   { _onConfirm?.Invoke(amount); }
            catch { /* handler-side already logs through KmhLog */ }
            Close();
        }
    }
}
