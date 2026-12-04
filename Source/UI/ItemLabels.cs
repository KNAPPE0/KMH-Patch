using System.Collections.Generic;
using KMHPatch.Items;
using RimWorld;
using UnityEngine;
using Verse;

namespace KMHPatch.UI
{
    internal static class ItemLabels
    {
        private static readonly Dictionary<string, string> Cache
            = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);

        internal static int CachedCountForTest => Cache.Count;

        public static string ResolveLabel(string defName)
        {
            if (string.IsNullOrEmpty(defName)) return "?";

            if (defName.IndexOf(ItemKeys.Sep) >= 0) return ItemKeys.LabelForKey(defName);

            if (Cache.TryGetValue(defName, out string cached)) return cached;

            string resolved = ResolveUncached(defName);
            // A name no def has is another player's text: drawn inert and never kept, or each new one grew the cache.
            if (resolved == null) return KmhDisplayText.Inert(defName, 64);
            // Lock-free cache write; races only repeat the same lookup, not bad data.
            Cache[defName] = resolved;
            return resolved;
        }

        public static string ResolveStuffedLabel(string itemDefName, string stuffDefName)
        {
            if (string.IsNullOrEmpty(stuffDefName)) return ResolveLabel(itemDefName);
            return $"{ResolveLabel(stuffDefName)} {ResolveLabel(itemDefName)}";
        }

        private static string ResolveUncached(string defName)
        {
            try
            {
                ThingDef td = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                if (td != null) return string.IsNullOrEmpty(td.label) ? defName : td.label;
            }
            catch
            {
                // DefDatabase can fail before game load finishes; the caller shows the name inert and retries later.
            }
            return null;
        }

        // A failed icon falls back to its category, never the red-X BadTex; an unsafe def draws nothing at all.
        public static void DrawIcon(Rect rect, string key)
        {
            ThingDef td = DefOf(key);
            Texture2D icon = td == null ? null : KmhItemSafety.SafeIcon(td);
            if (icon == null || icon == BaseContent.BadTex) return;
            Color prev = GUI.color;
            Color tint = td.uiIconColor;
            GUI.color  = tint == default ? Color.white : tint;
            Widgets.DrawTextureFitted(rect, icon, 1f);
            GUI.color  = prev;
        }

        private static ThingDef DefOf(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            ItemKeys.Split(key, out string defName, out _, out _);
            try { return DefDatabase<ThingDef>.GetNamedSilentFail(defName); } catch { return null; }
        }
    }
}
