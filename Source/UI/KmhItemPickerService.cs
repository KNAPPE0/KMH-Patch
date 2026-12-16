using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace KMHPatch.UI
{
    internal static class KmhItemPickerService
    {
        // DefDatabase is stable after load, so one scan serves every picker.
        private static Dictionary<string, int> _pickable;

        // -1 = unlimited (no count shown). No market-value filter: placeholder defs report 0, and the server validates anyway.
        public static Dictionary<string, int> AllPickableItems()
        {
            if (_pickable != null) return _pickable;
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (ThingDef td in DefDatabase<ThingDef>.AllDefsListForReading)
                    // The shared safety gate keeps minified wrappers, corpses, pawns and non-items out of every picker.
                    if (!string.IsNullOrEmpty(td?.defName) && !td.destroyOnDrop && td.tradeability != Tradeability.None
                        && Items.KmhItemSafety.IsSafeDef(td, out _))
                        result[td.defName] = -1;
            }
            catch
            {
                // DefDatabase can fail before game load, so return partial picker data instead of crashing.
            }
            return _pickable = result;
        }

        // Re-filtered even though callers filter too, so a source built elsewhere cannot smuggle a blocked def in.
        public static Dictionary<string, int> SafeSource(Dictionary<string, int> source)
        {
            Dictionary<string, int> outp = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (source == null) return outp;
            foreach (KeyValuePair<string, int> kv in source)
                if (KmhItemDisplayService.IsAllowed(kv.Key)) outp[kv.Key] = kv.Value;
            return outp;
        }

        // Payload stacks ride unfiltered: already-owned stock, and the server re-verifies every withdraw.
        public static void Open(string title, string pickActionLabel, Dictionary<string, int> source,
                                Action<string, int> onPick, Func<Dictionary<string, int>> refreshSource = null,
                                IList<Items.KmhThingPayload> payloads = null,
                                Action<Items.KmhThingPayload, int> onPickPayload = null,
                                Func<IList<Items.KmhThingPayload>> refreshPayloads = null,
                                bool closeOnPick = false, bool intoThisGame = false, Func<int> requestLimit = null)
        {
            // A withdraw keeps owned rows this game cannot load, greyed with the reason, rather than hiding them.
            Func<Dictionary<string, int>, Dictionary<string, int>> filter = intoThisGame ? (Func<Dictionary<string, int>, Dictionary<string, int>>)Owned : SafeSource;
            Verse.Find.WindowStack.Add(new Dialog_KMHItemPicker(
                title, pickActionLabel, filter(source), onPick,
                refreshSource == null ? (Func<Dictionary<string, int>>)null : () => filter(refreshSource()),
                payloads, onPickPayload, refreshPayloads, closeOnPick, intoThisGame, requestLimit));
        }

        private static Dictionary<string, int> Owned(Dictionary<string, int> source)
            => source == null ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                              : new Dictionary<string, int>(source, StringComparer.OrdinalIgnoreCase);
    }
}
