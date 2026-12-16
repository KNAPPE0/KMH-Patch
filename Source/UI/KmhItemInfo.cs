using System;
using System.Collections.Generic;
using KMHPatch.Features.Marketplace;
using KMHPatch.Features.Marketplace.Dto;
using KMHPatch.Items;
using RimWorld;
using UnityEngine;
using Verse;

namespace KMHPatch.UI
{
    // Works without a live Thing, because a server-side item exists here only as a def plus payload metadata.
    internal static class KmhItemInfo
    {
        public const float Size = 24f;

        // The native stats renderer reads scenario factors when the card repaints.
        // At the main menu there is no scenario, but the stored details still work.
        private static bool CanShowBaseStats => Current.ProgramState == ProgramState.Playing
            && Current.Game != null && Find.Scenario != null;

        public static void ButtonForKey(float x, float y, string key)
        {
            ItemKeys.Split(key, out string defName, out string stuffName, out _, out string inner);
            ButtonForDef(x, y, string.IsNullOrEmpty(inner) ? defName : inner, stuffName);
        }

        public static void ButtonForDef(float x, float y, string defName, string stuffName = null)
        {
            if (string.IsNullOrEmpty(defName)) return;
            if (!CanShowBaseStats)
            {
                if (Inspect(x, y)) Find.WindowStack.Add(new ItemDetails(defName, -1, null, null, baseStuff: stuffName));
                return;
            }
            ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
            if (def == null) return;
            ThingDef stuff = string.IsNullOrEmpty(stuffName) ? null : DefDatabase<ThingDef>.GetNamedSilentFail(stuffName);
            try { Widgets.InfoCardButton(x, y, def, stuff); }
            catch { /* a modded def with broken stats must not break the row */ }
        }

        // A click opens the snapshot. Only a separate action can open its quantity selector.
        private static bool Inspect(float x, float y)
            => Widgets.ButtonImage(new Rect(x, y, Size, Size), TexButton.Info, GUI.color, true,
                                   KmhText.Get("KMH_Item_ViewInfo", "Item details"));

        public static void ButtonForKey(float x, float y, string key, int available,
                                        string actionLabel = null, Action onAction = null)
        {
            if (!string.IsNullOrEmpty(key) && Inspect(x, y))
                Find.WindowStack.Add(new ItemDetails(key, available, actionLabel, onAction));
        }

        public static void ButtonForPayload(float x, float y, KmhThingPayload p,
                                            string actionLabel = null, Action onAction = null)
        {
            if (p != null && Inspect(x, y))
                Find.WindowStack.Add(new ItemDetails(p.DefName, p.StackCount, actionLabel, onAction, payload: p));
        }

        public static void ButtonForListing(float x, float y, MarketplaceListing listing,
                                            string actionLabel = null, Action onAction = null)
        {
            if (listing != null && Inspect(x, y))
                Find.WindowStack.Add(new ItemDetails(listing.ItemDefName, listing.RemainingQty, actionLabel, onAction, listing: listing));
        }

        internal static string StateDetails(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            // Parsed before shortening: a long label would otherwise cut off the closing bracket and lose the details.
            string note = KmhDisplayText.InertLine(raw, 400);
            // A legacy note might describe only the first stack in a combined listing.
            int prefix = note.IndexOf("x ", StringComparison.Ordinal);
            if (prefix <= 0 || !int.TryParse(note.Substring(0, prefix), out _)) return KmhDisplayText.InertLine(note, 96);
            int details = note.LastIndexOf('(');
            return details > prefix && note.EndsWith(")", StringComparison.Ordinal)
                ? KmhDisplayText.InertLine(note.Substring(details + 1, note.Length - details - 2), 96) : "";
        }

        // This window uses the local def and server-supplied facts. It never creates a
        // Thing from remote data, and does not invent a pristine copy for the stats card.
        private sealed class ItemDetails : Window_KMHBase
        {
            public override Vector2 InitialSize => DialogLayout.FitToScreen(510f, 426f);
            private readonly string _name, _title, _available, _notes, _actionLabel;
            private readonly ThingDef _def, _stuff;
            private readonly Action _onAction;
            private readonly MarketplaceListing _listing;
            private readonly int _quantity;
            private readonly List<(string Label, string Value)> _rows = new List<(string, string)>();
            private Vector2 _scroll;

