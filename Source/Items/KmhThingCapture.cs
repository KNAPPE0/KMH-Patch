using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using KMHPatch.Diagnostics;
using KMHPatch.UI;
using RimWorld;
using Verse;

namespace KMHPatch.Items
{
    // A round-trip must never clean, repair, reroll or strip an item, so anything stateful deep-serializes.
    internal static class KmhThingCapture
    {
        // A def whose full state is exactly def+count: plain stackables with no quality/rot/biocode/comp identity. Food
        // that never rots (kibble) still lists its ingredients, which a bare count would drop.
        public static bool IsSimple(ThingDef d)
            => IsFungible(d) && !d.HasComp(typeof(CompRottable)) && !d.HasComp(typeof(CompIngredients));

        // A count cannot restore the source list on skulls or the dissolution timer on wastepacks.
        internal static bool RequiresExactState(ThingDef d)
            => d != null && (d.HasComp(typeof(CompHasSources)) || d.HasComp(typeof(CompHasPawnSources))
                             || d.HasComp(typeof(CompDissolution)));

        // Pawn references would point into a different save on delivery. A wastepack's
        // native SplitOff also leaves the detached part with a fresh dissolution timer.
        internal static string StorageRefusal(Thing thing, int take)
        {
            if (thing.TryGetComp<CompHasPawnSources>()?.pawnSources?.Count > 0)
                return KmhText.Get("KMH_Item_PawnSources", "This item is linked to a pawn in this save and cannot be deposited.");
            if (take < thing.stackCount && thing.def.HasComp(typeof(CompDissolution)))
                return KmhText.Get("KMH_Item_Dissolution", "Deposit whole stacks to preserve their dissolution timers.");
            return null;
        }

        // Sets the Mergeable flag only; it never changes what is captured, so nothing is stripped.
        public static bool IsFungible(ThingDef d)
        {
            if (d == null || d.category != ThingCategory.Item) return false;
            if (d.stackLimit <= 1) return false;
            if (d.IsApparel || d.IsWeapon || RequiresExactState(d)) return false;
            if (typeof(MinifiedThing).IsAssignableFrom(d.thingClass)) return false;
            if (d.HasComp(typeof(CompQuality)) || d.HasComp(typeof(CompBiocodable))
                || d.HasComp(typeof(CompArt)) || d.HasComp(typeof(CompBladelinkWeapon))) return false;
            return true;
        }

        // Kept one to a stack by the game, yet with nothing of its own to remember: a stone chunk, a bionic arm.
        private static bool IsPlainSingle(Thing thing, KmhThingPayload p)
            => p.StackCount == 1 && p.Quality == 0 && !p.Tainted && p.StuffDefName.Length == 0
            && !(thing is MinifiedThing) && !RequiresExactState(thing.def) && thing.def.stackLimit <= 1 && IsPlainBlob(p.ScribeXml);

        // Mirrors the addon's KmhItemSafety. RimWorld leaves default state out, so any field not listed here is state
        // somebody would lose.
        internal static bool IsPlainBlob(string xml)
        {
            try
            {
                var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4L * 1024 * 1024 };
                XDocument doc;
                using (var reader = XmlReader.Create(new System.IO.StringReader(xml), settings)) doc = XDocument.Load(reader);
                if (doc.Root == null || doc.Root.Elements("t").Count() != 1) return false;
                foreach (XElement field in doc.Root.Element("t").Elements())
                {
                    string name = field.Name.LocalName;
                    if (field.HasElements) return false;
                    if (name == "questTags") { if ((string)field.Attribute("IsNull") == "True") continue; return false; }
                    if (field.HasAttributes) return false;
                    if (name is "def" or "id" or "health" or "stackCount" or "map" or "pos" or "rot" or "spawnedTick" or "despawnedTick"
                        or "tickDelta" or "beenRevealed" or "seenByPlayer" or "forbidden") continue;
                    if (name == "faction" && field.Value.Trim() == "null") continue;
                    return false;
                }
                return true;
            }
            catch (XmlException) { return false; }
        }

