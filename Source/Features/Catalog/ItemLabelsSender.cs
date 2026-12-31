using System.Collections.Generic;
using KMHPatch.Diagnostics;
using KMHPatch.Features.Catalog.Dto;
using KMHPatch.SubProtocol;
using KMHPatch.UI;
using Verse;

namespace KMHPatch.Features.Catalog
{
    internal static class ItemLabelsSender
    {
        // Keeps each message well under the router frame; the server's Apply is additive, so nothing is lost off the tail.
        private const int ChunkSize = 800;

        // Shared with every other catalog pusher, so one of them cannot quietly lose the re-push throttle.
        internal const string GuardKind = "item-labels";

        internal const string KindLabels = "labels", KindValues = "values", KindConditions = "conditions", KindPrices = "prices";

        // From the hello: "kind:fingerprint" for catalogs the server already took whole. Null from an older server.
        private static HashSet<string> _serverHas;
        internal static void ServerHasAtJoin(IEnumerable<string> have)
            => _serverHas = have == null ? null : new HashSet<string>(have, System.StringComparer.Ordinal);

        internal static bool ServerHas(string kind, string fingerprint)
            => _serverHas != null && !string.IsNullOrEmpty(fingerprint) && _serverHas.Contains(kind + ":" + fingerprint);

        internal static List<string> HaveFrom(Newtonsoft.Json.Linq.JToken field)
        {
            if (!(field is Newtonsoft.Json.Linq.JArray arr)) return null;
            var have = new List<string>();
            foreach (Newtonsoft.Json.Linq.JToken t in arr)
                if (t.Type == Newtonsoft.Json.Linq.JTokenType.String && have.Count < 64) have.Add((string)t);
            return have;
        }

