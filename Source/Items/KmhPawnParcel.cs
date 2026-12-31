using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using KMHPatch.Diagnostics;
using RimWorld;
using Verse;

namespace KMHPatch.Items
{
    // A pawn is saved with ids of its own world: "Faction_9" or "Ideo_4" is someone else in the receiver's, or nobody. A prisoner
    // whose holder is nobody throws on every tick and breaks the save. Whatever points out of the pawn is cleared before it loads.
    internal static class KmhPawnParcel
    {
        internal enum Status { None, Free, Prisoner, Slave }

        private static readonly string[] OtherWorld =
            { "ideo/ideo", "guest/hostFaction", "guest/slaveFaction", "guest/ideoForConversion", "playerSettings/master", "deadlifeDustFaction" };
        private static readonly string[] OtherWorldLists =
        {
            "ideo/previousIdeos", "ideo/babyIdeoExposure", "social/directRelations", "royalty/titles", "royalty/favor", "royalty/highestTitles",
            "royalty/heirs", "royalty/permits", "royalty/abilities", "playerSettings/allowedAreas", "relations/pregnancyApproaches", "social/pregnancyApproaches",
        };

        // The pawn's data ready for this world. mine: this player's own faction id.
        internal static string Clean(string xml, string mine, Func<string, int> nextId, out Status status)
        {
            status = Status.None;
            XDocument doc = Read(xml);
            XElement pawn = doc.Root?.Elements().FirstOrDefault();
            if (pawn == null) return xml;
            XElement guest = pawn.Element("guest");
            string held = ((string)guest?.Element("guestStatus") ?? "").Trim();
            bool some = Points(pawn.Element("faction"));
            status = held == "Prisoner" ? Status.Prisoner : held == "Slave" ? Status.Slave : some ? Status.Free : Status.None;
            guest?.Element("guestStatus")?.Remove();
            Set(pawn, "faction", status == Status.Free ? mine : "null");
            foreach (string path in OtherWorld)
            {
                XElement e = At(pawn, path);
                if (e != null) e.ReplaceAll("null");
            }
            foreach (string path in OtherWorldLists)
            {
                XElement e = At(pawn, path);
                if (e == null) continue;
                bool pairs = e.Element("keys") != null || e.Element("values") != null;
                e.RemoveAll();
                if (pairs) e.Add(new XElement("keys"), new XElement("values"));
            }
            return NewIds(doc, nextId);
        }

        // Everything it wears and carries, each injury and each gene keeps the number of the other world, which may be taken here.
        internal static string CleanThing(string xml, Func<string, int> nextId) => NewIds(Read(xml), nextId);

        private static string NewIds(XDocument doc, Func<string, int> nextId)
        {
            var renamed = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (XElement e in doc.Descendants().ToList())
            {
                string name = e.Name.LocalName, value = e.HasElements ? null : e.Value.Trim();
                if (string.IsNullOrEmpty(value) || e.Parent == null) continue;
                if (name == "id")
                {
                    string def = ((string)e.Parent.Element("def") ?? "").Trim();
                    if (def.Length == 0 || !value.StartsWith(def, StringComparison.Ordinal) || !int.TryParse(value.Substring(def.Length), out _)) continue;
                    string now = def + nextId("Thing").ToString(CultureInfo.InvariantCulture);
                    renamed["Thing_" + value] = "Thing_" + now;
                    e.Value = now;
                    continue;
                }
                string list = e.Parent.Parent?.Name.LocalName ?? "";
                string kind = name == "loadID" && list == "hediffs" ? "Hediff" : name == "loadID" && (list == "xenogenes" || list == "endogenes") ? "Gene"
                            : name == "Id" && list == "abilities" ? "Ability" : null;
                if (kind == null || !int.TryParse(value, out _)) continue;
                string number = nextId(kind).ToString(CultureInfo.InvariantCulture);
                renamed[kind + "_" + value] = kind + "_" + number;
                e.Value = number;
            }
            // What pointed at the old numbers follows; an attack's own id starts with its weapon's.
            if (renamed.Count > 0)
                foreach (XElement e in doc.Descendants())
                {
                    if (e.HasElements || e.Value.IndexOf('_') < 0) continue;
                    string v = e.Value;
                    if (renamed.TryGetValue(v, out string whole)) { e.Value = whole; continue; }
                    if (e.Name.LocalName != "loadID") continue;
                    foreach (KeyValuePair<string, string> r in renamed)
                        if (v.StartsWith(r.Key + "_", StringComparison.Ordinal)) { e.Value = r.Value + v.Substring(r.Key.Length); break; }
                }
            return doc.ToString(SaveOptions.DisableFormatting);
        }