        // A far weaker claim than merging: RimWorld already holds these units in one stack, so they interchange.
        public static bool IsSplittableStack(Thing thing)
        {
            if (thing?.def == null) return false;
            if (thing.def.category != ThingCategory.Item) return false;
            if (thing.def.stackLimit <= 1) return false;
            if (typeof(MinifiedThing).IsAssignableFrom(thing.def.thingClass)) return false;
            // A server-side split copies the same XML to both grants, duplicating source identities.
            if (RequiresExactState(thing.def)) return false;
            return thing.stackCount > 1;
        }

        public static KmhThingPayload Capture(Thing thing)
        {
            if (thing == null) return null;
            // Returning null aborts the all-or-nothing caller, so an unsafe type keeps every item in the colony.
            if (!KmhItemSafety.CanKmhHandleThing(thing, KmhItemContext.Store, out string block)
                || (block = StorageRefusal(thing, thing.stackCount)) != null)
            {
                KmhLog.Warn($"KMH: refused to capture '{thing.def?.defName}' - {block}");
                return null;
            }
            KmhThingPayload p = new KmhThingPayload
            {
                DefName      = thing.def?.defName ?? "",
                StuffDefName = thing.Stuff?.defName ?? "",
                StackCount   = Math.Max(1, thing.stackCount),
                Quality      = ItemKeys.QualityIndexOf(thing),
                Tainted      = (thing as Apparel)?.WornByCorpse ?? false,
                DisplayLabel = SafeLabel(thing),
            };
            try { if (thing.def != null && thing.def.useHitPoints) { p.HitPoints = thing.HitPoints; p.MaxHitPoints = thing.MaxHitPoints; } } catch { }
            try { p.MarketValue = (long)Math.Round(thing.MarketValue); } catch { }

            // Additive metadata only; rot rides along so the server can weight-average freshness on merge.
            try
            {
                p.Mergeable  = IsFungible(thing.def);
                p.Splittable = IsSplittableStack(thing);
                CompRottable rot = thing.TryGetComp<CompRottable>();
                if (rot != null) p.RotProgressTicks = (long)rot.RotProgress;
            }
            catch { }

            if (IsSimple(thing.def))
            {
                p.Fidelity = KmhThingPayload.FidelityFull;   // def+count fully represents it
            }
            else
            {
                string xml = KmhThingScribe.Save(thing);
                if (!string.IsNullOrEmpty(xml))
                {
                    p.ScribeXml = xml;
                    p.Fidelity  = KmhThingPayload.FidelityFull;
                    if (!p.Mergeable) p.Mergeable = IsPlainSingle(thing, p);
                }
                else if (thing is MinifiedThing || RequiresExactState(thing.def))
                {
                    KmhLog.Warn($"KMH: refused to capture '{thing.def?.defName}' without its required saved state.");
                    return null;
                }
                else
                {
                    p.Fidelity = KmhThingPayload.FidelityMetadata;
                    p.Warnings.Add("deep item state could not be captured; material/quality/HP/taint preserved, other data may be lost");
                }
            }
            p.Fingerprint = Fingerprint(p);
            return p;
        }