        // Same as the server's ItemLabelCache.FingerprintOf, pinned by one vector in both self-tests. Each field is
        // length-prefixed, so content cannot be shifted across an entry boundary to borrow another catalog's fingerprint.
        internal static string FingerprintOf(IEnumerable<KeyValuePair<string, string>> entries, IEnumerable<string> flagged)
        {
            var rows = new List<KeyValuePair<string, string>>(entries ?? new KeyValuePair<string, string>[0]);
            rows.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            var marks = new List<string>(flagged ?? new string[0]);
            marks.Sort(string.CompareOrdinal);
            var sb = new System.Text.StringBuilder();
            void Field(string s) { s = s ?? ""; sb.Append(s.Length).Append(':').Append(s); }
            foreach (KeyValuePair<string, string> r in rows) { Field(r.Key); Field(r.Value); }
            sb.Append('#');
            foreach (string m in marks) Field(m);
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] h = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(sb.ToString()));
                return rows.Count + "-" + System.BitConverter.ToString(h, 0, 16).Replace("-", "").ToLowerInvariant();
            }
        }

        private static IEnumerable<KeyValuePair<string, string>> AsText(Dictionary<string, long> values)
        {
            foreach (KeyValuePair<string, long> kv in values)
                yield return new KeyValuePair<string, string>(kv.Key, kv.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        public static bool PushOnce()
        {
            var __clock = System.Diagnostics.Stopwatch.StartNew();
            if (!KmhDispatcher.IsKmhServer) return false;

            string endpoint = CatalogPushGuard.CurrentEndpoint();
            if (CatalogPushGuard.AlreadySent(GuardKind, endpoint, out int agoSeconds))
            {
                KmhLog.Debug($"ItemLabels: catalog already sent to {endpoint} {agoSeconds}s ago - skipping re-push.");
                return true;   // report success so the session's push guard latches and won't retry over chat
            }

            Dictionary<string, string> labels = BuildCatalog(out int discovered, out Dictionary<string, long> values, out Dictionary<string, long> prices, out HashSet<string> fungible);
            if (labels.Count == 0)
            {
                KmhLog.Warn("ItemLabels: no items resolved from DefDatabase, skipping push");
                return false;
            }

            string fpLabels = FingerprintOf(labels, fungible);
            if (ServerHas(KindLabels, fpLabels))
                KmhLog.Debug($"ItemLabels: the server already holds this client's {labels.Count} labels ({fpLabels}) - not re-sent.");
            else
            {
                if (!SendChunkedComplete(KmhProtocol.Kind.ItemLabels, labels, forValues: false, fpLabels, fungible)) return false;
                KmhLog.Debug($"ItemLabels: pushed {labels.Count} labels (of {discovered} discovered) in {__clock.ElapsedMilliseconds}ms.");
            }

            // Values decide site pricing on the server, so a half-sent set is worse than none - it must not latch.
            string fpValues = FingerprintOf(AsText(values), null);
            if (values.Count > 0 && !ServerHas(KindValues, fpValues)
                && !SendChunkedComplete(KmhProtocol.Kind.ItemValues, ToStr(values), forValues: true, fpValues))
                return false;
            if (prices.Count > 0 && KmhCapabilities.Has(KmhCapabilities.ItemPrices))
            {
                string fpPrices = FingerprintOf(AsText(prices), null);
                if (!ServerHas(KindPrices, fpPrices)
                    && !SendChunkedComplete(KmhProtocol.Kind.ItemPrices, ToStr(prices), forValues: true, fpPrices)) return false;
            }
            if (!PushConditionDefs()) return false;

            CatalogPushGuard.MarkSent(GuardKind, endpoint);
            return true;
        }

        // True only when EVERY chunk went, or a half-sent catalog latches as complete.
        private static bool SendChunkedComplete(string kind, Dictionary<string, string> map, bool forValues, string fingerprint,
                                                HashSet<string> fungibleSet = null)
        {
            int total = (map.Count + ChunkSize - 1) / ChunkSize;
            int sent = SendChunked(kind, map, forValues, fingerprint, fungibleSet);
            if (sent == total) return true;
            KmhLog.Warn($"ItemLabels: only {sent} of {total} '{kind}' chunk(s) reached the server - the catalog is "
                      + "incomplete and will be sent again rather than treated as pushed.");
            return false;
        }

        private static int SendChunked(string kind, Dictionary<string, string> map, bool forValues, string fingerprint, HashSet<string> fungibleSet = null)
        {
            List<KeyValuePair<string, string>> all = new List<KeyValuePair<string, string>>(map);
            int total = (all.Count + ChunkSize - 1) / ChunkSize;
            if (total <= 0) return 0;
            int sent = 0;
            for (int c = 0; c < total; c++)
            {
                ItemLabelsPush push = new ItemLabelsPush { ChunkIndex = c + 1, ChunkTotal = total, Fingerprint = fingerprint ?? "" };
                for (int i = c * ChunkSize; i < all.Count && i < (c + 1) * ChunkSize; i++)
                {
                    if (forValues) { if (long.TryParse(all[i].Value, out long v)) push.Values[all[i].Key] = v; }
                    else           push.Labels[all[i].Key] = all[i].Value;
                    if (fungibleSet != null && fungibleSet.Contains(all[i].Key)) push.Fungible.Add(all[i].Key);
                }
                if (KmhDispatcher.Send(kind, push)) sent++;
            }
            return sent;
        }

        private static Dictionary<string, string> ToStr(Dictionary<string, long> m)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, long> kv in m) d[kv.Key] = kv.Value.ToString();
            return d;
        }

        // GameConditionDefs (incl. modded) so the server's discovered-weather pool knows what this game can show.
        private static bool PushConditionDefs()
        {
            try
            {
                Dictionary<string, string> conditions = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
                foreach (GameConditionDef def in DefDatabase<GameConditionDef>.AllDefsListForReading)
                {
                    if (def == null || string.IsNullOrEmpty(def.defName)) continue;
                    conditions[def.defName] = string.IsNullOrEmpty(def.label) ? def.defName : def.LabelCap;
                }
                if (conditions.Count == 0) return true;
                string fp = FingerprintOf(conditions, null);
                if (ServerHas(KindConditions, fp)) return true;
                if (!SendChunkedComplete(KmhProtocol.Kind.ConditionDefs, conditions, forValues: false, fp)) return false;
                KmhLog.Debug($"ItemLabels: pushed {conditions.Count} game condition defs.");
                return true;
            }
            catch (System.Exception ex) { KmhLog.Warn($"ItemLabels: condition-def push threw: {ex.Message}"); return false; }
        }

        // Deliberately uncapped: chunking handles size, so the full modpack catalog reaches the server.
        private static Dictionary<string, string> BuildCatalog(out int discovered, out Dictionary<string, long> values, out Dictionary<string, long> prices, out HashSet<string> fungible)
        {
            discovered = 0;
            Dictionary<string, string> result = new Dictionary<string, string>(
                System.StringComparer.OrdinalIgnoreCase);
            values = new Dictionary<string, long>(System.StringComparer.OrdinalIgnoreCase);
            prices = new Dictionary<string, long>(System.StringComparer.OrdinalIgnoreCase);
            fungible = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            try
            {
                Dictionary<string, int> pickable = KmhItemPickerService.AllPickableItems();
                discovered = pickable.Count;
                foreach (string defName in pickable.Keys)
                {
                    if (string.IsNullOrEmpty(defName)) continue;
                    string label = ItemLabels.ResolveLabel(defName);
                    // Only ship real labels; identity mappings add noise with no value.
                    if (string.IsNullOrEmpty(label)) continue;
                    if (string.Equals(label, defName, System.StringComparison.Ordinal)) continue;
                    result[defName] = label;
                    ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                    if (def != null)
                    {
                        long whole = (long)System.Math.Round(def.BaseMarketValue), milli = (long)System.Math.Round(def.BaseMarketValue * 1000.0);
                        if (def.BaseMarketValue > 0f) values[defName] = whole;
                        // Only where the whole number is wrong: raw food under a silver, a chunk worth nothing.
                        if (milli >= 0 && (whole <= 0 || milli != whole * 1000)) prices[defName] = milli;
                    }
                    // Vouch fungibility so the server can consolidate legacy (pre-mergeable-flag) treasury payloads.
                    if (def != null && Items.KmhThingCapture.IsFungible(def)) fungible.Add(defName);
                }
            }
            catch (System.Exception ex)
            {
                KmhLog.Warn($"ItemLabels: catalog build threw: {ex.Message}");
            }
            return result;
        }
    }
}
