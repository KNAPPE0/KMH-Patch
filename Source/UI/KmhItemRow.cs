using KMHPatch.Items;
using UnityEngine;
using Verse;

namespace KMHPatch.UI
{
    internal static class KmhItemRow
    {
        public const float IconSize = 22f;

        // Returns the decision so the caller's action button greys out for the same reason the row does.
        public static KmhItemDecision Draw(Rect row, string defName, int count, float rightReserve)
        {
            KmhItemDecision d = KmhItemDisplayService.DecisionFor(defName);

            Color prev = GUI.color;
            if (!d.Allowed) GUI.color = new Color(1f, 1f, 1f, 0.45f);

            ItemLabels.DrawIcon(new Rect(row.x + 6f, row.y + 4f, IconSize, IconSize), defName);

            string countText = count > 0 ? $"   <color=#A9AFB9>x{count}</color>" : "";
            Rect labelRect = new Rect(row.x + 6f + IconSize + 8f, row.y + 6f, row.width - rightReserve - IconSize - 24f, row.height - 12f);
            KmhItemFacts facts = KmhItemFactsText.ForPlainKey(defName);
            DialogLayout.LabelTrunc(labelRect, $"{ItemLabels.ResolveLabel(defName)}{KmhItemFactsText.Brief(defName, facts)}{countText}");
            GUI.color = prev;

            if (Mouse.IsOver(row)) TooltipHandler.TipRegion(row, KmhItemFactsText.JoinTip(KmhItemDisplayService.Tooltip(defName, d), KmhItemFactsText.Tip(defName, facts)));
            return d;
        }

        // No safety greyout: these are already-owned vault stacks and the server re-verifies every withdraw.
        public static void DrawPayload(Rect row, KmhThingPayload p, float rightReserve)
        {
            ItemLabels.DrawIcon(new Rect(row.x + 6f, row.y + 4f, IconSize, IconSize), p.DefName);
            Rect labelRect = new Rect(row.x + 6f + IconSize + 8f, row.y + 6f, row.width - rightReserve - IconSize - 24f, row.height - 12f);
            DialogLayout.LabelTrunc(labelRect, PayloadLine(p, KmhItemFactsText.Brief(p.DefName, p.Facts)));
            string tip = KmhItemFactsText.Tip(p.DefName, p.Facts);
            if (tip.Length > 0 && Mouse.IsOver(labelRect)) TooltipHandler.TipRegion(labelRect, tip);
        }

        // Keep the available amount in front of the details on narrow Treasury and picker rows.
        internal static string PayloadLine(KmhThingPayload p, string facts)
            => $"{PayloadLabel(p)}  <color=#A9AFB9>x{p.StackCount:N0}</color>{PayloadSuffix(p)}{facts}";

        // Written by the depositor's client and drawn as rich text, so made inert for every view.
        public static string PayloadLabel(KmhThingPayload p)
            => string.IsNullOrEmpty(p?.DisplayLabel) ? ItemLabels.ResolveLabel(p?.DefName ?? "") : KmhDisplayText.InertLine(p.DisplayLabel, 80);

        // The material is the depositor's text too, so it is resolved to a label (inert when no def has that name).
        public static string PayloadSuffix(KmhThingPayload p)
        {
            string s = "";
            void Add(string bit) => s = s.Length == 0 ? bit : s + ", " + bit;
            if (!string.IsNullOrEmpty(p.StuffDefName)) Add(ItemLabels.ResolveLabel(p.StuffDefName));
            if (p.Quality > 0) Add("q" + p.Quality);
            if (p.Facts?.HpMin >= 0 && p.Facts.HpMax > p.Facts.HpMin && p.MaxHitPoints > 0)
                Add($"{p.Facts.HpMin}-{p.Facts.HpMax}/{p.MaxHitPoints}hp");
            else if (p.HitPoints >= 0 && p.MaxHitPoints > 0 && p.HitPoints < p.MaxHitPoints) Add($"{p.HitPoints}/{p.MaxHitPoints}hp");
            if (p.Tainted) Add("tainted");
            if (p.Legacy) Add("legacy");
            else if (string.Equals(p.Fidelity, KmhThingPayload.FidelityMetadata, System.StringComparison.OrdinalIgnoreCase)) Add("partial");
            return s.Length > 0 ? " <color=#A9AFB9>(" + s + ")</color>" : "";
        }
    }
}