        // Null on total failure, so the caller falls back to the legacy path rather than losing the item.
        public static Thing Restore(KmhThingPayload p)
        {
            if (p == null) return null;
            ThingDef def = ColonyGoods.Def(p.DefName);
            if (!KmhItemSafety.IsDeliverable(def))
            {
                KmhLog.Warn($"KMH: refused to restore '{p.DefName}' - it is not an item.");
                return null;
            }

            if (!string.IsNullOrEmpty(p.ScribeXml))
            {
                Thing t = KmhThingScribe.Load(p.ScribeXml, p.DefName);
                if (t != null)
                {
                    if (p.StackCount > 1 && t.def != null && t.def.stackLimit >= p.StackCount) t.stackCount = p.StackCount;
                    // The payload's rot wins over the blob's: merged stacks share one representative blob.
                    if (p.Mergeable) ApplyAveragedWear(t, p);
                    return t;
                }
                if (RequiresExactState(def)) return null;
                KmhLog.Warn($"KMH: exact item restore failed for {p.DefName}; rebuilding from captured state (some detail may be lost).");
            }

            if (def == null) { KmhLog.Warn($"KMH: cannot restore unknown item '{p.DefName}'."); return null; }
            // The metadata rebuild below cannot reconstruct an inner building; an empty crate reads as a loss.
            if (KmhItemSafety.IsMinifiedDef(def))
            {
                KmhLog.Warn($"KMH: refused to rebuild minified '{p.DefName}' from metadata - the deep blob is the only faithful copy.");
                return null;
            }
            try
            {
                ThingDef stuff = string.IsNullOrEmpty(p.StuffDefName) ? null : DefDatabase<ThingDef>.GetNamedSilentFail(p.StuffDefName);
                if (!string.IsNullOrEmpty(p.StuffDefName) && stuff == null)
                {
                    KmhLog.Warn($"KMH: cannot rebuild {p.DefName} - its material '{p.StuffDefName}' is not loaded.");
                    return null;
                }
                Thing t = ThingMaker.MakeThing(def, def.MadeFromStuff ? (stuff ?? GenStuff.DefaultStuffFor(def)) : null);
                t.stackCount = Math.Max(1, Math.Min(p.StackCount, def.stackLimit));
                if (p.Quality > 0) ItemKeys.ApplyQuality(t, p.Quality);
                if (p.HitPoints > 0 && def.useHitPoints) t.HitPoints = Math.Min(p.HitPoints, t.MaxHitPoints);
                if (p.Tainted && t is Apparel ap) ap.WornByCorpse = true;
                return t;
            }
            catch (Exception ex) { KmhLog.Warn($"KMH: metadata restore of {p.DefName} threw: {ex.Message}"); return null; }
        }

        // In lockstep with the addon's GetStateFingerprint: a difference that must not merge has to change this.
        public static string Fingerprint(KmhThingPayload p)
        {
            if (p == null) return "";
            string basis = string.Join("|", new[]
            {
                p.DefName ?? "", p.StuffDefName ?? "", p.Quality.ToString(),
                p.HitPoints.ToString(), p.MaxHitPoints.ToString(), p.Tainted ? "1" : "0",
                Hash(p.ScribeXml),
            });
            return Hash(basis).Substring(0, 16);
        }