        private static XDocument Read(string xml)
        {
            var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null };
            using (var reader = System.Xml.XmlReader.Create(new System.IO.StringReader(xml), settings)) return XDocument.Load(reader);
        }

        private static bool Points(XElement e) { string v = e?.Value.Trim() ?? ""; return v.Length > 0 && v != "null"; }
        private static XElement At(XElement from, string path) { foreach (string s in path.Split('/')) from = from?.Element(s); return from; }
        private static void Set(XElement on, string name, string value) { XElement e = on.Element(name); if (e == null) on.Add(new XElement(name, value)); else e.ReplaceAll(value); }

        // Why a pawn cannot live in this game: its race or kind belongs to a mod or DLC that is not here. Null when it can.
        internal static string Missing(string xml, Func<string, bool> hasThing = null, Func<string, bool> hasKind = null)
        {
            try
            {
                XElement pawn = Read(xml).Root?.Elements().FirstOrDefault();
                string def = ((string)pawn?.Element("def") ?? "").Trim(), kind = ((string)pawn?.Element("kindDef") ?? "").Trim();
                if (def.Length == 0 || !(hasThing ?? (d => DefDatabase<ThingDef>.GetNamedSilentFail(d)?.race != null))(def)) return def.Length == 0 ? "?" : def;
                return kind.Length == 0 || !(hasKind ?? (d => DefDatabase<PawnKindDef>.GetNamedSilentFail(d) != null))(kind) ? (kind.Length == 0 ? "?" : kind) : null;
            }
            catch (Exception ex) { KmhLog.Warn($"Transfers: a pawn's data could not be read ({ex.GetType().Name})."); return "?"; }
        }

        internal static int NextId(string kind)
        {
            UniqueIDsManager ids = Find.UniqueIDsManager;
            switch (kind)
            {
                case "Hediff": return ids.GetNextHediffID();
                case "Gene": return ids.GetNextGeneID();
                case "Ability": return ids.GetNextAbilityID();
                default: return ids.GetNextThingID();
            }
        }

        // After loading: the parts this game's DLC expect, and its place in this colony.
        internal static void Settle(Pawn pawn, Status status)
        {
            if (pawn == null) return;
            PawnComponentsUtility.CreateInitialComponents(pawn);
            pawn.needs?.mood?.thoughts?.memories?.Memories?.RemoveAll(m => m == null || m is ISocialThought && m.otherPawn == null);
            if (pawn.Dead || pawn.guest == null) return;
            if (status == Status.Slave && !ModsConfig.IdeologyActive) status = Status.Prisoner;
            if (status == Status.Prisoner)
            {
                float resistance = pawn.guest.resistance, will = pawn.guest.will;
                Faction home = pawn.kindDef?.defaultFactionDef == null ? null : Find.FactionManager.FirstFactionOfDef(pawn.kindDef.defaultFactionDef);
                if (home != null && !home.IsPlayer) pawn.SetFactionDirect(home);
                pawn.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Prisoner);
                if (resistance >= 0f) pawn.guest.resistance = resistance;
                if (will >= 0f) pawn.guest.will = will;
            }
            else if (status == Status.Slave) pawn.guest.SetGuestStatus(Faction.OfPlayer, GuestStatus.Slave);
        }

        // For a pawn that comes home: its family, faith and titles are in this world, so they are looked up here.
        internal static bool ComingHome;

        internal static void KnowThisWorld(LoadedObjectDirectory ___loadedObjectDirectory)
        {
            if (!ComingHome || ___loadedObjectDirectory == null) return;
            LoadedObjectDirectory known = ___loadedObjectDirectory;
            void Know(ILoadReferenceable r) { try { if (r != null) known.RegisterLoaded(r); } catch (Exception) { } }
            foreach (Faction f in Find.FactionManager.AllFactions) Know(f);
            if (ModsConfig.IdeologyActive)
                foreach (Ideo i in Find.IdeoManager.IdeosListForReading) { Know(i); foreach (Precept p in i.PreceptsListForReading) Know(p); }
            foreach (Pawn p in PawnsFinder.All_AliveOrDead) Know(p);
        }

        internal static void Rejoin(Pawn pawn)
        {
            if (pawn?.relations == null) return;
            foreach (DirectPawnRelation r in pawn.relations.DirectRelations.ToList())
                if (r.def.reflexive && r.otherPawn?.relations != null && !r.otherPawn.relations.DirectRelationExists(r.def, pawn))
                    r.otherPawn.relations.DirectRelations.Add(new DirectPawnRelation(r.def, pawn, r.startTicks));
        }
    }
}