            internal ItemDetails(string key, int quantity, string actionLabel, Action onAction,
                                 KmhThingPayload payload = null, MarketplaceListing listing = null, string baseStuff = null)
            {
                doCloseX = true;
                absorbInputAroundWindow = true;
                forcePause = false;
                draggable = true;
                _listing = listing;
                _quantity = quantity;
                _actionLabel = actionLabel;

                ItemKeys.Split(key, out string defName, out string stuff, out int quality, out string inner);
                _name = string.IsNullOrEmpty(inner) ? defName : inner;
                string material = payload?.StuffDefName ?? listing?.StuffDefName ?? baseStuff;
                if (!string.IsNullOrEmpty(material)) stuff = material;
                int grade = payload?.Quality ?? listing?.QualityIndex ?? 0;
                if (grade > 0) quality = grade;
                _def = ColonyGoods.Def(_name);
                _stuff = ColonyGoods.Def(stuff);
                _title = ItemLabels.ResolveLabel(_name).CapitalizeFirst();
                _available = quantity < 0 ? "" : KmhText.Get("KMH_Amount_Available", "Available: {0}", quantity.ToString("N0"));
                string missing = KmhItemDisplayService.MissingHere(defName, stuff, inner);
                // The row decides whether its action is allowed; a second rule here hid a Buy the row offered.
                if (quantity > 0 && !string.IsNullOrEmpty(actionLabel)) _onAction = onAction;

                if (listing != null)
                {
                    _rows.Add((KmhText.Get("KMH_Market_ColSeller", "Seller"), KmhDisplayText.InertLine(listing.SellerUsername, 80)));
                    _rows.Add((KmhText.Get("KMH_Market_ColUnit", "Unit"),
                        KmhText.Get("KMH_Item_UnitPrice", "{0} silver each", listing.UnitPriceDisplay.ToString("0.###"))));
                }
                if (!string.IsNullOrWhiteSpace(payload?.DisplayLabel)
                    && !string.Equals(_title, payload.DisplayLabel, StringComparison.OrdinalIgnoreCase))
                    _rows.Add((KmhText.Get("KMH_Item_Name", "Saved name"), KmhDisplayText.InertLine(payload.DisplayLabel, 96)));
                if (!string.IsNullOrEmpty(stuff))
                    _rows.Add((KmhText.Get("KMH_Item_Material", "Material"), ItemLabels.ResolveLabel(stuff)));
                if (quality >= 1 && quality <= 7)
                    _rows.Add((KmhText.Get("KMH_Item_Quality", "Quality"), ((QualityCategory)(quality - 1)).GetLabel().CapitalizeFirst()));
                if (_def?.stackLimit > 1)
                    _rows.Add((KmhText.Get("KMH_Item_StackLimit", "Map stack limit"), _def.stackLimit.ToString("N0")));

                KmhItemFacts facts = listing != null
                    ? KmhItemFactsText.ForListing(_name, listing.StateFingerprint, listing.ItemFacts)
                    : payload != null ? payload.Facts : KmhItemFactsText.ForPlainKey(key);
                if (facts == null && payload?.RotProgressTicks >= 0)
                    facts = new KmhItemFacts { RotMin = payload.RotProgressTicks, RotMax = payload.RotProgressTicks };
                string condition = Condition(payload, listing, facts);
                if (!string.IsNullOrEmpty(condition))
                    _rows.Add((KmhText.Get("KMH_Item_Condition", "Condition"), condition));

                var notes = new List<string>();
                if (missing != null) notes.Add("<color=#ffba92>" + missing + "</color>");
                int step = listing?.QtyStep ?? facts?.QtyStep ?? 1;
                if (step > 1)
                    notes.Add(KmhText.Get("KMH_Trade_Increments", "Whole stacks of {0} only", step.ToString("N0")));
                if (payload?.Legacy == true || payload?.Fidelity == KmhThingPayload.FidelityLegacy
                    || payload?.Fidelity == KmhThingPayload.FidelityMetadata)
                    notes.Add(KmhText.Get("KMH_Item_Partial", "Some original details were unavailable when this item was stored."));
                string tip = KmhItemFactsText.Tip(_name, facts);
                if (!string.IsNullOrEmpty(tip)) notes.Add(tip);
                if (!string.IsNullOrWhiteSpace(_def?.description)) notes.Add(_def.description);
                _notes = string.Join("\n\n", notes);
            }