        private static string Hash(string s)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(s ?? ""));
                StringBuilder sb = new StringBuilder(h.Length * 2);
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        // The server discards the extra blobs anyway, so folding here changes only the wire size.
        public static bool TryFoldFungible(List<KmhThingPayload> captured, KmhThingPayload p)
        {
            if (captured == null || p == null || !p.Mergeable) return false;
            foreach (KmhThingPayload e in captured)
            {
                if (!CanMergeFungible(e, p)) continue;
                MergeFungible(e, p);
                return true;
            }
            return false;
        }

        // Wear is deliberately not identity, since MergeFungible averages it; material, taint and the rest of the saved
        // state are: a fold keeps one blob, so a meal's ingredients from a second stack would vanish.
        internal static bool CanMergeFungible(KmhThingPayload a, KmhThingPayload b)
        {
            if (a == null || b == null || !a.Mergeable || !b.Mergeable) return false;
            return string.Equals(a.DefName, b.DefName, StringComparison.OrdinalIgnoreCase)
                && string.Equals(a.StuffDefName ?? "", b.StuffDefName ?? "", StringComparison.OrdinalIgnoreCase)
                && a.Quality == b.Quality
                && a.Tainted == b.Tainted
                && a.MaxHitPoints == b.MaxHitPoints
                && a.SchemaVersion == b.SchemaVersion && a.Legacy == b.Legacy && a.Fidelity == b.Fidelity
                && (long)a.StackCount + b.StackCount <= int.MaxValue
                && SameMergeState(a.ScribeXml, b.ScribeXml);
        }

        // Once per blob: compared afresh, every stack re-read every other, quadratic in a big deposit. A capture's blobs
        // die with it, so the stripped text is kept as is; the server hashes it because its vault blobs stay.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<string, string> MergeStates
            = new System.Runtime.CompilerServices.ConditionalWeakTable<string, string>();

        internal static bool SameMergeState(string a, string b)
        {
            bool blobA = !string.IsNullOrEmpty(a), blobB = !string.IsNullOrEmpty(b);
            if (!blobA || !blobB) return blobA == blobB;
            return ReferenceEquals(a, b) || MergeStates.GetValue(a, MergeStateOf) == MergeStates.GetValue(b, MergeStateOf);
        }

        // Match the addon's merge comparison. Only the outer stack's scalar fields can be
        // averaged or discarded. In a nested item even an "id" or "health" is significant.
        private static string MergeStateOf(string xml)
        {
            try
            {
                var settings = new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
                    IgnoreComments = true, MaxCharactersInDocument = 4L * 1024 * 1024,
                };
                XDocument doc;
                using (var reader = XmlReader.Create(new System.IO.StringReader(xml), settings))
                    doc = XDocument.Load(reader);
                XElement root = doc.Root;
                if (root == null || root.Elements("t").Skip(1).Any()) return "raw:" + xml;
                foreach (XElement e in root.DescendantsAndSelf())
                    if (e.Name.Namespace != XNamespace.None || e.Attributes().Any(a => a.IsNamespaceDeclaration || a.Name.Namespace != XNamespace.None))
                        return "raw:" + xml;

                XElement item = root;
                if (root.Name != "thing")
                {
                    if ((root.Name != "kmhthing" && root.Name != "savegame") || root.Elements().Skip(1).Any())
                        return "raw:" + xml;
                    item = root.Element("t");
                }
                if (item == null || item.Elements("def").Count() != 1 || string.IsNullOrWhiteSpace((string)item.Element("def")))
                    return "raw:" + xml;
                // Match the server's indentation rule without changing text-only fields or CDATA.
                foreach (XElement parent in root.DescendantsAndSelf())
                    if (parent.HasElements && !parent.Nodes().OfType<XText>()
                        .Any(n => n is XCData || !string.IsNullOrWhiteSpace(n.Value)))
                        foreach (XText text in parent.Nodes().OfType<XText>().ToList()) text.Remove();
                foreach (XElement field in item.Elements().ToList())
                {
                    if (field.HasAttributes || field.HasElements) continue;
                    if (field.Name.LocalName is "id" or "pos" or "rot" or "map" or "stackCount" or "health"
                        or "rotProg" or "forbidden" or "spawnedTick" or "despawnedTick" or "tickDelta"
                        or "beenRevealed" or "seenByPlayer") field.Remove();
                }
                return "xml:" + root.ToString(SaveOptions.DisableFormatting);
            }
            catch (XmlException) { return "raw:" + xml; }
        }

        // Weight-averaged by count, so a merged stack is neither refreshed nor over-rotted.
        private static void MergeFungible(KmhThingPayload target, KmhThingPayload incoming)
        {
            if (target == null || incoming == null) return;
            long ct = Math.Max(1, target.StackCount);
            long ci = Math.Max(1, incoming.StackCount);
            target.HitPoints        = (int)WeightedAvg(target.HitPoints, ct, incoming.HitPoints, ci);
            target.RotProgressTicks = WeightedAvg(target.RotProgressTicks, ct, incoming.RotProgressTicks, ci);
            target.StackCount       = (int)Math.Min(int.MaxValue, ct + ci);
        }

        // A negative value means unknown and is skipped, so -1 comes back only when both are unknown.
        private static long WeightedAvg(long a, long ca, long b, long cb)
        {
            if (a < 0 && b < 0) return -1;
            if (a < 0) return b;
            if (b < 0) return a;
            long denom = ca + cb;
            return denom <= 0 ? a : (long)Math.Round((a * (double)ca + b * (double)cb) / denom);
        }

        // The server's averaged freshness wins over whatever the representative blob happened to carry.
        private static void ApplyAveragedWear(Thing t, KmhThingPayload p)
        {
            if (t == null || p == null) return;
            try
            {
                if (p.RotProgressTicks >= 0)
                {
                    CompRottable rot = t.TryGetComp<CompRottable>();
                    if (rot != null) rot.RotProgress = p.RotProgressTicks;
                }
                if (p.HitPoints > 0 && t.def != null && t.def.useHitPoints)
                    t.HitPoints = Math.Min(p.HitPoints, t.MaxHitPoints);
            }
            catch (Exception ex) { KmhLog.Debug($"KMH: apply averaged wear for {p.DefName} threw: {ex.Message}"); }
        }

        private static string SafeLabel(Thing t)
        {
            try { return t.LabelCapNoCount; } catch { return t.def?.label ?? t.def?.defName ?? "item"; }
        }
    }
}
