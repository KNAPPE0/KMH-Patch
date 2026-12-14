using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using KMHPatch.Items;
using RimWorld;
using Verse;

namespace KMHPatch.UI
{
    // Ingredients and freshness of stored or listed goods, the same way in every economy window: a short grey line after
    // the name ("rice, corn · 4.5d"), the full detail in the row's tooltip, and the ingredient names for the search fields.
    internal static class KmhItemFactsText
    {
        private const int BriefIngredients = 3;

        private sealed class Text { public string Lang, Brief, Tip, Search; }

        // Per facts instance, which lives as long as the snapshot that carried it; a language change rebuilds the texts.
        private static readonly ConditionalWeakTable<KmhItemFacts, Text> Cache = new ConditionalWeakTable<KmhItemFacts, Text>();

        // Goods kept without a saved state (v1.4.0 entries, rewards) are made new on delivery: fresh, no ingredient list.
        private static readonly Dictionary<string, KmhItemFacts> MadeFresh = new Dictionary<string, KmhItemFacts>(StringComparer.Ordinal);

        public static KmhItemFacts ForPlainKey(string defName)
        {
            if (string.IsNullOrEmpty(defName) || defName.IndexOf(ItemKeys.Sep) >= 0) return null;
            lock (MadeFresh)
            {
                if (MadeFresh.TryGetValue(defName, out KmhItemFacts f)) return f;
                ThingDef def = DefOf(defName);
                f = def?.GetCompProperties<CompProperties_Rottable>() != null ? new KmhItemFacts { RotMin = 0, RotMax = 0 } : null;
                if (def != null) MadeFresh[defName] = f;
                return f;
            }
        }

        // A listing posted from stored stacks carries the server's facts; a plain-key listing is made new on delivery.
        public static KmhItemFacts ForListing(string defName, string stateFingerprint, KmhItemFacts serverFacts)
            => serverFacts ?? (string.IsNullOrEmpty(stateFingerprint) ? ForPlainKey(defName) : null);

        // " · rice, corn · 4.5d" in grey, or "" when there is nothing to tell.
        public static string Brief(string defName, KmhItemFacts f)
        {
            string b = Get(defName, f)?.Brief;
            return string.IsNullOrEmpty(b) ? "" : "  <color=#A9AFB9>· " + b + "</color>";
        }

        public static string Tip(string defName, KmhItemFacts f) => Get(defName, f)?.Tip ?? "";

        public static string Search(string defName, KmhItemFacts f) => Get(defName, f)?.Search ?? "";

        // "a\n\nb" when both are there.
        public static string JoinTip(string first, string second)
            => string.IsNullOrEmpty(second) ? first ?? "" : string.IsNullOrEmpty(first) ? second : first + "\n\n" + second;

        private static Text Get(string defName, KmhItemFacts f)
        {
            if (f == null) return null;
            string lang = LanguageDatabase.activeLanguage?.folderName ?? "";
            if (Cache.TryGetValue(f, out Text t) && t.Lang == lang) return t;
            t = Build(DefOf(defName), f, lang);
            Cache.Remove(f);
            Cache.Add(f, t);
            return t;
        }

        private static Text Build(ThingDef def, KmhItemFacts f, string lang)
        {
            var brief = new List<string>();
            var tip = new List<string>();
            List<string> ing = f.Ingredients ?? new List<string>();
            List<string> labels = ing.Select(ItemLabels.ResolveLabel).ToList();
            if (labels.Count > 0)
            {
                string shown = string.Join(", ", labels.Take(BriefIngredients));
                if (labels.Count > BriefIngredients) shown += " +" + (labels.Count - BriefIngredients);
                brief.Add(shown);
                tip.Add("Ingredients".Translate() + ": " + string.Join(", ", labels));
            }

            CompProperties_Rottable rot = def?.GetCompProperties<CompProperties_Rottable>();
            if (rot != null && f.RotMin >= 0)
            {
                long most = rot.TicksToRotStart - f.RotMin, least = rot.TicksToRotStart - Math.Max(f.RotMin, f.RotMax);
                if (most <= 0)
                {
                    brief.Add("RotStateRotting".Translate());
                    tip.Add("RotStateRotting".Translate());
                }
                else if (least == most)
                {
                    brief.Add(KmhText.Get("KMH_Item_SpoilsBrief", "spoils in {0}", Short(least)));
                    tip.Add("NotRefrigerated".Translate(Long(least)));
                }
                else
                {
                    brief.Add(KmhText.Get("KMH_Item_SpoilsBrief", "spoils in {0}",
                                          (least <= 0 ? "RotStateRotting".Translate().ToString() : Short(least)) + "-" + Short(most)));
                    tip.Add(KmhText.Get("KMH_Item_FreshnessMixed", "Mixed freshness: some spoil in {0}, some in {1} unrefrigerated.",
                                        least <= 0 ? "RotStateRotting".Translate().ToString() : Long(least), Long(most)));
                }
                tip.Add("<color=#A9AFB9>" + KmhText.Get("KMH_Item_FreshnessKept", "Kept as it is while stored; it starts to spoil once taken out.") + "</color>");
            }

            if (brief.Count == 0) return new Text { Lang = lang, Brief = "", Tip = "", Search = "" };
            return new Text
            {
                Lang = lang,
                Brief = string.Join(" · ", brief),
                Tip = string.Join("\n", tip),
                Search = string.Join("\n", ing.Concat(labels)).ToLowerInvariant(),
            };
        }

        private static string Short(long ticks) => ((int)Math.Min(int.MaxValue, ticks)).ToStringTicksToPeriod(false, true, true, false, true);

        private static string Long(long ticks) => ((int)Math.Min(int.MaxValue, ticks)).ToStringTicksToPeriod(false, false, true, false, false);

        private static ThingDef DefOf(string defName)
        {
            if (string.IsNullOrEmpty(defName)) return null;
            try { return DefDatabase<ThingDef>.GetNamedSilentFail(defName); }
            catch { return null; }
        }
    }
}