            private static string Condition(KmhThingPayload p, MarketplaceListing listing, KmhItemFacts facts)
            {
                int value = p?.HitPoints ?? listing?.ConditionHp ?? -1;
                int scale = p?.MaxHitPoints ?? listing?.ConditionMaxHp ?? -1;
                string hp = "";
                bool hasRange = facts?.HpMin >= 0 && facts.HpMax > facts.HpMin;
                if (hasRange) hp = $"{facts.HpMin}-{facts.HpMax}";
                else if (facts?.HpMin >= 0 && facts.HpMax == facts.HpMin) hp = facts.HpMin.ToString();
                else if (value >= 0) hp = value.ToString();
                if (hp.Length > 0) hp = scale > 0 ? KmhText.Get("KMH_ItemInfo_HpOf", "{0}/{1} HP", hp, scale) : KmhText.Get("KMH_ItemInfo_Hp", "{0} HP", hp);
                if (p?.Tainted == true)
                    hp += (hp.Length > 0 ? ", " : "") + KmhText.Get("KMH_Want_Tainted", "tainted");
                if (listing == null || string.IsNullOrWhiteSpace(listing.StateNote)) return hp;
                string note = StateDetails(listing.StateNote);
                if (hp.Length == 0) return note;
                foreach (string field in note.Split(','))
                {
                    string s = field.Trim();
                    if (s.Length != 0 && !s.EndsWith("hp", StringComparison.OrdinalIgnoreCase)
                        && !(hasRange && s.Equals("mixed condition", StringComparison.OrdinalIgnoreCase))) hp += ", " + s;
                }
                return hp;
            }

            protected override void DrawContents(Rect rect)
            {
                Text.Font = GameFont.Medium;
                ItemLabels.DrawIcon(new Rect(2f, 3f, 48f, 48f), _name);
                DialogLayout.LabelTrunc(new Rect(62f, 0f, rect.width - 88f, 30f), _title);
                Text.Font = GameFont.Small;
                DialogLayout.LabelTrunc(new Rect(62f, 31f, rect.width - 66f, 26f), "<color=#b9dfff>" + _available + "</color>");
                Widgets.DrawLineHorizontal(0f, 60f, rect.width);

                Rect body = new Rect(0f, 68f, rect.width, DialogLayout.BodyHeight(rect, 68f));
                float width = body.width - DialogLayout.ScrollbarReserveWidth - 4f;
                float rowH = DialogLayout.TextRowH + 8f;
                float contentH = _rows.Count * rowH + 12f + Text.CalcHeight(_notes, width - 16f);
                Widgets.BeginScrollView(body, ref _scroll, new Rect(0f, 0f, width, Mathf.Max(body.height, contentH)));
                try
                {
                    float y = 0f, split = width * 0.38f;
                    foreach (var row in _rows)
                    {
                        Widgets.DrawAltRect(new Rect(0f, y, width, rowH - 2f));
                        DialogLayout.LabelTrunc(new Rect(8f, y, split - 12f, rowH - 2f),
                            "<color=#a9afb9>" + row.Label + "</color>", TextAnchor.MiddleLeft);
                        DialogLayout.LabelTrunc(new Rect(split, y, width - split - 8f, rowH - 2f), row.Value, TextAnchor.MiddleRight);
                        y += rowH;
                    }
                    DialogLayout.LabelWrapped(8f, y + 8f, width - 16f, _notes);
                }
                finally { Widgets.EndScrollView(); }

                float w = (rect.width - 16f) / 3f, bottom = rect.height - 34f;
                if (_def != null && CanShowBaseStats && Widgets.ButtonText(new Rect(0f, bottom, w, 32f), KmhText.Get("KMH_Item_Stats", "Base stats")))
                    Find.WindowStack.Add(new Dialog_InfoCard(_def, _stuff, null));
                if (Widgets.ButtonText(new Rect(_onAction == null ? rect.width - w : w + 8f, bottom, w, 32f),
                    KmhText.Get("KMH_Common_Close", "Close"))) { Close(); return; }
                if (_onAction == null || !Widgets.ButtonText(new Rect(rect.width - w, bottom, w, 32f), _actionLabel)) return;
                Close();
                if (_listing != null && MarketplaceHandler.CurrentOffer(_listing)?.RemainingQty != _quantity)
                {
                    Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_Item_NotCurrent", "This listing changed. Reopen it to see the current offer."));
                    return;
                }
                _onAction();
            }
        }
    }
}
