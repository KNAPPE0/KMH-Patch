using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace KMHPatch.Features.Enforcement
{
    // Any parse error falls back to the server text, so a bad config can never emit broken XML.
    internal static class ConfigMerge
    {
        // The server's text comes back untouched unless a personal value differs, so merging is idempotent and a first copy equals a later merge.
        public static string MergePreservingPersonal(string serverText, string playerText)
            => MergeSettings(serverText, playerText, true);

        // These three scalar fields describe a local launch. Never exempt arbitrary hashes,
        // cache options, nested settings, attributed values, lists or duplicate fields.
        private static bool IsStartupField(XElement el)
        {
            if (el == null || el.HasElements || el.HasAttributes || el.Parent?.Name != "ModSettings" ||
                el.Parent.Parent?.Name != "SettingsBlock" || el.Parent.Parent.Parent != null ||
                el.Name.Namespace != XNamespace.None || el.Parent.Parent.Elements("ModSettings").Skip(1).Any()) return false;
            string key = el.Name.LocalName;
            if (!string.Equals(key, "LastVersion", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(key, "lastLoadingModHash", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(key, "loadingTimesMeasuredToMenu", StringComparison.OrdinalIgnoreCase)) return false;
            return !el.Parent.Elements(el.Name).Skip(1).Any();
        }

        private static void StripStartupFields(XElement root)
        {
            if (root == null || root.Name != "SettingsBlock") return;
            XElement settings = root.Element("ModSettings");
            if (settings == null || root.Elements("ModSettings").Skip(1).Any()) return;
            foreach (XElement field in settings.Elements().Where(IsStartupField).ToList()) field.Remove();
        }

        internal static string MergeSettings(string serverText, string playerText, bool preserve)
        {
            if (string.IsNullOrEmpty(playerText)) return serverText;
            try
            {
                XDocument sDoc = ParseNoDtd(serverText);
                XElement sSet = sDoc.Descendants("ModSettings").FirstOrDefault();
                XElement pSet = ParseNoDtd(playerText).Descendants("ModSettings").FirstOrDefault();
                if (sSet == null || pSet == null) return serverText;

                bool changed = false;

                foreach (XElement sField in sSet.Elements().ToList())
                {
                    if (!(preserve && ConfigHeuristics.IsPersonalField(sField.Name.LocalName)) && !IsStartupField(sField)) continue;
                    XElement pField = pSet.Elements().FirstOrDefault(e => e.Name == sField.Name);
                    if (pField == null || (!preserve && !IsStartupField(pField)) || (Covers(sField, pField, null) && Covers(pField, sField, null))) continue;
                    sField.ReplaceWith(new XElement(pField));
                    changed = true;
                }

                foreach (XElement pField in pSet.Elements())
                {
                    if (!(preserve && ConfigHeuristics.IsPersonalField(pField.Name.LocalName)) && !IsStartupField(pField)) continue;
                    if (sSet.Elements().Any(e => e.Name == pField.Name)) continue;
                    sSet.Add(new XElement(pField));
                    changed = true;
                }

                return changed ? Write(sDoc.Root) : serverText;
            }
            catch { return serverText; }
        }

        // The same values both ways; layout, attribute order and a byte order mark do not count.
        public static bool SameValues(string a, string b, bool modSettings = false)
        {
            if (a == b) return true;
            try
            {
                XElement x = ParseNoDtd(a).Root, y = ParseNoDtd(b).Root;
                if (modSettings) { StripStartupFields(x); StripStartupFields(y); }
                return Covers(x, y, null) && Covers(y, x, null);
            }
            catch { return false; }
        }

        // Every value the server sets is in the live file; a field a mod adds when it saves again is not drift.
        public static bool Enforces(string serverText, string liveText, bool personalKept, bool modSettings = false)
        {
            if (serverText == liveText) return true;
            try
            {
                XElement want = ParseNoDtd(serverText).Root, have = ParseNoDtd(liveText).Root;
                if (modSettings) { StripStartupFields(want); StripStartupFields(have); }
                XElement set = personalKept ? want.Descendants("ModSettings").FirstOrDefault() : null;
                return Covers(want, have, f => set != null && f.Parent == set && ConfigHeuristics.IsPersonalField(f.Name.LocalName));
            }
            catch { return false; }
        }

        public static bool HasBom(string path)
        {
            byte[] head = new byte[3];
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                return fs.Read(head, 0, 3) == 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF;
        }

        public static byte[] Encode(string text, bool bom)
        {
            var utf8 = new UTF8Encoding(bom);
            return utf8.GetPreamble().Concat(utf8.GetBytes(text)).ToArray();
        }

        // Fields match by name, so extra ones in have pass; a list is one value, item for item.
        private static bool Covers(XElement want, XElement have, Func<XElement, bool> skip)
        {
            if (want.Name != have.Name || !SameAttributes(want, have)) return false;
            if (!want.HasElements) return !have.HasElements && want.Value.Trim() == have.Value.Trim();
            // Grouped once: looking up the n-th same-named child per element made a long settings list cost its square.
            var byName = new Dictionary<XName, List<XElement>>();
            foreach (XElement e in have.Elements())
            {
                if (!byName.TryGetValue(e.Name, out List<XElement> same)) byName[e.Name] = same = new List<XElement>();
                same.Add(e);
            }
            var seen = new Dictionary<XName, int>();
            foreach (XElement w in want.Elements())
            {
                if (skip != null && skip(w)) continue;
                seen.TryGetValue(w.Name, out int n);
                seen[w.Name] = n + 1;
                XElement h = byName.TryGetValue(w.Name, out List<XElement> named) && n < named.Count ? named[n] : null;
                if (h == null || !Covers(w, h, skip)) return false;
            }
            return want.Elements("li").Count() == (byName.TryGetValue("li", out List<XElement> items) ? items.Count : 0);
        }

        private static bool SameAttributes(XElement a, XElement b)
        {
            int count = 0;
            foreach (XAttribute x in a.Attributes())
            {
                if (x.IsNamespaceDeclaration) continue;
                count++;
                if ((string)b.Attribute(x.Name) != x.Value) return false;
            }
            return count == b.Attributes().Count(y => !y.IsNamespaceDeclaration);
        }

        // Laid out as RimWorld's Scribe writes settings.
        private static string Write(XElement root)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?>" + Environment.NewLine);
            var settings = new XmlWriterSettings { OmitXmlDeclaration = true, Indent = true, IndentChars = "\t" };
            using (var w = XmlWriter.Create(new StringWriter(sb), settings)) root.WriteTo(w);
            return sb.ToString();
        }

        // No DTD and no resolver: server text never expands entities or reaches for another file. Layout between elements
        // is dropped, so another machine's line endings merge alike; a value made only of spaces is a value and stays.
        private static XDocument ParseNoDtd(string text)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            XDocument doc;
            using (var reader = XmlReader.Create(new StringReader(text), settings))
                doc = XDocument.Load(reader);
            // Rebuilt per element, not removed node by node: each Remove walks its siblings, so a laid-out long list cost its square.
            foreach (XElement e in doc.Descendants().Where(x => x.HasElements).ToList())
            {
                List<XNode> kept = e.Nodes().Where(n => !(n is XText t) || !string.IsNullOrWhiteSpace(t.Value)).ToList();
                if (kept.Count != e.Nodes().Count()) e.ReplaceNodes(kept);
            }
            return doc;
        }
    }
}
