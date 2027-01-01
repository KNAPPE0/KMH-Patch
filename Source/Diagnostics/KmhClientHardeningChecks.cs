using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KMHPatch.Features.Global;
using KMHPatch.SubProtocol;
using Newtonsoft.Json.Linq;
#if RWT_RT
using System.Net.Sockets;
using HarmonyLib;
using KMHPatch.Compat;
using KMHPatch.Patches;
using RTClient.Dialogs.Default;
using RTClient.Dialogs.ServerBrowser;
using RTClient.Managers;
using RTNetwork.Components;
using RTNetwork.Packets;
using RTNetwork.Packets.ServerBrowser;
using RTShared.Misc;
#endif

namespace KMHPatch.Diagnostics
{
    // Files stay under one temp folder (this runs in a player's game); not *SelfTest, or the runner runs it standalone.
    internal static class KmhClientHardeningChecks
    {
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;

        internal static void Run(List<(string, bool, string)> r)
        {
            string scratch = Path.Combine(Path.GetTempPath(), "kmh-harden-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(scratch);
            try
            {
                Guard(r, "global http", () => BoundedBody(r));
                Guard(r, "global timeout", () => TimeoutIsUnreachable(r));
                Guard(r, "directory", () => DirectorySnapshots(r, scratch));
                Guard(r, "server text", () => ServerSuppliedText(r, scratch));
                Guard(r, "guild name", () => GuildNamesDrawInert(r));
                Guard(r, "global dm", () => DmMapsLocked(r));
                Guard(r, "account", () => AccountWriteIsAtomic(r, scratch));
                Guard(r, "steam link", () => SteamLinkUrl(r));
                Guard(r, "enforcement text", () => EnforcementText(r));
                Guard(r, "video", () => VideoDownloadBounds(r, scratch));
                Guard(r, "subscribe", () => SubscribeShowsIds(r));
                Guard(r, "presence", () => PresenceNeedsTheDialledServer(r));
                Guard(r, "publish", () => PublishPartSize(r, scratch));
                Guard(r, "duplicate copies", () => DuplicateCopies(r));
                Guard(r, "data folder", () => DataFolderMove(r, scratch));
                Guard(r, "legacy folder", () => LegacyFolder(r, scratch));
                Guard(r, "entry points", () => EntryPoints(r));
                Guard(r, "restored items", () => RestoredItems(r));
                Guard(r, "server names", () => ServerNames(r));
                Guard(r, "workshop details", () => WorkshopDetails(r));
                Guard(r, "official standing", () => OfficialStanding(r));
                Guard(r, "client update", () => ClientUpdate(r));
                Guard(r, "lone surrogates", () => LoneSurrogates(r));
                Guard(r, "board notes", () => BoardNotes(r));
                Guard(r, "image eviction", () => ImageEviction(r));
                Guard(r, "pre-session", () => PreSession(r));
                Guard(r, "rwt dialogs", () => RwtDialogRedirect(r));
                Guard(r, "capability probe", () => CapabilityFallback(r));
                Guard(r, "mod profile backoff", () => ModProfileBackoff(r));
                Guard(r, "name format", () => NameFormatFollowsItsInputs(r));
                Guard(r, "browser list", () => BrowserListFollowsChoices(r));
                Guard(r, "dm pane", () => DmPaneMeasuresOncePerPage(r));
                Guard(r, "dm pane video", () => DmPaneVideo(r));
                Guard(r, "video retry and fallback", () => VideoRetryAndFallback(r));
                Guard(r, "comms dms and toasts", () => CommsDmsAndToasts(r));
                Guard(r, "builds", () => BuildsShown(r));
                Guard(r, "presence and sdk", () => PresenceAndSdk(r));
                Guard(r, "phase d lows", () => PhaseDLows(r));
                Guard(r, "deposit durability", () => DepositDurability(r, scratch));
                Guard(r, "phase f", () => PhaseFClient(r));
                Guard(r, "synced sites", () => SyncedSites(r));
                Guard(r, "world sweep", () => WorldSweep(r));
                Guard(r, "world hold", () => WorldHold(r));
                Guard(r, "large packets", () => LargePackets(r));
                Guard(r, "rwt transfers", () => RwtTransfers(r));
                Guard(r, "pawn parcels", () => PawnParcels(r));
                Guard(r, "world hold bounds", () => WorldHoldBounds(r));
                Guard(r, "rwt market", () => RwtMarket(r));
                Guard(r, "gravship takeoff", () => GravshipTakeoff(r));
                Guard(r, "private quest sites", () => PrivateQuestSites(r));
                Guard(r, "world placement", () => WorldPlacement(r));
                Guard(r, "rwt saves", () => RwtSaves(r, scratch));
                Guard(r, "api relink", () => ApiRelinkRehydrates(r));
#if RWT_RT
                Guard(r, "rwt browser", () => RwtBrowser(r));
                Guard(r, "rwt job queue", () => RwtJobQueue(r));
                Guard(r, "rwt fix hooks", () => RwtFixHooks(r));
#endif
            }
            finally { try { Directory.Delete(scratch, true); } catch (Exception) { } }
        }

        // RWT's copies of other players' sites must not count as the player's own in one-per-world rules.
        private static void SyncedSites(List<(string, bool, string)> r)
        {
            const string own = "synced sites: a site from the player's own quest is theirs, RWT's copy of another player's is not";
            if (Verse.Find.World == null || RimWorld.SitePartDefOf.AncientComplex == null || RimWorld.QuestScriptDefOf.AncientComplex_Mission == null)
            { r.Add(KmhSelfTestResult.Skipped(own, "needs a loaded game with Ideology")); return; }
            RimWorld.Planet.Site Complex(bool mine)
            {
                var s = (RimWorld.Planet.Site)RimWorld.Planet.WorldObjectMaker.MakeWorldObject(RimWorld.WorldObjectDefOf.Site);
                s.AddPart(new RimWorld.Planet.SitePart(s, RimWorld.SitePartDefOf.AncientComplex, new RimWorld.Planet.SitePartParams()));
                if (mine) s.questTags = new List<string> { "Quest1.site" };
                return s;
            }
            RimWorld.Planet.Site mineSite = Complex(true), copy = Complex(false);
            r.Add((own, KMHPatch.Patches.RwtSyncedSites.IsOwn(mineSite) && !KMHPatch.Patches.RwtSyncedSites.IsOwn(copy) && KMHPatch.Patches.RwtSyncedSites.IsAncientComplex(copy),
                   $"own {KMHPatch.Patches.RwtSyncedSites.IsOwn(mineSite)}, copy {KMHPatch.Patches.RwtSyncedSites.IsOwn(copy)}"));

            var none = new List<RimWorld.Quest>();
            var mission = new List<RimWorld.Quest> { new RimWorld.Quest { root = RimWorld.QuestScriptDefOf.AncientComplex_Mission } };
            bool othersOnly = KMHPatch.Patches.RwtSyncedSites.AncientComplexAllowed(new RimWorld.Planet.WorldObject[] { copy }, none, () => true).Accepted;
            bool ownBlocks = !KMHPatch.Patches.RwtSyncedSites.AncientComplexAllowed(new RimWorld.Planet.WorldObject[] { copy, mineSite }, none, () => true).Accepted;
            bool missionBlocks = !KMHPatch.Patches.RwtSyncedSites.AncientComplexAllowed(new RimWorld.Planet.WorldObject[] { copy }, mission, () => true).Accepted;
            bool noTile = !KMHPatch.Patches.RwtSyncedSites.AncientComplexAllowed(new RimWorld.Planet.WorldObject[0], none, () => false).Accepted;
            r.Add(("ancient complex: another player's complex does not block the ritual; the player's own complex, an active mission or no free tile still do",
                   othersOnly && ownBlocks && missionBlocks && noTile, $"others only {othersOnly}, own blocks {ownBlocks}, mission blocks {missionBlocks}, no tile {noTile}"));

            Func<System.Reflection.MethodBase, bool> ours = m => m != null && (HarmonyLib.Harmony.GetPatchInfo(m)?.Owners.Contains(Constants.HarmonyId) ?? false);
            bool patched = ours(HarmonyLib.AccessTools.Method(typeof(RimWorld.RitualAttachableOutcomeEffectWorker_DiscoverAncientComplex), "CanApplyNow"))
                        && ours(HarmonyLib.AccessTools.Method(typeof(RimWorld.QuestGen.QuestNode_Root_WorkSite), "AppearanceFrequency"));
            bool gate = !KMHPatch.Patches.Patch_DiscoverAncientComplex_OwnSites.UsesOwnRule(false, new RimWorld.Planet.WorldObject[] { copy })
                     && !KMHPatch.Patches.Patch_DiscoverAncientComplex_OwnSites.UsesOwnRule(true, new RimWorld.Planet.WorldObject[] { mineSite })
                     && KMHPatch.Patches.Patch_DiscoverAncientComplex_OwnSites.UsesOwnRule(true, new RimWorld.Planet.WorldObject[] { copy });
            r.Add(("ancient complex: patched, and only in an RWT session with another player's complex on the map; single player keeps vanilla's rule",
                   patched && gate, $"patched {patched}, gate {gate}"));

            float none5 = KMHPatch.Patches.RwtSyncedSites.WorkSiteScale(5, 0), same = KMHPatch.Patches.RwtSyncedSites.WorkSiteScale(3, 3), equal = KMHPatch.Patches.RwtSyncedSites.WorkSiteScale(5, 4);
            r.Add(("work sites: other players' copies no longer make the player's own work-site quests rarer",
                   Math.Abs(none5 - 10f) < 0.01f && Math.Abs(same - 1f) < 0.001f && Math.Abs(equal - 1f) < 0.001f, $"5 copies {none5}, all own {same}, 4 own of 5 {equal}"));
        }

        // RWT's login sweep must keep the player's own quest sites and mapped places, and nothing that is RWT's or another player's.
        private static void WorldSweep(List<(string, bool, string)> r)
        {
            const string keep = "world sweep: quest sites, quest-held settlements, open maps and anything off the surface survive RWT's login sweep; untagged sites, NPC settlements and RWT's copies do not";
            if (Verse.Find.World == null || Verse.Find.QuestManager == null) { r.Add(KmhSelfTestResult.Skipped(keep, "needs a loaded game")); return; }
            RimWorld.Planet.WorldObject Make(RimWorld.WorldObjectDef def, string tag)
            {
                RimWorld.Planet.WorldObject o = RimWorld.Planet.WorldObjectMaker.MakeWorldObject(def);
                if (tag != null) o.questTags = new List<string> { tag };
                return o;
            }
            var quests = new List<RimWorld.Quest>();
            var site = Make(RimWorld.WorldObjectDefOf.Site, "Quest9001.site");
            var plain = Make(RimWorld.WorldObjectDefOf.Site, null);
            var heldSite = Make(RimWorld.WorldObjectDefOf.Site, null);
            var town = Make(RimWorld.WorldObjectDefOf.Settlement, "Quest9001.site");
            var tradeTown = Make(RimWorld.WorldObjectDefOf.Settlement, "Quest9002.settlement");
            RimWorld.WorldObjectDef claimDef = Verse.DefDatabase<RimWorld.WorldObjectDef>.GetNamedSilentFail("ClaimableSite");
            var claim = claimDef == null ? null : Make(claimDef, "Quest9001.site");
            RimWorld.WorldObjectDef rtDef = Verse.DefDatabase<RimWorld.WorldObjectDef>.GetNamedSilentFail("RTSite");
            var rt = rtDef == null ? null : Make(rtDef, "Quest9001.site");
            RimWorld.Planet.PlanetLayer orbitLayer = System.Linq.Enumerable.FirstOrDefault(Verse.Find.WorldGrid.PlanetLayers.Values, l => l.Def != RimWorld.PlanetLayerDefOf.Surface);
            var orbital = Make(RimWorld.WorldObjectDefOf.Site, null);
            if (orbitLayer != null) orbital.Tile = new RimWorld.Planet.PlanetTile(0, orbitLayer);
            var held = new RimWorld.Quest { id = 9002 };
            held.AddPart(new RimWorld.QuestPart_SpawnWorldObject { worldObject = heldSite });
            HarmonyLib.AccessTools.Field(typeof(RimWorld.Quest), "acceptanceTick").SetValue(held, 1);
            var none = KMHPatch.Patches.Patch_RwtWorldSweep.Holds.From(quests);
            var open = KMHPatch.Patches.Patch_RwtWorldSweep.Holds.From(new List<RimWorld.Quest> { held });
            Func<RimWorld.Planet.WorldObject, KMHPatch.Patches.Patch_RwtWorldSweep.Holds, bool> kept = (o, h) => KMHPatch.Patches.Patch_RwtWorldSweep.OwnReason(o, h) != null;
            RimWorld.Planet.MapParent home = Verse.Find.CurrentMap?.Parent;
            bool tagged = kept(site, none) && (claim == null || kept(claim, none));
            bool untagged = !kept(plain, none) && !kept(plain, open);
            bool byQuest = kept(heldSite, open) && !kept(heldSite, none);
            bool npc = !kept(town, open) && kept(tradeTown, open) && !kept(tradeTown, none);
            bool copy = rt == null || !kept(rt, none);
            bool offSurface = orbitLayer == null || kept(orbital, none);
            bool mapped = home == null || KMHPatch.Patches.Patch_RwtWorldSweep.OwnReason(home, none) == "a map is open there";
            r.Add((keep, tagged && untagged && byQuest && npc && copy && offSurface && mapped,
                   $"quest site {tagged}, untagged {untagged}, held by an open quest {byQuest}, settlements only while an open quest holds them {npc}, RWT copy {copy}, off the surface {offSurface} (orbit layer {(orbitLayer != null)}), open map {mapped} (ClaimableSite {(claim != null)}, RTSite {(rt != null)})"));

            Type g = typeof(KMHPatch.Patches.Patch_RwtWorldSweep);
            MethodInfo enter = g.GetMethod("Enter", Hidden), enterCheck = g.GetMethod("EnterCheck", Hidden), leave = g.GetMethod("Leave", Hidden), keepOwn = g.GetMethod("KeepOwn", Hidden);
            bool Ask(RimWorld.Planet.WorldObject o) => (bool)keepOwn.Invoke(null, new object[] { o, null });
            void Done() => leave.Invoke(null, new object[] { null });
            bool Check(MethodBase m) { bool runs = (bool)enterCheck.Invoke(null, new object[] { m }); Done(); return runs; }
            MethodBase settlementCheck = typeof(string).GetMethod("Trim", Type.EmptyTypes), siteCheck = typeof(string).GetMethod("ToUpper", Type.EmptyTypes);
            site.Tile = new RimWorld.Planet.PlanetTile(4244, Verse.Find.WorldGrid.Surface);
            plain.Tile = new RimWorld.Planet.PlanetTile(4245, Verse.Find.WorldGrid.Surface);
            bool outside = Ask(site);
            bool alone = Check(settlementCheck) && Check(settlementCheck);
            enter.Invoke(null, null);
            bool inside, insidePlain, first, repeat, other, otherRepeat;
            try
            {
                inside = Ask(site);
                insidePlain = Ask(plain);
                first = Check(settlementCheck);
                repeat = Check(settlementCheck);
                other = Check(siteCheck);
                otherRepeat = Check(siteCheck);
            }
            finally { Done(); }
            bool after = Ask(site) && Check(settlementCheck);
            r.Add(("world sweep: a removal is refused only inside RWT's sweep; the game's own removals and anything after the sweep go through, and each settlement or site check runs once per sweep",
                   outside && !inside && insidePlain && after && first && !repeat && other && !otherRepeat && alone,
                   $"outside {outside}, inside refused {!inside}, untagged inside {insidePlain}, after {after}; checks: first {first}, repeat skipped {!repeat}, other check {other}, its repeat skipped {!otherRepeat}, outside a sweep every call {alone}"));

            // RWT's own candidate filters: what the guard keeps is never a candidate, so RWT neither removes nor reports it.
            const string filtersRow = "world sweep: RWT's settlement and site checks never pick what the guard keeps, and pick the rest as before";
            List<MethodInfo> filters = KMHPatch.Patches.Patch_RwtWorldSweep.Filters;
            if (!KMHPatch.Patches.Patch_RwtWorldSweep.Applied)
                r.Add(KmhSelfTestResult.Skipped(filtersRow, "no RimWorld Together sweep loaded"));
            else
            {
                MethodInfo bySettlement = filters.Find(m => m.Name.StartsWith("<SanitizeSettlements>", StringComparison.Ordinal));
                MethodInfo bySite = filters.Find(m => m.Name.StartsWith("<SanitizeSites>", StringComparison.Ordinal));
                bool Picks(MethodInfo f, RimWorld.Planet.WorldObject o)
                    => (bool)f.Invoke(f.IsStatic ? null : f.DeclaringType.GetField("<>9", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null), new object[] { o });
                var foreignTown = Make(RimWorld.WorldObjectDefOf.Settlement, null);
                foreignTown.Tile = new RimWorld.Planet.PlanetTile(4246, Verse.Find.WorldGrid.Surface);
                var orbitTown = Make(RimWorld.WorldObjectDefOf.Settlement, null);
                if (orbitLayer != null) orbitTown.Tile = new RimWorld.Planet.PlanetTile(1, orbitLayer);
                bool both = filters.Count == 2 && bySettlement != null && bySite != null;
                bool before = both && Picks(bySite, site) && (orbitLayer == null || Picks(bySettlement, orbitTown));
                bool skipsKept = false, picksRest = false;
                if (both)
                {
                    enter.Invoke(null, null);
                    try
                    {
                        skipsKept = !Picks(bySite, site) && (orbitLayer == null || !Picks(bySettlement, orbitTown));
                        picksRest = Picks(bySite, plain) && Picks(bySettlement, foreignTown);
                    }
                    finally { Done(); }
                }
                bool afterSweep = both && Picks(bySite, site);
                r.Add((filtersRow, both && before && skipsKept && picksRest && afterSweep,
                       $"filters found {filters.Count} ({string.Join(", ", filters.ConvertAll(m => m.Name))}); outside a sweep RWT's choice {before}, inside: kept quest site and orbit town left out {skipsKept}, untagged site and NPC town still picked {picksRest}, after {afterSweep} (orbit layer {(orbitLayer != null)})"));
            }

            RimWorld.Quest Lost(int id)
            {
                var q = new RimWorld.Quest { id = id };
                var s = new RimWorld.QuestPart_SpawnWorldObject { worldObject = null };
                HarmonyLib.AccessTools.Field(typeof(RimWorld.QuestPart_SpawnWorldObject), "spawned").SetValue(s, true);
                q.AddPart(s);
                HarmonyLib.AccessTools.Field(typeof(RimWorld.Quest), "acceptanceTick").SetValue(q, 1);
                return q;
            }
            var lost = Lost(9003);
            lost.AddPart(new RimWorld.QuestPart_QuestEnd { inSignal = "Quest9003.site.MapRemoved", outcome = RimWorld.QuestEndOutcome.Unknown });
            var noExit = Lost(9004);
            var chained = Lost(9005);
            chained.AddPart(new RimWorld.QuestPart_Pass { inSignal = "Quest9005.target.Destroyed", outSignal = "Quest9005.lost" });
            chained.AddPart(new RimWorld.QuestPart_Pass { inSignal = "Quest9005.lost", outSignal = "Quest9005.won" });
            chained.AddPart(new RimWorld.QuestPart_QuestEnd { inSignal = "Quest9005.won", outcome = RimWorld.QuestEndOutcome.Success });
            var present = Lost(9006);
            ((RimWorld.QuestPart_SpawnWorldObject)present.PartsListForReading[0]).worldObject = heldSite;
            var empty = new HashSet<string>();
            bool found = KMHPatch.Patches.Patch_RwtWorldSweep.LostItsSite(lost, o => false) && KMHPatch.Patches.Patch_RwtWorldSweep.SiteGoneExit(lost, empty) != null;
            bool tagAlive = KMHPatch.Patches.Patch_RwtWorldSweep.SiteGoneExit(lost, new HashSet<string> { "Quest9003.site" }) == null;
            bool siteHere = !KMHPatch.Patches.Patch_RwtWorldSweep.LostItsSite(present, o => o == heldSite) && KMHPatch.Patches.Patch_RwtWorldSweep.LostItsSite(present, o => false);
            bool noOwnEnd = KMHPatch.Patches.Patch_RwtWorldSweep.SiteGoneExit(noExit, empty) == null;
            bool throughPass = KMHPatch.Patches.Patch_RwtWorldSweep.SiteGoneExit(chained, empty) == "Quest9005.target.Destroyed";
            r.Add(("world sweep: only a quest whose site is gone and whose own end covers that site's loss, directly or through a pass step, is closed; a quest with its site, a live tag or no such end is left alone",
                   found && tagAlive && siteHere && noOwnEnd && throughPass, $"lost and ends {found}, tag still live {tagAlive}, site still here {siteHere}, no own end {noOwnEnd}, through a pass step {throughPass}"));

            const int T = 4242;
            RimWorld.Planet.PlanetTile surfaceT = new RimWorld.Planet.PlanetTile(T, Verse.Find.WorldGrid.Surface);
            var mine = Make(RimWorld.WorldObjectDefOf.Site, "Quest9001.site");
            var copySite = Make(RimWorld.WorldObjectDefOf.Site, null);
            var copyTown = Make(RimWorld.WorldObjectDefOf.Settlement, null);
            foreach (var o in new[] { mine, copySite, copyTown }) o.Tile = surfaceT;
            var onTile = new List<RimWorld.Planet.WorldObject> { mine, copySite, copyTown };
            bool siteCopy = KMHPatch.Patches.Patch_RwtRelayedRemovals.PickCopy(onTile, T, 1, null) == copySite;
            bool townCopy = KMHPatch.Patches.Patch_RwtRelayedRemovals.PickCopy(onTile, T, 0, null) == copyTown;
            bool spared = KMHPatch.Patches.Patch_RwtRelayedRemovals.PickCopy(new List<RimWorld.Planet.WorldObject> { mine, copyTown }, T, 1, null) == null;
            bool otherTile = KMHPatch.Patches.Patch_RwtRelayedRemovals.PickCopy(onTile, T + 1, 1, null) == null;
            r.Add(("relayed removals: another player's removal takes RWT's copy of that kind on that tile, never the player's quest site or another kind",
                   siteCopy && townCopy && spared && otherTile, $"site copy {siteCopy}, settlement copy {townCopy}, own quest site spared {spared}, other tile {otherTile}"));

            RimWorld.Planet.PlanetTile Orbit(int id) => new RimWorld.Planet.PlanetTile(id, orbitLayer);
            RimWorld.Planet.PlanetTile Ground(int id) => new RimWorld.Planet.PlanetTile(id, Verse.Find.WorldGrid.Surface);
            bool orbitSkip = orbitLayer == null || KMHPatch.Patches.Patch_RwtGravship.OrbitOnly(7, new[] { Orbit(7) });
            bool bothKept = orbitLayer == null || !KMHPatch.Patches.Patch_RwtGravship.OrbitOnly(7, new[] { Orbit(7), Ground(7) });
            bool surfaceSent = !KMHPatch.Patches.Patch_RwtGravship.OrbitOnly(7, new[] { Ground(7) });
            bool unknownSent = !KMHPatch.Patches.Patch_RwtGravship.OrbitOnly(8, new[] { Ground(7) });
            r.Add(("gravship sync: a colony number is kept out of RWT's registry only when this player's home with it is off the surface and none on the surface has it",
                   orbitSkip && bothKept && surfaceSent && unknownSent, $"orbit only {orbitSkip}, orbit and surface {bothKept}, surface {surfaceSent}, no home {unknownSent} (orbit layer {(orbitLayer != null)})"));

            var orphan = RimWorld.Planet.WorldObjectMaker.MakeWorldObject(RimWorld.WorldObjectDefOf.PocketMap) as RimWorld.Planet.PocketMapParent;
            var live = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(Verse.Find.World.pocketMaps, p => p?.Map != null));
            var entries = new List<RimWorld.Planet.PocketMapParent>(live) { orphan };
            var cleared = KMHPatch.Patches.Patch_RwtPocketMaps.ClearOrphans(entries);
            bool orphanGone = orphan != null && cleared.Count == 1 && cleared[0] == orphan && !entries.Contains(orphan);
            bool liveKept = entries.Count == live.Count && System.Linq.Enumerable.All(live, entries.Contains);
            bool homeNotPocket = Verse.Find.CurrentMap == null || !KMHPatch.Patches.Patch_RwtPocketMaps.OwnPocketMap(Verse.Find.CurrentMap);
            bool ownPocket = System.Linq.Enumerable.All(live, p => KMHPatch.Patches.Patch_RwtPocketMaps.OwnPocketMap(p.Map) == (p.sourceMap?.IsPlayerHome ?? false));
            r.Add(("pocket maps: an entry left without a map is cleared, live pocket maps stay, and only pocket maps of the player's homes count as theirs",
                   orphanGone && liveKept && homeNotPocket && ownPocket, $"orphan cleared {orphanGone}, live kept {liveKept} ({live.Count} live), home map not a pocket map {homeNotPocket}, own pocket maps {ownPocket}"));

            Verse.Map Pocket(Verse.Map source)
            {
                var entry = RimWorld.Planet.WorldObjectMaker.MakeWorldObject(RimWorld.WorldObjectDefOf.PocketMap) as RimWorld.Planet.PocketMapParent;
                entry.sourceMap = source;
                var m = new Verse.Map();
                m.info.parent = entry;
                return m;
            }
            Type pk = typeof(KMHPatch.Patches.Patch_RwtPocketMaps);
            Verse.Map gone = Pocket(null);
            var goneEntry = (RimWorld.Planet.PocketMapParent)gone.Parent;
            Verse.Find.World.pocketMaps.Add(goneEntry);
            bool entryLeft;
            try { pk.GetMethod("DropEntry", Hidden).Invoke(null, new object[] { gone }); }
            finally { entryLeft = Verse.Find.World.pocketMaps.Remove(goneEntry); }
            Verse.Map homeMap = Verse.Find.CurrentMap != null && Verse.Find.CurrentMap.IsPlayerHome ? Verse.Find.CurrentMap : null;
            bool quitKeeps = true;
            if (homeMap != null)
            {
                Verse.Map own = Pocket(homeMap), stray = Pocket(null), foreign = new Verse.Map();
                object[] quitArgs = { new[] { own, stray, foreign } };
                pk.GetMethod("KeepOwnPocketMaps", Hidden).Invoke(null, quitArgs);
                var quitList = (Verse.Map[])quitArgs[0];
                quitKeeps = quitList.Length == 2 && Array.IndexOf(quitList, own) < 0 && Array.IndexOf(quitList, stray) >= 0 && Array.IndexOf(quitList, foreign) >= 0;
            }
            r.Add(("pocket maps: removing a pocket map takes its world entry, and RWT's quit keeps only the pocket maps of the player's homes",
                   !entryLeft && quitKeeps, $"entry removed with its map {!entryLeft}, quit list keeps own pocket maps {quitKeeps} (home map {(homeMap != null)})"));

#if RWT_RT
            Func<MethodBase, bool> ours = m => m != null && (HarmonyLib.Harmony.GetPatchInfo(m)?.Owners.Contains(Constants.HarmonyId) ?? false);
            Type pm = HarmonyLib.AccessTools.TypeByName("RTClient.PacketManagers.PM_WorldObject");
            Type ps = HarmonyLib.AccessTools.TypeByName("RTClient.PacketManagers.PM_Settlements");
            bool hooked = KMHPatch.Patches.Patch_RwtWorldSweep.Applied && KMHPatch.Patches.Patch_RwtRelayedRemovals.Applied && KMHPatch.Patches.Patch_RwtGravship.Applied
                       && ours(HarmonyLib.AccessTools.Method(typeof(RimWorld.Planet.WorldObjectsHolder), "Remove"))
                       && (pm == null || (ours(HarmonyLib.AccessTools.Method(pm, "ClearAllObjects")) && ours(HarmonyLib.AccessTools.Method(pm, "RemoveWorldObject"))))
                       && (ps == null || ours(HarmonyLib.AccessTools.Method(ps, "SendNewPlayerSettlement")));
            Type rm = HarmonyLib.AccessTools.TypeByName("RTClient.Managers.RimworldManager");
            bool pocketHooked = KMHPatch.Patches.Patch_RwtPocketMaps.Applied && ours(HarmonyLib.AccessTools.Method(typeof(Verse.Game), "DeinitAndRemoveMap"))
                                && ours(HarmonyLib.AccessTools.Method(typeof(RimWorld.GravshipUtility), "AbandonMap"))
                                && (rm == null || ours(HarmonyLib.AccessTools.Method(rm, "GetLoadedForeignMaps")));
            r.Add(("world sweep: the guards are on RWT's login sweep, its relayed removals, its settlement registry, its quit and the gravship takeoff in this build", hooked && pocketHooked,
                   $"sweep {KMHPatch.Patches.Patch_RwtWorldSweep.Applied}, removals {KMHPatch.Patches.Patch_RwtRelayedRemovals.Applied}, gravship {KMHPatch.Patches.Patch_RwtGravship.Applied}, pocket maps {pocketHooked}, PM_WorldObject {(pm != null)}, RimworldManager {(rm != null)}"));
#endif
        }

        private static readonly List<object> _replayed = new List<object>();
        private static void Replay(object x) => _replayed.Add(x);

        // Changes held while the world loads replay in arrival order, and nothing overtakes a held one.
        private static void WorldHold(List<(string, bool, string)> r)
        {
            Type h = typeof(KMHPatch.Patches.Patch_RwtWorldHold);
            MethodInfo hold = h.GetMethod("Hold", Hidden), replay = typeof(KmhClientHardeningChecks).GetMethod(nameof(Replay), Hidden);
            bool Ask(object x) => (bool)hold.Invoke(null, new object[] { replay, null, new[] { x } });
            _replayed.Clear();
            bool loadingHeld, settledQueued, passThrough;
            int waiting;
            try
            {
                KMHPatch.Patches.Patch_RwtWorldHold.ResetForTest();
                KMHPatch.Patches.Patch_RwtWorldHold.ReadyForTest = () => false;
                loadingHeld = !Ask(1) && !Ask(2);
                KMHPatch.Patches.Patch_RwtWorldHold.ReadyForTest = () => true;
                settledQueued = !Ask(3);
                waiting = KMHPatch.Patches.Patch_RwtWorldHold.Waiting;
                KMHPatch.Patches.Patch_RwtWorldHold.Pump();
                passThrough = Ask(4);
            }
            finally { KMHPatch.Patches.Patch_RwtWorldHold.ResetForTest(); }
            bool inOrder = _replayed.Count == 3 && (int)_replayed[0] == 1 && (int)_replayed[1] == 2 && (int)_replayed[2] == 3;
            r.Add(("world packets: changes that arrive while the world loads wait, replay in arrival order once it has loaded, and none overtakes a held one",
                   loadingHeld && settledQueued && waiting == 3 && inOrder && passThrough,
                   $"held while loading {loadingHeld}, queued behind held ones {settledQueued}, waiting {waiting}, replayed [{string.Join(",", _replayed)}], straight through after {passThrough}"));
        }

        private static void LargePackets(List<(string, bool, string)> r)
        {
            byte[] Head(int length) => BitConverter.GetBytes(length);
            const int MiB = 1024 * 1024;
            bool small = !KMHPatch.Patches.Patch_RwtLargePackets.Allows(Head(MiB));
            bool large = KMHPatch.Patches.Patch_RwtLargePackets.Allows(Head(16 * MiB)) && KMHPatch.Patches.Patch_RwtLargePackets.Allows(Head(64 * MiB - 1));
            bool capped = !KMHPatch.Patches.Patch_RwtLargePackets.Allows(Head(64 * MiB)) && !KMHPatch.Patches.Patch_RwtLargePackets.Allows(Head(-1));
            bool malformed = !KMHPatch.Patches.Patch_RwtLargePackets.Allows(null) && !KMHPatch.Patches.Patch_RwtLargePackets.Allows(new byte[2]);
            int timeout;
            bool keepAlive;
            using (var tcp = new System.Net.Sockets.TcpClient())
            {
                KMHPatch.Patches.Patch_RwtLargePackets.Arm(tcp);
                timeout = tcp.ReceiveTimeout;
                keepAlive = Convert.ToInt32(tcp.Client.GetSocketOption(System.Net.Sockets.SocketOptionLevel.Socket, System.Net.Sockets.SocketOptionName.KeepAlive)) != 0;
            }
            r.Add(("large packets: 16 to 64 MiB pass where RimWorld Together stopped, nothing past 64 MiB or malformed does, and a link has keepalive and a read timeout",
                   small && large && capped && malformed && timeout == KMHPatch.Patches.Patch_RwtLargePackets.DeadLinkMs && keepAlive,
                   $"under 16 MiB left to RWT {small}, 16-64 MiB {large}, 64 MiB and negative refused {capped}, malformed {malformed}, read timeout {timeout} ms, keepalive {keepAlive}"));
        }

        private static void RwtTransfers(List<(string, bool, string)> r)
        {
            string a = KMHPatch.Patches.KmhManifestHash.Of(new List<string> { "Silver x120", "MealSimple x10 (Zoë)" }, new List<string> { "Ada" });
            string empty = KMHPatch.Patches.KmhManifestHash.Of(new List<string>(), new List<string>());
            string moved = KMHPatch.Patches.KmhManifestHash.Of(new List<string> { "Silver x120" }, new List<string> { "MealSimple x10 (Zoë)", "Ada" });
            r.Add(("transfers: the manifest digest is byte for byte the server's",
                   a == "97ff9d98d2d325ccac1a145db486301b" && empty == "59a9c6d7704ce9dd1c521fb0a0d56350" && moved == "3bdd0ad04fe649a0a887c12f58fc3f01",
                   $"two things one pawn {a}, empty {empty}, a thing moved to pawns {moved}"));

            const int Req = KMHPatch.Patches.Patch_RwtTransfers.Request, Acc = KMHPatch.Patches.Patch_RwtTransfers.Accept,
                      Rej = KMHPatch.Patches.Patch_RwtTransfers.Reject, Counter = KMHPatch.Patches.Patch_RwtTransfers.ReRequest;
            Func<int, string, string, bool, string> reply = KMHPatch.Patches.Patch_RwtTransfers.ReplyVerdict;
            const string pass = KMHPatch.Patches.Patch_RwtTransfers.Pass, ignore = KMHPatch.Patches.Patch_RwtTransfers.Ignore, refuse = KMHPatch.Patches.Patch_RwtTransfers.RefuseCounter;
            bool request = reply(Req, "x", null, false) == pass;
            bool own = reply(Acc, "h", "h", false) == pass && reply(Rej, "h", "h", false) == pass;
            bool foreign = reply(Acc, "h", "other", false) == ignore && reply(Rej, "h", null, false) == ignore;
            bool counterOwn = reply(Counter, null, null, true) == pass;
            bool counterStray = reply(Counter, null, null, false) == refuse;
            r.Add(("transfers: a reply reaches only the transfer whose manifest it carries, and a counter-offer only this player's own open trade",
                   request && own && foreign && counterOwn && counterStray,
                   $"request {request}, matching reply {own}, foreign or late reply ignored {foreign}, counter to own trade {counterOwn}, stray counter refused back {counterStray}"));

            Func<bool, bool, bool, bool, bool, string> ask = KMHPatch.Patches.Patch_RwtTransfers.RequestVerdict;
            bool returned = ask(true, false, false, false, true) == KMHPatch.Patches.Patch_RwtTransfers.PlaceReturned;
            bool held = ask(true, false, true, false, false) == KMHPatch.Patches.Patch_RwtTransfers.HoldIt && ask(true, false, false, true, false) == KMHPatch.Patches.Patch_RwtTransfers.HoldIt;
            bool free = ask(true, false, false, false, false) == KMHPatch.Patches.Patch_RwtTransfers.ToRwt;
            bool declined = ask(false, true, true, false, false) == KMHPatch.Patches.Patch_RwtTransfers.DeclineTrade && ask(false, true, false, true, false) == KMHPatch.Patches.Patch_RwtTransfers.DeclineTrade;
            bool tradeFree = ask(false, true, false, false, false) == KMHPatch.Patches.Patch_RwtTransfers.ToRwt;
            r.Add(("transfers: a gift is never left to RWT while it would destroy it - a returned one is placed, a busy or auto-rejecting colony holds it; a trade then goes back",
                   returned && held && free && declined && tradeFree,
                   $"returned gift placed {returned}, held while busy or auto-reject {held}, free gift to RWT {free}, busy trade declined back {declined}, free trade to RWT {tradeFree}"));

            // Two identical gifts are two ids: each packet takes the next id asked for with its contents, and an id the server will not send is dropped.
            var expected = new Dictionary<string, List<string>>();
            KMHPatch.Patches.Patch_RwtTransfers.Expect(expected, "h1", "a");
            KMHPatch.Patches.Patch_RwtTransfers.Expect(expected, "h1", "b");
            KMHPatch.Patches.Patch_RwtTransfers.Expect(expected, "h1", "a");
            KMHPatch.Patches.Patch_RwtTransfers.Expect(expected, "h2", "c");
            KMHPatch.Patches.Patch_RwtTransfers.Forget(expected, "c");
            Func<string, string> next = h => KMHPatch.Patches.Patch_RwtTransfers.TakeExpected(expected, h);
            bool paired = next("h1") == "a" && next("h1") == "b" && next("h1") == "" && next("h2") == "" && next(null) == "" && expected.Count == 0;
            Func<string, string, string> have = KMHPatch.Patches.Patch_RwtTransfers.HaveOutcome;
            const string Got = KMHPatch.Patches.WorldComponent_KmhTransfers.Received, Held = KMHPatch.Patches.WorldComponent_KmhTransfers.Queued;
            bool answered = have(Got, "placed") == "placed" && have(Got, "returned") == "returned" && have(Got, "") == "placed" && have(Held, "") == "held" && have(null, null) == null;
            Func<int, bool, bool> traded = KMHPatch.Patches.Patch_RwtTransfers.TradeAnswer;
            bool tradeAck = traded(Rej, true) && traded(KMHPatch.Patches.Patch_RwtTransfers.ReAccept, true) && traded(KMHPatch.Patches.Patch_RwtTransfers.ReReject, true)
                            && !traded(Rej, false) && !traded(Acc, true) && !traded(Req, true) && !traded(Counter, true) && !traded(KMHPatch.Patches.Patch_RwtTransfers.Recover, true);
            // Without its hooks a game can neither answer an announcement nor confirm a save, so it does not claim to.
            PropertyInfo hooked = typeof(KMHPatch.Patches.Patch_RwtTransfers).GetProperty("Applied", BindingFlags.NonPublic | BindingFlags.Static);
            bool applied0 = KMHPatch.Patches.Patch_RwtTransfers.Applied, declared;
            try
            {
                hooked.SetValue(null, false);
                declared = !KMHPatch.SubProtocol.KmhClientCapabilities.All.Contains(KMHPatch.SubProtocol.KmhClientCapabilities.RwtTransfers);
                hooked.SetValue(null, true);
                declared = declared && KMHPatch.SubProtocol.KmhClientCapabilities.All.Contains(KMHPatch.SubProtocol.KmhClientCapabilities.RwtTransfers);
            }
            finally { hooked.SetValue(null, applied0); }
            r.Add(("transfers: an announced gift is asked for only when this save lacks its id, identical packets take their ids in order, and only a trade answer is confirmed after a save",
                   paired && answered && tradeAck && declared,
                   $"ids paired in order, repeats and dropped ids ignored {paired}; announcement answered placed/returned/held or asked for {answered}; trade answers confirmed, nothing else {tradeAck}; declared only when hooked {declared}"));

            const int TradeMode = KMHPatch.Patches.Patch_RwtTransfers.Trade, Rebound = KMHPatch.Patches.Patch_RwtTransfers.Rebound;
            Func<int, bool, bool, bool> stale = KMHPatch.Patches.Patch_RwtTransfers.StaleCounter;
            Func<bool, int, int, bool, bool> putBack = KMHPatch.Patches.Patch_RwtTransfers.PutsBackBeforeSave;
            bool staleRefused = stale(Rebound, false, false) && stale(Rebound, true, true) && !stale(Rebound, true, false) && !stale(TradeMode, false, true) && !stale(KMHPatch.Patches.Patch_RwtTransfers.Gift, false, true);
            bool offerBack = putBack(true, TradeMode, Req, false) && !putBack(true, Rebound, Counter, false) && !putBack(true, KMHPatch.Patches.Patch_RwtTransfers.Gift, Req, false)
                             && !putBack(false, TradeMode, Req, false) && !putBack(true, TradeMode, Req, true);
            r.Add(("transfers: a counter-offer cannot be accepted once its trade is closed, and a lost connection's save first puts back only this player's own open offer",
                   staleRefused && offerBack, $"closed counter-offer refused, open one allowed {staleRefused}; own open offer put back, counter-offers, gifts and closed trades left {offerBack}"));

            var esc = new KMHPatch.Patches.WorldComponent_KmhTransfers(null);
            var e = esc.Add(KMHPatch.Patches.WorldComponent_KmhTransfers.Queued, 0, 1, 2, new[] { "Silver x5" }, new string[0]);
            bool named = e.Hash == KMHPatch.Patches.KmhManifestHash.Of(new List<string> { "Silver x5" }, new List<string>());
            bool once = esc.Take(KMHPatch.Patches.WorldComponent_KmhTransfers.Queued, e.Hash) == e && esc.Take(KMHPatch.Patches.WorldComponent_KmhTransfers.Queued, e.Hash) == null;
            for (int i = 0; i < 45; i++) esc.Remember(KMHPatch.Patches.WorldComponent_KmhTransfers.Sent, "s" + i, 0, 1, 2);
            esc.Remember(KMHPatch.Patches.WorldComponent_KmhTransfers.Sent, "s44", 0, 1, 2);
            bool newest = esc.Count(KMHPatch.Patches.WorldComponent_KmhTransfers.Sent) == 40 && !esc.Has(KMHPatch.Patches.WorldComponent_KmhTransfers.Sent, "s4")
                          && esc.Has(KMHPatch.Patches.WorldComponent_KmhTransfers.Sent, "s5") && esc.Has(KMHPatch.Patches.WorldComponent_KmhTransfers.Sent, "s44");
            r.Add(("transfers: a held gift is named by its manifest and taken once, and the sent list keeps the newest 40 without repeats", named && once && newest,
                   $"named by manifest {named}, taken once {once}, newest 40 kept {newest} ({esc.Count(KMHPatch.Patches.WorldComponent_KmhTransfers.Sent)})"));

            // The save counts copies: two identical gifts with their own ids are two entries, the same id twice is one.
            var copies = new KMHPatch.Patches.WorldComponent_KmhTransfers(null);
            copies.Remember(Got, "same", 0, 1, 2, "placed", "t:1");
            copies.Remember(Got, "same", 0, 1, 2, "placed", "t:2");
            copies.Remember(Got, "same", 0, 1, 2, "placed", "t:2");
            copies.Add(Held, 0, 1, 2, new[] { "Silver x5" }, new string[0], id: "t:3");
            copies.Remember(Got, "legacy", 0, 1, 2, "placed");
            copies.Remember(Got, "legacy", 0, 1, 2, "placed");
            bool perCopy = copies.Count(Got) == 3 && copies.ById("t:1")?.Kind == Got && copies.ById("t:2")?.Kind == Got && copies.ById("t:3")?.Kind == Held
                           && copies.ById("t:4") == null && copies.ById("") == null;
            r.Add(("transfers: the save keeps one entry per delivered copy by its id, so a second identical gift is never taken for the first",
                   perCopy, $"two ids two entries, one id once, held copy found by id, unknown id none, id-less copies by contents {perCopy} ({copies.Count(Got)} received)"));

            var acks = new List<string>();
            KMHPatch.Patches.Patch_RwtTransfers.ResetAcksForTest();
            KMHPatch.Patches.Patch_RwtTransfers.AckForTest = (h, o) => acks.Add(h + ":" + o);
            try
            {
                KMHPatch.Patches.Patch_RwtTransfers.AckAfterSave("t:1", "g1", "placed", save: false);
                KMHPatch.Patches.Patch_RwtTransfers.AckAfterSave("t:2", "g2", "returned", save: false);
                KMHPatch.Patches.Patch_RwtTransfers.AckAfterSave("", "g3", "traded", save: false);
                bool waits = acks.Count == 0 && KMHPatch.Patches.Patch_RwtTransfers.AcksWaiting == 3;
                KMHPatch.Patches.Patch_RwtTransfers.AfterSaveSent();
                bool sent = string.Join(",", acks) == "t:1:placed,t:2:returned,g3:traded" && KMHPatch.Patches.Patch_RwtTransfers.AcksWaiting == 0;
                KMHPatch.Patches.Patch_RwtTransfers.AfterSaveSent();
                bool onlyOnce = acks.Count == 3;
                r.Add(("transfers: a placed or declined gift, and a trade answer, is confirmed to the server only behind the upload of the save that holds it, by its id where it has one",
                       waits && sent && onlyOnce,
                       $"waits for the save {waits}, sent in order after it, by id {sent}, sent once {onlyOnce}"));
            }
            finally
            {
                KMHPatch.Patches.Patch_RwtTransfers.AckForTest = null;
                KMHPatch.Patches.Patch_RwtTransfers.ResetAcksForTest();
            }

            var rwt = new List<string>();
            var caps = KMHPatch.SubProtocol.KmhCapabilities.SaveForTest();
            bool suppress0 = KMHPatch.SubProtocol.KmhDispatcher.SuppressSendForTest;
            int suppressed0 = KMHPatch.SubProtocol.KmhDispatcher.SuppressedSendCount;
            try
            {
                KMHPatch.Patches.Patch_RwtTransfers.RwtSendForTest = (kind, data) => { rwt.Add(kind + " " + Newtonsoft.Json.JsonConvert.SerializeObject(data)); return true; };
                KMHPatch.SubProtocol.KmhDispatcher.SuppressSendForTest = true;
                KMHPatch.SubProtocol.KmhCapabilities.Apply(KMHPatch.SubProtocol.KmhCapabilities.RwtTransfers, true);
                KMHPatch.Patches.Patch_RwtTransfers.AckAfterSave("t:5", "g5", "placed", save: false);
                KMHPatch.Patches.Patch_RwtTransfers.AckAfterSave("", "g6", "traded", save: false);
                KMHPatch.Patches.Patch_RwtTransfers.AckAfterSave("t:7", "g7", "held", save: false);
                KMHPatch.Patches.Patch_RwtTransfers.AfterSaveSent();
                string ack = KMHPatch.SubProtocol.KmhProtocol.Kind.RwtTransferAck;
                bool onRwt = rwt.Count == 2 && rwt[0] == ack + " {\"i\":\"t:5\",\"h\":\"g5\",\"o\":\"placed\"}" && rwt[1] == ack + " {\"i\":\"\",\"h\":\"g6\",\"o\":\"traded\"}";
                bool heldApart = KMHPatch.SubProtocol.KmhDispatcher.SuppressedSendCount == suppressed0 + 1;
                KMHPatch.SubProtocol.KmhCapabilities.Apply("", true);
                KMHPatch.Patches.Patch_RwtTransfers.AckAfterSave("t:8", "g8", "placed", save: false);
                KMHPatch.Patches.Patch_RwtTransfers.AfterSaveSent();
                bool quiet = rwt.Count == 2 && KMHPatch.SubProtocol.KmhDispatcher.SuppressedSendCount == suppressed0 + 1;
                r.Add(("transfers: a confirmation that lets the server drop its copy goes on RWT's own connection, behind the save upload; \"held\" goes on the Colony Nexus link",
                       onRwt && heldApart && quiet, $"placed and traded on RWT's connection in order {onRwt} [{string.Join(" | ", rwt)}], held on the link {heldApart}, nothing without the server's support {quiet}"));
            }
            finally
            {
                KMHPatch.Patches.Patch_RwtTransfers.RwtSendForTest = null;
                KMHPatch.SubProtocol.KmhDispatcher.SuppressSendForTest = suppress0;
                KMHPatch.SubProtocol.KmhCapabilities.RestoreForTest(caps);
                KMHPatch.Patches.Patch_RwtTransfers.ResetAcksForTest();
            }
        }

        // A placed payment or purchase is marked before the save that follows; the capability is declared only when hooked.
        private static void RwtMarket(List<(string, bool, string)> r)
        {
            const string name = "rwt market: a placed payment or purchase is marked and saved, nothing when the server cannot hold it, and the capability follows the hooks";
            Type pkt = HarmonyLib.AccessTools.TypeByName("RTNetwork.Packets.PKT_Market"), entry = HarmonyLib.AccessTools.TypeByName("RTShared.Files.Marketplace.MarketEntry");
            if (!KMHPatch.Patches.Patch_RwtMarket.Applied || pkt == null || entry == null) { r.Add(KmhSelfTestResult.Skipped(name, "this RWT build's market is not hooked")); return; }
            var sent = new List<string>();
            int saves = 0;
            var caps = KMHPatch.SubProtocol.KmhCapabilities.SaveForTest();
            var applied = HarmonyLib.AccessTools.Property(typeof(KMHPatch.Patches.Patch_RwtMarket), nameof(KMHPatch.Patches.Patch_RwtMarket.Applied));
            try
            {
                KMHPatch.Patches.Patch_RwtMarket.SendForTest = (kind, data) => { sent.Add(kind + " " + Newtonsoft.Json.JsonConvert.SerializeObject(data)); return true; };
                KMHPatch.Patches.Patch_RwtMarket.SaveForTest = _ => saves++;
                object Packet(int pay, string id)
                {
                    object p = Activator.CreateInstance(pkt);
                    HarmonyLib.AccessTools.Property(pkt, "Payment").SetValue(p, pay);
                    var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(entry));
                    if (id != null)
                    {
                        object e = Activator.CreateInstance(entry);
                        HarmonyLib.AccessTools.Property(entry, "Identifier").SetValue(e, id);
                        list.Add(e);
                    }
                    HarmonyLib.AccessTools.Property(pkt, "Entries").SetValue(p, list);
                    return p;
                }
                KMHPatch.SubProtocol.KmhCapabilities.Apply(KMHPatch.SubProtocol.KmhCapabilities.RwtMarket, true);
                KMHPatch.Patches.Patch_RwtMarket.AfterPayment(Packet(300, null));
                KMHPatch.Patches.Patch_RwtMarket.AfterPayment(Packet(0, null));
                KMHPatch.Patches.Patch_RwtMarket.AfterBuy(Packet(0, "listing-7"));
                bool marked = sent.Count == 2 && sent[0] == KMHPatch.SubProtocol.KmhProtocol.Kind.RwtMarketPlacing + " {\"k\":\"pay\",\"n\":300}"
                              && sent[1] == KMHPatch.SubProtocol.KmhProtocol.Kind.RwtMarketPlacing + " {\"k\":\"buy\",\"id\":\"listing-7\"}" && saves == 2;
                KMHPatch.SubProtocol.KmhCapabilities.Apply("", true);
                KMHPatch.Patches.Patch_RwtMarket.AfterPayment(Packet(300, null));
                bool quiet = sent.Count == 2 && saves == 2;
                bool declared = KMHPatch.SubProtocol.KmhClientCapabilities.All.Contains(KMHPatch.SubProtocol.KmhClientCapabilities.RwtMarket);
                applied.SetValue(null, false);
                bool withheld = !KMHPatch.SubProtocol.KmhClientCapabilities.All.Contains(KMHPatch.SubProtocol.KmhClientCapabilities.RwtMarket);
                applied.SetValue(null, true);
                bool control = KMHPatch.SubProtocol.KmhDispatcher.IsTransportControlKind(KMHPatch.SubProtocol.KmhProtocol.Kind.RwtMarketPlacing);
                r.Add((name, marked && quiet && declared && withheld && control, $"marked and saved={marked} [{string.Join(" | ", sent)}], nothing without the server's support={quiet}, declared={declared}, withheld without the hooks={withheld}, rides chat with the fallback off={control}"));
            }
            finally
            {
                applied.SetValue(null, true);
                KMHPatch.Patches.Patch_RwtMarket.SendForTest = null;
                KMHPatch.Patches.Patch_RwtMarket.SaveForTest = null;
                KMHPatch.SubProtocol.KmhCapabilities.RestoreForTest(caps);
            }
        }

        // The hold is bounded, and a change held from an earlier connection is never applied to the next session's world.
        private static void WorldHoldBounds(List<(string, bool, string)> r)
        {
            MethodInfo hold = typeof(KMHPatch.Patches.Patch_RwtWorldHold).GetMethod("Hold", Hidden), replay = typeof(KmhClientHardeningChecks).GetMethod(nameof(Replay), Hidden);
            bool Ask(object x) => (bool)hold.Invoke(null, new object[] { replay, null, new[] { x } });
            _replayed.Clear();
            int byCount, byBytes, missedByCap = -1, missedStale = -1, dropped0 = KMHPatch.Patches.Patch_RwtWorldHold.Dropped;
            string replayedNow;
            try
            {
                KMHPatch.Patches.Patch_RwtWorldHold.ResetForTest();
                KMHPatch.Patches.Patch_RwtWorldHold.ReadyForTest = () => false;
                KMHPatch.Patches.Patch_RwtWorldHold.CountCap = 3;
                for (int i = 1; i <= 5; i++) Ask(i);
                byCount = KMHPatch.Patches.Patch_RwtWorldHold.Waiting;
                KMHPatch.Patches.Patch_RwtWorldHold.MissedForTest = n => missedByCap = n;
                KMHPatch.Patches.Patch_RwtWorldHold.ReadyForTest = () => true;
                KMHPatch.Patches.Patch_RwtWorldHold.Pump();
                _replayed.Clear();
                KMHPatch.Patches.Patch_RwtWorldHold.ResetForTest();
                KMHPatch.Patches.Patch_RwtWorldHold.ReadyForTest = () => false;
                KMHPatch.Patches.Patch_RwtWorldHold.BytesCap = 25;
                for (int i = 0; i < 3; i++) Ask(new byte[10]);
                byBytes = KMHPatch.Patches.Patch_RwtWorldHold.Waiting;
                KMHPatch.Patches.Patch_RwtWorldHold.ResetForTest();
                object before = new object(), now = new object();
                KMHPatch.Patches.Patch_RwtWorldHold.ReadyForTest = () => false;
                KMHPatch.Patches.Patch_RwtWorldHold.LinkForTest = () => before;
                Ask(7);
                KMHPatch.Patches.Patch_RwtWorldHold.LinkForTest = () => now;
                Ask(8);
                KMHPatch.Patches.Patch_RwtWorldHold.MissedForTest = n => missedStale = n;
                KMHPatch.Patches.Patch_RwtWorldHold.ReadyForTest = () => true;
                KMHPatch.Patches.Patch_RwtWorldHold.Pump();
                replayedNow = string.Join(",", _replayed);
            }
            finally { KMHPatch.Patches.Patch_RwtWorldHold.ResetForTest(); }
            int dropped = KMHPatch.Patches.Patch_RwtWorldHold.Dropped - dropped0;
            bool idle = !KMHPatch.Patches.Patch_RwtWorldHold.LoadThreadRunning() || Verse.LongEventHandler.AnyEventNowOrWaiting;
            r.Add(("world packets: the hold keeps at most its count and byte caps, dropping the oldest and telling the player how many, and a change held from an earlier connection is dropped, not replayed",
                   byCount == 3 && missedByCap == 2 && byBytes == 2 && replayedNow == "8" && missedStale == -1 && dropped == 4 && idle,
                   $"after 5 with a cap of 3: {byCount}, player told of {missedByCap}; after 30 bytes with a cap of 25: {byBytes}; replayed [{replayedNow}], told of a stale drop {missedStale != -1}; dropped {dropped} of 4; no load thread while idle {idle}"));
        }

        // Only RWT's own abandon report or 1.7's null pocket-map read, after the old map is gone, lets a failed takeoff go on.
        private static void GravshipTakeoff(List<(string, bool, string)> r)
        {
            string ns = KMHPatch.RwtCompat.ClientNsRoot;
            Func<Type, string, string, bool> known = KMHPatch.Patches.Patch_RwtGravship.KnownFault;
            bool rwt = known(typeof(InvalidOperationException), "   at " + ns + ".PacketManagers.PM_Settlements.AbandonSettlement(Int32 tile)\n   at RimWorld.GravshipUtility.AbandonMap(Map map)", ns);
            bool pocket = known(typeof(NullReferenceException), "   at Verse.Game.DeinitAndRemoveMap(Map map, Boolean notifyPlayer)\n   at RimWorld.Planet.MapParent.Abandon(Boolean wasGravshipLaunch)", ns);
            bool modNre = !known(typeof(NullReferenceException), "   at SomeMod.Patch.MapRemoved(Map map)\n   at Verse.Game.DeinitAndRemoveMap(Map map, Boolean notifyPlayer)", ns);
            bool otherType = !known(typeof(InvalidOperationException), "   at Verse.Game.DeinitAndRemoveMap(Map map, Boolean notifyPlayer)", ns);
            bool lookalike = !known(typeof(Exception), "   at Not" + ns + ".Thing.Do()", ns);
            bool noStack = !known(typeof(NullReferenceException), null, ns);
            bool liveMap = Verse.Find.CurrentMap == null || !KMHPatch.Patches.Patch_RwtGravship.TakeoffCanGoOn(Verse.Find.CurrentMap);
            bool noShip = Verse.Find.World == null || !KMHPatch.Patches.Patch_RwtGravship.TakeoffCanGoOn(null);
            bool ran = false, flyingMapKept = false, flyingMapGone = false;
            var controller = Verse.Find.World?.GetComponent<Verse.WorldComponent_GravshipController>();
            FieldInfo ship = HarmonyLib.AccessTools.Field(typeof(Verse.WorldComponent_GravshipController), "gravship");
            FieldInfo landing = HarmonyLib.AccessTools.Field(typeof(Verse.WorldComponent_GravshipController), "landingTile");
            if (controller != null && ship != null && landing != null && Verse.Find.CurrentMap != null)
            {
                object ship0 = ship.GetValue(controller), landing0 = landing.GetValue(controller);
                try
                {
                    ship.SetValue(controller, System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(ship.FieldType));
                    landing.SetValue(controller, Verse.Find.CurrentMap.Tile);
                    flyingMapKept = !KMHPatch.Patches.Patch_RwtGravship.TakeoffCanGoOn(Verse.Find.CurrentMap);
                    flyingMapGone = KMHPatch.Patches.Patch_RwtGravship.TakeoffCanGoOn(null);
                    ran = true;
                }
                finally { ship.SetValue(controller, ship0); landing.SetValue(controller, landing0); }
            }
            bool inFlight = Verse.Find.World == null || (ran && flyingMapKept && flyingMapGone);
            MethodInfo keep = typeof(KMHPatch.Patches.Patch_RwtGravship).GetMethod("KeepTakeoffGoing", Hidden);
            var unknown = new InvalidOperationException("selftest");
            bool rethrown = ReferenceEquals(keep.Invoke(null, new object[] { unknown, Verse.Find.CurrentMap }), unknown) && keep.Invoke(null, new object[] { null, null }) == null;
            r.Add(("gravship: a failed takeoff goes on only for RWT's report or the null pocket-map read in DeinitAndRemoveMap itself, once the old map is gone and a gravship is in flight; anything else is RimWorld's",
                   rwt && pocket && modNre && otherType && lookalike && noStack && liveMap && noShip && inFlight && rethrown,
                   $"RWT frame {rwt}, pocket-map read {pocket}, a mod's NRE refused {modNre}, other type refused {otherType}, look-alike namespace refused {lookalike}, no stack refused {noStack}, map still there refused {liveMap}, no gravship refused {noShip}, in flight: map still there refused {flyingMapKept}, map gone goes on {flyingMapGone} (ran {ran}), unknown rethrown {rethrown}"));
        }

        // The player's quest sites stay off the server; settlements and untagged sites are reported as before.
        private static void PrivateQuestSites(List<(string, bool, string)> r)
        {
            const string name = "quest sites: a new quest site of the player's is not sent to the server; a settlement or an untagged site still is";
            if (Verse.Find.World == null) { r.Add(KmhSelfTestResult.Skipped(name, "needs a loaded game")); return; }
            var mine = (RimWorld.Planet.Site)RimWorld.Planet.WorldObjectMaker.MakeWorldObject(RimWorld.WorldObjectDefOf.Site);
            mine.questTags = new List<string> { "Quest1.site" };
            var plain = (RimWorld.Planet.Site)RimWorld.Planet.WorldObjectMaker.MakeWorldObject(RimWorld.WorldObjectDefOf.Site);
            var town = RimWorld.Planet.WorldObjectMaker.MakeWorldObject(RimWorld.WorldObjectDefOf.Settlement);
            town.questTags = new List<string> { "Quest2.settlement" };
            MethodInfo pre = typeof(KMHPatch.Patches.Patch_RwtPrivateQuestSites).GetMethod("KeepPrivate", Hidden);
            bool Sent(RimWorld.Planet.WorldObject o) => (bool)pre.Invoke(null, new object[] { o });
            bool rule = !Sent(mine) && Sent(plain) && Sent(town) && Sent(null);
            bool hooked = true;
#if RWT_RT
            Type add = HarmonyLib.AccessTools.TypeByName("RTClient.Patches.Patch_WorldObjectsHolder_Add");
            MethodInfo post = add == null ? null : HarmonyLib.AccessTools.Method(add, "DoPost");
            hooked = KMHPatch.Patches.Patch_RwtPrivateQuestSites.Applied && post != null
                     && (HarmonyLib.Harmony.GetPatchInfo(post)?.Prefixes is var ps1 && ps1 != null && System.Linq.Enumerable.Any(ps1, p => p.PatchMethod == pre));
#endif
            r.Add((name, rule && hooked, $"own quest site kept back {!Sent(mine)}, untagged site sent {Sent(plain)}, quest-tagged settlement sent {Sent(town)}, on RWT's report {hooked}"));

            const string removal = "quest sites: a finished quest site is reported removed only where the server listed a site at login, so an older server does not disconnect the player";
            mine.Tile = new RimWorld.Planet.PlanetTile(4242, Verse.Find.WorldGrid.Surface);
            plain.Tile = mine.Tile;
            bool Reported(RimWorld.Planet.WorldObject o, ICollection<int> tiles) => KMHPatch.Patches.Patch_RwtPrivateQuestSites.ReportsRemoval(o, tiles);
            bool heldBack = !Reported(mine, new HashSet<int>()) && !Reported(mine, new HashSet<int> { 4243 }) && !Reported(mine, null);
            bool cleared = Reported(mine, new HashSet<int> { 4242 });
            bool others = Reported(plain, new HashSet<int>()) && Reported(town, null);
            bool removeHooked = true;
#if RWT_RT
            MethodInfo rpre = typeof(KMHPatch.Patches.Patch_RwtPrivateQuestSites).GetMethod("ReportRemoval", Hidden);
            Type rem = HarmonyLib.AccessTools.TypeByName("RTClient.Patches.Patch_WorldObjectsHolder_Remove");
            MethodInfo rpost = rem == null ? null : HarmonyLib.AccessTools.Method(rem, "DoPost");
            removeHooked = rpost != null && (HarmonyLib.Harmony.GetPatchInfo(rpost)?.Prefixes is var ps2 && ps2 != null && System.Linq.Enumerable.Any(ps2, p => p.PatchMethod == rpre));
#endif
            r.Add((removal, heldBack && cleared && others && removeHooked,
                   $"no record or unreadable held back {heldBack}, a record on its tile cleared {cleared}, other objects reported {others}, on RWT's report {removeHooked}"));

            SharedQuestSites(r);

            const string modded = "world sweep: a modded settlement RWT never records survives its login sweep, unless a record on its tile names another faction";
            RimWorld.Faction npc = System.Linq.Enumerable.FirstOrDefault(Verse.Find.FactionManager.AllFactionsListForReading, f => !f.IsPlayer && f.def.canSiege);
            if (npc == null) { r.Add(KmhSelfTestResult.Skipped(modded, "needs a non-player faction")); return; }
            var city = RimWorld.Planet.WorldObjectMaker.MakeWorldObject(RimWorld.WorldObjectDefOf.Settlement);
            city.def = new RimWorld.WorldObjectDef { defName = "KmhSelfTestCity", worldObjectClass = typeof(RimWorld.Planet.Settlement) };
            city.SetFaction(npc);
            city.Tile = new RimWorld.Planet.PlanetTile(4243, Verse.Find.WorldGrid.Surface);
            var vanilla = RimWorld.Planet.WorldObjectMaker.MakeWorldObject(RimWorld.WorldObjectDefOf.Settlement);
            vanilla.SetFaction(npc);
            vanilla.Tile = city.Tile;
            var holds = KMHPatch.Patches.Patch_RwtWorldSweep.Holds.From(new List<RimWorld.Quest>());
            Func<RimWorld.Planet.WorldObject, bool> kept = o => KMHPatch.Patches.Patch_RwtWorldSweep.OwnReason(o, holds) != null;
            holds.SettlementRecords = new Dictionary<int, string>();
            bool noRecord = kept(city);
            holds.SettlementRecords = new Dictionary<int, string> { [4243] = npc.def.defName };
            bool sameFaction = kept(city) && !kept(vanilla);
            holds.SettlementRecords = new Dictionary<int, string> { [4243] = "KmhSelfTestOtherFaction" };
            bool otherFaction = !kept(city);
            r.Add((modded, noRecord && sameFaction && otherFaction,
                   $"no record kept {noRecord}, record of its faction kept and a vanilla settlement not {sameFaction}, record of another faction left to RWT {otherFaction}"));
        }

        // SF-1: an orbit tile's number is a different, unrelated tile on the surface, which the server would build on and charge for.
        private static void WorldPlacement(List<(string, bool, string)> r)
        {
            const string name = "world placement: a site, a caravan's tile or a Guild Hall off the planet's surface is refused before anything is sent; the same number on the surface still goes through";
            if (Verse.Find.World == null) { r.Add(KmhSelfTestResult.Skipped(name, "needs a loaded game")); return; }
            RimWorld.Planet.PlanetLayer orbit = System.Linq.Enumerable.FirstOrDefault(Verse.Find.WorldGrid.PlanetLayers.Values, l => l.Def != RimWorld.PlanetLayerDefOf.Surface);
            if (orbit == null) { r.Add(KmhSelfTestResult.Skipped(name, "needs a planet layer off the surface (Odyssey)")); return; }
            RimWorld.Planet.PlanetLayer surface = Verse.Find.WorldGrid.Surface;
            int id = -1;
            for (int i = 0; i < orbit.TilesCount && id < 0; i++)
            {
                var down = new RimWorld.Planet.PlanetTile(i, surface);
                if (!Verse.Find.World.Impassable(down) && !Verse.Find.WorldObjects.AnyWorldObjectAt(down)) id = i;
            }
            if (id < 0) { r.Add(KmhSelfTestResult.Skipped(name, "no orbit tile number is also a free surface tile")); return; }
            var up = new RimWorld.Planet.PlanetTile(id, orbit);
            var ground = new RimWorld.Planet.PlanetTile(id, surface);

            int Id(RimWorld.Planet.PlanetTile t, out string off) => KMHPatch.Features.Sites.KmhWorldPlacement.TileId(t, out off);
            bool rule = Id(up, out string offUp) == -1 && offUp != null && Id(ground, out string offGround) == id && offGround == null
                        && Id(RimWorld.Planet.PlanetTile.Invalid, out string offNone) == -1 && offNone == null;

            var dlg = new KMHPatch.Features.Sites.Dialog_KMHBuildSite();
            FieldInfo tileField = typeof(KMHPatch.Features.Sites.Dialog_KMHBuildSite).GetField("_tile", BindingFlags.NonPublic | BindingFlags.Instance);
            MethodInfo picked = typeof(KMHPatch.Features.Sites.Dialog_KMHBuildSite).GetMethod("OnTilePicked", BindingFlags.NonPublic | BindingFlags.Instance);
            tileField.SetValue(dlg, -1);
            bool siteUp = (bool)picked.Invoke(dlg, new object[] { new RimWorld.Planet.GlobalTargetInfo(up) });
            int afterUp = (int)tileField.GetValue(dlg);
            bool siteGround;
            int afterGround;
            try
            {
                siteGround = (bool)picked.Invoke(dlg, new object[] { new RimWorld.Planet.GlobalTargetInfo(ground) });
                afterGround = (int)tileField.GetValue(dlg);
            }
            finally { Verse.Find.WindowStack.TryRemove(dlg, false); }
            bool site = !siteUp && afterUp == -1 && siteGround && afterGround == id;

            int sends = KMHPatch.SubProtocol.KmhDispatcher.SuppressedSendCount;
            bool hallUp = KMHPatch.Features.Guilds.Dialog_KMHGuildHall.OnHallTilePicked(new RimWorld.Planet.GlobalTargetInfo(up));
            bool hallUpQuiet = KMHPatch.SubProtocol.KmhDispatcher.SuppressedSendCount == sends;
            bool hallGround = KMHPatch.Features.Guilds.Dialog_KMHGuildHall.OnHallTilePicked(new RimWorld.Planet.GlobalTargetInfo(ground));
            bool hall = !hallUp && hallUpQuiet && hallGround;

            int HallAt(RimWorld.Planet.PlanetTile caravan, RimWorld.Planet.PlanetTile home, RimWorld.Planet.PlanetTile[] homes, out string off)
                => KMHPatch.Features.Treasury.EconomyCtx.HallTile(caravan, home, homes, out off);
            var none = RimWorld.Planet.PlanetTile.Invalid;
            bool caravanUp = HallAt(up, ground, new[] { ground }, out string offCaravan) == -1 && offCaravan != null;
            bool homeUp = HallAt(none, up, new[] { up, ground }, out string offHome) == id && offHome == null;
            bool onlyUp = HallAt(none, up, new[] { up }, out string offOnly) == -1 && offOnly != null;
            bool homeGround = HallAt(none, ground, new[] { ground }, out string offGroundHome) == id && offGroundHome == null;
            bool here = caravanUp && homeUp && onlyUp && homeGround;

            r.Add((name, rule && site && hall && here,
                   $"tile number {id}: orbit refused and surface kept {rule}; site map pick orbit {siteUp} (tile {afterUp}), surface {siteGround} (tile {afterGround}); "
                   + $"hall map pick orbit {hallUp} (sent nothing {hallUpQuiet}), surface {hallGround}; hall at my caravan in orbit refused {caravanUp}, "
                   + $"a home in orbit gives way to one on the surface {homeUp}, only homes in orbit refused {onlyUp}, a surface home kept {homeGround}"));
        }

        // Quest sites on one shared planet: the own list goes only to a server that keeps it, and another player's is a marker.
        private static void SharedQuestSites(List<(string, bool, string)> r)
        {
            const string sync = "quest sites: on a server that keeps quest-site records this game sends its own quest sites' whole list, again after a change or an unanswered send, and for one refused in part a few times, then every ten minutes; an older server gets nothing";
            var caps = KMHPatch.SubProtocol.KmhCapabilities.SaveForTest();
            bool olderSilent, declared;
            try
            {
                KMHPatch.SubProtocol.KmhCapabilities.Apply("", present: true);
                olderSilent = !KMHPatch.Features.Sites.KmhQuestSites.Available && !KMHPatch.Features.Sites.KmhQuestSites.RequestSnapshot();
                KMHPatch.SubProtocol.KmhCapabilities.Apply(KMHPatch.SubProtocol.KmhCapabilities.QuestSites, present: true);
                olderSilent &= KMHPatch.Features.Sites.KmhQuestSites.Available;
            }
            finally { KMHPatch.SubProtocol.KmhCapabilities.RestoreForTest(caps); }
            declared = KMHPatch.SubProtocol.KmhClientCapabilities.All.Contains(KMHPatch.SubProtocol.KmhClientCapabilities.QuestSites);
            Func<bool, string, string, string, float, int, float, bool> due = KMHPatch.Features.Sites.KmhQuestSites.Due;
            int most = KMHPatch.Features.Sites.KmhQuestSites.MaxTries;
            float wait = KMHPatch.Features.Sites.KmhQuestSites.ResendSeconds, slow = KMHPatch.Features.Sites.KmhQuestSites.SlowResendSeconds;
            bool rules = !due(false, "0:5", null, null, 0f, 0, 10f) && due(true, "0:5", null, null, 0f, 0, 10f) && !due(true, "0:5", "0:5", null, 0f, 0, 10f)
                         && !due(true, "0:5", null, "0:5", wait - 1f, 1, 10f) && due(true, "0:5", null, "0:5", wait + 1f, 1, 10f)
                         && !due(true, "0:5", null, "0:5", wait + 1f, most, 10f) && due(true, "0:6", null, "0:5", 1f, most, 10f)
                         && !due(true, "0:5", null, "0:5", slow - 1f, most + 5, 10f) && due(true, "0:5", null, "0:5", slow + 1f, most + 5, 10f)
                         && !due(true, "0:6", null, null, 0f, 0, 1f)
                         && KMHPatch.Features.Sites.KmhQuestSites.Acknowledged("0:5", "0:5") && !KMHPatch.Features.Sites.KmhQuestSites.Acknowledged("0:5", "")
                         && KMHPatch.Features.Sites.KmhQuestSites.ListKey(new[] { (0, 5), (1, 7) }) == "0:5,1:7";
            List<string> gate = KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.KmhQuestSites", "SendGated");
            bool gated = gate.Contains("get_Available") && gate.Contains("Send");
            r.Add((sync, olderSilent && declared && rules && gated,
                   $"older server sent nothing {olderSilent}, client declares it {declared}, send/resend/give-up rules {rules}, every send gated {gated}"));

            // A snapshot posted from the network thread can land while 1.7 loads the world on another thread.
            var notMidLoad = new List<string>();
            foreach (var (type, method) in new[] { ("KMHPatch.Features.Sites.KmhQuestSites", "Reconcile"),
                                                   ("KMHPatch.Features.Sites.WorldComponent_KMHSiteMarkers", "TryReconcile"),
                                                   ("KMHPatch.Features.Roadworks.WorldComponent_KMHRoads", "TryReconcile") })
                if (!KmhIlReader.CallsMadeBy(type, method).Contains("get_AnyEventNowOrWaiting")) notMidLoad.Add(type.Substring(type.LastIndexOf('.') + 1) + "." + method);
            r.Add(("world markers: quest-site, site and road markers never change the world while a load is running", notMidLoad.Count == 0,
                   notMidLoad.Count == 0 ? "all three wait for the load" : "no load check in " + string.Join(", ", notMidLoad)));

            const string marker = "quest sites: another player's quest site is a marker that names only its owner, has nothing to enter, is never saved and keeps settling, landing and new quest sites off its tile; this game's own get no marker, nor does a tile where this world already shows a site or settlement, which stays reserved";
            if (Verse.Find.World == null || !KMHPatch.SubProtocol.KmhDispatcher.IsKmhServer) { r.Add(KmhSelfTestResult.Skipped(marker, "needs a loaded game on a Colony Nexus server")); return; }
            RimWorld.Planet.PlanetLayer surface = Verse.Find.WorldGrid.Surface;
            var free = new List<int>();
            for (int t = 0; t < surface.TilesCount && free.Count < 2; t += 97)
            {
                var pt = new RimWorld.Planet.PlanetTile(t, surface);
                if (!Verse.Find.WorldObjects.AnyWorldObjectAt(pt) && RimWorld.Planet.TileFinder.IsValidTileForNewSettlement(pt)) free.Add(t);
            }
            if (free.Count < 2) { r.Add(KmhSelfTestResult.Skipped(marker, "no free tiles found")); return; }
            RimWorld.Planet.MapParent standing = Verse.Find.WorldObjects.MapParents.Find(x => x != null && x.Tile.Valid && x.Tile.LayerDef == RimWorld.PlanetLayerDefOf.Surface);
            if (standing == null) { r.Add(KmhSelfTestResult.Skipped(marker, "no settlement or site on the surface")); return; }
            var held = KMHPatch.Features.Sites.KmhQuestSites.Snapshot;
            string other = "kmhselftest_other", me = KMHPatch.UI.KmhSession.Me;
            var fake = new KMHPatch.Features.Sites.Dto.QuestSiteSnapshot { Revision = long.MaxValue };
            fake.Sites.Add(new KMHPatch.Features.Sites.Dto.QuestSiteEntry { Owner = other, LayerId = surface.LayerID, TileId = free[0] });
            fake.Sites.Add(new KMHPatch.Features.Sites.Dto.QuestSiteEntry { Owner = me, LayerId = surface.LayerID, TileId = free[1] });
            fake.Sites.Add(new KMHPatch.Features.Sites.Dto.QuestSiteEntry { Owner = other, LayerId = surface.LayerID, TileId = standing.Tile.tileId });
            caps = KMHPatch.SubProtocol.KmhCapabilities.SaveForTest();
            Verse.LoadSaveMode mode = Verse.Scribe.mode;
            bool drawn = false, onlyOwner = false, nothingToEnter = false, blocked = false, ownFree = false, unsaved = false, notOnTop = false;
            string why = "";
            try
            {
                KMHPatch.SubProtocol.KmhCapabilities.Apply(KMHPatch.SubProtocol.KmhCapabilities.QuestSites, present: true);
                KMHPatch.Features.Sites.KmhQuestSites.ApplyForTest(null);
                KMHPatch.Features.Sites.KmhQuestSites.ApplyForTest(fake);
                var all = System.Linq.Enumerable.ToList(System.Linq.Enumerable.OfType<KMHPatch.Features.Sites.KMHQuestSiteWorldObject>(Verse.Find.WorldObjects.AllWorldObjects));
                var m = all.Find(x => x.Tile.tileId == free[0]);
                drawn = m != null && !all.Exists(x => x.Tile.tileId == free[1]);
                notOnTop = !all.Exists(x => x.Tile.tileId == standing.Tile.tileId) && KMHPatch.Features.Sites.KmhQuestSites.Reserved(standing.Tile);
                onlyOwner = m != null && m.Owner == other && m.GetInspectString().Contains("Only");
                nothingToEnter = m != null && !typeof(RimWorld.Planet.MapParent).IsInstanceOfType(m) && !System.Linq.Enumerable.Any(m.GetGizmos());
                var reason = new System.Text.StringBuilder();
                blocked = !RimWorld.Planet.TileFinder.IsValidTileForNewSettlement(new RimWorld.Planet.PlanetTile(free[0], surface), reason) && reason.Length > 0;
                ownFree = RimWorld.Planet.TileFinder.IsValidTileForNewSettlement(new RimWorld.Planet.PlanetTile(free[1], surface));
                why = reason.ToString();
                // The save's own path: the marker is out of the list while it is written and back after.
                MethodInfo pre = typeof(KMHPatch.Features.Sites.Patch_WorldObjectsHolder_KmhTransientMarkers).GetMethod("Prefix", Hidden);
                MethodInfo fin = typeof(KMHPatch.Features.Sites.Patch_WorldObjectsHolder_KmhTransientMarkers).GetMethod("Finalizer", Hidden);
                Verse.Scribe.mode = Verse.LoadSaveMode.Saving;
                pre.Invoke(null, new object[] { Verse.Find.WorldObjects });
                bool outDuringSave = m != null && !Verse.Find.WorldObjects.AllWorldObjects.Contains(m);
                fin.Invoke(null, new object[] { Verse.Find.WorldObjects });
                unsaved = outDuringSave && Verse.Find.WorldObjects.AllWorldObjects.Contains(m);
            }
            finally
            {
                Verse.Scribe.mode = mode;
                KMHPatch.SubProtocol.KmhCapabilities.RestoreForTest(caps);
                KMHPatch.Features.Sites.KmhQuestSites.ApplyForTest(null);
                if (held != null) KMHPatch.Features.Sites.KmhQuestSites.ApplyForTest(held);
            }
            bool gone = !System.Linq.Enumerable.Any(System.Linq.Enumerable.OfType<KMHPatch.Features.Sites.KMHQuestSiteWorldObject>(Verse.Find.WorldObjects.AllWorldObjects), x => x.Owner == other);
            r.Add((marker, drawn && onlyOwner && nothingToEnter && blocked && ownFree && unsaved && gone && notOnTop,
                   $"drawn for the other player only {drawn}, names its owner {onlyOwner}, no map or actions {nothingToEnter}, its tile refused ({why}) {blocked}, own tile free {ownFree}, kept out of the save {unsaved}, gone with the list {gone}, none over {standing.def?.defName} at {standing.Tile.tileId} yet reserved {notOnTop}"));
        }

        private static void RwtSaves(List<(string, bool, string)> r, string scratch)
        {
            Func<long, long, bool> ahead = KMHPatch.Patches.Patch_RwtSaves.LocalWasAhead;
            bool rule = ahead(200, 100) && !ahead(100, 100) && !ahead(100, 200) && !ahead(0, 50) && !ahead(100, -1);
            string plain = Path.Combine(scratch, "plain.rws"), straddle = Path.Combine(scratch, "straddle.rws");
            File.WriteAllText(plain, "<savegame><game><tickManager><ticksGame>123456</ticksGame></tickManager></game></savegame>");
            File.WriteAllText(straddle, new string('x', (1 << 16) - 6) + "<ticksGame>777</ticksGame>");
            long a = KMHPatch.Patches.Patch_RwtSaves.TicksIn(plain), b = KMHPatch.Patches.Patch_RwtSaves.TicksIn(straddle), c = KMHPatch.Patches.Patch_RwtSaves.TicksIn(Path.Combine(scratch, "missing.rws"));
            r.Add(("saves: the letter calls this computer's copy further along only when both ticks are read and it is strictly ahead, and the tick is read across a buffer edge",
                   rule && a == 123456 && b == 777 && c == -1, $"rule {rule}, ticks {a}, across the edge {b}, missing {c}"));

            // A copy is kept only verified, and goes only when byte-identical to what the server wrote; ticks never decide.
            string folder = Path.Combine(scratch, "SaveBackups"), local = Path.Combine(scratch, "RT - colony.rws");
            Func<string, string, bool> copy0 = KMHPatch.Patches.Patch_RwtSaves.CopyForTest;
            try
            {
                string Make(string body) { File.WriteAllText(local, body); return KMHPatch.Patches.Patch_RwtSaves.KeepCopy(local, folder, new DateTime(2026, 12, 12, 10, 0, 0), KMHPatch.Patches.Patch_RwtSaves.TicksIn(local)); }
                string Leftovers() => Directory.Exists(folder) ? string.Join(",", System.Linq.Enumerable.Select(Directory.GetFiles(folder), Path.GetFileName)) : "";
                bool Refused(Func<string, string, bool> how)
                {
                    KMHPatch.Patches.Patch_RwtSaves.CopyForTest = how;
                    try { Make("<ticksGame>5</ticksGame>"); return false; }
                    catch (IOException) { return Leftovers() == ""; }
                    finally { KMHPatch.Patches.Patch_RwtSaves.CopyForTest = copy0; }
                }
                bool failed = Refused((from, to) => false) && Refused((from, to) => { File.WriteAllText(to, "<ticksGame>5</ticksGame>torn"); return true; });
                (string Title, string Body) Settle(string backup) => KMHPatch.Patches.Patch_RwtSaves.Settle(backup + KMHPatch.Patches.Patch_RwtSaves.PendingExt, onlyIfSame: false);
                string same = Make("<ticksGame>100</ticksGame>colony");
                bool verified = File.Exists(same) && File.Exists(same + KMHPatch.Patches.Patch_RwtSaves.PendingExt) && KMHPatch.Patches.Patch_RwtSaves.SameBytes(same, local);
                bool sameGone = KMHPatch.Patches.Patch_RwtSaves.Settle(same + KMHPatch.Patches.Patch_RwtSaves.PendingExt, onlyIfSame: true).Body == null && Leftovers() == "";
                string paused = Make("<ticksGame>100</ticksGame>gift placed while paused");
                File.WriteAllText(local, "<ticksGame>100</ticksGame>server copy");
                bool firstLook = KMHPatch.Patches.Patch_RwtSaves.Settle(paused + KMHPatch.Patches.Patch_RwtSaves.PendingExt, onlyIfSame: true).Body == null && File.Exists(paused + KMHPatch.Patches.Patch_RwtSaves.PendingExt);
                string differs = Settle(paused).Body;
                bool equalTicksKept = firstLook && File.Exists(paused) && differs != null && differs.Contains(paused) && !File.Exists(paused + KMHPatch.Patches.Patch_RwtSaves.PendingExt);
                string unread = Make("no tick here");
                File.WriteAllText(local, "<ticksGame>90</ticksGame>server copy");
                bool unreadableKept = Settle(unread).Body != null && File.Exists(unread);
                string further = Make("<ticksGame>200000</ticksGame>further");
                File.WriteAllText(local, "<ticksGame>100</ticksGame>server copy");
                bool aheadKept = File.Exists(further) && Settle(further).Title == UI.KmhText.Get("KMH_SaveAhead_Title", "Your copy was further along");
                // A load that never reached its comparison leaves the note; the next look still compares and keeps it.
                string crashed = Make("<ticksGame>300</ticksGame>before the crash");
                // Same length, same tick, other bytes: only the digest tells them apart.
                File.WriteAllText(local, "<ticksGame>300</ticksGame>half-written now");
                bool interrupted = Settle(crashed).Body != null && File.Exists(crashed) && !File.Exists(crashed + KMHPatch.Patches.Patch_RwtSaves.PendingExt);
                // Ten newest differing copies of a colony stay, and one still waiting for its comparison stays however old.
                string pruneDir = Path.Combine(folder, "prune");
                Directory.CreateDirectory(pruneDir);
                for (int d = 1; d <= 12; d++) File.WriteAllText(Path.Combine(pruneDir, $"RT - colony 202612{d:00}-000000.rws"), "x");
                File.WriteAllText(Path.Combine(pruneDir, "RT - colony 20261201-000000.rws" + KMHPatch.Patches.Patch_RwtSaves.PendingExt), "waiting");
                typeof(KMHPatch.Patches.Patch_RwtSaves).GetMethod("Prune", Hidden).Invoke(null, new object[] { pruneDir, "RT - colony" });
                bool pruned = File.Exists(Path.Combine(pruneDir, "RT - colony 20261201-000000.rws")) && !File.Exists(Path.Combine(pruneDir, "RT - colony 20261202-000000.rws"))
                              && File.Exists(Path.Combine(pruneDir, "RT - colony 20261203-000000.rws")) && Directory.GetFiles(pruneDir, "*.rws").Length == 11;
                Directory.Delete(pruneDir, true);
                interrupted = interrupted && pruned;
                // RWT's own write: without a verified copy it does not happen and the game goes back to the menu, its copy untouched.
                MethodInfo before = typeof(KMHPatch.Patches.Patch_RwtSaves).GetMethod("BeforeServerCopy", Hidden), after = typeof(KMHPatch.Patches.Patch_RwtSaves).GetMethod("AfterServerCopy", Hidden);
                bool left = false;
                KMHPatch.Patches.Patch_RwtSaves.FolderForTest = folder;
                KMHPatch.Patches.Patch_RwtSaves.LocalForTest = local;
                KMHPatch.Patches.Patch_RwtSaves.ToMenuForTest = () => left = true;
                int Notes() => Directory.GetFiles(folder, "*" + KMHPatch.Patches.Patch_RwtSaves.PendingExt).Length;
                File.WriteAllText(local, "<ticksGame>400</ticksGame>mine");
                int files0 = Directory.GetFiles(folder).Length;
                KMHPatch.Patches.Patch_RwtSaves.CopyForTest = (from, to) => false;
                bool stopped = !(bool)before.Invoke(null, new object[] { new { ForceUseSave = true } }) && left && KMHPatch.Patches.Patch_RwtSaves.RefusalForTest != null
                               && File.ReadAllText(local) == "<ticksGame>400</ticksGame>mine" && Directory.GetFiles(folder).Length == files0;
                KMHPatch.Patches.Patch_RwtSaves.CopyForTest = copy0;
                KMHPatch.Patches.Patch_RwtSaves.RefusalForTest = null;
                left = false;
                bool notForced = (bool)before.Invoke(null, new object[] { new { ForceUseSave = false } }) && !left && Directory.GetFiles(folder).Length == files0;
                bool goes = (bool)before.Invoke(null, new object[] { new { ForceUseSave = true } }) && !left && Notes() == 1;
                after.Invoke(null, null);
                goes = goes && Notes() == 0 && Directory.GetFiles(folder).Length == files0;
                r.Add(("saves: the server's copy replaces this computer's only after a verified copy is kept; that copy goes only when byte-identical, so equal or unreadable ticks and an interrupted load keep it",
                       failed && verified && sameGone && equalTicksKept && unreadableKept && aheadKept && interrupted && stopped && notForced && goes,
                       $"failed or torn copy stops the load, nothing left {failed}; verified with a note {verified}; identical removed {sameGone}; equal ticks, different colony kept {equalTicksKept}; unreadable tick kept {unreadableKept}; ahead kept, letter says so {aheadKept}; interrupted load kept, ten newest and any still waiting kept {interrupted}; "
                       + $"RWT's write refused and back to the menu without a copy {stopped}; no copy when not forced {notForced}; forced copy kept, then removed once identical {goes}"));
            }
            finally
            {
                KMHPatch.Patches.Patch_RwtSaves.FolderForTest = null;
                KMHPatch.Patches.Patch_RwtSaves.LocalForTest = null;
                KMHPatch.Patches.Patch_RwtSaves.ToMenuForTest = null;
                KMHPatch.Patches.Patch_RwtSaves.RefusalForTest = null;
                KMHPatch.Patches.Patch_RwtSaves.CopyForTest = copy0;
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); File.Delete(local); } catch (Exception) { }
            }

#if RWT_RT
            Type handshake = HarmonyLib.AccessTools.TypeByName("RTClient.PacketManagers.PM_Handshake");
            MethodInfo deny = handshake == null ? null : HarmonyLib.AccessTools.Method(handshake, "OnHandshakeDeny");
            MethodInfo onMain = typeof(KMHPatch.Patches.Patch_RwtBrowserGuard).GetMethod("DenyOnMainThread", Hidden);
            bool hooked = deny != null && (HarmonyLib.Harmony.GetPatchInfo(deny)?.Prefixes is var ps2 && ps2 != null && System.Linq.Enumerable.Any(ps2, p => p.PatchMethod == onMain));
            MethodInfo noop = typeof(KmhClientHardeningChecks).GetMethod(nameof(NoOp), Hidden);
            bool here = (bool)onMain.Invoke(null, new object[] { noop, new object[0] });
            bool away = true;
            var t = new Thread(() => away = (bool)onMain.Invoke(null, new object[] { noop, new object[0] }));
            t.Start();
            t.Join();
            r.Add(("handshake: RWT's refusal dialog is shown from the main thread, never from its network thread", hooked && here && !away,
                   $"on RWT's refusal {hooked}, runs in place on the main thread {here}, handed to the main thread from another {!away}"));
#endif
        }

        private static void NoOp() { }

        private sealed class TypedHolder { public object x = null; }

        // Only Colony Nexus Global may say a server is official, or speak as Colony Nexus; a server never can.
        private static void OfficialStanding(List<(string, bool, string)> r)
        {
            // The last four use Greek Ν, Cyrillic Н, Cyrillic В and Cyrillic М: capitals whose lower case is no look-alike.
            string[] claims = { "Colony Nexus", "C0l0ny-N3xus", "ＧＬＯＢＡＬ", "Glоbal", "GIoba1", "Off​icial", "KMH", "Verified", "Worldweave", "CN Staff",
                                "ΝEXUS", "KMН", "GLOВAL", "SYSTEМ" };
            string[] plain = { "Owner", "Admin", "Mod", "Builder", "Trader", "Dev" };
            var misread = new List<string>();
            foreach (string c in claims) if (!UI.KmhBrandWords.ClaimsAuthority(c)) misread.Add(c);
            foreach (string p in plain) if (UI.KmhBrandWords.ClaimsAuthority(p)) misread.Add("flagged " + p);
            string stripped = UI.KmhBrandWords.StripMarks("★ Best Server ✔");
            r.Add(("official: a badge or name dressed as Colony Nexus is caught through digits, look-alikes and hidden characters, and stars are stripped",
                   misread.Count == 0 && stripped == "Best Server", $"misread [{string.Join(", ", misread)}]; stripped '{stripped}'"));

            var badges = (System.Collections.IDictionary)typeof(Features.Identity.KmhStaff).GetField("_badges", Hidden).GetValue(null);
            var roles = (Dictionary<string, string>)typeof(Features.Identity.KmhStaff).GetField("_roles", Hidden).GetValue(null);
            var savedBadges = new List<System.Collections.DictionaryEntry>();
            foreach (System.Collections.DictionaryEntry e in badges) savedBadges.Add(e);
            var savedRoles = new Dictionary<string, string>(roles, StringComparer.OrdinalIgnoreCase);
            try
            {
                // The made-up role carries a plain label, so only the role check can keep its badge off.
                Features.Identity.KmhStaff.ApplyWire("owner:Colony Nexus:#ff0000;admin:G1obal Mod:#00ff00;moderator:Helper:#0000ff;god:Guide:#ffffff");
                Features.Identity.KmhStaff.ApplyRoles("kmh-test-ada:owner;kmh-test-bob:god");
                Features.Identity.KmhStaff.TryBadgeForRole("owner", out string owner, out _);
                Features.Identity.KmhStaff.TryBadgeForRole("admin", out string admin, out _);
                Features.Identity.KmhStaff.TryBadgeForRole("moderator", out string mod, out _);
                bool god = Features.Identity.KmhStaff.TryBadgeForRole("god", out _, out _);
                string tip = Features.Identity.KmhStaff.Tooltip("kmh-test-ada") ?? "";
                bool ok = owner == "Owner" && admin == "Admin" && mod == "Helper" && !god
                          && Features.Identity.KmhStaff.RoleOf("kmh-test-bob") == "" && tip.Contains("not a Colony Nexus title");
                r.Add(("official: a server's staff badge names its own roles, never Colony Nexus's, and an unknown role is dropped", ok,
                       $"owner '{owner}', admin '{admin}', moderator '{mod}', made-up role kept: {god}; tooltip '{tip}'"));

                // A Discord user can take a staff player's name; the toast must mark it as unproven, as the chat row does.
                Features.Chat.Dto.ChatMessage Said(string origin, bool verified) => new Features.Chat.Dto.ChatMessage
                    { Channel = Features.Chat.ChatChannels.Server, FromUsername = "kmh-test-ada", Origin = origin, SenderVerified = verified };
                string unproven = Features.Chat.KmhCommsNotifications.ServerWho(Said("discord", false));
                string linked = Features.Chat.KmhCommsNotifications.ServerWho(Said("discord", true));
                string player = Features.Chat.KmhCommsNotifications.ServerWho(Said("ingame", true));
                bool toast = unproven.StartsWith("[D?] ") && !unproven.Contains(owner) && linked.StartsWith("[D] ") && player.Contains(owner);
                r.Add(("official: a chat toast never gives an unproven Discord name a staff badge", toast,
                       $"unverified '{unproven}', linked '{linked}', player '{player}'"));
            }
            finally
            {
                badges.Clear();
                foreach (System.Collections.DictionaryEntry e in savedBadges) badges[e.Key] = e.Value;
                roles.Clear();
                foreach (var kv in savedRoles) roles[kv.Key] = kv.Value;
            }

            string wasUrl = GlobalHttp.BaseUrl;
            try
            {
                var row = new JObject { ["server_id"] = "srv-x", ["name"] = "★ Real Name ✔", ["official"] = true };
                GlobalHttp.BaseUrl = GlobalHttp.DefaultBaseUrl;
                ServerCardDto ours = DirectoryParse.Card(row);
                GlobalHttp.BaseUrl = "https://directory.example.org";
                ServerCardDto typed = DirectoryParse.Card(row);
                bool ok = ours.Official && !typed.Official && ours.Name == "Real Name";
                r.Add(("official: only Colony Nexus's own directory can mark a server official, and a star in a name is not the mark", ok,
                       $"own directory: {ours.Official}; typed-in directory: {typed.Official}; name '{ours.Name}'"));
            }
            finally { GlobalHttp.BaseUrl = wasUrl; }

            string staging = GlobalHttp.PlaytestBaseUrl;
            bool release = GlobalHttp.ForRelease(staging, false) == "" && GlobalHttp.ForRelease(staging + "/", false) == ""
                        && GlobalHttp.ForRelease(staging, true) == staging && GlobalHttp.ForRelease("https://my.example.org", false) == "https://my.example.org";
            r.Add(("official: a playtester's saved staging address is cleared by the release build and kept by a playtest build", release, staging));

            string listed = KmhServerLabel.For("Listed Name", "Colony Nexus HQ", "1.2.3.4:5555");
            string posing = KmhServerLabel.For("", "★ Colony Nexus HQ", "1.2.3.4:5555");
            string own = KmhServerLabel.For("", "Ada's Farm ★", "1.2.3.4:5555");
            bool labels = listed == "Listed Name" && posing.Contains("1.2.3.4:5555") && !posing.Contains("Nexus") && own == "Ada's Farm"
                          && Features.Reports.KmhReportClient.ServerLabel("Colony Nexus HQ") == UI.KmhText.Get("KMH_Report_ThisServer", "this server");
            r.Add(("official: a server is named by its directory card, and a name posing as Colony Nexus falls back to its address", labels,
                   $"listed '{listed}'; posing '{posing}'; own '{own}'"));

            bool? trustWas = Features.Chat.KmhDeveloperMark.TrustForTest, officialWas = Features.Chat.KmhDeveloperMark.OfficialServerForTest;
            try
            {
                string gold = UI.KmhTheme.Hex(Features.Chat.KmhDeveloperMark.Gold);
                Features.Chat.Dto.ChatMessage From(Newtonsoft.Json.Linq.JObject o)
                    => Features.Chat.GlobalChatBridge.ToMessage(Features.Global.GlobalChatClient.Parse(o));
                Newtonsoft.Json.Linq.JObject Wire(string relay, string badge) => new Newtonsoft.Json.Linq.JObject
                {
                    ["message_id"] = "m1", ["player_global_id"] = "dev-id", ["username"] = "[Developer] KNAPPE0", ["body"] = "hi",
                    ["relay_source"] = relay, ["author_badge"] = badge, ["sent_at"] = 1,
                };
                var devOwn = From(Wire("", "developer"));
                var named = From(Wire("", ""));
                var relayedDev = From(Wire("discord", "developer"));
                var srv = new Features.Chat.Dto.ChatMessage { Channel = Features.Chat.ChatChannels.Server, FromUsername = "KNAPPE0", Body = "hi",
                                                              Origin = "ingame", SenderDeveloper = true, SentUtcTicks = DateTime.UtcNow.Ticks };
                var srvDiscord = new Features.Chat.Dto.ChatMessage { Channel = Features.Chat.ChatChannels.Server, FromUsername = "KNAPPE0", Body = "hi",
                                                                     Origin = "discord", SenderDeveloper = true, SentUtcTicks = DateTime.UtcNow.Ticks };
                Features.Chat.KmhDeveloperMark.TrustForTest = true;
                Features.Chat.KmhDeveloperMark.OfficialServerForTest = false;
                string devOwnLine = Features.Chat.ChatPanel.Line(devOwn), namedLine = Features.Chat.ChatPanel.Line(named);
                bool globalMark = Features.Chat.KmhDeveloperMark.Shows(devOwn) && devOwnLine.Contains(gold) && !devOwnLine.Contains("[Developer] KNAPPE0")
                                  && !Features.Chat.KmhDeveloperMark.Shows(named) && !namedLine.Contains(gold)
                                  && !relayedDev.SenderDeveloper && !Features.Chat.KmhDeveloperMark.Shows(relayedDev);
                bool community = !Features.Chat.KmhDeveloperMark.Shows(srv) && !Features.Chat.ChatPanel.Line(srv).Contains(gold);
                Features.Chat.KmhDeveloperMark.OfficialServerForTest = true;
                bool official = Features.Chat.KmhDeveloperMark.Shows(srv) && Features.Chat.ChatPanel.Line(srv).Contains(gold)
                                && !Features.Chat.KmhDeveloperMark.Shows(srvDiscord);
                Features.Chat.KmhDeveloperMark.TrustForTest = false;
                bool otherGlobal = !Features.Chat.KmhDeveloperMark.Shows(devOwn) && !Features.Chat.KmhDeveloperMark.Shows(srv);
                r.Add(("official: the developer mark comes only from Global's field, or an official server on Colony Nexus's own Global; never from a name",
                       globalMark && community && official && otherGlobal && Features.Chat.KmhDeveloperMark.Icon != null,
                       $"global {globalMark}; community server {community}; official server {official}; another Global {otherGlobal}; icon {Features.Chat.KmhDeveloperMark.Icon != null}; line '{devOwnLine}'"));
            }
            finally
            {
                Features.Chat.KmhDeveloperMark.TrustForTest = trustWas;
                Features.Chat.KmhDeveloperMark.OfficialServerForTest = officialWas;
            }

            bool markers = UI.KmhTheme.ClampMarker("​") == UI.KmhTheme.DefaultDiscordMarker && UI.KmhTheme.ClampMarker("★") == UI.KmhTheme.DefaultDiscordMarker
                        && UI.KmhTheme.ClampMarker("́") == UI.KmhTheme.DefaultDiscordMarker && UI.KmhTheme.ClampMarker("◆") == "◆";
            string n1 = UI.KmhTheme.ServerNameNormal, t1 = UI.KmhTheme.ServerTextNormal, n2 = UI.KmhTheme.ServerNameDiscord, t2 = UI.KmhTheme.ServerTextDiscord;
            string marker = UI.KmhTheme.DiscordMarker;
            try
            {
                UI.KmhTheme.ApplyServerChatTheme(n1, t1, n2, t2, "◆");
                var g = new Features.Chat.Dto.ChatMessage { Channel = Features.Chat.ChatChannels.Global, FromUsername = "Ann", Body = "hi", Origin = "discord",
                                                            SentUtcTicks = DateTime.UtcNow.Ticks };
                var s = new Features.Chat.Dto.ChatMessage { Channel = Features.Chat.ChatChannels.Server, FromUsername = "Ann", Body = "hi", Origin = "discord",
                                                            SentUtcTicks = DateTime.UtcNow.Ticks };
                string globalLine = Features.Chat.ChatPanel.Line(g), serverLine = Features.Chat.ChatPanel.Line(s);
                string relayed = Features.Chat.KmhCommsNotifications.GlobalWho(new Features.Chat.Dto.ChatMessage { FromUsername = "<b>Ann</b>", Origin = "ingame" });
                string discord = Features.Chat.KmhCommsNotifications.GlobalWho(g);
                bool lines = globalLine.Contains(UI.KmhTheme.DefaultDiscordMarker) && !globalLine.Contains("◆") && serverLine.Contains("◆")
                             && relayed.StartsWith("[relayed] ") && !relayed.Contains("<") && discord.StartsWith("[D?] ");
                r.Add(("official: a server's Discord marker must be visible and never styles Global lines; Global toasts say who relayed a name",
                       markers && lines, $"markers {markers}; global '{globalLine}'; server '{serverLine}'; toast names '{relayed}', '{discord}'"));

                // Global marks every relayed Discord line [D?], a linked sender's too, so its tip must not say there is no link.
                string globalTip = Features.Chat.ChatPanel.DiscordTip(g), serverTip = Features.Chat.ChatPanel.DiscordTip(s);
                bool tips = globalTip.Contains("does not check who wrote") && !globalTip.Contains("has not linked")
                            && serverTip.Contains("has not linked their Discord to a player on this server");
                r.Add(("official: in Global chat a [D?] line says Colony Nexus does not check relayed senders, never that the sender has no link", tips,
                       $"global '{globalTip}'; server '{serverTip}'"));

                // From Global's own relay of the official channel the link is checked, so an unverified line there truly has none.
                var official = Features.Chat.GlobalChatBridge.ToMessage(new Features.Global.GlobalChatEntry
                    { MessageId = "o1", UserId = "", Username = "Wanderer", Body = "hi", OriginServerName = "Discord", RelaySource = "discord", SentAtUnix = 1 });
                var linkedLine = Features.Chat.GlobalChatBridge.ToMessage(new Features.Global.GlobalChatEntry
                    { MessageId = "o2", UserId = "u1", Username = "Ann", Body = "hi", OriginServerName = "Discord", RelaySource = "discord_linked", SentAtUnix = 1 });
                string officialTip = Features.Chat.ChatPanel.DiscordTip(official), linkedTip = Features.Chat.ChatPanel.DiscordTip(linkedLine);
                r.Add(("official: a line from the official Discord says its sender has not linked an account, and a linked sender's says the name is verified",
                       officialTip.Contains("official Colony Nexus Discord") && officialTip.Contains("has not linked a Colony Nexus account")
                       && !officialTip.Contains("relays") && linkedTip.Contains("verified Colony Nexus account link"),
                       $"official '{officialTip}'; linked '{linkedTip}'"));
            }
            finally { UI.KmhTheme.ApplyServerChatTheme(n1, t1, n2, t2, marker); }

            var fake = new Features.Chat.Dto.ChatMessage { Channel = Features.Chat.ChatChannels.Server, FromUsername = "Global · Ann", Body = "hi",
                                                           SentUtcTicks = DateTime.UtcNow.Ticks };
            string overlay = Features.Chat.ChatOverlay.TextFor(fake);
            r.Add(("official: an overlay line names its channel first, so a server player named like Global still reads as server chat",
                   overlay.StartsWith("<color=#A9AFB9>" + Features.Chat.KmhCommsNotifications.Label(Features.Chat.ChatChannels.Server) + "</color>"), overlay));

            string unknownBoard = Features.Leaderboards.LeaderboardText.Title(new Features.Leaderboards.Dto.LeaderboardBoard { Key = "zz-new", Title = "<color=red>Top</color>" });
            var site = new Features.Sites.Dto.SiteEntry { SiteName = "<size=90>Fort</size>", OwnerKind = Features.Sites.Dto.SiteEntry.OwnerSystem,
                                                         ControllerFaction = "<color=gold>Colony Nexus</color>" };
            string drawn = unknownBoard + Features.Sites.SiteLabels.Name(site) + Features.Sites.SiteLabels.Controller(site)
                         + Features.Sites.KmhMarkerArt.LabelFor(site, "");
            r.Add(("official: board titles, site names and controllers a server sends are drawn as text", !drawn.Contains("<"), drawn));
        }

        // What a server, or a player posing as one on a stock RWT server, can make this client do.
        private static void EntryPoints(List<(string, bool, string)> r)
        {
            // A stock RWT server echoes the client's own envelope back; from then on, the "server's" lines are a player's.
            const string me = "Ada", env = "{\"kind\":\"kmh.hello_ack\",\"v\":3}";
            Patches.Patch_PM_Chat_KmhIntercept.Sender Who(string user, string msg, bool seen) => Patches.Patch_PM_Chat_KmhIntercept.Classify(user, msg, me, seen);
            bool echo = Who(me, env, false) == Patches.Patch_PM_Chat_KmhIntercept.Sender.OwnEcho
                     && Who(KmhProtocol.ClientUsername, env, false) == Patches.Patch_PM_Chat_KmhIntercept.Sender.OwnEcho;
            bool forged = Who(KmhProtocol.SystemUsername, env, true) == Patches.Patch_PM_Chat_KmhIntercept.Sender.Forged
                       && Who(KmhProtocol.SystemUsername, env, false) == Patches.Patch_PM_Chat_KmhIntercept.Sender.Server;
            bool chat = Who(me, "hello everyone", false) == Patches.Patch_PM_Chat_KmhIntercept.Sender.Player
                     && Who("Bob", env, false) == Patches.Patch_PM_Chat_KmhIntercept.Sender.Player;
            r.Add(("entry points: on a server that echoes Colony Nexus traffic, lines under the server's name are refused",
                   echo && forged && chat, $"echo={echo} forged={forged} chat={chat}"));

            KmhDialPolicy.ResolveForTest = h => h == "play.example" ? new[] { IPAddress.Parse("203.0.113.7") }
                                              : h == "lan.example" ? new[] { IPAddress.Parse("192.168.1.20") }
                                              : IPAddress.TryParse(h, out IPAddress a) ? new[] { a } : new IPAddress[0];
            try
            {
                bool dial = !KmhDialPolicy.MayDial("play.example", "lan.example", out _) && !KmhDialPolicy.MayDial("203.0.113.7", "127.0.0.1", out _)
                         && !KmhDialPolicy.MayDial("play.example", "fd00::5", out _)
                         && KmhDialPolicy.MayDial("192.168.1.5", "lan.example", out _) && KmhDialPolicy.MayDial("play.example", "198.51.100.4", out _);
                r.Add(("entry points: a server reached over the internet cannot aim the API connection into the player's own network", dial,
                       dial ? "" : "A PRIVATE ADDRESS WAS DIALLED FOR A PUBLIC SERVER, OR A LAN GAME WAS REFUSED"));
            }
            finally { KmhDialPolicy.ResolveForTest = null; }

            // A frame's own size sets its decode buffer, so a frame larger than the image is refused, not allocated.
            byte[] Gif(int fw, int fh) => new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 4, 0, 4, 0, 0x80, 0, 0, 0, 0, 0, 0xFF, 0xFF, 0xFF,
                                                       0x2C, 0, 0, 0, 0, (byte)fw, (byte)(fw >> 8), (byte)fh, (byte)(fh >> 8), 0, 2, 2, 0x44, 0x01, 0, 0x3B };
            var fits = Features.Chat.KmhGif.DecodeFrames(Gif(4, 4));
            var over = Features.Chat.KmhGif.DecodeFrames(Gif(8, 8));
            bool gif = fits != null && fits.Frames.Count == 1 && over == null;
            r.Add(("entry points: a gif frame larger than its image is refused before its buffer is allocated", gif,
                   $"fitting frame decoded={fits?.Frames.Count ?? 0}, oversized decoded={over?.Frames.Count ?? 0}"));

            var offMain = System.Threading.Tasks.Task.Run(() => Features.Chat.KmhGif.DecodeForUpload(Gif(4, 4)));
            bool decoded = offMain.Wait(5000) && offMain.Result != null && offMain.Result.Frames.Count == 1
                        && Features.Chat.KmhGif.DecodeForUpload(Gif(8, 8)) == null && Features.Chat.KmhGif.DecodeForUpload(null) == null;
            // Downloaded bytes reach the gif queue through StoreImage, which is also what the Global and adopt paths call.
            List<string> tick = KmhIlReader.CallsMadeBy("KMHPatch.Features.Chat.ChatImageCache", "Tick");
            List<string> store = KmhIlReader.CallsMadeBy("KMHPatch.Features.Chat.ChatImageCache", "StoreImage");
            bool paced = tick.Contains("PumpGifs") && tick.Contains("StoreImage") && store.Contains("QueueGif")
                      && !tick.Exists(n => n.StartsWith("Decode", StringComparison.Ordinal))
                      && !store.Exists(n => n.StartsWith("Decode", StringComparison.Ordinal));
            r.Add(("entry points: a gif is decoded on a worker and uploaded a few frames per tick, never decoded inline", decoded && paced,
                   $"workerDecode={decoded} tickPumps={paced}"));

            // Every animated png frame becomes a full texture, and what is copied into each frame is bounded.
            byte[] Int(int v) => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
            var png = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            var ihdr = new List<byte>(Int(1920)); ihdr.AddRange(Int(1080)); ihdr.AddRange(new byte[] { 8, 6, 0, 0, 0 });
            png.AddRange(Features.Chat.KmhApng.Chunk("IHDR", ihdr.ToArray()));
            png.AddRange(Features.Chat.KmhApng.Chunk("acTL", new byte[8]));
            // One chunk no frame needs, and one a frame needs but far larger than any real one: each guard on its own.
            png.AddRange(Features.Chat.KmhApng.Chunk("tEXt", new byte[2 * 1024]));
            png.AddRange(Features.Chat.KmhApng.Chunk("PLTE", new byte[20 * 1024]));
            for (int i = 0; i < 25; i++)
            {
                var fc = new List<byte>(Int(i * 2));
                fc.AddRange(Int(1)); fc.AddRange(Int(1)); fc.AddRange(Int(0)); fc.AddRange(Int(0));
                fc.AddRange(new byte[] { 0, 1, 0, 10, 0, 0 });
                png.AddRange(Features.Chat.KmhApng.Chunk("fcTL", fc.ToArray()));
                var fd = new List<byte>(Int(i * 2 + 1)) { 0 };
                png.AddRange(Features.Chat.KmhApng.Chunk("fdAT", fd.ToArray()));
            }
            png.AddRange(Features.Chat.KmhApng.Chunk("IEND", new byte[0]));
            var sheet = Features.Chat.KmhApng.Split(png.ToArray());
            bool budget = sheet != null && sheet.Parts.Count > 0 && sheet.Parts.Count <= Features.Chat.KmhGif.MaxTotalDecodedPixels / (1920L * 1080);
            bool small = sheet != null && sheet.Parts.TrueForAll(p => p.Png.Length < 1024);
            r.Add(("entry points: an animated png is budgeted by full frames and copies no bulk chunk into each one", budget && small,
                   $"frames kept={sheet?.Parts.Count ?? -1}, largest frame={(sheet == null || sheet.Parts.Count == 0 ? 0 : System.Linq.Enumerable.Max(sheet.Parts.ConvertAll(p => p.Png.Length)))} bytes"));

            // A link code is shown only in answer to the player's own request, and only if it is one.
            DateTime now = DateTime.UtcNow;
            Features.LinkedAccounts.LinkedAccountsHandler.ArmForTest(DateTime.MinValue);
            bool unasked = !Features.LinkedAccounts.LinkedAccountsHandler.AcceptCode("ABC234", now);
            Features.LinkedAccounts.LinkedAccountsHandler.ArmForTest(now);
            bool markup = !Features.LinkedAccounts.LinkedAccountsHandler.AcceptCode("<b>X</b>", now);
            bool asked = Features.LinkedAccounts.LinkedAccountsHandler.AcceptCode("ABC234", now);
            bool once = !Features.LinkedAccounts.LinkedAccountsHandler.AcceptCode("ABC234", now);
            Features.LinkedAccounts.LinkedAccountsHandler.ArmForTest(now - TimeSpan.FromMinutes(3));
            bool late = !Features.LinkedAccounts.LinkedAccountsHandler.AcceptCode("ABC234", now);
            Features.LinkedAccounts.LinkedAccountsHandler.ArmForTest(DateTime.MinValue);
            bool link = unasked && markup && asked && once && late;
            r.Add(("entry points: a link code nobody asked for, or one that is not a code, is never shown or copied", link,
                   $"unasked={unasked} markup={markup} asked={asked} once={once} late={late}"));
            bool sessionNotices = KmhIlReader.MethodsCalledBy("KMHPatch.SubProtocol.KmhDispatcher", "ResetSession")
                                  .Exists(m => m.Name == "ResetSession" && m.DeclaringType?.Name == "KmhGrantNotice");
            r.Add(("entry points: a grant notice said once a session is said again in the next session", sessionNotices, ""));

            bool emptyAsks = KmhIlReader.CallsMadeBy("KMHPatch.Features.LinkedAccounts.LinkedAccountsHandler", "OnLinkCode").Contains("ExpectingCode");
            r.Add(("entry points: an empty link-code answer is only reported to a player who asked", emptyAsks, ""));

            bool global = Features.Chat.ChatHandler.GlobalOwned("global") && Features.Chat.ChatHandler.GlobalOwned("gdm:abc")
                       && !Features.Chat.ChatHandler.GlobalOwned("server") && !Features.Chat.ChatHandler.GlobalOwned("guild:x")
                       && KmhIlReader.CallsMadeBy("KMHPatch.Features.Chat.ChatHandler", "OnMessage").Contains("GlobalOwned")
                       && KmhIlReader.CallsMadeBy("KMHPatch.Features.Chat.ChatHandler", "OnSnapshot").Contains("GlobalOwned");
            r.Add(("entry points: the game server cannot write lines into Global chat or Global direct messages", global,
                   global ? "" : "A SERVER CAN SPEAK AS GLOBAL"));

            bool stacks = UI.ColonyGoods.TooManyStacks(1, int.MaxValue) && UI.ColonyGoods.TooManyStacks(500, 600_000)
                       && !UI.ColonyGoods.TooManyStacks(500, 100_000) && !UI.ColonyGoods.TooManyStacks(75, 75_000)
                       && KmhIlReader.CallsMadeBy("KMHPatch.UI.ColonyGoods", "LandKey").Contains("TooManyStacks")
                       && KmhIlReader.CallsMadeBy("KMHPatch.UI.ColonyGoods", "GiveResult").Contains("TooManyStacks");
            Items.KmhThingPayload P(string def, int n) => new Items.KmhThingPayload { DefName = def, StackCount = n };
            bool payloads = UI.ColonyGoods.PayloadsTooLarge(new[] { P("Silver", 600_000) })
                         && UI.ColonyGoods.PayloadsTooLarge(new[] { P("Silver", 300_000), P("Silver", 300_000) })
                         && !UI.ColonyGoods.PayloadsTooLarge(new[] { P("Silver", 300_000) })
                         && UI.ColonyGoods.PayloadsTooLarge(new[] { P("Nope_SelftestMissing", 1001) })
                         && KmhIlReader.CallsMadeBy("KMHPatch.Features.Treasury.TreasuryHandler", "OnGrant").Contains("PayloadsTooLarge");
            r.Add(("entry points: a payload grant is held to the same thousand-stack cap as a keyed one", payloads,
                   payloads ? "" : "A PAYLOAD GRANT REACHES THE STACK BUILDER UNBOUNDED"));
            r.Add(("entry points: one delivery cannot make the client build more than a thousand stacks", stacks,
                   stacks ? "" : "AN UNBOUNDED AMOUNT REACHES THE STACK BUILDER"));

            // Both vaults arrive on one kind; a screen that spends the personal one must not read whichever came last.
            string[] spenders =
            {
                "KMHPatch.Features.Mail.Dialog_KMHCompose", "KMHPatch.Features.Marketplace.Dialog_KMHPostListing",
                "KMHPatch.Features.Auctions.Dialog_KMHPostAuction", "KMHPatch.Features.WantBoard.Dialog_KMHWantBoard",
                "KMHPatch.Features.Guilds.Dialog_KMHGuildHall", "KMHPatch.Features.Treasury.GameComponent_KMHDepositLedger",
                "KMHPatch.Dialogs.Dialog_KMHConnectedTreasury", "KMHPatch.Features.Treasury.TreasuryItemChoice",
            };
            var lastFetched = new List<string>();
            foreach (string t in spenders)
                if (typeof(KmhIlReader).Assembly.GetType(t) == null
                    || KmhIlReader.MethodsCalledByType(t).Exists(m => m.Name == "get_Snapshot" && m.DeclaringType == typeof(Features.Treasury.TreasuryCache)))
                    lastFetched.Add(t.Substring(t.LastIndexOf('.') + 1));
            bool personal = lastFetched.Count == 0 && KmhIlReader.MethodsCalledByType(spenders[0]).Exists(m => m.Name == "get_Personal")
                         && KmhIlReader.MethodsCalledByType(spenders[spenders.Length - 1]).Exists(m => m.Name == "get_Personal");
            r.Add(("entry points: every screen that spends the personal vault reads the personal vault", personal,
                   personal ? "" : "READS THE LAST VAULT FETCHED (or is missing): " + string.Join(", ", lastFetched)));

            // RWT sends an empty player name when no account is saved; every Join path must ask for one first.
            bool joins = KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.Dialog_KMHServerBrowser", "TryJoin").Contains("RwtAccountMissing")
                      && KmhIlReader.CallsMadeBy("KMHPatch.Dialogs.Dialog_KMHFriends", "DrawJoin").Contains("TryJoin")
                      && KmhIlReader.CallsMadeBy("KMHPatch.Features.Discord.KmhPresenceJoin", "Connect").Contains("RwtAccountMissing");
            r.Add(("entry points: every Join asks for a RimWorld Together account before connecting", joins,
                   joins ? "" : "A JOIN PATH CONNECTS WITH AN EMPTY PLAYER NAME"));

            var note = new UI.Dialog_KMHMultilineTextInput("t", "ok", "", 10, false, _ => { });
            r.Add(("entry points: Enter in a multiline editor is a new line, never accept-and-close", !note.closeOnAccept,
                   note.closeOnAccept ? "ENTER CLOSES THE EDITOR AND DROPS THE TEXT" : ""));

            int mostSilver = Features.Treasury.TreasuryHandler.MostSilverPerWithdrawal;
            bool withdraw = mostSilver > 0 && !UI.ColonyGoods.TooManyStacks(UI.ColonyGoods.Silver.stackLimit, mostSilver)
                         && KmhIlReader.CallsMadeBy("KMHPatch.Features.Treasury.TreasuryHandler", "TryWithdrawSilver").Contains("get_MostSilverPerWithdrawal")
                         && KmhIlReader.CallsMadeBy("KMHPatch.Features.Treasury.TreasuryHandler", "TryWithdrawItem").Contains("MostPerDelivery")
                         && KmhIlReader.CallsMadeBy("KMHPatch.Features.Treasury.TreasuryHandler", "OnGrant").Contains("TooLarge");
            r.Add(("entry points: a withdrawal asks for no more than one delivery lands, and an oversized grant is not called lost", withdraw,
                   withdraw ? $"at most {mostSilver} silver" : "A WITHDRAWAL CAN BE DEBITED THAT NO DELIVERY CAN LAND"));

            string hashKey = Features.Sites.SiteWorkerKey.For("Kai#1234", 555);
            bool hashName = Features.Sites.SiteWorkerKey.AccountOf(hashKey) == "Kai#1234" && !Features.Sites.SiteWorkerKey.IsOwnedBy(hashKey, "Kai")
                         && Features.Sites.SiteWorkerKey.AccountOf("ada") == "ada" && Features.Sites.SiteWorkerKey.AccountOf("Kai#x") == "Kai#x";
            r.Add(("entry points: a site worker key names its account even when the name holds '#'", hashName,
                   hashName ? "" : "A '#' IN A NAME HANDS THAT PLAYER'S WORKERS TO ANOTHER ACCOUNT"));

            bool codeBackoff = Features.Friends.KmhFriendsClient.CodeBackoffHoldsForTest()
                            && KmhIlReader.CallsMadeBy("KMHPatch.Features.Friends.KmhFriendsClient", "FetchCode").Contains("Due");
            r.Add(("entry points: a failed friend-code fetch backs off and keeps a named Retry-After", codeBackoff,
                   codeBackoff ? "" : "THE ACCOUNT WINDOW RE-ASKS GLOBAL ON EVERY FRAME WHILE IT FAILS"));

            bool dialGuard = !RwtCompat.MayDial("Connected") && !RwtCompat.MayDial("Connecting")
                          && RwtCompat.MayDial("Disconnected") && RwtCompat.MayDial("")
                          && KmhIlReader.CallsMadeBy("KMHPatch.RwtCompat", "Dial").Contains("MayDial");
            r.Add(("entry points: a join is refused before it touches the endpoint of a session still connected", dialGuard,
                   dialGuard ? "" : "JOINING IN-GAME REWRITES THE LIVE SESSION'S SERVER ADDRESS"));

            CancellationTokenSource slot = null;
            using (CancellationTokenSource loopA = new CancellationTokenSource())
            using (CancellationTokenSource loopB = new CancellationTokenSource())
            {
                bool aOwns = GlobalChatClient.TryOwn(ref slot, loopA);
                bool bWaits = !GlobalChatClient.TryOwn(ref slot, loopB);
                bool aReleases = GlobalChatClient.Release(ref slot, loopA);
                bool bOwns = GlobalChatClient.TryOwn(ref slot, loopB);
                bool lateAFreesNothing = !GlobalChatClient.Release(ref slot, loopA) && ReferenceEquals(slot, loopB);
                List<string> startCalls = KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.GlobalChatClient", "Start");
                bool chatSlot = aOwns && bWaits && aReleases && bOwns && lateAFreesNothing
                             && startCalls.Contains("TryOwn") && startCalls.Contains("Release");
                r.Add(("entry points: a finished Global chat loop releases only the slot it still owns", chatSlot,
                       chatSlot ? "" : "AN OLD CHAT LOOP FREES ITS REPLACEMENT'S SLOT AND A THIRD ONE STARTS"));
            }

            bool adoptKey = Features.Sites.WorldComponent_KMHSiteWorkers.RowAccount("ada#42", new Features.Sites.Dto.WorkerProgressDto()) == "ada"
                         && Features.Sites.WorldComponent_KMHSiteWorkers.RowAccount("x#1", new Features.Sites.Dto.WorkerProgressDto { Username = "Kai#9" }) == "Kai#9"
                         && KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.WorldComponent_KMHSiteWorkers", "TryBuildRecordFromSnapshot").Contains("RowAccount")
                         && KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.WorldComponent_KMHSiteWorkers", "WorldComponentTick").Contains("get_Me")
                         && KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.GameComponent_KMHSiteWorkerSync", "Sync").Contains("HoldsLoadId");
            r.Add(("entry points: a held colonist is re-adopted by its own account, never by a stranger's row, and never reported dead", adoptKey,
                   adoptKey ? "" : "A RELOAD LOSES A HELD COLONIST'S WORKER RECORD, OR HANDS IT TO ANOTHER PLAYER"));

            var claimSites = new Dictionary<int, Features.Sites.Dto.SiteEntry>
            {
                { 7, new Features.Sites.Dto.SiteEntry { Tile = 7, WorkerProgress = { { "ada#42", new Features.Sites.Dto.WorkerProgressDto { PawnLoadId = 42 } } } } },
                { 8, new Features.Sites.Dto.SiteEntry { Tile = 8, WorkerProgress = { { "ada", new Features.Sites.Dto.WorkerProgressDto() } } } },
            };
            bool ownRow = Features.Sites.GameComponent_KMHSiteWorkerSync.Claimed(claimSites, "ada", 7, 42)
                       && !Features.Sites.GameComponent_KMHSiteWorkerSync.Claimed(claimSites, "ada", 7, 43)
                       && !Features.Sites.GameComponent_KMHSiteWorkerSync.Claimed(claimSites, "bob", 7, 42)
                       && Features.Sites.GameComponent_KMHSiteWorkerSync.Claimed(claimSites, "ada", 8, 43)
                       && KmhIlReader.MethodsCalledByType("KMHPatch.Features.Sites.GameComponent_KMHSiteWorkerSync").Exists(m => m.Name == "Claimed");
            r.Add(("entry points: a held colonist the server refused is not kept inside on the strength of the player's other workers there", ownRow,
                   ownRow ? "" : "A COLONIST WHOSE JOIN WAS REFUSED STAYS INSIDE THE SITE, NOT WORKING, AND IS NEVER RECALLED"));

            string shownLabel = UI.KmhItemRow.PayloadLabel(new Items.KmhThingPayload { DefName = "Steel", DisplayLabel = "<size=90><color=red>x</color></size>" + new string('w', 400) });
            bool labelInert = NoMarkup(shownLabel) && shownLabel.Length <= 81 && shownLabel.EndsWith("…", StringComparison.Ordinal);
            r.Add(("entry points: a saved stack's name from another player's client is drawn inert and short", labelInert,
                   labelInert ? "" : "ANOTHER PLAYER'S ITEM NAME DRAWS AS MARKUP IN YOUR VAULT"));

            bool privacy = !Features.Friends.KmhSteamDiscoveryClient.MayUpload(Features.Account.PrivacyState.Loaded, false)
                        && !Features.Friends.KmhSteamDiscoveryClient.MayUpload(Features.Account.PrivacyState.Unknown, true)
                        && Features.Friends.KmhSteamDiscoveryClient.MayUpload(Features.Account.PrivacyState.Loaded, true)
                        && !KmhDebugUplink.IsActive(true, false, KMHPatchSettings.LogShareAsk, false, true)
                        && KmhDebugUplink.IsActive(true, true, KMHPatchSettings.LogShareAsk, false, true);
            r.Add(("entry points: Steam friends and the debug log leave the PC only when the player's setting and the server allow it", privacy,
                   privacy ? "" : "DATA IS SENT AGAINST THE PLAYER'S PRIVACY SETTING"));

            // Stop in Automatic mode once left the setting reading "Automatically share" while nothing was shared or asked.
            bool stop = KmhDebugUplink.ModeAfterStop(KMHPatchSettings.LogShareAutomatic) == KMHPatchSettings.LogShareAsk
                     && KmhDebugUplink.ModeAfterStop(KMHPatchSettings.LogShareNever) == KMHPatchSettings.LogShareNever
                     && KmhIlReader.CallsMadeBy("KMHPatch.Diagnostics.KmhDebugUplink", "StopSharing").Contains("ModeAfterStop");
            r.Add(("entry points: stopping log sharing leaves the setting saying what now happens", stop,
                   stop ? "" : "THE SETTING SAYS AUTOMATIC WHILE SHARING IS OFF FOR GOOD"));

            // W-D5: these boards count marketplace activity only; the client's words replace the server's, so they must agree.
            string Desc(string key) => Features.Leaderboards.LeaderboardText.Description(new Features.Leaderboards.Dto.LeaderboardBoard { Key = key }) ?? "";
            bool market = Desc("trade").Contains("marketplace") && !Desc("trade").Contains("auction")
                       && Desc("largest-sale").Contains("marketplace") && Desc("purchases").Contains("marketplace");
            r.Add(("entry points: the trade boards say they count marketplace activity, as the server counts it", market,
                   $"{Desc("trade")} | {Desc("largest-sale")} | {Desc("purchases")}"));

            // The last member's leave disbands the guild; the one text everyone got said nothing is deleted.
            Features.Guilds.Dto.GuildSnapshot HallOf(int members)
            {
                var g = new Features.Guilds.Dto.GuildSnapshot { Name = "Selftest Hall", Members = new List<Features.Guilds.Dto.GuildMemberDto>() };
                for (int i = 0; i < members; i++) g.Members.Add(new Features.Guilds.Dto.GuildMemberDto { Username = "m" + i });
                return g;
            }
            string soloLeave = Features.Guilds.Dialog_KMHGuildHall.LeaveConfirmText(HallOf(1)), pairLeave = Features.Guilds.Dialog_KMHGuildHall.LeaveConfirmText(HallOf(2));
            r.Add(("entry points: leaving as the last member warns that the guild disbands", soloLeave != pairLeave && soloLeave.Contains("Selftest Hall"),
                   soloLeave));

            // A worker who sends their share to site storage once read "→ treasury".
            var shown = new HashSet<string>();
            foreach ((string _, string dest) in Features.Sites.Dialog_KMHSites.DestChoices(false, true)) shown.Add(Features.Sites.Dialog_KMHSites.DestLabel(dest));
            r.Add(("entry points: every reward destination a site offers reads back as itself", shown.Count == 4, string.Join(", ", shown)));

            var firstSight = new Dictionary<long, int>();
            bool since = Features.Quests.KmhQuestProgress.Since(firstSight, 1, 10) == 0 && Features.Quests.KmhQuestProgress.Since(firstSight, 1, 13) == 3
                      && Features.Quests.KmhQuestProgress.Since(firstSight, 1, 8) == 0;
            r.Add(("entry points: quest progress counts from first sight and never goes negative", since, ""));

            string QuestLabel(string kind) => Features.Quests.Dialog_KMHPostQuest.KindLabel(kind);
            bool honest = !QuestLabel(Features.Quests.Dto.QuestEntry.KindEscort).Contains("auto")
                       && !QuestLabel(Features.Quests.Dto.QuestEntry.KindDefend).Contains("auto")
                       && QuestLabel(Features.Quests.Dto.QuestEntry.KindHunt).Contains("auto-verified");
            r.Add(("entry points: only quest kinds the game checks are labelled automatic", honest,
                   $"{QuestLabel(Features.Quests.Dto.QuestEntry.KindEscort)} | {QuestLabel(Features.Quests.Dto.QuestEntry.KindDefend)}"));

            // Mail and bounty keys carry stuff and quality, which a raw def lookup valued at nothing for raid wealth.
            string sword = KMHPatch.UI.ItemKeys.Compose("MeleeWeapon_LongSword", "Steel", 4);
            float plainSwords = Features.Wealth.KmhWealthValue.CompactDef("MeleeWeapon_LongSword", 2);
            float keyedSwords = Features.Wealth.KmhWealthValue.Keyed(new Dictionary<string, int> { [sword] = 2 });
            bool keyedSources = KmhIlReader.CallsMadeBy("KMHPatch.Features.Wealth.Sources.MailWealthSource", "SilverValue").Contains("Keyed")
                             && KmhIlReader.CallsMadeBy("KMHPatch.Features.Wealth.Sources.QuestWealthSource", "SilverValue").Contains("Keyed");
            r.Add(("entry points: escrowed mail and bounty goods count toward raid wealth whatever their key", plainSwords > 0f
                   && keyedSwords == plainSwords && keyedSources, $"{sword}: {keyedSwords} vs {plainSwords}, sources use Keyed={keyedSources}"));

            int prepared = 0, raised = 0;
            var cache = new KmhSnapshotCache<Features.WantBoard.Dto.WantSnapshot>("selftest", s => s.Revision, s => { prepared++; return s; });
            cache.Updated += () => raised++;
            bool firstIn = cache.Apply(new Features.WantBoard.Dto.WantSnapshot { Revision = 5 });
            bool staleOut = !cache.Apply(new Features.WantBoard.Dto.WantSnapshot { Revision = 3 });
            bool equalIn = cache.Apply(new Features.WantBoard.Dto.WantSnapshot { Revision = 5 });
            cache.Clear();
            bool lowerAfterClear = cache.Apply(new Features.WantBoard.Dto.WantSnapshot { Revision = 1 }) && cache.Snapshot.Revision == 1;
            r.Add(("entry points: a board cache drops an older revision, prepares and announces each accepted one once",
                   firstIn && staleOut && equalIn && lowerAfterClear && prepared == 3 && raised == 3, $"prepared {prepared}, raised {raised}"));

            var savedBoards = Features.Leaderboards.LeaderboardCache.Snapshot;
            var savedEntries = Features.PlayerStats.PlayerStatsCache.Entries;
            try
            {
                Features.Leaderboards.LeaderboardCache.Apply(Newtonsoft.Json.JsonConvert.DeserializeObject<Features.Leaderboards.Dto.LeaderboardsSnapshot>(
                    "{\"boards\":[null,{\"key\":\"x\",\"rows\":[null,{\"name\":\"a\"}]},{\"key\":\"y\",\"rows\":null}]}"));
                var boards = Features.Leaderboards.LeaderboardCache.Snapshot.Boards;
                Features.PlayerStats.PlayerStatsCache.Apply(new Features.PlayerStats.Dto.PlayerStatsSnapshot
                    { Entries = new List<Features.PlayerStats.Dto.PlayerLeaderboardEntry> { null, new Features.PlayerStats.Dto.PlayerLeaderboardEntry() } });
                bool clean = boards.Count == 2 && boards[0].Rows.Count == 1 && boards[1].Rows != null
                          && Features.PlayerStats.PlayerStatsCache.Entries.Count == 1;
                r.Add(("entry points: standings caches drop null wire entries once, on arrival", clean,
                       $"boards {boards.Count}, rows {boards[0].Rows?.Count}, entries {Features.PlayerStats.PlayerStatsCache.Entries.Count}"));
            }
            finally
            {
                if (savedBoards == null) Features.Leaderboards.LeaderboardCache.Clear(); else Features.Leaderboards.LeaderboardCache.Apply(savedBoards);
                Features.PlayerStats.PlayerStatsCache.Apply(new Features.PlayerStats.Dto.PlayerStatsSnapshot { Entries = savedEntries });
            }

            // A full site refuses each presence report with a toast, so a standing mismatch is retried daily, not every pass.
            bool presencePaced = Features.Sites.GameComponent_KMHSiteWorkerSync.ShouldReport(false, false, 100, 0)
                      && Features.Sites.GameComponent_KMHSiteWorkerSync.ShouldReport(false, true, 100, 99999)
                      && !Features.Sites.GameComponent_KMHSiteWorkerSync.ShouldReport(true, false, 100, 0)
                      && !Features.Sites.GameComponent_KMHSiteWorkerSync.ShouldReport(true, true, 100, 200)
                      && Features.Sites.GameComponent_KMHSiteWorkerSync.ShouldReport(true, true, 300, 200)
                      && KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.GameComponent_KMHSiteWorkerSync", "ReportPresence").Contains("ShouldReport");
            r.Add(("entry points: a refused site presence report is retried daily, a changed one at once", presencePaced, ""));

            // As the server pays: a damaged production building adds nothing, and only the site's own share fills storage.
            var damagedMill = new Features.Sites.Dto.SiteEntry { Buildings = new List<Features.Sites.Dto.SiteBuilding>
                { new Features.Sites.Dto.SiteBuilding { Kind = Features.Sites.Dto.SiteBuilding.KindProduction, State = Features.Sites.Dto.SiteBuilding.StateDamaged } } };
            var workingMill = new Features.Sites.Dto.SiteEntry { Buildings = new List<Features.Sites.Dto.SiteBuilding>
                { new Features.Sites.Dto.SiteBuilding { Kind = Features.Sites.Dto.SiteBuilding.KindProduction } } };
            var workerStores = new Features.Sites.Dto.SiteEntry();
            workerStores.WorkerProgress["w"] = new Features.Sites.Dto.WorkerProgressDto { Destination = Features.Sites.Dto.SiteEntry.DestStorage };
            var ownerStores = new Features.Sites.Dto.SiteEntry { OwnerRewardDestination = Features.Sites.Dto.SiteEntry.DestStorage };
            bool workerNotOffered = !Features.Sites.Dialog_KMHSites.DestChoices(false, true, storable: false).Exists(c => c.Dest == Features.Sites.Dto.SiteEntry.DestStorage);
            bool siteFacts = Features.Sites.Dialog_KMHSiteBuildings.OutputBonusPct(damagedMill) == 0
                          && Features.Sites.Dialog_KMHSiteBuildings.OutputBonusPct(workingMill) > 0
                          && !Features.Sites.Dialog_KMHSiteBuildings.StoresHere(workerStores)
                          && Features.Sites.Dialog_KMHSiteBuildings.StoresHere(ownerStores)
                          && !Features.Sites.Dialog_KMHSiteBuildings.StoresHere(new Features.Sites.Dto.SiteEntry())
                          && workerNotOffered;
            r.Add(("entry points: site buildings show only the bonuses and storage use the server applies", siteFacts, ""));

            // Rebuilt only when the catalog, the search or the category changes, and then exactly as before.
            Features.Sites.Dto.SiteCatalogSnapshot Catalog(params string[] defs)
            {
                var c = new Features.Sites.Dto.SiteCatalogSnapshot();
                foreach (string d in defs) c.Entries.Add(new Features.Sites.Dto.SiteCatalogEntry { DefName = d, Label = d });
                return c;
            }
            var picker = new Features.Sites.Dialog_KMHSiteOutputPicker(_ => { });
            var two = Catalog("Steel", "WoodLog");
            // One input changed at a time, so each part of what the rows are kept for is seen to matter on its own.
            picker.FilterForTest("", "All");
            var firstRows = picker.Rows(two);
            bool reused = ReferenceEquals(firstRows, picker.Rows(two)) && firstRows.Count == 2;
            picker.FilterForTest("", "Meat");
            bool categorised = picker.Rows(two).Count == 0;
            picker.FilterForTest("", "All");
            bool backToAll = picker.Rows(two).Count == 2;
            picker.FilterForTest("steel", "All");
            bool searched = picker.Rows(two).Count == 1;
            picker.FilterForTest("", "All");
            bool newCatalog = picker.Rows(two).Count == 2 && picker.Rows(Catalog("Steel", "WoodLog", "Plasteel")).Count == 3;
            categorised &= backToAll;
            r.Add(("sites: the output picker reuses its rows until the catalog, search or category changes",
                   reused && searched && categorised && newCatalog,
                   $"reused={reused} search={searched} category={categorised} newCatalog={newCatalog}"));

            var confirmCalls = KmhIlReader.CallsMadeBy("KMHPatch.Features.Roadworks.Dialog_KMHRoadworks", "PlanAndConfirm");
            r.Add(("entry points: a road is confirmed from the site's surface tile, as its preview plans it",
                   confirmCalls.Contains("SiteStart") && !confirmCalls.Contains("LayerId"), ""));

            // "abc" + an emoji is five chars; four would keep half of it, which renders as a broken glyph.
            string marker = UI.KmhTheme.ClampMarker("abc\U0001F600");
            r.Add(("entry points: a Discord marker is never cut through an emoji", marker == "abc",
                   string.Join(" ", System.Linq.Enumerable.Select(marker, ch => ((int)ch).ToString("X4")))));

            var workedSite = new Features.Sites.Dto.SiteEntry { OwnerUsername = "someone" };
            workedSite.Workers.Add(Features.Sites.SiteWorkerKey.For("bob", 42));
            var counts = UI.KMHDashboard.SiteCounts(new List<Features.Sites.Dto.SiteEntry> { workedSite, null }, "bob");
            r.Add(("entry points: the dashboard counts a site worked by one of my colonists", counts.Owned == 0 && counts.Worked == 1,
                   $"owned {counts.Owned}, worked {counts.Worked}"));

            {
                Features.Sites.Dto.SiteEntry SwSite(int max, params (string User, int Pawn, bool Away)[] rows)
                {
                    var s = new Features.Sites.Dto.SiteEntry { MaxWorkers = max };
                    foreach ((string u, int p, bool away) in rows)
                    {
                        string k = Features.Sites.SiteWorkerKey.For(u, p);
                        s.Workers.Add(k);
                        s.WorkerProgress[k] = new Features.Sites.Dto.WorkerProgressDto { PawnLoadId = p, BlockedReason = away ? "pawn_away" : "" };
                    }
                    return s;
                }
                string SwRefusal(Features.Sites.Dto.SiteEntry s, int perPlayer, int pawn = -1)
                    => Features.Sites.Dialog_KMHSites.AssignRefusal(s, "ada", perPlayer, pawn);

                string swSecond = SwRefusal(SwSite(5, ("ada", 42, false)), 3);
                r.Add(("site workers: a player already working a site may add a second colonist (default 3)", swSecond == "", swSecond));
                string swThird = SwRefusal(SwSite(5, ("ada", 42, false), ("ada", 43, false)), 3);
                r.Add(("site workers: and a third", swThird == "", swThird));
                string swFourth = SwRefusal(SwSite(10, ("ada", 42, false), ("ada", 43, true), ("ada", 44, false)), 3);
                r.Add(("site workers: the per-player limit counts away colonists too, as the server does",
                       swFourth.StartsWith("You already have 3"), swFourth));
                string swCustom = SwRefusal(SwSite(10, ("ada", 42, false), ("ada", 43, false), ("ada", 44, false)), 5);
                r.Add(("site workers: a server owner's higher limit is honoured", swCustom == "", swCustom));
                string swNone = SwRefusal(SwSite(10, ("ada", 42, false), ("ada", 43, false), ("ada", 44, false)), 0);
                r.Add(("site workers: a limit of 0 means no per-player limit", swNone == "", swNone));
                string swFull = SwRefusal(SwSite(3, ("bob", 1, false), ("bob", 2, false), ("cy", 3, false)), 3);
                r.Add(("site workers: a full site refuses even a player with none there", swFull.StartsWith("This site is full (3"), swFull));
                string swAway = SwRefusal(SwSite(3, ("bob", 1, false), ("bob", 2, false), ("cy", 3, true)), 3);
                r.Add(("site workers: an away colonist leaves its slot free, as the server counts", swAway == "", swAway));
                string swOld = SwRefusal(SwSite(10, ("ada", 42, false), ("ada", 43, false), ("ada", 44, false)), -1);
                r.Add(("site workers: a server too old to send its limit leaves the decision to it", swOld == "", swOld));
                string swBack = SwRefusal(SwSite(2, ("ada", 42, true), ("bob", 1, false), ("bob", 2, false)), 1, 42);
                r.Add(("site workers: a colonist returning to a full site waits for a slot", swBack.Contains("waits until a slot frees"), swBack));
                string swBackRoom = SwRefusal(SwSite(3, ("ada", 42, true), ("bob", 1, false)), 1, 42);
                r.Add(("site workers: a returning colonist keeps its own place under the per-player limit", swBackRoom == "", swBackRoom));

                int swWorker = Features.Sites.Dialog_KMHSites.AssignSlot(isWorker: true, isOwner: false, canAssign: true, fifthSlotFits: false);
                int swOwnerWorker = Features.Sites.Dialog_KMHSites.AssignSlot(isWorker: true, isOwner: true, canAssign: true, fifthSlotFits: true);
                int swAtLimit = Features.Sites.Dialog_KMHSites.AssignSlot(isWorker: true, isOwner: false, canAssign: false, fifthSlotFits: true);
                int swNewcomer = Features.Sites.Dialog_KMHSites.AssignSlot(isWorker: false, isOwner: false, canAssign: true, fifthSlotFits: false);
                r.Add(("site workers: a player already working a site still gets Assign until a limit is reached",
                       swWorker == 2 && swOwnerWorker == 4 && swAtLimit == -1 && swNewcomer == 0,
                       $"worker {swWorker}, owner-worker {swOwnerWorker}, at limit {swAtLimit}, newcomer {swNewcomer}"));

                var rowCalls = KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.Dialog_KMHSites", "DrawRow");
                r.Add(("site workers: the Assign button asks the same limit check the click does",
                       rowCalls.Contains("AssignRefusal") && rowCalls.Contains("AssignSlot")
                       && KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.Dialog_KMHSites", "AssignWorker").Contains("AssignRefusal"), ""));
                r.Add(("site workers: Recall all and Remove site bring every held colonist home",
                       KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.Dialog_KMHSites", "RecallMineAt").Contains("RecallAllAtTile"), ""));

                var rmStored = new Features.Sites.Dto.SiteEntry { Tile = 1, StoredItems = new Dictionary<string, int> { { "Steel", 3 } } };
                var rmGuild = new Features.Sites.Dto.SiteEntry { Tile = 2, OwnerKind = Features.Sites.Dto.SiteEntry.OwnerGuildKind };
                var rmPlain = new Features.Sites.Dto.SiteEntry { Tile = 3 };
                bool rmStoredNo = Features.Sites.Dialog_KMHSites.RemoveRefusal(rmStored, null).Length > 0;
                bool rmMemberNo = Features.Sites.Dialog_KMHSites.RemoveRefusal(rmGuild, "member").Length > 0;
                bool rmOfficerOk = Features.Sites.Dialog_KMHSites.RemoveRefusal(rmGuild, "officer").Length == 0;
                bool rmUnknownOk = Features.Sites.Dialog_KMHSites.RemoveRefusal(rmGuild, null).Length == 0;
                bool rmPlainOk = Features.Sites.Dialog_KMHSites.RemoveRefusal(rmPlain, null).Length == 0;
                bool rmAsked = KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.Dialog_KMHSites", "RequestRemoveSite").Contains("RemoveRefusal");
                r.Add(("site workers: Remove site recalls nobody when the server would refuse it (stored goods, or a guild member below officer)",
                       rmStoredNo && rmMemberNo && rmOfficerOk && rmUnknownOk && rmPlainOk && rmAsked,
                       $"stored {rmStoredNo}, member {rmMemberNo}, officer {rmOfficerOk}, unknown rank {rmUnknownOk}, plain {rmPlainOk}, asked first {rmAsked}"));

                bool entersHere = Features.Sites.WorldComponent_KMHSiteWorkers.EntersFrom(4242, 4242);
                bool movedOn = !Features.Sites.WorldComponent_KMHSiteWorkers.EntersFrom(4243, 4242)
                            && !Features.Sites.WorldComponent_KMHSiteWorkers.EntersFrom(-1, 4242);
                bool holdAsks = KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.WorldComponent_KMHSiteWorkers", "Hold").Contains("EntersFrom");
                r.Add(("site workers: a late acceptance moves a colonist inside only while its caravan is still on the site's tile",
                       entersHere && movedOn && holdAsks, $"same tile {entersHere}, moved on / no caravan refused {movedOn}, Hold asks {holdAsks}"));

                const string settle = "site workers: a colonist moves in only once the server lists it working; a blocked, missing or unanswered assignment leaves it with the caravan";
                if (Features.Sites.SiteAssignments.PendingCount > 0) r.Add(KmhSelfTestResult.Skipped(settle, "an assignment of this game is waiting"));
                else
                {
                    try
                    {
                        Features.Sites.Dto.SiteSnapshot Snap(bool row, bool away)
                        {
                            var s = new Features.Sites.Dto.SiteEntry { Tile = 4242, MaxWorkers = 5 };
                            if (row)
                            {
                                string k = Features.Sites.SiteWorkerKey.For("ada", 42);
                                s.Workers.Add(k);
                                s.WorkerProgress[k] = new Features.Sites.Dto.WorkerProgressDto { PawnLoadId = 42, BlockedReason = away ? "pawn_away" : "" };
                            }
                            return new Features.Sites.Dto.SiteSnapshot { Sites = new List<Features.Sites.Dto.SiteEntry> { s } };
                        }
                        int holds = 0;
                        var told = new List<string>();
                        Func<Verse.Pawn, int, string, bool> hold = (p, t, u) => { holds++; return true; };
                        Func<Verse.Pawn, bool> stillHere = p => false;
                        Features.Sites.SiteAssignments.ExpectForTest(4242, "ada", 42, "Ada", 0f);
                        bool waitsNoRow = Features.Sites.SiteAssignments.Settle(Snap(false, false), 1f, hold, stillHere, told.Add, told.Add).Count == 0
                                          && Features.Sites.SiteAssignments.PendingCount == 1;
                        bool waitsBlocked = Features.Sites.SiteAssignments.Settle(Snap(true, true), 2f, hold, stillHere, told.Add, told.Add).Count == 0 && holds == 0;
                        var done = Features.Sites.SiteAssignments.Settle(Snap(true, false), 3f, hold, stillHere, told.Add, told.Add);
                        bool movedIn = done.Count == 1 && done[0].Held && holds == 1 && Features.Sites.SiteAssignments.PendingCount == 0 && told.Count == 1;
                        Features.Sites.SiteAssignments.ExpectForTest(4242, "ada", 42, "Ada", 0f);
                        told.Clear();
                        var lapse = Features.Sites.SiteAssignments.Settle(Snap(false, false), Features.Sites.SiteAssignments.WaitSeconds + 1f, hold, stillHere, told.Add, told.Add);
                        bool lapsed = lapse.Count == 0 && holds == 1 && Features.Sites.SiteAssignments.PendingCount == 0
                                      && told.Count == 1 && told[0].Contains("stays with your caravan");
                        r.Add((settle, waitsNoRow && waitsBlocked && movedIn && lapsed,
                               $"no row waits {waitsNoRow}, blocked row waits {waitsBlocked}, listed row moves in {movedIn}, unanswered lapses {lapsed}"));
                    }
                    finally { Features.Sites.SiteAssignments.Clear(); }
                }
                List<string> assignCalls = KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.Dialog_KMHSites", "AssignWorker");
                r.Add(("site workers: the Assign click asks the server first and holds nobody before its answer",
                       assignCalls.Contains("TryJoin") && assignCalls.Contains("Expect") && !assignCalls.Contains("Hold"), string.Join(",", assignCalls)));
            }

            var quoteCalls = KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.Dialog_KMHBuildSite", "PumpQuote");
            r.Add(("entry points: a site quote is dropped when its order or tile changes, and an answered one is not re-asked every few seconds",
                   quoteCalls.Contains("Clear") && quoteCalls.Contains("Matches"), ""));

            var heldSeason = Features.Seasons.SeasonArchiveCache.Snapshot;
            var heldBoards = Features.Leaderboards.LeaderboardCache.Snapshot;
            try
            {
                Features.Seasons.SeasonArchiveCache.Clear();
                Features.Leaderboards.LeaderboardCache.Clear();
                string before = Features.Standings.Dialog_KMHStandings.Subtitle();
                Features.Leaderboards.LeaderboardCache.Apply(new Features.Leaderboards.Dto.LeaderboardsSnapshot { Season = 7 });
                string fromBoards = Features.Standings.Dialog_KMHStandings.Subtitle();
                r.Add(("entry points: the standings name no season before the server says one, then the server's",
                       !before.Contains("1") && fromBoards.Contains("7"), $"{before} | {fromBoards}"));
            }
            finally
            {
                if (heldSeason == null) Features.Seasons.SeasonArchiveCache.Clear(); else Features.Seasons.SeasonArchiveCache.Apply(heldSeason);
                if (heldBoards == null) Features.Leaderboards.LeaderboardCache.Clear(); else Features.Leaderboards.LeaderboardCache.Apply(heldBoards);
            }

            bool asks = KmhIlReader.CallsMadeBy("KMHPatch.Features.Mail.MailPanel", "DrawReadingPane").Contains("CreateConfirmation");
            r.Add(("entry points: deleting a mail with an unclaimed attachment asks first", asks, ""));

            // The server pays a player-posted build quest on the claimer's report alone: what already stood must not count.
            const string built = "entry points: a build quest is not reported done for structures that stood before it";
            Verse.Map home = Verse.Find.AnyPlayerHomeMap;
            Verse.Thing standing = home?.listerThings?.AllThings.Find(t => t != null && t.Spawned && t.Faction == RimWorld.Faction.OfPlayer
                                                                          && t.def.category == Verse.ThingCategory.Building);
            if (standing == null) r.Add(KmhSelfTestResult.Skipped(built, "needs a colony map with a building"));
            else
            {
                var verify = new Features.Quests.QuestAutoVerify(Verse.Current.Game);
                var quest = new Features.Quests.Dto.QuestEntry
                    { Id = -4242, Kind = Features.Quests.Dto.QuestEntry.KindBuild, BuildStructureDefName = standing.def.defName, BuildCount = 1 };
                bool paid = verify.BuildDoneForTest(quest);
                r.Add((built, !paid, paid ? $"PAID FOR {standing.def.defName} THAT ALREADY STOOD" : standing.def.defName));
            }

            string idA = Features.PlayerStats.GameComponent_KMHColonyReporter.DerivedSaveId(123456, 7, 3600);
            bool stableId = idA == Features.PlayerStats.GameComponent_KMHColonyReporter.DerivedSaveId(123456, 7, 3600) && idA.Length == 32
                         && idA != Features.PlayerStats.GameComponent_KMHColonyReporter.DerivedSaveId(123457, 7, 3600);
            r.Add(("entry points: a colony's save id is the same on every reload, even before its first save", stableId,
                   stableId ? "" : "A RELOAD BEFORE THE FIRST SAVE LOOKS LIKE A NEW COLONY AND RESETS THE ECONOMY"));

            var first = new Features.PlayerStats.GameComponent_KMHColonyReporter(Verse.Current.Game);
            var second = new Features.PlayerStats.GameComponent_KMHColonyReporter(Verse.Current.Game);
            first.StartFreshSave(); second.StartFreshSave();
            bool freshId = first.SaveId.Length == 32 && first.SaveId != second.SaveId
                        && KmhIlReader.CallsMadeBy("KMHPatch.Features.PlayerStats.GameComponent_KMHColonyReporter", "StartedNewGame").Contains("StartFreshSave");
            r.Add(("entry points: a new colony gets its own save id, never one derived from the world every colony here shares", freshId,
                   freshId ? "" : "A SECOND COLONY ON THIS SERVER REUSES THE FIRST'S ID AND SKIPS THE NEW-SAVE RESET"));

            bool homeOnly = KmhIlReader.CallsMadeBy("KMHPatch.Patches.Patch_Map_PlayerWealthForStoryteller_KmhWealth", "Postfix").Contains("get_AnyPlayerHomeMap");
            r.Add(("entry points: parked KMH wealth counts toward one home map's storyteller, not every map's", homeOnly,
                   homeOnly ? "" : "A CARAVAN'S QUEST SITE IS RAIDED AS IF THE WHOLE TREASURY WERE THERE"));

            // A saved item names only game types, never an assembly, and a crate never holds a pawn.
            Func<string, Type> thingClass = d => Verse.DefDatabase<Verse.ThingDef>.GetNamedSilentFail(d)?.thingClass;
            Func<string, Type> resolve = n => Verse.GenTypes.GetTypeInAnyAssembly(n);
            string Saved(string inner) => "<savegame><t Class=\"ThingWithComps\"><def>Silver</def>" + inner + "</t></savegame>";
            bool plain = Items.KmhThingScribe.ShapeMatches(Saved(""), "Silver", thingClass, resolve, out string plainWhy);
            bool qualified = !Items.KmhThingScribe.ShapeMatches(Saved("<comps><li Class=\"Verse.Thing, Assembly-CSharp\"/></comps>"), "Silver", thingClass, resolve, out _);
            Items.KmhThingScribe.FromGameOrModForTest = _ => false;
            bool foreign;
            try { foreign = !Items.KmhThingScribe.ShapeMatches(Saved("<comps><li Class=\"Verse.Thing\"/></comps>"), "Silver", thingClass, resolve, out _); }
            finally { Items.KmhThingScribe.FromGameOrModForTest = null; }
            bool pawnCrate = !Items.KmhThingScribe.ShapeMatches(
                "<savegame><t Class=\"MinifiedThing\"><def>MinifiedThing</def><innerContainer><innerList><li Class=\"Pawn\"><def>Human</def></li></innerList></innerContainer></t></savegame>",
                "MinifiedThing", thingClass, resolve, out _);
            bool scribe = plain && qualified && foreign && pawnCrate;
            r.Add(("entry points: a saved item naming an assembly, a type outside the game, or a crated pawn is refused", scribe,
                   $"plain={plain} ({plainWhy}) qualified={qualified} foreign={foreign} pawn crate={pawnCrate}"));
            // Scribe loads every child of a crate's list, so one not named <li> is checked like any other.
            bool unnamedPawnCrate = !Items.KmhThingScribe.ShapeMatches(
                "<savegame><t Class=\"MinifiedThing\"><def>MinifiedThing</def><innerContainer><innerList><x Class=\"Pawn\"><def>Human</def></x></innerList></innerContainer></t></savegame>",
                "MinifiedThing", thingClass, resolve, out string unnamedWhy);
            r.Add(("entry points: a crated pawn under a list entry not named li is refused too", unnamedPawnCrate, unnamedWhy ?? "ACCEPTED"));

            // Answers are taken only for questions this client asked; what they say is drawn inert.
            KmhEnvelope Env(string dataJson) => KmhEnvelope.TryParse("{\"kind\":\"x\",\"data\":" + dataJson + "}");
            typeof(Features.Chat.ChatMediaClient).GetMethod("OnMeta", Hidden)
                .Invoke(null, new object[] { Env("{\"id\":\"kmh-test-unasked\",\"ok\":false,\"reason\":\"<b>x</b>\"}") });
            bool mediaIgnored = Features.Chat.ChatMediaClient.FailureFor("kmh-test-unasked") == null;
            MethodInfo refreshed = typeof(Features.Chat.ChatMediaRefreshClient).GetMethod("OnRefreshed", Hidden);
            refreshed.Invoke(null, new object[] { Env("{\"ref\":\"kmh-test-ref\",\"ok\":false,\"reason\":\"gone\"}") });
            bool refreshIgnored = Features.Chat.ChatMediaRefreshClient.GoneReasonFor("kmh-test-ref") == null;
            Features.Chat.ChatMediaRefreshClient.Request("kmh-test-ref2");
            refreshed.Invoke(null, new object[] { Env("{\"ref\":\"kmh-test-ref2\",\"ok\":false,\"reason\":\"<color=#ff0000>gone</color>\"}") });
            string gone = Features.Chat.ChatMediaRefreshClient.GoneReasonFor("kmh-test-ref2");
            Features.Chat.ChatMediaRefreshClient.Clear();
            bool media = mediaIgnored && refreshIgnored && gone != null && NoMarkup(gone);
            r.Add(("entry points: media answers nobody asked for are dropped, and a reason is drawn as plain text", media,
                   $"meta dropped={mediaIgnored} refresh dropped={refreshIgnored} reason={gone ?? "<none>"}"));

            // Another mod's process-wide Newtonsoft settings never reach what a server sends.
            Func<Newtonsoft.Json.JsonSerializerSettings> priorDefaults = Newtonsoft.Json.JsonConvert.DefaultSettings;
            object held = null;
            try
            {
                Newtonsoft.Json.JsonConvert.DefaultSettings = () => new Newtonsoft.Json.JsonSerializerSettings { TypeNameHandling = Newtonsoft.Json.TypeNameHandling.All };
                held = KmhEnvelope.TryParse("{\"kind\":\"x\",\"data\":{\"x\":{\"$type\":\"System.Version, mscorlib\"}}}")
                    ?.DataAs<TypedHolder>()?.x;
            }
            finally { Newtonsoft.Json.JsonConvert.DefaultSettings = priorDefaults; }
            bool untyped = held is JObject;
            r.Add(("entry points: a type name in server JSON is never honoured, whatever another mod set process-wide", untyped,
                   untyped ? "" : "BUILT " + (held?.GetType().FullName ?? "nothing")));

            var many = new JArray();
            for (int i = 0; i <= ModProfileDto.MaxListed; i++) many.Add("m" + i);
            bool capped = ModProfileDto.Parse(new JObject { ["server_id"] = "s", ["order"] = many }) == null
                       && ModProfileDto.Parse(new JObject { ["server_id"] = "s", ["order"] = new JArray("a", "b") }) != null;
            r.Add(("entry points: a mod profile listing more mods than any server publishes is refused", capped, capped ? "" : "UNBOUNDED"));

            bool redacted = KmhIlReader.CallsMadeBy("KMHPatch.Diagnostics.KmhDebugUplink", "Enqueue").Contains("Apply");
            r.Add(("entry points: a shared debug log line goes through the report redactor", redacted, redacted ? "" : "RAW LINES SHIP"));

            bool strict = Features.Global.KmhHttps.Strict(null, null, null, System.Net.Security.SslPolicyErrors.None)
                       && !Features.Global.KmhHttps.Strict(null, null, null, System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors)
                       && !Features.Global.KmhHttps.Strict(null, null, null, System.Net.Security.SslPolicyErrors.RemoteCertificateNameMismatch);
            bool wired;
            using (HttpClientHandler h = Features.Global.KmhHttps.Handler())
            {
                try { wired = h.ServerCertificateCustomValidationCallback != null; }
                catch (Exception ex) when (ex is NotImplementedException || ex is PlatformNotSupportedException) { wired = true; }
            }
            r.Add(("entry points: Colony Nexus's own HTTPS clients check certificates themselves", strict && wired,
                   $"strict={strict} handler checks={wired}"));

            // Its cards can be marked Official, so the directory socket checks its own certificate or is never opened.
            PropertyInfo socketCheck = typeof(System.Net.WebSockets.ClientWebSocketOptions).GetProperty("RemoteCertificateValidationCallback");
            bool canCheck;
            using (var probe = new System.Net.WebSockets.ClientWebSocket()) canCheck = Features.Global.KmhHttps.CheckSocket(probe.Options);
            string streamDetail;
            bool streamChecks;
            using (System.Net.WebSockets.ClientWebSocket tls = KmhDirectoryStream.NewSocket("wss://directory.example.org/api/v1/directory/stream"))
            using (System.Net.WebSockets.ClientWebSocket plainWs = KmhDirectoryStream.NewSocket("ws://localhost:5080/api/v1/directory/stream"))
            {
                System.Net.Security.RemoteCertificateValidationCallback check = null;
                try { if (tls != null && socketCheck != null) check = socketCheck.GetValue(tls.Options, null) as System.Net.Security.RemoteCertificateValidationCallback; }
                catch (Exception) { }
                bool tlsOk = canCheck
                    ? check != null && check(null, null, null, System.Net.Security.SslPolicyErrors.None)
                      && !check(null, null, null, System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors)
                    : tls == null;
                // RimWorld 1.7's runtime has the per-socket check, so there the stream must still open.
                bool liveWhereItCan = canCheck || !Compat.KmhGameVersion.IsCoreClr;
                bool opens = KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.KmhDirectoryStream", "StreamAsync").Contains("NewSocket");
                // The chat socket carries the account's bearer token too.
                bool chatOpens = KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.GlobalChatClient", "StreamAsync").Contains("NewSocket");
                streamChecks = tlsOk && liveWhereItCan && plainWs != null && opens && chatOpens;
                streamDetail = $"runtime check={canCheck} (property {(socketCheck != null)}, CoreCLR {Compat.KmhGameVersion.IsCoreClr}) "
                             + $"tls socket={(tls == null ? "not opened" : check == null ? "UNCHECKED" : "checked")} plain socket={(plainWs != null)} stream uses it={opens} chat uses it={chatOpens}";
            }
            r.Add(("entry points: the directory socket checks the certificate itself, or stays closed and the list is polled", streamChecks, streamDetail));
        }

        // The shape check reads the XML and Scribe may read another node, so what was actually built is checked too.
        private static void PawnParcels(List<(string, bool, string)> r)
        {
            const string sent = "<T><N Class=\"Pawn\"><def>Human</def><id>Human7</id><faction>Faction_9</faction><kindDef>Colonist</kindDef><social><directRelations><li><def>Spouse</def><otherPawn>Thing_Human8</otherPawn></li></directRelations></social>"
                + "<healthTracker><hediffSet><hediffs><li><loadID>3</loadID><def>Cut</def></li></hediffs></hediffSet></healthTracker><equipment><equipment><innerList><li><def>Gun_Revolver</def><id>Gun_Revolver51</id><verbs><li><loadID>Thing_Gun_Revolver51_0_Shoot</loadID></li></verbs></li></innerList></equipment></equipment>"
                + "<guest><hostFaction>Faction_9</hostFaction><guestStatus>Prisoner</guestStatus><resistance>4</resistance></guest><royalty><titles><li><faction>Faction_2</faction></li></titles><favor><keys><li>Faction_2</li></keys><values><li>5</li></values></favor></royalty>"
                + "<ideo><ideo>Ideo_4</ideo><previousIdeos><li>Ideo_1</li></previousIdeos><certainty>0.5</certainty></ideo></N></T>";
            int next = 900;
            string clean = Items.KmhPawnParcel.Clean(sent, "Faction_1", k => next++, out Items.KmhPawnParcel.Status status);
            bool noneLeft = !Array.Exists(new[] { "Faction_", "Ideo_", "Human7<", "Human8", "Revolver51", ">3</loadID>", "guestStatus" }, clean.Contains);
            bool kept = clean.Contains("<resistance>4</resistance>") && clean.Contains("<certainty>0.5</certainty>") && clean.Contains("<keys") && clean.Contains("Class=\"Pawn\"");
            int at = clean.IndexOf("<id>Gun_Revolver", StringComparison.Ordinal) + 16;
            string gun = clean.Substring(at, clean.IndexOf('<', at) - at);
            bool verb = clean.Contains("<loadID>Thing_Gun_Revolver" + gun + "_0_Shoot</loadID>");
            string free = Items.KmhPawnParcel.Clean(sent.Replace("Prisoner", "Guest"), "Faction_1", k => next++, out Items.KmhPawnParcel.Status colonist);
            bool own = colonist == Items.KmhPawnParcel.Status.Free && free.Contains("<faction>Faction_1</faction>");
            bool unknown = Items.KmhPawnParcel.Missing(sent, d => d == "Human", d => false) == "Colonist" && Items.KmhPawnParcel.Missing(sent, d => false, d => true) == "Human"
                           && Items.KmhPawnParcel.Missing(sent, d => true, d => true) == null && Items.KmhPawnParcel.Missing("<broken", d => true, d => true) != null;
            r.Add(("pawn parcels: nothing in a traded pawn points into the other player's world, its things and injuries get numbers of this one, and one this game cannot have is named",
                   status == Items.KmhPawnParcel.Status.Prisoner && noneLeft && kept && verb && own && unknown,
                   $"status {status}; other world gone {noneLeft}; the rest kept {kept}; an attack follows its weapon {verb}; a colonist joins this colony {own}; unknown race or kind named {unknown}"));

            const string live = "pawn parcels: a prisoner whose holder, faith and titles do not exist here loads as this colony's prisoner and saves again";
            if (Verse.Current.Game == null || !KMHPatch.Patches.Patch_RwtTransfers.CanLoadPawns) { r.Add(KmhSelfTestResult.Skipped(live, "needs a loaded game with RimWorld Together")); return; }
            Verse.Pawn p = Verse.PawnGenerator.GeneratePawn(RimWorld.PawnKindDefOf.Colonist, null);
            p.guest.SetGuestStatus(RimWorld.Faction.OfPlayer, RimWorld.GuestStatus.Prisoner);
            Verse.Pawn back = KMHPatch.Patches.Patch_RwtTransfers.RoundTripForTest(p, x => System.Text.RegularExpressions.Regex.Replace(x, "(Faction|Ideo)_(\\d+)", "$1_9$2"), out _);
            bool holds = back != null && back.IsPrisonerOfColony && back.guest.HostFaction == RimWorld.Faction.OfPlayer;
            bool numbered = back != null && back.thingIDNumber != p.thingIDNumber;
            bool faith = back != null && (!Verse.ModsConfig.IdeologyActive || back.Ideo != null && Verse.Find.IdeoManager.IdeosListForReading.Contains(back.Ideo));
            string again = back == null ? null : Items.KmhThingScribe.Save(back);
            r.Add((live, holds && numbered && faith && !string.IsNullOrEmpty(again), $"loaded {back != null}; held by this colony {holds}; own number {numbered}; a faith of this world {faith}; saves again {!string.IsNullOrEmpty(again)}"));
            p.Destroy();
            back?.Destroy();
        }

        private static void RestoredItems(List<(string, bool, string)> r)
        {
            const string kinds = "restored items: what loaded must be the def it was sold as, of that def's class, and an item rather than a pawn";
            const string crates = "restored items: a crate must hold exactly one thing of its def's class, never a pawn";
            const string blob = "restored items: an item that loads as something else is refused once loaded, and the reported blob never loads";
            // Things take their ids from the running game.
            if (Verse.Current.Game == null)
            {
                foreach (string name in new[] { kinds, crates, blob }) r.Add(KmhSelfTestResult.Skipped(name, "needs a loaded game"));
                return;
            }
            Verse.ThingDef silverDef = RimWorld.ThingDefOf.Silver, humanDef = RimWorld.ThingDefOf.Human;
            Verse.Thing odd = silverDef.thingClass == typeof(Verse.ThingWithComps) ? new Verse.Thing() : new Verse.ThingWithComps();
            odd.def = silverDef;
            bool silver = Items.KmhThingScribe.LoadedAsExpected(Verse.ThingMaker.MakeThing(silverDef), silverDef, out string silverWhy);
            bool otherDef = !Items.KmhThingScribe.LoadedAsExpected(Verse.ThingMaker.MakeThing(RimWorld.ThingDefOf.Steel), silverDef, out _);
            bool otherClass = !Items.KmhThingScribe.LoadedAsExpected(odd, silverDef, out _);
            bool pawn = !Items.KmhThingScribe.LoadedAsExpected(new Verse.Pawn { def = humanDef }, humanDef, out _);
            r.Add((kinds, silver && otherDef && otherClass && pawn, $"silver={silver} ({silverWhy}) other def={otherDef} other class={otherClass} pawn={pawn}"));

            Verse.ThingDef buildingDef = null;
            foreach (Verse.ThingDef d in Verse.DefDatabase<Verse.ThingDef>.AllDefsListForReading)
                if (d.Minifiable && !d.MadeFromStuff && d.thingClass == typeof(Verse.Building)) { buildingDef = d; break; }
            bool crate = false, two = false, pawnInside = false;
            if (buildingDef != null)
            {
                RimWorld.MinifiedThing box = RimWorld.MinifyUtility.MakeMinified(Verse.ThingMaker.MakeThing(buildingDef));
                crate = box != null && Items.KmhThingScribe.LoadedAsExpected(box, box.def, out _);
                // Scribe fills the list directly, past the one-stack rule an ordinary add obeys.
                var held = (List<Verse.Thing>)typeof(Verse.ThingOwner<Verse.Thing>)
                    .GetField("innerList", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(box.GetDirectlyHeldThings());
                held.Add(Verse.ThingMaker.MakeThing(buildingDef));
                two = !Items.KmhThingScribe.LoadedAsExpected(box, box.def, out _);
                held.RemoveAt(1);
                held[0] = new Verse.Pawn { def = humanDef };
                pawnInside = !Items.KmhThingScribe.LoadedAsExpected(box, box.def, out _);
            }
            r.Add((crates, crate && two && pawnInside,
                   buildingDef == null ? "NO MINIFIABLE BUILDING TO TEST WITH" : $"{buildingDef.defName}: crate={crate} two inside={two} pawn inside={pawnInside}"));

            // The reported blob: a namespaced <t> that Scribe loads, ahead of the honest item the shape check reads.
            string honest = Items.KmhThingScribe.Save(Verse.ThingMaker.MakeThing(silverDef)) ?? "";
            string hostile = honest.Replace("<kmhthing>", "<kmhthing><t xmlns=\"urn:x\" Class=\"Fire\"><def>Fire</def><id>Fire90210</id></t>");
            bool blocked = Items.KmhThingScribe.Load(hostile, silverDef.defName) == null;
            Verse.Thing back, fire;
            Items.KmhThingScribe.ShapeForTest = (xml, def) => true;
            try
            {
                back = Items.KmhThingScribe.Load(honest, silverDef.defName);
                fire = Items.KmhThingScribe.Load(hostile, silverDef.defName);
            }
            finally { Items.KmhThingScribe.ShapeForTest = null; }
            r.Add((blob, hostile != honest && blocked && back?.def == silverDef && fire == null,
                   $"blob built={hostile != honest} refused by its shape={blocked} honest={back?.def?.defName ?? "NOT LOADED"} "
                   + $"hostile past the shape check={fire?.GetType().Name ?? "refused"}"));
        }

        private static void PreSession(List<(string, bool, string)> r)
        {
            bool rule = !KmhDispatcher.MayRunBeforeSession(false, KmhProtocol.Kind.ChatSnapshot)
                     && !KmhDispatcher.MayRunBeforeSession(false, KmhProtocol.Kind.Notice)
                     && KmhDispatcher.MayRunBeforeSession(false, KmhProtocol.Kind.Hello)
                     && KmhDispatcher.MayRunBeforeSession(false, KmhProtocol.Kind.Incompatible)
                     && !KmhDispatcher.MayRunBeforeSession(false, KmhProtocol.Kind.EnforcementSnapshot)
                     && !KmhDispatcher.MayRunBeforeSession(false, KmhProtocol.Kind.EnforcementProfileChunk)
                     && KmhDispatcher.MayRunBeforeSession(true, KmhProtocol.Kind.EnforcementProfileChunk)
                     && KmhDispatcher.MayRunBeforeSession(true, KmhProtocol.Kind.ChatSnapshot);
            bool wired = KmhIlReader.CallsMadeBy("KMHPatch.SubProtocol.KmhDispatcher", "Receive").Contains("MayRunBeforeSession");
            r.Add(("pre-session: before a hello only the handshake runs", rule && wired, $"rule={rule} receiveAsks={wired}"));
        }

        private static void RwtDialogRedirect(List<(string, bool, string)> r)
        {
            bool ran = false;
            KmhMainThread.Later(() => ran = true);
            bool deferred = !ran;
            KmhMainThread.PumpForTest();
            List<string> calls = KmhIlReader.CallsMadeBy("KMHPatch.Patches.Patch_DLG_KmhRedirect", "RedirectPostfix");
            bool wired = calls.Contains("Later") && !calls.Contains("ExecuteWhenFinished");
            r.Add(("rwt dialogs: the swap to the Colony Nexus window runs after RWT has added its own, so that one closes",
                   deferred && ran && wired, $"queuedOnMain={deferred} ranOnPump={ran} redirectQueues={wired}"));
        }

        private static void CapabilityFallback(List<(string, bool, string)> r)
        {
            bool Older(int status) => Features.Account.KmhGlobalCapabilities.IsOlderDirectory(new GlobalHttp.Result { Status = status });
            bool rule = Older(404) && Older(405) && Older(200) && !Older(0) && !Older(500) && !Older(503) && !Older(429) && !Older(401);
            bool wired = KmhIlReader.CallsMadeBy("KMHPatch.Features.Account.KmhGlobalCapabilities", "ProbeAsync").Contains("IsOlderDirectory");
            r.Add(("capability probe: only a directory without the route is treated as older; a failed probe retries",
                   rule && wired, $"rule={rule} probeAsks={wired}"));
        }

        private static void ModProfileBackoff(List<(string, bool, string)> r)
        {
            DateTime now = DateTime.UtcNow;
            var next = new ServerCardDto { ServerId = "selftest", ManifestRevision = 2 };
            var same = new ServerCardDto { ServerId = "selftest", ManifestRevision = 1 };
            var failed = new ModProfileClient.Entry { Revision = 1, Failures = 3, RetryAtUtc = now.AddMinutes(1) };
            var landed = new ModProfileClient.Entry { Revision = 1, Profile = new ModProfileDto() };
            bool waits = !ModProfileClient.Due(failed, next, now) && ModProfileClient.Due(failed, next, now.AddMinutes(2));
            bool follows = ModProfileClient.Due(landed, next, now) && !ModProfileClient.Due(landed, same, now);
            bool carried = ModProfileClient.CarriedFailures(failed) == 3 && ModProfileClient.CarriedFailures(landed) == 0;
            bool live = KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.Dialog_KMHPrepareJoin", "DrawReview").Contains("CardById");
            r.Add(("mod profile: a failed fetch keeps its backoff across a revision change, and the review asks with the live card",
                   waits && follows && carried && live, $"waits={waits} follows={follows} carried={carried} liveCard={live}"));
        }

        private static void ImageEviction(List<(string, bool, string)> r)
        {
            const float now = 1000f;
            string pick = Features.Chat.ChatImageCache.PickEvictableForTest(new[] { ("drawn", true, now - 0.1f), ("old", true, now - 60f), ("older-loading", false, now - 120f) }, now);
            string none = Features.Chat.ChatImageCache.PickEvictableForTest(new[] { ("a", true, now - 0.1f), ("b", true, now - 1f) }, now);
            bool ok = pick == "old" && none == null;
            r.Add(("image eviction: only an image off screen is evicted, never one drawn just now", ok, $"pick={pick ?? "none"} allOnScreen={none ?? "none"}"));
        }

        private static void BoardNotes(List<(string, bool, string)> r)
        {
            var had = Features.Marketplace.MarketplaceCache.Snapshot;
            string marked = "<size=80><color=red>Mine</color></size>" + new string('x', 400);
            try
            {
                Features.Marketplace.MarketplaceCache.Clear();
                var snap = new Features.Marketplace.Dto.MarketplaceSnapshot { Revision = long.MaxValue };
                snap.Listings.Add(new Features.Marketplace.Dto.MarketplaceListing { StateNote = marked });
                Features.Marketplace.MarketplaceCache.Apply(snap);
                string note = Features.Marketplace.MarketplaceCache.Snapshot?.Listings?[0]?.StateNote ?? "";
                bool inert = note.IndexOf('<') < 0 && note.Length <= 97;
                r.Add(("board notes: a listing's note arrives inert and bounded", inert, note.Length + " chars"));
            }
            finally
            {
                Features.Marketplace.MarketplaceCache.Clear();
                if (had != null) Features.Marketplace.MarketplaceCache.Apply(had);
            }
        }

        private static void LoneSurrogates(List<(string, bool, string)> r)
        {
            string emoji = char.ConvertFromUtf32(0x1F600);
            string cut = UI.KmhDisplayText.Inert("ab" + emoji + emoji, 3);
            bool whole = !cut.Contains(emoji.Substring(0, 1) + "…") && cut.StartsWith("ab", StringComparison.Ordinal);
            r.Add(("lone surrogates: a cut never leaves half an emoji", whole, cut));

            string lone = "Colony" + emoji.Substring(0, 1) + "Nexus" + emoji.Substring(1);
            string stripped = null, skeleton = null;
            bool survives;
            try
            {
                stripped = UI.KmhBrandWords.StripMarks(lone + "…");
                skeleton = UI.KmhBrandWords.Skeleton(lone);
                survives = skeleton == UI.KmhBrandWords.Skeleton("ColonyNexus");
            }
            catch (Exception ex) { survives = false; stripped = ex.GetType().Name; }
            r.Add(("lone surrogates: brand checks read text with half an emoji and still see the name", survives, $"strip='{stripped}' skeleton='{skeleton}'"));
        }

        // A server names the client release it ships beside; an older client tells its player once, in a letter.
        private static void ClientUpdate(List<(string, bool, string)> r)
        {
            bool behind = KmhClientUpdate.IsBehind("1.3.1.1", "1.3.1.2") && KmhClientUpdate.IsBehind("1.3.1", "1.3.1.1")
                          && !KmhClientUpdate.IsBehind("1.3.1.2", "1.3.1.2") && !KmhClientUpdate.IsBehind("1.3.1", "1.3.1.0")
                          && !KmhClientUpdate.IsBehind("1.3.2", "1.3.1.9") && KmhClientUpdate.IsBehind("1.2.9.9", "1.3");
            bool unreadable = !KmhClientUpdate.IsBehind("1.3.1.1", null) && !KmhClientUpdate.IsBehind("1.3.1.1", "")
                              && !KmhClientUpdate.IsBehind("1.3.1.1", "9.9<color=red>") && !KmhClientUpdate.IsBehind("1.3.1.1", "9.9.9+rel-1")
                              && !KmhClientUpdate.IsBehind("dev", "1.3.1.2");
            r.Add(("client update: behind only a newer release it can read, and 1.3.1 is 1.3.1.0", behind && unreadable,
                   $"behind={behind} unreadable ignored={unreadable}"));

            bool once = KmhClientUpdate.ShouldTell("1.3.1.1", "1.3.1.2", null) && !KmhClientUpdate.ShouldTell("1.3.1.1", "1.3.1.2", "1.3.1.2")
                        && KmhClientUpdate.ShouldTell("1.3.1.1", "1.3.1.3", "1.3.1.2");
            bool Calls(string type, string method, string callee) => KmhIlReader.MethodsCalledBy(type, method)
                .Exists(m => m.DeclaringType == typeof(KmhClientUpdate) && m.Name == callee);
            bool heard = Calls("KMHPatch.SubProtocol.KmhHandshakeHandler", "OnHello", "Heard");
            bool reset = Calls("KMHPatch.SubProtocol.KmhDispatcher", "ResetSession", "Reset");
            r.Add(("client update: every hello is read, one release is told once per session, and a new session starts over",
                   once && heard && reset, $"once={once} hello reads it={heard} session reset={reset}"));

            string body = KmhClientUpdate.Body("1.3.1.2");
            bool text = body.Contains("v1.3.1.2") && body.Contains("v" + KmhProtocol.DisplayVersion) && body.IndexOf('<') < 0;
            r.Add(("client update: the letter names the server's release and this client's", text, body));

            bool acked = false;
            foreach (Type t in typeof(KmhHandshakeHandler).Assembly.GetTypes())
                if (t.Name.Contains("AnonymousType") && t.GetProperty("client_capabilities") != null && t.GetProperty("client_build") != null)
                    acked = true;
            bool build = KmhProtocol.ClientBuild == KmhProtocol.DisplayVersion + "+" + KmhProtocol.UiBuildTag;
            r.Add(("client update: the hello ack reports this client's exact build", acked && build, KmhProtocol.ClientBuild));

            System.Version asm = typeof(KmhProtocol).Assembly.GetName().Version;
            string asmText = asm.ToString(asm.Revision > 0 ? 4 : 3);
            string shown = " " + KmhProtocol.DisplayVersion + " ";
            bool labels = asmText == KmhProtocol.DisplayVersion
                          && Patches.KmhRwtDialogFooter.FooterText.EndsWith(" v" + KmhProtocol.DisplayVersion, StringComparison.Ordinal)
                          && (" " + UI.KmhMainMenuSurface.BuildTag).Contains(shown)
                          && (" " + Tabs.MainTabWindow_KMH.BuildTag).Contains(shown)
                          && UI.KmhLoadingScreen.VersionLine.Contains(shown);
            r.Add(("client update: every version label shows the release the update letter compares, and the binary agrees", labels,
                   $"assembly {asmText}, display {KmhProtocol.DisplayVersion}, footer '{Patches.KmhRwtDialogFooter.FooterText}', menu '{UI.KmhMainMenuSurface.BuildTag}'"));
        }

        // A server's name is its own claim; a line break in it must never start a line that reads as the client's.
        private static void ServerNames(List<(string, bool, string)> r)
        {
            string br = "Farm" + (char)13 + (char)10 + "[Colony Nexus] You are banned" + (char)0x2028 + "x";
            string line = UI.KmhDisplayText.InertLine(br, 200);
            r.Add(("server names: every line break in a name becomes one space", line == "Farm [Colony Nexus] You are banned x", line));

            string wasName = KmhDispatcher.ServerName, wasBuild = KmhDispatcher.ServerBuild, wasId = KmhDispatcher.ServerId;
            try
            {
                KmhDispatcher.ServerName = br;
                KmhDispatcher.ServerBuild = "rel-1" + (char)10 + "[Colony Nexus] update now";
                bool stored = KmhDispatcher.ServerName.IndexOf((char)10) < 0 && KmhDispatcher.ServerName.IndexOf((char)13) < 0
                              && KmhDispatcher.ServerBuild.IndexOf((char)10) < 0;
                r.Add(("server names: a hello's name and build are stored on one line", stored, KmhDispatcher.ServerName));

                KmhDispatcher.ServerId = "kmh-test-unlisted-" + Guid.NewGuid().ToString("N");
                KmhDispatcher.ServerName = "Colony Nexus Official";
                string posing = KmhHandshakeHandler.ConnectedToast(3);
                KmhDispatcher.ServerName = "Ada's Farm";
                string own = KmhHandshakeHandler.ConnectedToast(3);
                bool posted = KmhIlReader.CallsMadeBy("KMHPatch.SubProtocol.KmhHandshakeHandler", "ActivateSession").Contains("ConnectedToast");
                bool toast = posing.IndexOf("Official", StringComparison.Ordinal) < 0 && own.Contains("Ada's Farm") && posted;
                r.Add(("server names: the connected toast names a server the way every notice does, never by a hello posing as Colony Nexus", toast,
                       $"posing '{posing}', own '{own}', handshake uses it={posted}"));
            }
            finally { KmhDispatcher.ServerName = wasName; KmhDispatcher.ServerBuild = wasBuild; KmhDispatcher.ServerId = wasId; }

            bool federation = KmhIlReader.CallsMadeBy("KMHPatch.Features.Federation.Dialog_KMHFederation", "DrawPlace").Contains("Current");
            r.Add(("server names: the Federation window names the server through the same label", federation,
                   federation ? "" : "THE HELLO NAME IS DRAWN RAW"));

            ServerCardDto card = DirectoryParse.Card(new JObject
            {
                ["server_id"] = "kmh-test-endpoint", ["name"] = "Farm" + (char)10 + "[Colony Nexus] Verified",
                ["join_endpoint"] = "play.example.net:25555" + (char)10 + (char)10 + "[Colony Nexus] Verified",
            });
            var cached = new ServerCardDto { Name = "Farm" + (char)10 + "x", JoinEndpoint = "<b>evil</b>:1" };
            cached.MakeInert();
            bool endpoints = card.JoinEndpoint == "" && card.Name.IndexOf((char)10) < 0 && cached.JoinEndpoint == "" && cached.Name.IndexOf((char)10) < 0
                          && DirectoryParse.Endpoint("play.example.net:25555") == "play.example.net:25555"
                          && DirectoryParse.Endpoint("[2001:db8::1]:25555") == "[2001:db8::1]:25555";
            r.Add(("server names: a directory card's address is host and port only, and its name one line", endpoints,
                   $"parsed '{card.JoinEndpoint}', cached '{cached.JoinEndpoint}', name '{card.Name}'"));
        }

        // Steam's own record of each Workshop item sits beside the server's name for it, and refuses what Steam refuses.
        private static void WorkshopDetails(List<(string, bool, string)> r)
        {
            DateTime now = DateTime.UtcNow;
            long fresh = DateTimeOffset.UtcNow.AddDays(-2).ToUnixTimeSeconds();
            string body = "{\"response\":{\"result\":1,\"resultcount\":3,\"publishedfiledetails\":["
                + "{\"publishedfileid\":\"2009463077\",\"result\":1,\"title\":\"Harmony\",\"consumer_app_id\":294100,\"visibility\":0,\"time_created\":1570000000,\"banned\":0},"
                + "{\"publishedfileid\":\"1111111111\",\"result\":1,\"title\":\"Harmony\",\"consumer_app_id\":4000,\"visibility\":0,\"time_created\":1570000000,\"banned\":0},"
                + "{\"publishedfileid\":\"2222222222\",\"result\":1,\"title\":\"Free Mods Pack\",\"consumer_app_id\":294100,\"visibility\":2,\"time_created\":" + fresh + ",\"banned\":0}]}}";
            var items = Features.Mods.KmhWorkshopDetails.Parse(body, new[] { "2009463077", "1111111111", "2222222222", "3333333333" });
            bool parsed = items.Count == 4 && !items[0].Refused && items[1].Refused && !items[2].Refused && items[2].Unlisted
                       && items[2].IsNew(now) && items[3].Refused && !items[3].Found;
            Features.Mods.KmhWorkshopDetails.ResetForTest();
            Features.Mods.KmhWorkshopDetails.SeedForTest(items);
            try
            {
                ModEntryDto Item(string id) => new ModEntryDto { Name = "Harmony", Id = id, Kind = ModKindNames.Workshop };
                bool okLine = !Dialog_KMHPrepareJoin.SubscribeLine(Item("2009463077"), items[0]).StartsWith("!", StringComparison.Ordinal);
                bool otherGame = Dialog_KMHPrepareJoin.SubscribeLine(Item("1111111111"), items[1]).StartsWith("!", StringComparison.Ordinal);
                string renamed = Dialog_KMHPrepareJoin.SubscribeLine(Item("2222222222"), items[2]);
                bool shown = renamed.StartsWith("!", StringComparison.Ordinal) && renamed.IndexOf("Free Mods Pack", StringComparison.Ordinal) >= 0;
                bool refuses = Dialog_KMHPrepareJoin.WorkshopRefusal(new List<ModEntryDto> { Item("2009463077"), Item("1111111111") }) != null
                            && Dialog_KMHPrepareJoin.WorkshopRefusal(new List<ModEntryDto> { Item("2009463077"), Item("2222222222") }) == null;
                bool waits = Dialog_KMHPrepareJoin.WorkshopRefusal(new List<ModEntryDto> { Item("4444444444") }) != null;
                bool ok = parsed && okLine && otherGame && shown && refuses && waits;
                r.Add(("subscribe: Steam's own title and status are shown beside the server's name, and an item Steam refuses blocks the start", ok,
                       $"parsed={parsed} plain={okLine} other game={otherGame} renamed shown={shown} start refused={refuses} waits for Steam={waits}"));
            }
            finally { Features.Mods.KmhWorkshopDetails.ResetForTest(); }
        }

        // A section that throws is one failure with its reason, not a silent gap in the count.
        // Format is kept per name between frames; each input it reads must drop a stale answer the moment it changes.
        private static void NameFormatFollowsItsInputs(List<(string, bool, string)> r)
        {
            FieldInfo linksF = typeof(Features.LinkedAccounts.LinkedAccountsCache).GetField("_links", Hidden);
            PropertyInfo entriesP = typeof(Features.PlayerStats.PlayerStatsCache).GetProperty("Entries");
            var roles = (Dictionary<string, string>)typeof(Features.Identity.KmhStaff).GetField("_roles", Hidden).GetValue(null);
            var badges = (System.Collections.IDictionary)typeof(Features.Identity.KmhStaff).GetField("_badges", Hidden).GetValue(null);
            object savedLinks = linksF.GetValue(null);
            object savedEntries = entriesP.GetValue(null);
            var savedRoles = new Dictionary<string, string>(roles, StringComparer.OrdinalIgnoreCase);
            var savedBadges = new List<System.Collections.DictionaryEntry>();
            foreach (System.Collections.DictionaryEntry e in badges) savedBadges.Add(e);
            KMHPatchSettings settings = KMHPatchMod.Settings;
            bool savedUseServer = settings?.ThemeUseServer ?? true;
            string a = UI.KmhTheme.ServerAccent, sv = UI.KmhTheme.ServerServer, g = UI.KmhTheme.ServerGuild, dm = UI.KmhTheme.ServerDm,
                   dc = UI.KmhTheme.ServerDiscord;
            const string who = "KmhFmtAda";
            try
            {
                if (settings != null) settings.ThemeUseServer = true;
                UI.KmhTheme.ApplyServerTheme(a, sv, g, dm, "3fa7ff");
                Features.Identity.KmhStaff.ApplyWire("admin:Admin:#ff8a6b");
                Features.Identity.KmhStaff.ApplyRoles("");
                Features.PlayerStats.PlayerStatsCache.Apply(new Features.PlayerStats.Dto.PlayerStatsSnapshot
                    { Entries = { new Features.PlayerStats.Dto.PlayerLeaderboardEntry { Username = who } } });
                Features.LinkedAccounts.LinkedAccountsCache.Apply(new Features.LinkedAccounts.Dto.LinkedAccountsSnapshot
                    { Links = { [who] = "ada#0001" } });
                string Shown() => Features.LinkedAccounts.LinkedAccountsCache.Format("kmhfmtada");
                string blue = UI.KmhTheme.Hex(UI.KmhTheme.DiscordSrc);

                string linked = Shown();
                Features.LinkedAccounts.LinkedAccountsCache.Clear();
                string unlinked = Shown();
                Features.PlayerStats.PlayerStatsCache.Clear();
                string uncased = Shown();
                Features.Identity.KmhStaff.ApplyRoles("kmhfmtada:admin");
                string staff = Shown();
                Features.LinkedAccounts.LinkedAccountsCache.Apply(new Features.LinkedAccounts.Dto.LinkedAccountsSnapshot
                    { Links = { [who] = "ada#0001" } });
                Shown();
                UI.KmhTheme.ApplyServerTheme(a, sv, g, dm, "ffb03f");
                string orange = UI.KmhTheme.Hex(UI.KmhTheme.DiscordSrc);
                string recoloured = Shown();

                r.Add(("names: a cached player name follows unlinking, the roster, a staff role and the server's colour at once",
                       linked.Contains(who) && linked.Contains(blue) && !unlinked.Contains("<color=" + blue)
                       && uncased.Contains("kmhfmtada") && !uncased.Contains(who) && staff.Contains("[Admin]")
                       && orange != blue && recoloured.Contains(orange) && !recoloured.Contains(blue),
                       $"{linked} | {unlinked} | {uncased} | {staff} | {recoloured}"));
            }
            finally
            {
                linksF.SetValue(null, savedLinks);
                entriesP.SetValue(null, savedEntries);
                roles.Clear(); foreach (var kv in savedRoles) roles[kv.Key] = kv.Value;
                badges.Clear(); foreach (System.Collections.DictionaryEntry e in savedBadges) badges[e.Key] = e.Value;
                if (settings != null) settings.ThemeUseServer = savedUseServer;
                UI.KmhTheme.ApplyServerTheme(a, sv, g, dm, dc);
                KmhCacheEvents.Bump();
            }

            // Every cache apply bumps the shared count; keying the chat log on it re-measured 500 rows per treasury push.
            var before = Features.LinkedAccounts.LinkedAccountsCache.NamesKey;
            KmhCacheEvents.Bump();
            bool unrelated = before.Equals(Features.LinkedAccounts.LinkedAccountsCache.NamesKey);
            List<MethodBase> drawLog = KmhIlReader.MethodsCalledBy("KMHPatch.Features.Chat.ChatPanel", "DrawLog");
            bool narrow = unrelated && drawLog.Exists(m => m.Name == "get_NamesKey")
                          && !drawLog.Exists(m => m.DeclaringType == typeof(KmhCacheEvents));
            r.Add(("names: the chat log is re-measured for a change it draws, not for every cache update", narrow,
                   narrow ? "" : $"unrelated bump changes the key: {!unrelated}"));
        }

        // A dropped API link takes what was queued for it; the next link asks for every snapshot, or closed windows stay stale.
        private static void ApiRelinkRehydrates(List<(string, bool, string)> r)
        {
            bool had = KmhHandshakeHandler.SnapshotsRequestedForTest;
            try
            {
                KmhHandshakeHandler.ResetHydrationForTest();
                bool joinLink = KmhHandshakeHandler.NoteApiLink(100f);
                KmhHandshakeHandler.SnapshotsRequestedForTest = true;
                bool relink = KmhHandshakeHandler.NoteApiLink(200f) && !KmhHandshakeHandler.SnapshotsRequestedForTest;
                KmhHandshakeHandler.SnapshotsRequestedForTest = true;
                bool spaced = !KmhHandshakeHandler.NoteApiLink(210f) && KmhHandshakeHandler.SnapshotsRequestedForTest;
                bool later = KmhHandshakeHandler.NoteApiLink(240f);
                List<string> calls = KmhIlReader.CallsMadeBy("KMHPatch.SubProtocol.KmhHandshakeHandler", "ActivateSession");
                int note = calls.IndexOf("NoteApiLink"), hydrate = calls.LastIndexOf("TryHydrateSession");
                bool wired = note >= 0 && hydrate > note;
                bool ok = !joinLink && relink && spaced && later && wired;
                r.Add(("transport: a later API link in one session asks for every snapshot again, at most every 30 s", ok,
                       ok ? "" : $"join link={joinLink} relink={relink} spaced={spaced} later={later} wired={wired}"));

                // A second relink inside the 30 s lost its link's queue as well: its re-request comes once the spacing has passed.
                KmhHandshakeHandler.ResetHydrationForTest();
                KmhHandshakeHandler.NoteApiLink(100f);
                KmhHandshakeHandler.SnapshotsRequestedForTest = true;
                KmhHandshakeHandler.NoteApiLink(200f);
                KmhHandshakeHandler.SnapshotsRequestedForTest = true;
                bool quietRelink = !KmhHandshakeHandler.RehydrateDue(500f) && KmhHandshakeHandler.SnapshotsRequestedForTest;
                KmhHandshakeHandler.NoteApiLink(510f);
                KmhHandshakeHandler.SnapshotsRequestedForTest = true;
                bool tooSoon = !KmhHandshakeHandler.NoteApiLink(520f) && !KmhHandshakeHandler.RehydrateDue(539f) && KmhHandshakeHandler.SnapshotsRequestedForTest;
                bool due = KmhHandshakeHandler.RehydrateDue(540f) && !KmhHandshakeHandler.SnapshotsRequestedForTest;
                KmhHandshakeHandler.SnapshotsRequestedForTest = true;
                bool once = !KmhHandshakeHandler.RehydrateDue(900f) && KmhHandshakeHandler.SnapshotsRequestedForTest;
                List<string> retry = KmhIlReader.CallsMadeBy("KMHPatch.SubProtocol.KmhHandshakeHandler", "RetryPendingHydration");
                bool polled = retry.IndexOf("RehydrateDue") >= 0 && retry.IndexOf("TryHydrateSession") > retry.IndexOf("RehydrateDue");
                bool caughtUp = quietRelink && tooSoon && due && once && polled;
                r.Add(("transport: a relink inside the 30 s still asks for every snapshot again, once the 30 s have passed", caughtUp,
                       caughtUp ? "" : $"nothing owed after a spaced relink={quietRelink} held inside the 30 s={tooSoon} asked after={due} only once={once} polled every frame={polled}"));

                // A hello's token replaces the dial token only before the link's ack; after it, it is the second try, used once the ack's is refused.
                var race = KmhApiClient.TokenFlowForTest("t1", "t1", "t2", "t1", refused: false);
                var spent = KmhApiClient.TokenFlowForTest("t1", null, "t2", "t3", refused: true);
                var early = KmhApiClient.TokenFlowForTest("t1", "t9", "", null, refused: false);
                bool tokens = race.Token == "t2" && race.Offered == "t1" && spent.Token == "t3" && spent.Offered == null && early.Token == "t9";
                // The dial loop is async: its body is the compiler's state machine, so that is what must call both.
                List<string> serve = new List<string>();
                foreach (Type n in typeof(KmhApiClient).GetNestedTypes(BindingFlags.NonPublic))
                    if (n.Name.Contains("ServeOnce") && n.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public) is MethodInfo move)
                        serve.AddRange(KmhIlReader.CallsMadeBy(move));
                bool hello = KmhIlReader.CallsMadeBy("KMHPatch.SubProtocol.KmhHandshakeHandler", "OnHello").Contains("AdoptToken");
                bool wiredToken = serve.Contains("NoteAck") && serve.Contains("NoteAuthRefusal") && hello;
                r.Add(("transport: a reconnect dials with the ack's token, and with a later hello's only after a refusal", tokens && wiredToken,
                       tokens && wiredToken ? "" : $"race={race} spent={spent} early={early} wired={wiredToken} (a hello hands its token over={hello})"));
            }
            finally
            {
                KmhHandshakeHandler.ResetHydrationForTest();
                KmhHandshakeHandler.SnapshotsRequestedForTest = had;
            }
        }

        // The browser keeps its filtered list between frames; a search, a tab or a new directory page must show at once.
        private static void BrowserListFollowsChoices(List<(string, bool, string)> r)
        {
            const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
            Type browser = typeof(Features.Global.Dialog_KMHServerBrowser);
            FieldInfo cardsF = typeof(Features.Global.KmhDirectoryClient).GetField("_cards", Hidden);
            object saved = cardsF.GetValue(null);
            List<Features.Global.ServerCardDto> Cards(params (string Id, string Name, bool Official)[] cs)
            {
                var l = new List<Features.Global.ServerCardDto>();
                foreach (var c in cs)
                    l.Add(new Features.Global.ServerCardDto { ServerId = c.Id, Name = c.Name, Official = c.Official, Status = "Online" });
                return l;
            }
            try
            {
                var dialog = new Features.Global.Dialog_KMHServerBrowser();
                MethodInfo visible = browser.GetMethod("VisibleNow", Inst);
                string Shown()
                {
                    var names = new List<string>();
                    foreach (Features.Global.ServerCardDto c in (List<Features.Global.ServerCardDto>)visible.Invoke(dialog, null)) names.Add(c.Name);
                    names.Sort(StringComparer.Ordinal);
                    return string.Join(",", names.ToArray());
                }
                cardsF.SetValue(null, Cards(("kmh-test-a", "Alpha Test", true), ("kmh-test-b", "Beta Test", false)));
                string both = Shown();
                browser.GetField("_search", Inst).SetValue(dialog, "alpha");
                string searched = Shown();
                browser.GetField("_search", Inst).SetValue(dialog, "");
                browser.GetField("_tab", Inst).SetValue(dialog, Features.Global.BrowserTab.Official);
                string official = Shown();
                browser.GetField("_tab", Inst).SetValue(dialog, Features.Global.BrowserTab.All);
                Shown();
                cardsF.SetValue(null, Cards(("kmh-test-c", "Gamma Test", false)));
                string paged = Shown();
                r.Add(("browser: the kept server list follows a search, a tab and a new directory page at once",
                       both == "Alpha Test,Beta Test" && searched == "Alpha Test" && official == "Alpha Test" && paged == "Gamma Test",
                       $"{both} | {searched} | {official} | {paged}"));
            }
            finally { cardsF.SetValue(null, saved); }
        }

        // The DM pane keeps its measured heights between frames; a new page, a new width or a new font measures again.
        private static void DmPaneMeasuresOncePerPage(List<(string, bool, string)> r)
        {
            var panel = new Features.Comms.GlobalDmPanel();
            int calls = 0;
            Func<string, float, float> height = (s, w) => { calls++; return 20f; };
            var page = new List<GlobalDmMessage> { new GlobalDmMessage { MessageId = "1", Body = "a" }, new GlobalDmMessage { MessageId = "2", Body = "b" } };
            bool first = panel.Measure(page, 300f, Verse.GameFont.Small, height);
            bool again = panel.Measure(page, 300f, Verse.GameFont.Small, height);
            int once = calls;
            var next = new List<GlobalDmMessage>(page) { new GlobalDmMessage { MessageId = "3", Body = "c" } };
            bool newPage = panel.Measure(next, 300f, Verse.GameFont.Small, height);
            bool wider = panel.Measure(next, 320f, Verse.GameFont.Small, height);
            bool font = panel.Measure(next, 320f, Verse.GameFont.Medium, height);
            bool wired = KmhIlReader.CallsMadeBy("KMHPatch.Features.Comms.GlobalDmPanel", "DrawMessages").Contains("Measure");
            r.Add(("dm: the message pane measures a page once, and again for a new page, width or font",
                   first && !again && once == 2 && newPage && wider && font && calls == 11 && wired,
                   $"first={first} repeat={again} measuredOnce={once} newPage={newPage} width={wider} font={font} calls={calls} wired={wired}"));
        }

        private static void BuildsShown(List<(string, bool, string)> r)
        {
            Features.Global.KmhCompatibility.TryBuild(KmhProtocol.ClientBuild, out System.Version _, out int tag);
            string rel = KmhProtocol.DisplayVersion;
            string same = Features.Global.KmhCompatibility.BuildLabel(KmhProtocol.ClientBuild);
            string older = Features.Global.KmhCompatibility.BuildLabel($"{rel}+rel-{tag - 1}");
            string untagged = Features.Global.KmhCompatibility.BuildLabel("1.4.0");
            string newer = Features.Global.KmhCompatibility.BuildLabel($"{rel}+rel-{tag + 1}");
            string newerRelease = Features.Global.KmhCompatibility.BuildLabel("9.9+rel-1");
            string hostile = Features.Global.KmhCompatibility.BuildLabel("<color=red>9.9</color>");
            string olderNote = older.Length > 0 && older.IndexOf("  (", StringComparison.Ordinal) > 0 ? older.Substring(older.IndexOf("  (", StringComparison.Ordinal)) : "";
            string newerNote = newer.Length > 0 && newer.IndexOf("  (", StringComparison.Ordinal) > 0 ? newer.Substring(newer.IndexOf("  (", StringComparison.Ordinal)) : "";
            bool shown = tag > 0 && same == $"{rel} (rel-{tag})" && older.StartsWith($"{rel} (rel-{tag - 1})  (") && newer.StartsWith($"{rel} (rel-{tag + 1})  (")
                      && olderNote.Length > 4 && newerNote.Length > 4 && olderNote != newerNote
                      && untagged == "1.4.0" + olderNote && newerRelease == "9.9 (rel-1)" + newerNote && hostile.IndexOf('<') < 0
                      // The window itself draws the label, not the raw version Global sent.
                      && KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.Dialog_KMHServerBrowser", "DrawDetails").Contains("BuildLabel");
            r.Add(("builds: the browser shows a server's exact build, and says when it is older or newer than this client's", shown,
                   $"same '{same}', older '{older}', untagged '{untagged}', newer '{newer}', hostile '{hostile}'"));

            string need = $"rel-{tag}";
            string said = $"Needs Colony Nexus {need} or newer: restart RimWorld to update. / Braucht Colony Nexus {need} oder neuer: "
                        + $"RimWorld neu starten. / Requiere Colony Nexus {need} o posterior: reinicia RimWorld.";
            int known = UI.KmhServerText.Match(said, out string[] parts);
            string local = UI.KmhServerText.Localize(said);
            bool refusal = known >= 0 && UI.KmhServerText.Known[known].Key == "KMH_ServerSays_ClientBuildOld" && parts.Length == 3
                        && Array.TrueForAll(parts, x => x == need) && local.Contains(need);
            r.Add(("builds: a server's refusal of an older build is recognised, so it reaches the player in their language", refusal, $"'{local}'"));

            const string reported = "1.4.0.1+rel-310";
            bool noted = KmhIlReader.CallsMadeBy("KMHPatch.SubProtocol.KmhHandshakeHandler", "OnHello").Contains("NoteServerBuild")
                      && KmhIlReader.CallsMadeBy("KMHPatch.SubProtocol.KmhDispatcher", "ResetSession").Contains("ResetServerBuild")
                      && KmhHandshakeHandler.CleanBuild(reported) == reported
                      && KmhHandshakeHandler.CleanBuild(null) == ""
                      && KmhHandshakeHandler.CleanBuild(reported + "<b>x\n") == ""
                      && KmhHandshakeHandler.CleanBuild(reported + "\n") == ""
                      && KmhHandshakeHandler.CleanBuild("1.4.0+rel-\u0661") == ""
                      && KmhHandshakeHandler.CleanBuild(new string('9', 99)) == "";
            r.Add(("builds: an exact server release is session-scoped and malformed tags are discarded whole", noted, ""));

            bool precise = KmhCompatibility.ReleaseLabel(reported) == "1.4.0.1"
                        && KmhCompatibility.ReleaseLabel("1.4.0") == "1.4.0"
                        && !Features.Servers.SeenServersStore.UseListedBuild(reported, "1.4.0")
                        && !Features.Servers.SeenServersStore.UseListedBuild(reported, "1.4.0.1")
                        && Features.Servers.SeenServersStore.UseListedBuild(reported, "1.4.0.1+rel-311")
                        && Features.Servers.SeenServersStore.UseListedBuild(reported, "1.4.1")
                        && !Features.Servers.SeenServersStore.UseListedBuild(reported, "1.4.0.1+rel-308")
                        && !Features.Servers.SeenServersStore.UseListedBuild(reported, "1.3.9")
                        && Features.Servers.SeenServersStore.UseListedBuild("", "1.4.0.1+rel-308")
                        && KmhIlReader.MethodsCalledBy("KMHPatch.UI.KMHDashboard", "BuildLines")
                            .Exists(m => m.DeclaringType == typeof(KmhHandshakeHandler) && m.Name == "get_ServerBuild");
            r.Add(("builds: the dashboard keeps patch digits and history survives a less precise directory refresh", precise, ""));
        }

        private static void DmPaneVideo(List<(string, bool, string)> r)
        {
            const string what = "video: a video in a cross-server direct message gets chat's click-to-play row below its words, and words alone get none";
            var saved = Features.Chat.ChatVideoPrepare.SaveForTest();
            bool wasKmh = KmhDispatcher.IsKmhServer;
            try
            {
                KmhDispatcher.IsKmhServer = true;
                Features.Chat.ChatVideoPrepare.Configure(true, false, false);
                const string link = "https://cdn.discordapp.com/attachments/1/2/clip.mp4";
                var panel = new Features.Comms.GlobalDmPanel();
                var page = new List<GlobalDmMessage> { new GlobalDmMessage { MessageId = "1", Body = "look " + link }, new GlobalDmMessage { MessageId = "2", Body = "just words" } };
                panel.Measure(page, 300f, Verse.GameFont.Small, (s, w) => 20f);
                bool offered = panel.VideoAt(0) == link && panel.VideoHeightAt(0, 300f) > 0f;
                bool plain = panel.VideoAt(1).Length == 0 && panel.VideoHeightAt(1, 300f) == 0f;
                List<string> calls = KmhIlReader.CallsMadeBy("KMHPatch.Features.Comms.GlobalDmPanel", "DrawMessages");
                bool drawn = calls.Contains("DrawPreparedBlock") && calls.Contains("VideoHeightAt");
                r.Add((what, offered && plain && drawn, $"video offered {offered}, words alone none {plain}, drawn below the words {drawn}"));
            }
            finally { KmhDispatcher.IsKmhServer = wasKmh; Features.Chat.ChatVideoPrepare.RestoreForTest(saved); }
        }

        private static void VideoRetryAndFallback(List<(string, bool, string)> r)
        {
            List<string> requestPlay = KmhIlReader.CallsMadeBy("KMHPatch.Features.Chat.ChatVideoPrepare", "RequestPlay");
            bool cleared = requestPlay.Contains("ClearFailure");
            r.Add(("video: a retry clears the last attempt's playback failure, so its progress shows instead", cleared, ""));

            const string mp4 = Features.Chat.ChatVideoPrepare.Mp4, vorbis = Features.Chat.ChatVideoPrepare.WebmVorbis, silent = Features.Chat.ChatVideoPrepare.WebmSilent;
            bool v16 = Features.Chat.ChatVideoPrepare.ProfileFor(false, false, false, true) == mp4
                    && Features.Chat.ChatVideoPrepare.ProfileFor(false, false, true, true) == vorbis
                    && Features.Chat.ChatVideoPrepare.ProfileFor(false, false, true, false) == mp4
                    && Features.Chat.ChatVideoPrepare.FallsBackToVp8(false, "WindowsVideoMedia error 0xc00d5212")
                    && !Features.Chat.ChatVideoPrepare.FallsBackToVp8(false, Features.Chat.ChatVideoPlayer.NotPlayable)
                    && !Features.Chat.ChatVideoPrepare.FallsBackToVp8(false, null);
            bool v17 = Features.Chat.ChatVideoPrepare.ProfileFor(true, false, false, true) == mp4
                    && Features.Chat.ChatVideoPrepare.ProfileFor(true, false, true, true) == silent
                    && Features.Chat.ChatVideoPrepare.FallsBackToVp8(true, "no Vulkan Video decode for h264")
                    && !Features.Chat.ChatVideoPrepare.FallsBackToVp8(true, "connection reset");
            r.Add(("video: 1.6 without an H.264 decoder falls back to VP8 with sound; 1.7 keeps its own rule", v16 && v17, $"1.6={v16} 1.7={v17}"));

            int had = Features.Chat.ChatVideoPrepare.CountForTest;
            var mine = new List<string>();
            try
            {
                for (int i = 0; i < Features.Chat.ChatVideoPrepare.MaxEntries + 5; i++)
                {
                    string link = "https://example.invalid/selftest-video-" + i + ".mp4";
                    mine.Add(link);
                    Features.Chat.ChatVideoPrepare.AddForTest(link, -1_000_000f + i);
                }
                int count = Features.Chat.ChatVideoPrepare.CountForTest;
                bool newestKept = Features.Chat.ChatVideoPrepare.Started(mine[mine.Count - 1]) && !Features.Chat.ChatVideoPrepare.Started(mine[0]);
                r.Add(("video: the videos played this session are capped, the least recently asked-for idle ones going first",
                       count <= Features.Chat.ChatVideoPrepare.MaxEntries && newestKept && requestPlay.Contains("MakeRoom"),
                       $"{count} kept (was {had}); newest kept={newestKept}; capped on play={requestPlay.Contains("MakeRoom")}"));
            }
            finally { foreach (string l in mine) Features.Chat.ChatVideoPrepare.ForgetForTest(l); }

            bool unbolded = Features.Chat.ChatPanel.Drawn("<b>Ada</b>: hi", true) == "Ada: hi" && Features.Chat.ChatPanel.Drawn("<b>Ada</b>: hi", false) == "<b>Ada</b>: hi"
                         && KmhIlReader.CallsMadeBy("KMHPatch.Features.Chat.ChatPanel", "DrawLog").Contains("Drawn");
            r.Add(("chat: on 1.7 rows are drawn without bold, which measures narrower than it draws; 1.6 keeps it", unbolded, ""));
        }

        private static void CommsDmsAndToasts(List<(string, bool, string)> r)
        {
            GlobalDmMessage M(string id) => new GlobalDmMessage { MessageId = id };
            var shown = new List<GlobalDmMessage> { M("a"), M("b"), M("c"), M("d") };
            var newest = new List<GlobalDmMessage> { M("c"), M("d"), M("e") };
            List<GlobalDmMessage> kept = KmhGlobalDmClient.KeepOlder(shown, newest, "older-cursor", "newest-cursor", out string cursor);
            List<GlobalDmMessage> gap = KmhGlobalDmClient.KeepOlder(shown, new List<GlobalDmMessage> { M("x"), M("y") }, "older-cursor", "gap-cursor", out string gapCursor);
            bool merged = string.Join(",", kept.ConvertAll(m => m.MessageId)) == "a,b,c,d,e" && cursor == "older-cursor"
                       && gap.Count == 2 && gapCursor == "gap-cursor";
            r.Add(("dms: a poll keeps the older messages the player loaded, and starts over only when there would be a gap", merged,
                   string.Join(",", kept.ConvertAll(m => m.MessageId)) + " / " + cursor));

            var before = new Dictionary<string, int>(StringComparer.Ordinal) { ["p1"] = 1, ["p2"] = 0 };
            var now = new List<GlobalDmConversation>
            {
                new GlobalDmConversation { PlayerGlobalId = "p1", Unread = 3 },
                new GlobalDmConversation { PlayerGlobalId = "p2", Unread = 0 },
                new GlobalDmConversation { PlayerGlobalId = "p3", Unread = 1 },
            };
            var arrived = KmhGlobalDmClient.Arrivals(now, before, primed: true);
            bool toasts = arrived.Count == 2 && arrived[0].Item2 == 2 && arrived[1].Item1.PlayerGlobalId == "p3"
                       && KmhGlobalDmClient.Arrivals(now, before, primed: false).Count == 0;
            r.Add(("dms: a cross-server message that arrives while the hub is closed raises a toast; the first poll only primes", toasts,
                   $"{arrived.Count} arrival(s)"));

            DateTime t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            Notifications.KmhNotifications.ResetGlobalToastForTest();
            try
            {
                string first = Notifications.KmhNotifications.ChannelToast("guild:w", "one", t0);
                string held = Notifications.KmhNotifications.ChannelToast("guild:w", "two", t0.AddSeconds(2));
                string other = Notifications.KmhNotifications.ChannelToast("dm:a|b", "three", t0.AddSeconds(3));
                string next = Notifications.KmhNotifications.ChannelToast("guild:w", "four", t0.AddSeconds(Notifications.KmhNotifications.GlobalToastSeconds + 1));
                bool paced = first == "one" && held == null && other == "three" && next != null && next.StartsWith("four", StringComparison.Ordinal) && next.Contains("1");
                r.Add(("chat: guild and DM toasts are held to one per channel per window, the held ones counted on the next", paced, next ?? "null"));
            }
            finally { Notifications.KmhNotifications.ResetGlobalToastForTest(); }

            bool popOut = KmhIlReader.CallsMadeBy("KMHPatch.Features.Comms.Dialog_KMHComms", "PostClose").Contains("Showing")
                       && !Features.Comms.Dialog_KMHComms.CanPopOut(Features.Chat.ChatChannels.GlobalDm("p1"), true)
                       && Features.Comms.Dialog_KMHComms.CanPopOut(Features.Chat.ChatChannels.Server, true)
                       && Features.Comms.Dialog_KMHChatPopout.Usable(Features.Chat.ChatChannels.GlobalDm("p1")) == Features.Chat.ChatChannels.Server
                       && Features.Comms.Dialog_KMHChatPopout.Usable("guild:w") == "guild:w";
            r.Add(("dms: closing the hub stops marking a conversation read, and a cross-server DM is never popped out to the server", popOut, ""));
        }

        // Phase E: EC-D1 (Steam join honours presence off), EC-D2 (a closed invite dialog never blocks the next),
        // EC-D3 (backoff resets only after a client stayed up), EC-D6 (SDK listing visibility), ET2-S5 (self-test off in a session).
        private static void PresenceAndSdk(List<(string, bool, string)> r)
        {
            var s = new KMHPatchSettings { DiscordPresenceEnabled = false, AllowDiscordJoin = true };
            bool presenceOff = !Features.Discord.KmhSteamPresence.MayOffer(s, onKmhServer: true);
            s.DiscordPresenceEnabled = true;
            bool on = Features.Discord.KmhSteamPresence.MayOffer(s, true) && !Features.Discord.KmhSteamPresence.MayOffer(s, false);
            s.AllowDiscordJoin = false;
            bool joinsOff = !Features.Discord.KmhSteamPresence.MayOffer(s, true);
            r.Add(("presence: Steam's Join Game is offered only with presence and joins on, on a KMH server",
                   presenceOff && on && joinsOff, $"presenceOff={presenceOff} on={on} joinsOff={joinsOff}"));

            // A dialog that was closed some other way (or never shown) is not on the stack, so the next invite gets through.
            Features.Discord.KmhPresenceJoin.ConfirmForTest = new Verse.Dialog_MessageBox("selftest");
            bool closedFrees = !Features.Discord.KmhPresenceJoin.ConfirmOpen;
            Features.Discord.KmhPresenceJoin.ConfirmForTest = null;
            r.Add(("presence: an invite dialog closed without its buttons never blocks the next invite", closedFrees, ""));

            DateTime t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            bool backoff = !Features.Discord.KmhRichPresence.StayedUp(t0, t0.AddSeconds(5))
                        && Features.Discord.KmhRichPresence.StayedUp(t0, t0 + Features.Discord.KmhRichPresence.StableAfter)
                        && !Features.Discord.KmhRichPresence.StayedUp(DateTime.MinValue, t0);
            bool tickGates = KmhIlReader.CallsMadeBy("KMHPatch.Features.Discord.KmhRichPresence", "Tick").Contains("StayedUp");
            r.Add(("presence: a client disposed right after it starts keeps backing off; only one that stayed up resets it",
                   backoff && tickGates, $"rule={backoff} tickAsksStayedUp={tickGates}"));

            var had = Features.Marketplace.MarketplaceCache.Snapshot;
            try
            {
                Features.Marketplace.MarketplaceCache.Clear();
                var snap = new Features.Marketplace.Dto.MarketplaceSnapshot { Revision = long.MaxValue };
                snap.Listings.Add(new Features.Marketplace.Dto.MarketplaceListing { Visibility = "guild" });
                snap.Listings.Add(new Features.Marketplace.Dto.MarketplaceListing { Visibility = null });
                Features.Marketplace.MarketplaceCache.Apply(snap);
                var seen = new Extensibility.MarketplaceCacheAdapter().Listings;
                bool vis = seen.Count == 2 && seen[0].Visibility == "guild" && seen[1].Visibility == "public";
                r.Add(("sdk: a listing's visibility reaches extensions as the server sent it",
                       vis, string.Join(",", System.Linq.Enumerable.Select(seen, l => l.Visibility))));
            }
            finally
            {
                Features.Marketplace.MarketplaceCache.Clear();
                if (had != null) Features.Marketplace.MarketplaceCache.Apply(had);
            }

            const string okKind = "selftest.ext.ok";
            bool muted = KmhLog.Muted;
            try
            {
                KmhLog.Muted = true;
                var host = new Extensibility.KmhClientHost("selftest");
                host.RegisterHandler(okKind, _ => { });
                bool heldBack = !KmhDispatcher.IsRegistered(okKind);
                host.CommitRegistrations();
                bool committed = KmhDispatcher.IsRegistered(okKind);

                int loaded = Extensibility.ExtensionLoader.Loaded.Count;
                bool contained = true;
                try
                {
                    Extensibility.ExtensionLoader.TryInstantiate(typeof(ThrowingNameExtension), typeof(ThrowingNameExtension).Assembly);
                    Extensibility.ExtensionLoader.TryInstantiate(typeof(HalfRegisteredExtension), typeof(HalfRegisteredExtension).Assembly);
                }
                catch { contained = false; }
                bool noKind = !KmhDispatcher.IsRegistered(HalfRegisteredExtension.Kind);
                r.Add(("sdk: a throwing extension is disabled alone and claims no handler kind",
                       heldBack && committed && contained && noKind && Extensibility.ExtensionLoader.Loaded.Count == loaded,
                       $"heldBack={heldBack} committed={committed} contained={contained} noKind={noKind}"));
            }
            finally
            {
                KmhLog.Muted = muted;
                KmhDispatcher.UnregisterForTest(okKind);
                KmhDispatcher.UnregisterForTest(HalfRegisteredExtension.Kind);
            }

            r.Add(("self-test: it refuses to run inside a live session",
                   KmhIlReader.CallsMadeBy("KMHPatch.Diagnostics.KmhSelfTest", "RunOnRequest").Contains("get_MayRunNow"), ""));
        }

        // Phase D wave D5: DN-D10, DM-D6, DM-D11, DM-D13, DP-D10.
        private static void PhaseDLows(List<(string, bool, string)> r)
        {
            string never = Features.Servers.Dialog_KMHServers.Ago(0);
            string recent = Features.Servers.Dialog_KMHServers.Ago(DateTime.UtcNow.AddHours(-2).Ticks);
            r.Add(("servers: a favourite never joined says so instead of counting days from year one",
                   never.IndexOf("d ago", StringComparison.Ordinal) < 0 && recent == "2h ago", $"'{never}' / '{recent}'"));

            var saved = new Features.Guilds.Dto.GuildSettingsDto { MemberDailyWithdrawCap = 5, DefaultListingsGuildOnly = true };
            var draft = new Features.Guilds.Dialog_KMHGuildSettings(saved).DraftForTest;
            r.Add(("guild settings: the dialog edits a copy, so a cancel or refusal leaves the guild's settings shown",
                   !ReferenceEquals(draft, saved) && draft.MemberDailyWithdrawCap == 5 && draft.DefaultListingsGuildOnly, ""));

            bool picker = UI.Dialog_KMHPlayerPicker.EmptyLine(null).StartsWith("Loading", StringComparison.Ordinal)
                       && !UI.Dialog_KMHPlayerPicker.EmptyLine(new List<Features.Guilds.Dto.InvitablePlayerDto>()).StartsWith("Loading", StringComparison.Ordinal)
                       && KmhIlReader.CallsMadeBy("KMHPatch.SubProtocol.KmhClientCaches", "ClearAll").Contains("ForgetInvitables");
            r.Add(("guild invite: an empty answer is not 'loading', and a server switch forgets the last server's list", picker, ""));

            bool hall = Features.Guilds.Dialog_KMHGuildHall.HallOptions(false, () => { }).Count == 2
                     && Features.Guilds.Dialog_KMHGuildHall.HallOptions(true, () => { }).Count == 3
                     && Features.Guilds.Dialog_KMHGuildHall.RankColor(Features.Guilds.Dto.GuildMemberDto.RankOwner)
                        != Features.Guilds.Dialog_KMHGuildHall.RankColor("no such rank");
            r.Add(("guild hall: Remove is offered only with a hall, and the owner has a colour of their own", hall, ""));

            r.Add(("settings: a failed config restore says so",
                   KmhIlReader.CallsMadeBy("KMHPatch.KmhEntry", "SettingsBody").Contains("ShowRestoreFailed"), ""));
        }

        // DM-D2: SaveGame logs a failed write and returns, so a deposit is confirmed only once the written file is seen to
        // hold its save generation; until then it is never confirmed nor reported committed, and a reload decides it.
        private static void DepositDurability(List<(string, bool, string)> r, string scratch)
        {
            Directory.CreateDirectory(scratch);
            string save = Path.Combine(scratch, "probe.rws"), packed = Path.Combine(scratch, "probe-packed.rws");
            DateTime start = DateTime.UtcNow;
            // Markers past a 1 MB block, so the streamed search has to cross a block boundary to find them.
            File.WriteAllText(save, "<?xml version=\"1.0\"?><savegame>" + new string(' ', (1 << 20) - 10)
                + "<kmhDepositEpoch>7</kmhDepositEpoch><kmhDepositLedgerId>abc</kmhDepositLedgerId></savegame>");
            File.WriteAllBytes(packed, new byte[] { 0x1F, 0x8B, 8, 0 });
            bool readsBack = Features.Treasury.GameComponent_KMHDepositLedger.Landed(save, 7, "abc", start)
                          && !Features.Treasury.GameComponent_KMHDepositLedger.Landed(save, 8, "abc", start)
                          && !Features.Treasury.GameComponent_KMHDepositLedger.Landed(save, 7, "other", start)
                          && !Features.Treasury.GameComponent_KMHDepositLedger.Landed(Path.Combine(scratch, "missing.rws"), 7, "abc", start)
                          && Features.Treasury.GameComponent_KMHDepositLedger.Landed(packed, 7, "abc", start);
            File.SetLastWriteTimeUtc(save, start.AddMinutes(-10));
            File.SetLastWriteTimeUtc(packed, start.AddMinutes(-10));
            bool oldFile = !Features.Treasury.GameComponent_KMHDepositLedger.Landed(save, 7, "abc", start)
                        && !Features.Treasury.GameComponent_KMHDepositLedger.Landed(packed, 7, "abc", start);
            r.Add(("deposits: a save counts only if the file written holds this generation (or, packed, was written by it)",
                   readsBack && oldFile, $"readsBack={readsBack} staleRefused={oldFile}"));

            var ledger = new Features.Treasury.GameComponent_KMHDepositLedger(null);
            var pending = new List<Features.Treasury.Dto.PendingDeposit> { new Features.Treasury.Dto.PendingDeposit { TxnId = "t1", Kind = Features.Treasury.Dto.PendingDeposit.KindItem } };
            ledger.RecordDeposit("t1");
            ledger.BeginSave();
            ledger.SaveLanded(false, "selftest");
            ledger.SelfHeal("selftest", pending, DateTime.UtcNow);
            ledger.ReconcileSets(out List<string> committed, out List<string> unsaved);
            bool held = ledger.ConfirmedForTest.Count == 0 && !committed.Contains("t1") && unsaved.Contains("t1");
            ledger.BeginSave();
            ledger.SaveLanded(true, "selftest");
            ledger.SelfHeal("selftest", pending, DateTime.UtcNow);
            ledger.ReconcileSets(out committed, out unsaved);
            bool released = ledger.ConfirmedForTest.Contains("t1") && committed.Contains("t1") && !unsaved.Contains("t1");
            r.Add(("deposits: a failed save confirms nothing and reports the deposit unsaved; the next save that lands confirms it",
                   held && released, $"heldAfterFailedSave={held} confirmedAfterLandedSave={released}"));

            List<string> post = KmhIlReader.CallsMadeBy("KMHPatch.Patches.Patch_GameDataSaveLoader_KmhDepositConfirm", "Postfix");
            r.Add(("deposits: the save hook reads the file back before any confirm", post.Contains("Landed") && post.Contains("SaveLanded"), ""));
            bool onlyWhenOwed = post.IndexOf("get_HasUnverified") >= 0 && post.IndexOf("get_HasUnverified") < post.IndexOf("Landed");
            r.Add(("deposits: a save with no deposit awaiting it reads nothing back", onlyWhenOwed, ""));
        }

        // Phase F client wave: chat, sockets, hunt credit, weather, enforcement ownership, payout preview, sites.
        private static void PhaseFClient(List<(string, bool, string)> r)
        {
            // Clients on different releases are compared by this, so it stays the value 1.3.1.1 computes.
            var outputs = new List<Features.Sites.Dto.SiteOutputMetadata>();
            foreach (string def in new[] { "WoodLog", "Steel", "Plasteel" }) outputs.Add(new Features.Sites.Dto.SiteOutputMetadata { DefName = def });
            string catalogFp = Features.Catalog.SiteMetadataSender.Fingerprint(outputs);
            r.Add(("site catalog: the fingerprint is the value released clients compute", catalogFp == "3-4e689b4ddc1800d7", catalogFp));

            // A guild site is run by whoever's guild controls it, by the rule the wealth share uses.
            var heldGuild = Features.Guilds.GuildCache.Envelope;
            var guildSite = new Features.Sites.Dto.SiteEntry { OwnerKind = Features.Sites.Dto.SiteEntry.OwnerGuildKind, ControllingGuild = "Iron Pact" };
            bool outsider, member;
            try
            {
                Features.Guilds.GuildCache.Clear();
                outsider = Features.Sites.SiteOwnershipClient.CanManage(guildSite, "selftest");
                Features.Guilds.GuildCache.Apply(new Features.Guilds.Dto.GuildSnapshotEnvelope
                    { InGuild = true, Guild = new Features.Guilds.Dto.GuildSnapshot { Name = "iron pact" } });
                member = Features.Sites.SiteOwnershipClient.CanManage(guildSite, "selftest");
            }
            finally
            {
                Features.Guilds.GuildCache.Clear();
                if (heldGuild != null) Features.Guilds.GuildCache.Apply(heldGuild);
            }
            r.Add(("sites: a guild site is managed by its controlling guild's members, nobody else", !outsider && member, $"outsider={outsider} member={member}"));

            var media = Features.Chat.ChatMediaRefreshClient.AnswerWindow;
            Features.Chat.ChatMediaRefreshClient.Clear();
            Features.Chat.ChatMediaRefreshClient.Request("selftest-ref");
            DateTime now = DateTime.UtcNow;
            bool waiting = Features.Chat.ChatMediaRefreshClient.GoneReasonFor("selftest-ref", now) == null;
            bool gaveUp = (Features.Chat.ChatMediaRefreshClient.GoneReasonFor("selftest-ref", now + media + TimeSpan.FromSeconds(1)) ?? "").Contains("did not answer");
            Features.Chat.ChatMediaRefreshClient.Clear();
            bool freshFirst = KmhIlReader.CallsMadeBy("KMHPatch.Features.Chat.ChatPanel", "DrawImageBlock").Contains("FreshUrlFor");
            r.Add(("chat media: an unanswered fresh-link request gives up; a fresh link that failed shows its own failure",
                   waiting && gaveUp && freshFirst, $"waitingAtFirst={waiting} gaveUp={gaveUp} freshLinkChecked={freshFirst}"));

            const string ch = "selftest-phase-f";
            Features.Chat.ChatCache.Append(new Features.Chat.Dto.ChatMessage { Id = 100, Channel = ch, Body = "live" }, notify: true);
            var history = new List<Features.Chat.Dto.ChatMessage>();
            for (int i = 1; i <= 100; i++) history.Add(new Features.Chat.Dto.ChatMessage { Id = i, Channel = ch, Body = "h" });
            Features.Chat.ChatCache.ApplySnapshot(ch, history);
            int unread = Features.Chat.ChatCache.Unread(ch);
            r.Add(("chat: a live line before the first snapshot does not make the whole history unread; the live line stays unread",
                   unread == 1, $"unread={unread} (want 1: the live line, not the 99 older)"));

            var capped = new List<Features.Chat.Dto.ChatMessage>();
            for (int i = 1; i <= Features.Chat.ChatCache.MaxPerChannel; i++) capped.Add(new Features.Chat.Dto.ChatMessage { Id = i + 7, Channel = ch });
            int one = Features.Chat.ChatPanel.NewerThan(capped, capped[capped.Count - 2].Id), none = Features.Chat.ChatPanel.NewerThan(capped, capped[capped.Count - 1].Id);
            r.Add(("chat: new lines still count once a channel is at its line cap", one == 1 && none == 0, $"one={one} none={none}"));

            bool follows = Features.Comms.GlobalDmPanel.Follow(true, true, 10f, 200f) == 200f
                        && Features.Comms.GlobalDmPanel.Follow(true, false, 10f, 200f) == 10f
                        && Features.Comms.GlobalDmPanel.Follow(false, true, 10f, 200f) == 10f;
            r.Add(("global dms: a new page follows the newest message only while the reader is at the bottom", follows, ""));

            var buffer = new byte[16];
            using (var frame = new MemoryStream())
            {
                var split = Read(new ScriptedSocket(null, ("{\"a\"", false), (":1", false), ("}", true)), buffer, frame, 64);
                var big = Read(new ScriptedSocket(null, (new string('x', 15), false), (new string('x', 15), true)), buffer, frame, 20);
                var refused = Read(new ScriptedSocket(System.Net.WebSockets.WebSocketCloseStatus.PolicyViolation), buffer, frame, 64);
                var closed = Read(new ScriptedSocket(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure), buffer, frame, 64);
                bool shared = KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.GlobalChatClient", "StreamAsync").Contains("NextAsync")
                           && KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.KmhDirectoryStream", "StreamAsync").Contains("NextAsync");
                bool ok = split.Kind == SocketRead.Text && split.Text == "{\"a\":1}" && big.Kind == SocketRead.TooLarge
                       && refused.Kind == SocketRead.Refused && closed.Kind == SocketRead.Closed && shared;
                r.Add(("sockets: a message split over receives arrives whole, an oversized one resets, a refusal reads as one",
                       ok, $"split={split.Kind}:{split.Text} big={big.Kind} refused={refused.Kind} closed={closed.Kind} bothSocketsShare={shared}"));
            }

            object gameA = new object(), gameB = new object();
            Patches.KmhRecentDamage.ForThisGame(gameA);
            Patches.KmhRecentDamage.RecordForTest(42, 10);
            Patches.KmhRecentDamage.ForThisGame(gameB);
            bool forgot = !Patches.KmhRecentDamage.HeldForTest(42);
            bool timeline = Patches.KmhRecentDamage.Recent(100, 50) && !Patches.KmhRecentDamage.Recent(100, 500) && !Patches.KmhRecentDamage.Recent(70000, 0);
            Patches.KmhRecentDamage.ForThisGame(null);
            r.Add(("hunt credit: a hit from another loaded game, or a tick from its future, never credits a kill", forgot && timeline,
                   $"forgotOnNewGame={forgot} timeline={timeline}"));

            var m = new Features.World.GameComponent_KMHWorldWeather.Managed { St = Features.World.GameComponent_KMHWorldWeather.State.Pending };
            var acts = new List<string>();
            for (int night = 0; night < 5; night++)
            {
                int t = night * 60000;
                acts.Add(Features.World.GameComponent_KMHWorldWeather.Decide(m, false, true, true, t).ToString());
                Features.World.GameComponent_KMHWorldWeather.Decide(m, true, true, true, t + 100);
                Features.World.GameComponent_KMHWorldWeather.Decide(m, true, false, true, t + 30000);
            }
            bool everyNight = acts.TrueForAll(a => a == "Apply");
            r.Add(("world weather: an aurora returns every night, not only the first three", everyNight, string.Join(",", acts)));

            const string file = "Mod_Foo_Bar_Settings.xml";
            bool longest = Features.Enforcement.EnforcementMods.Better(file, "Foo", null) && Features.Enforcement.EnforcementMods.Better(file, "Foo_Bar", "Foo")
                        && !Features.Enforcement.EnforcementMods.Better(file, "Foo", "Foo_Bar") && !Features.Enforcement.EnforcementMods.Better(file, "Baz", null);
            bool owned = KmhIlReader.CallsMadeBy("KMHPatch.Features.Enforcement.EnforcementMods", "IsSafeModConfigFile").Contains("OwnerOf")
                      && KmhIlReader.CallsMadeBy("KMHPatch.Features.Enforcement.EnforcementProfileApplier", "ModAwaitsRestart").Contains("Owns")
                      && KmhIlReader.CallsMadeBy("KMHPatch.Features.Enforcement.EnforcementProfileApplier", "IsModConfigEnforced").Contains("Owns");
            bool progress = KmhIlReader.CallsMadeBy("KMHPatch.Features.Enforcement.EnforcementProfileApplier", "OnProfileChunk").Contains("NoteProgress")
                         && KmhIlReader.CallsMadeBy("KMHPatch.Features.Enforcement.EnforcementProfileApplier", "OnProfileBegin").Contains("NoteProgress");
            r.Add(("enforcement: a settings file belongs to the longest matching mod, everywhere ownership is asked", longest && owned,
                   $"longestWins={longest} allAsk={owned}"));

            // A mod the server lists by its folder must be free in the settings lock exactly as its files are left alone.
            Verse.ModContentPack byFolder = Verse.LoadedModManager.RunningModsListForReading.Find(m => !string.IsNullOrEmpty(m.FolderName)
                && !string.Equals(m.FolderName, m.PackageId, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(m.FolderName, m.Name, StringComparison.OrdinalIgnoreCase));
            bool folderSafe = false;
            if (byFolder != null)
            {
                var hadSafe = Features.Enforcement.EnforcementCache.SwapSafeForTest(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { byFolder.FolderName });
                try { folderSafe = Features.Enforcement.EnforcementCache.IsSafeMod(byFolder); }
                finally { Features.Enforcement.EnforcementCache.SwapSafeForTest(hadSafe); }
            }
            bool oneRule = KmhIlReader.CallsMadeBy(typeof(Features.Enforcement.EnforcementCache).GetMethod("IsModEditable", new[] { typeof(Verse.ModContentPack) })).Contains("IsSafeMod")
                        && KmhIlReader.CallsMadeBy("KMHPatch.Features.Enforcement.EnforcementMods", "IsSafeModConfigFile").Contains("IsSafeMod");
            r.Add(("enforcement: the settings lock and the file enforcement share one safe-mod rule, folder name included",
                   byFolder != null && folderSafe && oneRule, $"mod={byFolder?.FolderName ?? "none found"} safeByFolder={folderSafe} sharedRule={oneRule}"));
            r.Add(("enforcement: a profile still arriving keeps the consent alive", progress, ""));

            bool edges = Features.Enforcement.EnforcementMods.Better("mod_FOO_x.xml", "foo", null) && !Features.Enforcement.EnforcementMods.Better("Mod_Foo.xml", "Foo", null)
                      && !Features.Enforcement.EnforcementMods.Better("Mod_Fo", "Foo", null) && !Features.Enforcement.EnforcementMods.Better("Xod_Foo_x.xml", "Foo", null);
            r.Add(("enforcement: a settings file's owner is matched in place, case-blind, up to the underscore after the folder", edges, ""));

            string cfgDir = Path.Combine(Path.GetTempPath(), "kmh-watch"), enforced = Path.Combine(cfgDir, "Mod_A_B.xml");
            var watchedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(enforced) };
            bool watchOnly = Features.Enforcement.EnforcementProfileApplier.Watched(watchedSet, enforced.ToUpperInvariant())
                          && Features.Enforcement.EnforcementProfileApplier.Watched(watchedSet, cfgDir)
                          && !Features.Enforcement.EnforcementProfileApplier.Watched(watchedSet, Path.Combine(cfgDir, "Prefs.xml"))
                          && !Features.Enforcement.EnforcementProfileApplier.Watched(watchedSet, Path.Combine(cfgDir, "Mod_A_BCache.xml"))
                          && KmhIlReader.CallsMadeBy("KMHPatch.Features.Enforcement.EnforcementProfileApplier", "OnConfigChanged").Contains("Watched");
            r.Add(("enforcement: only an enforced file (or a folder holding one) changing wakes the drift check", watchOnly, ""));

            (long g1, long n1) = Features.Marketplace.Dialog_KMHPostListing.Payout(1500, 3, 10);
            (long g2, long n2) = Features.Marketplace.Dialog_KMHPostListing.Payout(1, 1, 0);
            (long g3, long n3) = Features.Marketplace.Dialog_KMHPostListing.Payout(1000, 1, 100);
            (long g4, long n4) = Features.Marketplace.Dialog_KMHPostListing.Payout(1100, 1, 0);   // 1.1 silver: up is 2, half-way rounding is 1
            bool payout = g1 == 5 && n1 == 5 && g2 == 1 && n2 == 1 && g3 == 1 && n3 == 0 && g4 == 2 && n4 == 2;
            r.Add(("post listing: the payout preview rounds as the server charges (up, at least 1 silver)", payout, $"{g1}/{n1} {g2}/{n2} {g3}/{n3} {g4}/{n4}"));

            var mine = new Features.Sites.Dto.WorkerProgressDto { PawnName = "Ann", PawnLoadId = 7 };
            var nameOnly = new Features.Sites.Dto.WorkerProgressDto { PawnName = "Ann", PawnLoadId = 0 };
            bool adopt = !Features.Sites.WorldComponent_KMHSiteWorkers.NameAdoptable(mine, "Ann", id => id == 7)
                      && Features.Sites.WorldComponent_KMHSiteWorkers.NameAdoptable(mine, "Ann", id => false)
                      && Features.Sites.WorldComponent_KMHSiteWorkers.NameAdoptable(nameOnly, "Ann", id => true)
                      && !Features.Sites.WorldComponent_KMHSiteWorkers.NameAdoptable(nameOnly, "Bob", id => false);
            bool markerOwner = KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.WorldComponent_KMHSiteMarkers", "Apply").Contains("Controller");
            r.Add(("sites: a namesake never takes a row another living colonist's id holds; markers name the real controller",
                   adopt && markerOwner, $"adoption={adopt} markerOwner={markerOwner}"));

            string suffix = UI.KmhItemRow.PayloadSuffix(new Items.KmhThingPayload { DefName = "Steel", StuffDefName = "<color=red>x" });
            bool perThread = typeof(KmhDebugUplink).GetField("_sending", BindingFlags.NonPublic | BindingFlags.Static)?.IsDefined(typeof(ThreadStaticAttribute), false) == true;
            bool once = KmhIlReader.CallsMadeBy("KMHPatch.UI.DialogLayout", "ScrollList").Contains("WarnOnce");
            r.Add(("item rows: a payload's material is drawn inert; a broken list row is reported once; the uplink guards per thread",
                   !suffix.Contains("<color=red>") && once && perThread, $"suffix={suffix} rowWarnOnce={once} uplinkPerThread={perThread}"));

            var arch = new Features.Seasons.Dto.SeasonArchiveSnapshot();
            arch.ServerRecords.Add(new Features.Seasons.Dto.SeasonRecordDto { Category = "<b>Richest</b>", Detail = "<color=red>x</color>", Holder = "ann" });
            arch.Past.Add(new Features.Seasons.Dto.SeasonArchiveDto());
            arch.Past[0].Records.Add(new Features.Seasons.Dto.SeasonRecordDto { Category = "<i>c</i>" });
            Features.Seasons.SeasonHandler.MakeInert(arch);
            bool seasonInert = !arch.ServerRecords[0].Category.Contains("<") && !arch.ServerRecords[0].Detail.Contains("<")
                            && !arch.Past[0].Records[0].Category.Contains("<") && arch.ServerRecords[0].Holder == "ann";
            bool serverText = KmhIlReader.CallsMadeBy("KMHPatch.Features.Admin.ServerConfigCache", "OnApplied").Contains("Inert");
            r.Add(("server text: season records and the settings reply arrive inert; a holder's name is left to match on", seasonInert && serverText,
                   $"season={seasonInert} settingsReply={serverText}"));

            bool conversation = Features.Chat.ChatChannels.IsServerConversation(Features.Chat.ChatChannels.Guild("Wardens"))
                             && !Features.Chat.ChatChannels.IsServerConversation(Features.Chat.ChatChannels.Server)
                             && !Features.Chat.ChatChannels.IsServerConversation(Features.Chat.ChatChannels.Global)
                             && !Features.Chat.ChatChannels.IsServerConversation("");
            bool selfIn = Features.Chat.ChatMentions.SelfIn(Features.Chat.ChatChannels.Server) == UI.KmhSession.Me
                       && KmhIlReader.CallsMadeBy(typeof(Features.Chat.ChatPanel).GetMethod("Line", BindingFlags.NonPublic | BindingFlags.Static, null,
                              new[] { typeof(Features.Chat.Dto.ChatMessage), typeof(bool).MakeByRefType() }, null)).Contains("SelfIn")
                       && KmhIlReader.CallsMadeBy("KMHPatch.Features.Chat.KmhCommsNotifications", "OnMessage").Contains("SelfIn");
            r.Add(("chat: an open guild chat or DM refreshes by name; Global Chat mentions name the Global account", conversation && selfIn,
                   $"conversation={conversation} selfIn={selfIn}"));

            var notifyCalls = KmhIlReader.CallsMadeBy("KMHPatch.Features.Chat.KmhCommsNotifications", "OnMessage");
            bool wordsUnlogged = notifyCalls.Contains("Chat") && !notifyCalls.Contains("Neutral") && !notifyCalls.Contains("FromServer");
            r.Add(("chat: a chat notification is logged by channel only, never its words", wordsUnlogged, string.Join(",", notifyCalls)));

            bool watcher = KmhIlReader.CallsMadeBy("KMHPatch.Features.Enforcement.EnforcementProfileApplier", "WatcherLoopAsync").Contains("Post");
            r.Add(("enforcement: the settings watcher re-applies on the main thread, whatever thread its loop runs on", watcher, ""));

            var stopping = new Features.Chat.ChatVideoCache.Download();
            bool held = Features.Chat.ChatYouTube.StillStopping(stopping);
            stopping.WorkerDone = true;
            bool freed = !Features.Chat.ChatYouTube.StillStopping(stopping) && !Features.Chat.ChatYouTube.StillStopping(null);
            bool lookup = KmhIlReader.CallsMadeBy("KMHPatch.Features.Sites.GameComponent_KMHSiteWorkerSync", "FindColonist").Contains("get_AllMapsWorldAndTemporary_AliveOrDead");
            r.Add(("video: a replay waits for a stopped download to let go of its file; site workers are found wherever they are",
                   held && freed && lookup, $"heldWhileStopping={held} freedAfter={freed} findsEveryPawn={lookup}"));
        }

        private static (SocketRead Kind, string Text) Read(System.Net.WebSockets.WebSocket s, byte[] buffer, MemoryStream frame, int max)
            => KmhSocketText.NextAsync(s, buffer, frame, max, CancellationToken.None).GetAwaiter().GetResult();

        // Replays fixed receives, then closes with the given status.
        private sealed class ScriptedSocket : System.Net.WebSockets.WebSocket
        {
            private readonly Queue<(string Text, bool End)> _parts;
            private readonly System.Net.WebSockets.WebSocketCloseStatus? _close;
            private System.Net.WebSockets.WebSocketCloseStatus? _closed;

            public ScriptedSocket(System.Net.WebSockets.WebSocketCloseStatus? close, params (string Text, bool End)[] parts)
            { _close = close ?? System.Net.WebSockets.WebSocketCloseStatus.NormalClosure; _parts = new Queue<(string, bool)>(parts); }

            public override System.Net.WebSockets.WebSocketCloseStatus? CloseStatus => _closed;
            public override string CloseStatusDescription => "";
            public override string SubProtocol => "";
            public override System.Net.WebSockets.WebSocketState State => System.Net.WebSockets.WebSocketState.Open;
            public override void Abort() { }
            public override Task CloseAsync(System.Net.WebSockets.WebSocketCloseStatus s, string d, CancellationToken c) => Task.CompletedTask;
            public override Task CloseOutputAsync(System.Net.WebSockets.WebSocketCloseStatus s, string d, CancellationToken c) => Task.CompletedTask;
            public override void Dispose() { }
            public override Task SendAsync(ArraySegment<byte> b, System.Net.WebSockets.WebSocketMessageType t, bool e, CancellationToken c) => Task.CompletedTask;

            public override Task<System.Net.WebSockets.WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken c)
            {
                if (_parts.Count == 0)
                {
                    _closed = _close;
                    return Task.FromResult(new System.Net.WebSockets.WebSocketReceiveResult(0, System.Net.WebSockets.WebSocketMessageType.Close, true, _close, ""));
                }
                (string text, bool end) = _parts.Dequeue();
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                Array.Copy(bytes, 0, buffer.Array, buffer.Offset, bytes.Length);
                return Task.FromResult(new System.Net.WebSockets.WebSocketReceiveResult(bytes.Length, System.Net.WebSockets.WebSocketMessageType.Text, end));
            }
        }

        private sealed class ThrowingNameExtension : KMH.Sdk.Client.IKmhClientExtension
        {
            public string Name => throw new InvalidOperationException("selftest");
            public string Version => "1";
            public void Register(KMH.Sdk.Client.IKmhClientHost host) { }
            public void Shutdown() { }
        }

        private sealed class HalfRegisteredExtension : KMH.Sdk.Client.IKmhClientExtension
        {
            internal const string Kind = "selftest.ext.half";
            public string Name => "selftest half";
            public string Version => "1";
            public void Register(KMH.Sdk.Client.IKmhClientHost host)
            {
                host.RegisterHandler(Kind, _ => { });
                throw new InvalidOperationException("selftest");
            }
            public void Shutdown() { }
        }

        private static void Guard(List<(string, bool, string)> r, string what, Action run)
        {
            try { run(); }
            catch (Exception ex) { r.Add(($"hardening: the {what} checks ran", false, ex.GetType().Name + ": " + ex.Message)); }
        }

        private static bool NoMarkup(string s) => s != null && s.IndexOf('<') < 0 && s.IndexOf('>') < 0;

        private static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK)
            => new HttpResponseMessage(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

        private static T Answering<T>(Func<HttpRequestMessage, HttpResponseMessage> responder, Func<T> run)
        {
            Func<HttpRequestMessage, HttpResponseMessage> prior = GlobalHttp.RespondForTest;
            GlobalHttp.RespondForTest = responder;
            try { return run(); }
            finally { GlobalHttp.RespondForTest = prior; }
        }

        private static GlobalHttp.Result Get(string path)
            => GlobalHttp.GetAsync(path, CancellationToken.None).GetAwaiter().GetResult();

        private sealed class CountingStream : Stream
        {
            private readonly long _length;
            public long Served;
            public CountingStream(long length) { _length = length; }
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => Served; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count)
            {
                long left = _length - Served;
                if (left <= 0) return 0;
                int n = (int)Math.Min(count, left);
                Array.Clear(buffer, offset, n);
                Served += n;
                return n;
            }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        private sealed class SignOutOnReadStream : MemoryStream
        {
            private bool _signedOut;
            public SignOutOnReadStream(byte[] bytes) : base(bytes) { }
            private void SignOut() { if (!_signedOut) { _signedOut = true; Features.Global.KmhIdentityGeneration.Bump(); } }
            public override int Read(byte[] buffer, int offset, int count) { SignOut(); return base.Read(buffer, offset, count); }
            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) { SignOut(); return base.ReadAsync(buffer, offset, count, ct); }
        }

        private static void TimeoutIsUnreachable(List<(string, bool, string)> r)
        {
            GlobalHttp.Result timedOut = Answering(_ => throw new TaskCanceledException("client timeout"), () => Get("/api/v1/selftest/timeout"));
            bool callerCancel = false;
            using (CancellationTokenSource cts = new CancellationTokenSource())
            {
                cts.Cancel();
                try { Answering(_ => throw new TaskCanceledException("cancelled"), () => GlobalHttp.GetAsync("/api/v1/selftest/cancel", cts.Token).GetAwaiter().GetResult()); }
                catch (OperationCanceledException) { callerCancel = true; }
            }
            bool ok = timedOut != null && timedOut.Status == 0 && timedOut.ErrorCode == "KMH-NET-001" && callerCancel;
            r.Add(("global http: a timeout reads as Global unreachable, and only the caller's own cancel propagates", ok,
                   ok ? "" : $"status={timedOut?.Status} code={timedOut?.ErrorCode} callerCancelPropagates={callerCancel}"));
        }

        private static void BoundedBody(List<(string, bool, string)> r)
        {
            int max = GlobalHttp.MaxResponseBytes;

            var endless = new CountingStream(16L * 1024 * 1024);
            GlobalHttp.Result big = Answering(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(endless) },
                                              () => Get("/api/v1/directory/counters"));
            bool stopped = big.ErrorCode == "KMH-SEC-502" && endless.Served <= max + 64 * 1024;
            r.Add(("global http: a body with no length stops being read at the cap", stopped,
                   $"{endless.Served} byte(s) read of a {max}-byte cap, code {big.ErrorCode}"));

            var declared = new CountingStream(16L * 1024 * 1024);
            GlobalHttp.Result said = Answering(_ =>
            {
                var content = new StreamContent(declared);
                content.Headers.ContentLength = max + 1L;
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
            }, () => Get("/api/v1/directory/counters"));
            bool unread = said.ErrorCode == "KMH-SEC-502" && declared.Served == 0;
            r.Add(("global http: a body declared over the cap is refused without reading it", unread,
                   $"{declared.Served} byte(s) read, code {said.ErrorCode}"));

            byte[] body = Encoding.UTF8.GetBytes("{\"server_count\":7}");
            byte[] withBom = new byte[body.Length + 3];
            withBom[0] = 0xEF; withBom[1] = 0xBB; withBom[2] = 0xBF;
            Buffer.BlockCopy(body, 0, withBom, 3, body.Length);
            GlobalHttp.Result small = Answering(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(withBom) },
                                                () => Get("/api/v1/directory/counters"));
            bool read = small.Ok && small.Body != null && (int?)small.Body["server_count"] == 7;
            r.Add(("global http: an ordinary answer still reads, byte order mark and all", read,
                   read ? "" : $"ok={small.Ok} code={small.ErrorCode}"));

            // A wrong-typed field once threw past the apply, so the old balance went on reading as current.
            var badBalance = Features.ConnectedTreasury.ConnectedGlobalClient.ReadBalance(JObject.Parse("{\"balance\":{\"settled\":\"1,000\"}}"), out string badCode);
            var goodBalance = Features.ConnectedTreasury.ConnectedGlobalClient.ReadBalance(JObject.Parse("{\"balance\":{\"settled\":5}}"), out string goodCode);
            bool caught = badBalance == null && badCode == "KMH-SEC-503" && goodBalance?.Settled == 5 && goodCode == "";
            r.Add(("global http: an unreadable Global balance is reported as unreadable, not left showing the old one", caught,
                   $"bad -> {(badBalance == null ? "null" : "a balance")} {badCode}; good settled {goodBalance?.Settled}"));

            var withdrawCalls = KmhIlReader.CallsMadeBy("KMHPatch.Features.ConnectedTreasury.ConnectedTreasuryHandler", "TryWithdraw");
            r.Add(("global http: a second connected withdrawal while one is asking Global is not sent", withdrawCalls.Contains("IsInFlight"), ""));

            // A sign-out while the body is still arriving makes the answer the previous account's.
            var signOut = new SignOutOnReadStream(Encoding.UTF8.GetBytes("{\"ok\":true}"));
            GlobalHttp.Result late = Answering(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(signOut) },
                () => GlobalHttp.GetAsync("/api/v1/selftest/me", "selftest-bearer", CancellationToken.None).GetAwaiter().GetResult());
            bool refusedLate = late.Status == 409 && late.ErrorCode == GlobalHttp.IdentityChangedCode && GlobalHttp.Logged("/a?steam_id=1") == "/a";
            r.Add(("global http: an answer whose body arrives after a sign-out is refused, and a logged path drops its query", refusedLate,
                   $"status={late.Status} code={late.ErrorCode}"));

            // Headers then nothing: a headers-only read leaves the body outside the client timeout, so it needs its own.
            TimeSpan priorTimeout = GlobalHttp.BodyTimeout;
            var stall = new StallingStream();
            try
            {
                GlobalHttp.BodyTimeout = TimeSpan.FromMilliseconds(300);
                GlobalHttp.Result stalled = null;
                bool threw = false;
                Task call = Task.Run(() =>
                {
                    try { stalled = Answering(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(stall) },
                                              () => Get("/api/v1/directory/counters")); }
                    catch (OperationCanceledException) { threw = true; }
                });
                bool ended = call.Wait(3000);
                bool refused = ended && (threw || (stalled != null && !stalled.Ok));
                r.Add(("global http: a body that stops arriving is given up on, never taken as the whole answer", refused,
                       ended ? (threw ? "cancelled" : $"ok={stalled?.Ok} code={stalled?.ErrorCode}") : "STILL WAITING AFTER 3S"));
            }
            finally
            {
                GlobalHttp.BodyTimeout = priorTimeout;
                stall.Release();
            }

            // The responder above answers in-process, so the HttpClient call itself is checked by what it calls.
            bool headersOnly = false, buffered = false;
            foreach (MethodBase m in KmhIlReader.MethodsCalledBy("KMHPatch.Features.Global.GlobalHttp", "SendAsync"))
            {
                if (m.DeclaringType != typeof(HttpClient) || m.Name != "SendAsync") continue;
                bool withOption = false;
                foreach (ParameterInfo p in m.GetParameters()) if (p.ParameterType == typeof(HttpCompletionOption)) withOption = true;
                if (withOption) headersOnly = true; else buffered = true;
            }
            r.Add(("global http: the request asks for headers only, so the client never buffers a body first",
                   headersOnly && !buffered, headersOnly ? (buffered ? "A BUFFERING SEND IS ALSO MADE" : "") : "NO HEADERS-ONLY SEND FOUND"));
        }

        // Blocks each read until released or closed, then reads as a clean end, which is what a closed socket can do.
        private sealed class StallingStream : Stream
        {
            private readonly ManualResetEventSlim _go = new ManualResetEventSlim(false);
            public void Release() => _go.Set();
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => 0; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) { _go.Wait(5000); return 0; }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            protected override void Dispose(bool disposing) { _go.Set(); base.Dispose(disposing); }
        }

        private static string CardJson(string id, int players)
            => "{\"server_id\":\"" + id + "\",\"name\":\"S" + players + "\",\"status\":\"Online\",\"players\":" + players
             + ",\"max_players\":8,\"requires_password\":false}";

        private static int PlayersOf(IReadOnlyList<ServerCardDto> cards, string id)
        {
            foreach (ServerCardDto c in cards) if (c.ServerId == id) return c.Players;
            return -1;
        }

        private static void DirectorySnapshots(List<(string, bool, string)> r, string scratch)
        {
            string cacheRoot = Path.Combine(scratch, "dircache");
            string seenRoot = Path.Combine(scratch, "dirseen");
            Directory.CreateDirectory(cacheRoot);
            Directory.CreateDirectory(seenRoot);
            string cachePath = Path.Combine(cacheRoot, "KMH_DirectoryCache.json");
            string priorCache = KmhDirectoryCache.RootOverrideForTest;
            string priorSeen = Features.Servers.SeenServersStore.RootOverrideForTest;
            Action priorResync = KmhDirectoryStream.Resync;
            int resyncs = 0;
            string A = new string('a', 32), B = new string('b', 32), C = new string('c', 32), D = new string('d', 32);

            void Push(string id, int players)
                => KmhDirectoryStream.ApplyFrom("{\"type\":\"server\",\"revision\":0,\"server\":" + CardJson(id, players) + "}",
                                                KmhDirectoryClient.Generation);

            HttpResponseMessage Page(HttpRequestMessage req, string cards)
                => req.RequestUri.AbsolutePath.EndsWith("/counters", StringComparison.Ordinal)
                    ? Json("{\"server_count\":3,\"player_count\":1}")
                    : Json("{\"servers\":[" + cards + "],\"next_cursor\":null}");

            int Refresh(string cursor)
            {
                KmhDirectoryClient.RefreshAsync(cursor, CancellationToken.None).GetAwaiter().GetResult();
                return 0;
            }

            try
            {
                KmhDirectoryCache.RootOverrideForTest = cacheRoot;
                Features.Servers.SeenServersStore.RootOverrideForTest = seenRoot;
                Features.Servers.SeenServersStore.ReloadForTest();
                KmhDirectoryStream.Resync = () => resyncs++;
                KmhDirectoryStream.Reset();
                KmhDirectoryClient.ResetForTest();

                // A reader enumerating the list must never see it change under it.
                Push(A, 1);
                IReadOnlyList<ServerCardDto> before = KmhDirectoryClient.Cards;
                Push(B, 2);
                Push(A, 5);
                IReadOnlyList<ServerCardDto> after = KmhDirectoryClient.Cards;
                bool frozen = before.Count == 1 && before[0].Players == 1 && after.Count == 2
                           && !ReferenceEquals(before, after) && PlayersOf(after, A) == 5;
                r.Add(("directory: a pushed card publishes a new list and leaves the one being drawn untouched", frozen,
                       $"held {before.Count} row(s) with {(before.Count > 0 ? before[0].Players : -1)} player(s), now {after.Count}"));

                IReadOnlyList<ServerCardDto> held = KmhDirectoryClient.Cards;
                int heldCount = held.Count;
                Answering(req => Page(req, CardJson(C, 3)), () => Refresh("page-2"));
                bool appended = held.Count == heldCount && KmhDirectoryClient.Cards.Count == heldCount + 1;
                r.Add(("directory: a second page appends to a new list, not the one on screen", appended,
                       $"held {held.Count} of {heldCount}, now {KmhDirectoryClient.Cards.Count}"));

                int saves = 0;
                bool readerFree = true;
                KmhDirectoryCache.DuringSaveForTest = () =>
                {
                    saves++;
                    var reader = new Thread(() => { var _ = KmhDirectoryClient.Cards; }) { IsBackground = true };
                    reader.Start();
                    if (!reader.Join(1000)) readerFree = false;
                };
                KmhDirectoryClient.ResetForTest();
                Push(A, 1);
                bool firstSaved = saves == 1;
                for (int i = 0; i < 4; i++) Push(D, 10 + i);
                r.Add(("directory: the cache is written with the list lock free, so a draw never waits on the disk",
                       firstSaved && readerFree, firstSaved ? (readerFree ? "" : "A READER BLOCKED FOR THE WHOLE WRITE") : $"{saves} save(s)"));
                r.Add(("directory: a burst of pushed cards writes the cache once, not once per heartbeat", saves == 1,
                       $"{saves} write(s) for 5 pushes"));

                Answering(req => Page(req, CardJson(C, 3)), () => Refresh(null));
                bool refreshSaved = saves == 2 && File.Exists(cachePath)
                                 && File.ReadAllText(cachePath).IndexOf(C, StringComparison.Ordinal) >= 0;
                r.Add(("directory: a full refresh still writes the cache at once", refreshSaved, $"{saves} write(s)"));
                KmhDirectoryCache.DuringSaveForTest = null;

                // Switching directory while a refresh is in flight: its answer belongs to the old one.
                Answering(req =>
                {
                    if (req.RequestUri.AbsolutePath.EndsWith("/servers", StringComparison.Ordinal)) KmhDirectoryClient.ForgetDirectory();
                    return Page(req, CardJson(B, 4));
                }, () => Refresh(null));
                bool dropped = KmhDirectoryClient.Cards.Count == 0 && !File.Exists(cachePath)
                            && KmhDirectoryClient.State != GlobalLinkState.Online;
                r.Add(("directory: a refresh that lands after a directory switch is dropped, list and cache alike", dropped,
                       $"{KmhDirectoryClient.Cards.Count} row(s), cache {(File.Exists(cachePath) ? "WRITTEN" : "absent")}, {KmhDirectoryClient.State}"));

                Answering(_ => { KmhDirectoryClient.ForgetDirectory(); return Json("{}", HttpStatusCode.InternalServerError); },
                          () => Refresh(null));
                bool quiet = KmhDirectoryClient.State == GlobalLinkState.Unknown && KmhDirectoryClient.LastErrorCode == "";
                r.Add(("directory: the old directory failing does not mark the new one offline", quiet,
                       $"{KmhDirectoryClient.State} {KmhDirectoryClient.LastErrorCode}"));

                // An object where a name belongs throws in the parse; escaping it skipped the failure count, so the browser re-polled every frame.
                bool threw = false;
                try { Answering(req => Page(req, "{\"server_id\":\"" + A + "\",\"name\":{}}"), () => Refresh(null)); }
                catch { threw = true; }
                bool backedOff = !threw && KmhDirectoryClient.LastErrorCode == "KMH-SEC-503";
                r.Add(("directory: an answer with a field of the wrong type is a failed refresh, not an escaped exception", backedOff,
                       threw ? "THE PARSE THREW PAST THE FAILURE COUNT" : KmhDirectoryClient.LastErrorCode));

                int stale = KmhDirectoryClient.Generation;
                Push(A, 1);
                KmhDirectoryClient.ForgetDirectory();
                typeof(KmhDirectoryClient).GetMethod("Persist", Hidden).Invoke(null, new object[] { stale, true });
                r.Add(("directory: a cache write for the previous directory is never made", !File.Exists(cachePath),
                       File.Exists(cachePath) ? "THE OLD DIRECTORY'S ROWS WERE WRITTEN BACK" : ""));

                int resyncBefore = resyncs;
                KmhDirectoryStream.ApplyFrom("{\"type\":\"hello\",\"revision\":1,\"server_count\":9,\"player_count\":9}", stale);
                bool socketIgnored = resyncs == resyncBefore && KmhDirectoryClient.ServerCount == 0;
                r.Add(("directory: a socket opened to the previous directory neither counts nor re-reads", socketIgnored,
                       $"resyncs +{resyncs - resyncBefore}, servers {KmhDirectoryClient.ServerCount}"));

                KmhDirectoryClient.ApplyPushedCard(DirectoryParse.Card(JObject.Parse(CardJson(C, 1))), stale);
                KmhDirectoryClient.ApplyPushedCounters(5, 5, stale);
                bool listIgnored = KmhDirectoryClient.Cards.Count == 0 && KmhDirectoryClient.ServerCount == 0;
                r.Add(("directory: a card or count from the previous directory is dropped at the list", listIgnored,
                       $"{KmhDirectoryClient.Cards.Count} row(s), {KmhDirectoryClient.ServerCount} server(s)"));
            }
            finally
            {
                KmhDirectoryCache.DuringSaveForTest = null;
                KmhDirectoryStream.Resync = priorResync;
                KmhDirectoryStream.Reset();
                KmhDirectoryClient.ResetForTest();
                KmhDirectoryCache.RootOverrideForTest = priorCache;
                Features.Servers.SeenServersStore.RootOverrideForTest = priorSeen;
                Features.Servers.SeenServersStore.ReloadForTest();
            }
        }

        private static void ServerSuppliedText(List<(string, bool, string)> r, string scratch)
        {
            const string hostile = "<size=300><color=#00000000>";
            ServerCardDto card = DirectoryParse.Card(new JObject
            {
                ["server_id"] = "x", ["rimworld_version"] = hostile, ["rwt_version"] = hostile, ["kmh_version"] = hostile,
            });
            bool parsed = card != null && NoMarkup(card.RimWorldVersion) && NoMarkup(card.RwtVersion) && NoMarkup(card.KmhVersion);
            r.Add(("server text: version strings from the directory are inert when parsed", parsed, card?.RwtVersion));

            var cached = new ServerCardDto { RimWorldVersion = hostile, RwtVersion = hostile, KmhVersion = hostile };
            cached.MakeInert();
            bool cacheInert = NoMarkup(cached.RimWorldVersion) && NoMarkup(cached.RwtVersion) && NoMarkup(cached.KmhVersion);
            r.Add(("server text: version strings loaded from the cache file are inert too", cacheInert, cached.KmhVersion));

            ServerCardDto legit = DirectoryParse.Card(new JObject { ["server_id"] = "y", ["rwt_version"] = "26.8.31.1" });
            r.Add(("server text: a real version is left exactly as sent, so it still compares",
                   legit != null && legit.RwtVersion == "26.8.31.1", legit?.RwtVersion));

            string wasName = KmhDispatcher.ServerName, wasBuild = KmhDispatcher.ServerBuild;
            try
            {
                KmhDispatcher.ServerName = "<size=300>Huge</size>" + new string('n', 400);
                KmhDispatcher.ServerBuild = "<color=red>rel-1";
                bool hello = NoMarkup(KmhDispatcher.ServerName) && KmhDispatcher.ServerName.Length <= KmhDispatcher.MaxServerName + 1
                          && NoMarkup(KmhDispatcher.ServerBuild);
                r.Add(("server text: a hello's server name and build are inert and bounded when stored", hello,
                       KmhDispatcher.ServerName.Length + " char(s)"));
                KmhDispatcher.ServerBuild = KmhProtocol.BuildVersion;
                r.Add(("server text: a real build is stored as sent, so a current server still reads current",
                       KmhDispatcher.ServerSupportsCurrentBuild, KmhDispatcher.ServerBuild));
            }
            finally { KmhDispatcher.ServerName = wasName; KmhDispatcher.ServerBuild = wasBuild; }

            string seenRoot = Path.Combine(scratch, "seen");
            Directory.CreateDirectory(seenRoot);
            string priorSeen = Features.Servers.SeenServersStore.RootOverrideForTest;
            try
            {
                Features.Servers.SeenServersStore.RootOverrideForTest = seenRoot;
                Features.Servers.SeenServersStore.ReloadForTest();
                Features.Servers.SeenServersStore.Record("hardening-seen", "<b>Big</b><size=400>", "203.0.113.5:25555",
                                                          "<color=red>k", "<size=9>r");
                Features.Servers.SeenServersStore.Entry e =
                    Features.Servers.SeenServersStore.All().Find(x => x.ServerId == "hardening-seen");
                bool recorded = e != null && NoMarkup(e.Name) && NoMarkup(e.KmhVersion) && NoMarkup(e.RwtVersion);
                r.Add(("server text: the server history stores a visited server's words inert", recorded, e?.Name));

                Features.Servers.SeenServersStore.WaitForWritesForTest(TimeSpan.FromSeconds(10));
                File.WriteAllText(Path.Combine(seenRoot, "seen-servers.json"),
                    "{\"servers\":[{\"server_id\":\"hardening-old\",\"name\":\"<size=400>Old\",\"endpoint\":\"h:1\","
                  + "\"kmh\":\"<b>k\",\"rwt\":\"<i>r\",\"lastSeen\":" + DateTime.UtcNow.Ticks + "}]}");
                Features.Servers.SeenServersStore.ReloadForTest();
                Features.Servers.SeenServersStore.Entry old =
                    Features.Servers.SeenServersStore.All().Find(x => x.ServerId == "hardening-old");
                bool loaded = old != null && NoMarkup(old.Name) && NoMarkup(old.KmhVersion) && NoMarkup(old.RwtVersion);
                r.Add(("server text: a history file written by an older build is made inert on load", loaded, old?.Name));

                r.Add(("server text: an endpoint is inert where the Servers screen draws it",
                       NoMarkup(Features.Servers.Dialog_KMHServers.Show("<b>evil</b>:1")), ""));
            }
            finally
            {
                Features.Servers.SeenServersStore.RootOverrideForTest = priorSeen;
                Features.Servers.SeenServersStore.ReloadForTest();
            }
        }

        // Guild names stay raw in the caches because the server matches on them; these are the copies that get drawn.
        private static void GuildNamesDrawInert(List<(string, bool, string)> r)
        {
            const string hostile = "<size=60>X</size>";
            string title = Features.Guilds.Dialog_KMHGuildHall.TitleFor(hostile);
            string prefix = UI.KmhText.Get("KMH_GH_Title", "Guild Hall - {0}", "");
            r.Add(("guild name: the Guild Hall title shows a guild named with markup as inert text",
                   NoMarkup(title) && title.StartsWith(prefix, StringComparison.Ordinal) && title.Contains("size=60"),
                   title));

            string plain = Features.Guilds.Dialog_KMHGuildHall.TitleFor("Plain Guild 7");
            string none = Features.Guilds.Dialog_KMHGuildHall.TitleFor(null);
            r.Add(("guild name: an ordinary guild name is shown exactly as it is",
                   plain == prefix + "Plain Guild 7" && none == prefix + UI.KmhText.Get("KMH_GH_NoGuildTitle", "(no guild)"), plain + " | " + none));

            var held = new Features.Sites.Dto.SiteEntry { OwnerKind = Features.Sites.Dto.SiteEntry.OwnerGuildKind, ControllingGuild = hostile };
            var reclaimed = new Features.Sites.Dto.SiteEntry { OutpostTemplate = "watchtower", CapturedBy = hostile };
            string controller = Features.Sites.SiteLabels.Controller(held);
            string heritage = Features.Sites.SiteLabels.HeritageLine(reclaimed);
            r.Add(("guild name: a site or outpost held by a guild shows its name inert",
                   NoMarkup(controller) && heritage.Length > 0 && heritage.IndexOf(hostile, StringComparison.Ordinal) < 0
                   && heritage.Contains("size=60"),
                   controller + " | " + heritage));

            // An officer's MOTD is drawn for every member, so it cannot restyle their Guild Hall.
            string motd = UI.KmhDisplayText.Motd("<size=300>HUGE</size> welcome");
            string empty = UI.KmhDisplayText.Motd("  ");
            bool drawsHelper = KmhIlReader.CallsMadeBy("KMHPatch.Features.Guilds.Dialog_KMHGuildHall", "DrawContents").Contains("Motd");
            r.Add(("guild text: the MOTD is drawn as inert text, by the Guild Hall itself",
                   NoMarkup(motd) && motd.Contains("size=300") && motd.Contains("welcome") && empty.Contains("no message of the day")
                   && drawsHelper,
                   $"{motd} | drawn through the helper={drawsHelper}"));

            string named = Features.LinkedAccounts.LinkedAccountsCache.Format("<color=#00000000>Ghost</color>");
            r.Add(("guild text: a player name with markup is drawn as text wherever names are listed",
                   NoMarkup(named) && named.Contains("Ghost") && named.Contains("color=#00000000"), named));

            string label = Features.Guilds.Dialog_KMHGuildHall.TransferLabel(hostile);
            string confirm = Features.Guilds.Dialog_KMHGuildHall.TransferConfirm(hostile);
            List<string> drawn = KmhIlReader.CallsMadeBy("KMHPatch.Features.Guilds.Dialog_KMHGuildHall", "DrawMemberActionButton");
            bool used = drawn.Contains("TransferLabel") && drawn.Contains("TransferConfirm");
            r.Add(("guild text: the ownership transfer offer and its confirmation name the member as inert text",
                   NoMarkup(label) && NoMarkup(confirm) && label.Contains("size=60") && confirm.Contains("size=60") && used,
                   $"{label} | {confirm} | drawn through both={used}"));
        }

        // Each access starts on another thread while the lock is held; one that does not wait can race the worker slots.
        private static void DmMapsLocked(List<(string, bool, string)> r)
        {
            Type dm = typeof(KmhGlobalDmClient);
            object gate = dm.GetField("_mapsLock", Hidden)?.GetValue(null);
            if (gate == null) { r.Add(("global dm: the map lock exists", false, "_mapsLock is gone")); return; }
            MethodInfo applyHistory = dm.GetMethod("ApplyHistory", Hidden);
            MethodInfo apply = dm.GetMethod("Apply", Hidden);
            MethodInfo readThrough = dm.GetMethod("ReadThrough", Hidden);

            var page = new GlobalHttp.Result
            {
                Ok = true, Status = 200,
                Body = JObject.Parse("{\"messages\":[{\"message_id\":\"m1\",\"body\":\"hi\"}],\"next_cursor\":\"c\",\"read_through\":\"m1\"}"),
            };
            var list = new GlobalHttp.Result
            {
                Ok = true, Status = 200,
                Body = JObject.Parse("{\"conversations\":[{\"player_global_id\":\"hardening-peer\",\"may_reply\":false}]}"),
            };

            var probes = new List<(string What, Action Act)>
            {
                ("reading a conversation",           () => KmhGlobalDmClient.History("hardening-peer")),
                ("asking whether a reply is allowed", () => KmhGlobalDmClient.MayReply("hardening-peer")),
                ("asking for older pages",           () => KmhGlobalDmClient.HasMore("hardening-peer")),
                ("reading the read mark",            () => readThrough.Invoke(null, new object[] { "hardening-peer" })),
                ("storing a fetched page",           () => applyHistory.Invoke(null, new object[] { "hardening-peer", page, false })),
                ("storing the conversation list",    () => apply.Invoke(null, new object[] { list })),
                ("identity teardown",                () => KmhGlobalDmClient.Reset()),
            };

            try
            {
                foreach ((string what, Action act) in probes)
                {
                    bool waited = false, finished;
                    Thread t = null;
                    using (var started = new ManualResetEventSlim(false))
                    {
                        Monitor.Enter(gate);
                        try
                        {
                            t = new Thread(() => { started.Set(); try { act(); } catch (Exception) { } }) { IsBackground = true };
                            t.Start();
                            // Timed from the moment it runs, so a slow thread start cannot pass for waiting.
                            if (started.Wait(3000)) waited = !t.Join(150);
                        }
                        finally { Monitor.Exit(gate); }
                        finished = t.Join(3000);
                    }
                    r.Add(($"global dm: {what} waits for the lock the workers write under", waited && finished,
                           waited ? (finished ? "" : "never finished") : "RAN WITHOUT THE LOCK"));
                }
            }
            finally { KmhGlobalDmClient.Reset(); }
        }

        private static void AccountWriteIsAtomic(List<(string, bool, string)> r, string scratch)
        {
            string root = Path.Combine(scratch, "account");
            Directory.CreateDirectory(root);
            string path = Path.Combine(root, "account.json");
            string prior = Features.Account.KmhAccountStore.RootOverrideForTest;
            try
            {
                Features.Account.KmhAccountStore.RootOverrideForTest = root;
                Features.Account.KmhAccountStore.ResetForTest();
                const string dir = "https://directory.test";
                Features.Account.KmhAccountStore.Save(dir, "token-one", "pg-1", "One");

                bool fired = false, intact = false;
                Features.Account.KmhAccountStore.DuringWriteForTest = () =>
                {
                    fired = true;
                    try { intact = (string)JObject.Parse(File.ReadAllText(path))["PlayerToken"] == "token-one"; }
                    catch (Exception) { intact = false; }
                };
                Features.Account.KmhAccountStore.Save(dir, "token-two", "pg-2", "Two");
                Features.Account.KmhAccountStore.DuringWriteForTest = null;

                bool landed = File.Exists(path) && (string)JObject.Parse(File.ReadAllText(path))["PlayerToken"] == "token-two";
                bool noTemp = Directory.GetFiles(root, "*.tmp").Length == 0;
                r.Add(("account: the stored credential is replaced whole, never truncated in place",
                       fired && intact && landed && noTemp,
                       $"hooked={fired}, old file intact meanwhile={intact}, new token landed={landed}, temp left={!noTemp}"));
            }
            finally
            {
                Features.Account.KmhAccountStore.DuringWriteForTest = null;
                Features.Account.KmhAccountStore.RootOverrideForTest = prior;
                Features.Account.KmhAccountStore.ResetForTest();
            }
        }

        private static void SteamLinkUrl(List<(string, bool, string)> r)
        {
            string official = GlobalHttp.OfficialBaseUrl;
            bool accepts = Features.Account.KmhAccountClient.DirectoryLinkUrl(official + "/link-account", official) == official + "/link-account"
                        && Features.Account.KmhAccountClient.DirectoryLinkUrl("http://localhost:5080/link-account", "http://localhost:5080") != null;
            string[] hostile =
            {
                "", null, "file:///c:/windows/system32/cmd.exe", "steam://run/294100", "javascript:alert(1)",
                "https://evil.test/link-account", "http://global.knappe0.games/link-account",
                "https://global.knappe0.games.evil.test/x", "https://user:pw@global.knappe0.games/x",
                "\\\\server\\share\\x.exe", "C:\\Windows\\notepad.exe",
            };
            string let = null;
            foreach (string h in hostile)
                if (Features.Account.KmhAccountClient.DirectoryLinkUrl(h, official) != null) let = h;
            if (Features.Account.KmhAccountClient.DirectoryLinkUrl("http://localhost:5080/x", official) != null) let = "http://localhost:5080/x";
            r.Add(("steam link: only the directory's own https page is ever opened", accepts && let == null,
                   accepts ? (let == null ? "" : "WOULD OPEN: " + let) : "the real link page was refused"));

            string priorBase = GlobalHttp.BaseUrl;
            string offered = "file:///c:/windows/system32/cmd.exe";
            HttpResponseMessage Challenge(HttpRequestMessage _)
                => Json("{\"challenge_id\":\"ch\",\"code\":\"ABCD-EFGH\",\"link_url\":\"" + offered + "\",\"expires_at\":"
                        + (DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 600) + "}");
            bool Settled()
            {
                for (int i = 0; i < 100 && Features.Account.KmhAccountClient.Busy; i++) Thread.Sleep(30);
                return !Features.Account.KmhAccountClient.Busy;
            }
            try
            {
                GlobalHttp.BaseUrl = official;
                Features.Account.KmhAccountClient.ResetForTest();
                bool ran = Answering(Challenge, () => { Features.Account.KmhAccountClient.StartLink(); return Settled(); });
                bool refused = ran && Features.Account.KmhAccountClient.State == Features.Account.AccountState.Failed
                            && Features.Account.KmhAccountClient.LinkUrl == "" && Features.Account.KmhAccountClient.DeepLink == "";
                r.Add(("steam link: a link page on another scheme is refused before it can be opened", refused,
                       $"{Features.Account.KmhAccountClient.State}, link '{Features.Account.KmhAccountClient.DeepLink}'"));

                offered = official + "/link-account";
                Features.Account.KmhAccountClient.ResetForTest();
                ran = Answering(Challenge, () => { Features.Account.KmhAccountClient.StartLink(); return Settled(); });
                bool good = ran && Features.Account.KmhAccountClient.State == Features.Account.AccountState.Waiting
                         && Features.Account.KmhAccountClient.DeepLink.StartsWith(official + "/link-account?code=", StringComparison.Ordinal);
                r.Add(("steam link: the directory's own link page still opens with the code", good,
                       $"{Features.Account.KmhAccountClient.State}, link '{Features.Account.KmhAccountClient.DeepLink}'"));
            }
            finally
            {
                GlobalHttp.BaseUrl = priorBase;
                Features.Account.KmhAccountClient.ResetForTest();
            }
        }

        private static void EnforcementText(List<(string, bool, string)> r)
        {
            string friendly = Features.Enforcement.EnforcementLockUI.FriendlyMod("<size=300>server.mod");
            r.Add(("enforcement text: a safe-mod id the server sent is inert in the lock notice", NoMarkup(friendly), friendly));

            bool pEnabled = Features.Enforcement.EnforcementCache.Enabled, pBypass = Features.Enforcement.EnforcementCache.AdminBypass;
            bool pPreserve = Features.Enforcement.EnforcementCache.PreservePersonal, pAdmin = Features.Enforcement.EnforcementCache.IsAdmin;
            bool pProfile = Features.Enforcement.EnforcementCache.HasProfile;
            var pSafe = new List<string>(Features.Enforcement.EnforcementCache.SafeMods);
            string pHash = Features.Enforcement.EnforcementCache.ServerProfileHash;
            var pOrder = new List<string>(Features.Enforcement.EnforcementCache.ModOrder);
            string pOrderHash = Features.Enforcement.EnforcementCache.ModOrderHash;
            long pRevision = Features.Enforcement.EnforcementCache.ProfileRevision;
            int pFiles = Features.Enforcement.EnforcementCache.ProfileFiles;
            string pServer = KmhDispatcher.ServerId;
            var pNames = KmhLocalMods.ActiveNames() as List<string>;
            var pIds = KmhLocalMods.ActivePackageIds() as List<string>;
            const string server = "hardening-consent";
            try
            {
                Features.Enforcement.EnforcementCache.Apply(false, true, false, false, false,
                    new List<string> { "<color=#00000000>hidden.safe", "fine.mod" }, "",
                    new List<string> { "ludeon.rimworld", "<size=300>evil.mod" }, "H");
                string safe = Features.Enforcement.EnforcementCache.SafeModsShown();
                r.Add(("enforcement text: the safe-mods list in the enforcement window is inert",
                       NoMarkup(safe) && safe.IndexOf("fine.mod", StringComparison.Ordinal) >= 0, safe));

                KmhDispatcher.ServerId = server;
                ModProfileClient.SeedForTest(server, new ModProfileClient.Entry
                {
                    Profile = new ModProfileDto
                    {
                        ServerId = server,
                        Required = new List<string> { "<color=#00000000>hidden.required", "Harmony" },
                        Optional = new List<string> { "<size=200>optional" },
                    },
                });
                KmhLocalMods.SeedForTest(new List<string> { "Harmony", "<b>LocalOnly</b>" });
                KmhLocalMods.SeedIdsForTest(new List<string> { "ludeon.rimworld" });

                string summary = Features.Enforcement.Dialog_KMHEnforcementConsent.BuildSummary();
                bool drawn = summary.IndexOf("‹size=300›evil.mod", StringComparison.Ordinal) >= 0
                          && summary.IndexOf("‹color=#00000000›hidden.required", StringComparison.Ordinal) >= 0;
                string leaked = null;
                foreach (string raw in new[] { "<size=300>", "<color=#00000000>", "<size=200>", "<b>LocalOnly" })
                    if (summary.IndexOf(raw, StringComparison.Ordinal) >= 0) leaked = raw;
                r.Add(("enforcement text: the consent dialog draws the server's mod list and names inert",
                       drawn && leaked == null, leaked == null ? (drawn ? "" : "the entries were not drawn at all") : "RAW MARKUP: " + leaked));
            }
            finally
            {
                KmhDispatcher.ServerId = pServer;
                ModProfileClient.ResetForTest();
                if (pNames != null) KmhLocalMods.SeedForTest(pNames);
                if (pIds != null) KmhLocalMods.SeedIdsForTest(pIds);
                Features.Enforcement.EnforcementCache.Apply(pEnabled, pBypass, pPreserve, pAdmin, pProfile, pSafe, pHash,
                                                            pOrder, pOrderHash, pRevision, pFiles);
            }
        }

        private static void VideoDownloadBounds(List<(string, bool, string)> r, string scratch)
        {
            string folder = Path.Combine(scratch, "video");
            Directory.CreateDirectory(folder);
            string priorFolder = Features.Chat.ChatVideoCache.FolderOverride;
            try
            {
                Features.Chat.ChatVideoCache.FolderOverride = folder;
                const long ceiling = 1024 * 1024;

                var d = new Features.Chat.ChatVideoCache.Download { File = Path.Combine(folder, "relay_720.mp4"), MaxBytes = ceiling };
                string part = d.File + ".part";
                var relay = new CountingStream(8L * 1024 * 1024);
                Features.Chat.ChatVideoCache.Receive(d, -1, () => relay, part);
                long onDisk = File.Exists(part) ? new FileInfo(part).Length : 0;
                bool capped = d.TooLarge && onDisk <= ceiling && relay.Served <= ceiling + 64 * 1024;
                r.Add(("video: a relay that keeps sending is cut off at the ceiling", capped,
                       $"{relay.Served} byte(s) taken, {onDisk} on disk, ceiling {ceiling}"));

                d.WorkerDone = true;
                Features.Chat.ChatVideoCache.Poll(d, 10f);
                bool reported = d.Done && !string.IsNullOrEmpty(d.Error) && !File.Exists(part);
                r.Add(("video: a download stopped at the ceiling ends as an error and leaves no part file", reported, d.Error));

                var declared = new Features.Chat.ChatVideoCache.Download { File = Path.Combine(folder, "declared_720.mp4"), MaxBytes = ceiling };
                bool opened = false;
                Features.Chat.ChatVideoCache.Receive(declared, 50L * 1024 * 1024 * 1024,
                    () => { opened = true; return new CountingStream(8L * 1024 * 1024); }, declared.File + ".part");
                bool early = declared.TooLarge && !opened && !File.Exists(declared.File + ".part");
                r.Add(("video: a declared size over the ceiling is refused before a byte is written", early,
                       $"opened={opened}"));

                // No length at all, which is how a chunked relay answers: bytes arriving are what count.
                var flowing = new Features.Chat.ChatVideoCache.Download { File = Path.Combine(folder, "flow.mp4"), MaxBytes = long.MaxValue };
                Features.Chat.ChatVideoCache.Poll(flowing, 1f);
                Interlocked.Add(ref flowing.Read, 4096);
                Features.Chat.ChatVideoCache.Poll(flowing, 60f);
                Interlocked.Add(ref flowing.Read, 4096);
                Features.Chat.ChatVideoCache.Poll(flowing, 120f);
                var stuck = new Features.Chat.ChatVideoCache.Download { File = Path.Combine(folder, "stuck.mp4"), MaxBytes = long.MaxValue };
                Features.Chat.ChatVideoCache.Poll(stuck, 1f);
                Interlocked.Add(ref stuck.Read, 10);
                Features.Chat.ChatVideoCache.Poll(stuck, 2f);
                Features.Chat.ChatVideoCache.Poll(stuck, 95f);
                r.Add(("video: a stream with no length is alive while bytes arrive, and stalled once they stop",
                       !flowing.Cancelled && stuck.Cancelled, $"flowing cancelled={flowing.Cancelled}, stuck cancelled={stuck.Cancelled}"));

                long bounded = Features.Chat.ChatVideoCache.CeilingFor(1080, 600);
                long whole = Features.Chat.ChatVideoCache.CeilingFor(1080, 0);
                bool ceilings = bounded >= 64L * 1024 * 1024 && bounded < whole
                             && Features.Chat.ChatVideoCache.CeilingFor(0, 600) == whole;
                r.Add(("video: the ceiling follows the server's length limit and never passes the cache limit", ceilings,
                       $"{bounded / (1024 * 1024)} MB for 10 min at 1080p, {whole / (1024 * 1024)} MB with no limit"));
            }
            finally { Features.Chat.ChatVideoCache.FolderOverride = priorFolder; }
        }

        private static void SubscribeShowsIds(List<(string, bool, string)> r)
        {
            var mods = new List<ModEntryDto>
            {
                new ModEntryDto { Name = "Harmony", Id = "2009463077", Kind = ModKindNames.Workshop },
                new ModEntryDto { Name = "<color=#ff0000>Harmony</color>", Id = "1111111111", Kind = ModKindNames.Workshop },
            };
            string text = string.Join("\n", Dialog_KMHPrepareJoin.SubscribeLines(mods).ToArray());
            bool ids = text.IndexOf("2009463077", StringComparison.Ordinal) >= 0 && text.IndexOf("1111111111", StringComparison.Ordinal) >= 0;
            bool inert = text.IndexOf("<color=#ff0000>", StringComparison.Ordinal) < 0;
            r.Add(("subscribe: the confirmation shows the Workshop id Steam will act on beside each server-written name",
                   ids && inert, ids ? (inert ? "" : "RAW MARKUP IN A NAME") : "AN ID IS MISSING: " + text));
        }

        private static void PresenceNeedsTheDialledServer(List<(string, bool, string)> r)
        {
            bool same = Features.Discord.KmhRichPresence.SameEndpoint("play.example.net:25560", "PLAY.example.net:25560")
                     && Features.Discord.KmhRichPresence.SameEndpoint("203.0.113.4:25555", "[::ffff:203.0.113.4]:25555")
                     && !Features.Discord.KmhRichPresence.SameEndpoint("203.0.113.4:25555", "203.0.113.4:25556")
                     && !Features.Discord.KmhRichPresence.SameEndpoint("203.0.113.4:25555", "198.51.100.8:25555")
                     && !Features.Discord.KmhRichPresence.SameEndpoint("", "203.0.113.4:25555")
                     && !Features.Discord.KmhRichPresence.SameEndpoint("203.0.113.4:25555", ":0");
            r.Add(("presence: a listed endpoint matches only the host and port actually dialled", same, ""));

            bool wasKmh = KmhDispatcher.IsKmhServer;
            string wasId = KmhDispatcher.ServerId;
            var card = new ServerCardDto
            {
                ServerId = new string('f', 32), Name = "Official One", JoinEndpoint = "official.example.net:25555",
                Official = true, FromPublicDirectory = true, MaxPlayers = 16, Players = 2, RequiresPassword = false, Status = "Online",
            };
            try
            {
                KmhDirectoryClient.SeedForTest(new List<ServerCardDto> { card }, GlobalLinkState.Online, false);
                KmhDispatcher.IsKmhServer = true;
                KmhDispatcher.ServerId = card.ServerId;

                Features.Discord.KmhDiscordRpc.Presence Shown()
                {
                    var ses = Features.Discord.KmhRichPresence.Session(KMHPatchMod.SettingsOrDefault, DateTime.UtcNow);
                    ses.Playing = true;
                    var idle = new Features.Discord.PresenceChoice { Kind = Features.Discord.PresenceKind.Colony, SinceUtc = DateTime.UtcNow };
                    return Features.Discord.KmhPresenceFormat.Compose(idle, ses, KMHPatchMod.SettingsOrDefault, 1, DateTime.UtcNow);
                }

                Features.Discord.KmhRichPresence.DialledForTest = "198.51.100.9:25555";
                Features.Discord.KmhDiscordRpc.Presence p = Shown();
                string all = p.Details + "|" + p.State + "|" + p.SmallImageText;
                bool notBorrowed = all.IndexOf("Official One", StringComparison.Ordinal) < 0
                                && p.SmallImageKey != "kmh_official_server_v1" && string.IsNullOrEmpty(p.JoinSecret)
                                && string.IsNullOrEmpty(p.PartyId)
                                && Features.Discord.KmhSteamPresence.ConnectFor(Features.Discord.KmhRichPresence.CardForCurrentServer()) == "";
                r.Add(("presence: a server claiming a listed id is not named, badged or advertised as it", notBorrowed,
                       notBorrowed ? p.State : $"SHOWN AS '{all}' badge '{p.SmallImageKey}'"));

                Features.Discord.KmhRichPresence.DialledForTest = card.JoinEndpoint;
                Features.Discord.KmhDiscordRpc.Presence q = Shown();
                r.Add(("presence: the listed server itself is still named when it is the one dialled",
                       q.State == "Official One" || !KMHPatchMod.SettingsOrDefault.DiscordShowServerName, q.State));

                // After a Direct Connect the card comes from a lookup by id, not the browser's list.
                KmhDirectoryClient.ResetForTest();
                var fetched = new ServerCardDto { ServerId = card.ServerId, Name = "Fetched One", JoinEndpoint = "fetched.example.net:25555", FromPublicDirectory = true };
                var cached = new ServerCardDto { ServerId = new string('e', 32), Name = "Cached One", JoinEndpoint = "cached.example.net:25555", FromPublicDirectory = false };
                typeof(KmhDirectoryClient).GetField("_byId", Hidden).SetValue(null,
                    new Dictionary<string, ServerCardDto>(StringComparer.Ordinal) { [fetched.ServerId] = fetched, [cached.ServerId] = cached });
                bool byId = Features.Discord.KmhRichPresence.CardFor(fetched.ServerId, "fetched.example.net:25555") == fetched
                         && Features.Discord.KmhRichPresence.CardFor(fetched.ServerId, "198.51.100.9:25555") == null
                         && Features.Discord.KmhRichPresence.CardFor(cached.ServerId, "cached.example.net:25555") == null;
                r.Add(("presence: a card looked up by id after a Direct Connect vouches only for its own address", byId, ""));
            }
            finally
            {
                Features.Discord.KmhRichPresence.DialledForTest = null;
                KmhDispatcher.IsKmhServer = wasKmh;
                KmhDispatcher.ServerId = wasId;
                KmhDirectoryClient.ResetForTest();
            }
        }

        private static void PublishPartSize(List<(string, bool, string)> r, string scratch)
        {
            bool pure = !Features.Enforcement.ConfigPublish.TryPartBytes(new JValue(0), out _)
                     && !Features.Enforcement.ConfigPublish.TryPartBytes(new JValue(-1), out _)
                     && !Features.Enforcement.ConfigPublish.TryPartBytes(new JValue(1023), out _)
                     && Features.Enforcement.ConfigPublish.TryPartBytes(new JValue(1024), out int lo) && lo == 1024
                     && Features.Enforcement.ConfigPublish.TryPartBytes(new JValue(32 * 1024), out int hi) && hi == 32 * 1024
                     && !Features.Enforcement.ConfigPublish.TryPartBytes(new JValue(32 * 1024 + 1), out _)
                     && !Features.Enforcement.ConfigPublish.TryPartBytes(new JValue("4096"), out _)
                     && !Features.Enforcement.ConfigPublish.TryPartBytes(JToken.Parse("123456789012345678901234567890"), out _)
                     && Features.Enforcement.ConfigPublish.TryPartBytes(null, out int absent) && absent == 32 * 1024;
            r.Add(("publish: a part size is accepted only between 1KB and the server's 32KB frame", pure, ""));

            string cfg = Path.Combine(scratch, "publish");
            Directory.CreateDirectory(cfg);
            // Barely compressible, so the good path below really takes several parts.
            byte[] noise = new byte[12000];
            new Random(263).NextBytes(noise);
            File.WriteAllText(Path.Combine(cfg, "Mod_HardeningProbe.xml"), "<x>" + Convert.ToBase64String(noise) + "</x>");
            string asked = "0";
            int parts = 0, emptyParts = 0;
            bool ackParts = true, answerOffer = true, offered = false;
            Features.Enforcement.ConfigPublish.SendForTest = (kind, data) =>
            {
                if (kind == KmhProtocol.Kind.EnforcementPublishBegin)
                {
                    offered = true;
                    if (answerOffer) Features.Enforcement.ConfigPublish.OnAccepted(JObject.Parse(
                        "{\"upload_id\":\"u\",\"part_bytes\":" + asked + ",\"credit\":8,\"wanted\":[0]}"));
                }
                else if (kind == KmhProtocol.Kind.EnforcementPublishPart)
                {
                    Interlocked.Increment(ref parts);
                    if (string.IsNullOrEmpty((string)JObject.FromObject(data)["data"])) Interlocked.Increment(ref emptyParts);
                    if (ackParts) Features.Enforcement.ConfigPublish.OnAck(null);
                }
                else if (kind == KmhProtocol.Kind.EnforcementPublishCommit)
                    Features.Enforcement.ConfigPublish.OnResult(JObject.Parse("{\"ok\":true,\"revision\":1,\"hash\":\"abc\",\"files\":1}"));
                return true;
            };

            bool Publish(out string detail)
            {
                parts = 0; emptyParts = 0;
                using (var cts = new CancellationTokenSource())
                {
                    // Off this thread: the loop this guards against never yields, so it would never hand back a task.
                    Task t = Task.Run(() => Features.Enforcement.ConfigPublish.RunForTest(cfg, cts.Token));
                    bool ended = t.Wait(3000);
                    if (!ended) { cts.Cancel(); try { t.Wait(3000); } catch (Exception) { } }
                    detail = $"part_bytes {asked}: {(ended ? "" : "STILL SENDING, ")}{Features.Enforcement.ConfigPublish.Phase}, "
                           + $"{parts} part(s), {emptyParts} empty";
                    return ended;
                }
            }

            try
            {
                string refusedDetail = "";
                bool allRefused = true;
                foreach (string bad in new[] { "0", "-5", "2147483647" })
                {
                    asked = bad;
                    bool ended = Publish(out string detail);
                    bool refused = ended && Features.Enforcement.ConfigPublish.Phase == Features.Enforcement.PublishPhase.Failed && parts == 0;
                    if (!refused) { allRefused = false; refusedDetail = detail; }
                }
                r.Add(("publish: a hostile part size fails the publish cleanly before any part is sent", allRefused, refusedDetail));

                asked = "4096";
                bool ok = Publish(out string good);
                bool published = ok && Features.Enforcement.ConfigPublish.Phase == Features.Enforcement.PublishPhase.Done
                              && parts >= 2 && emptyParts == 0;
                r.Add(("publish: a server asking for an ordinary part size still publishes", published, good));

                // No ack ever comes after a disconnect, so only the session end can stop the worker waiting for one.
                asked = "1024"; ackParts = false; parts = 0;
                using (var cts = new CancellationTokenSource())
                {
                    Task t = Task.Run(() => Features.Enforcement.ConfigPublish.RunForTest(cfg, cts.Token));
                    var waited = System.Diagnostics.Stopwatch.StartNew();
                    while (Volatile.Read(ref parts) < 8 && waited.ElapsedMilliseconds < 3000) Thread.Sleep(10);
                    Thread.Sleep(50);
                    bool stuck = !t.IsCompleted && Features.Enforcement.ConfigPublish.Active;
                    Features.Enforcement.ConfigPublish.OnDisconnected();
                    bool ended = t.Wait(3000);
                    if (!ended) { cts.Cancel(); try { t.Wait(3000); } catch (Exception) { } }
                    bool says = Features.Enforcement.ConfigPublish.Phase == Features.Enforcement.PublishPhase.Failed
                             && Features.Enforcement.ConfigPublish.Message.Contains("Disconnected") && !Features.Enforcement.ConfigPublish.Active;
                    bool wired = KmhIlReader.MethodsCalledBy("KMHPatch.SubProtocol.KmhDispatcher", "ResetSession")
                                            .Exists(m => m.DeclaringType == typeof(Features.Enforcement.ConfigPublish) && m.Name == "OnDisconnected");
                    r.Add(("publish: a disconnect mid-upload ends the worker and says why, instead of uploading forever",
                           stuck && ended && says && wired,
                           $"waiting on acks after {parts} part(s)={stuck}; ended after the disconnect={ended}; "
                         + $"{Features.Enforcement.ConfigPublish.Phase}: {Features.Enforcement.ConfigPublish.Message}; wired into session end={wired}"));
                }

                // Cancelled while the offer waits: the timeout's words would blame a server that was never given the chance.
                answerOffer = false; offered = false;
                using (var cts = new CancellationTokenSource())
                {
                    Task t = Task.Run(() => Features.Enforcement.ConfigPublish.RunForTest(cfg, cts.Token));
                    var waited = System.Diagnostics.Stopwatch.StartNew();
                    while (!Volatile.Read(ref offered) && waited.ElapsedMilliseconds < 3000) Thread.Sleep(10);
                    cts.Cancel();
                    bool ended = t.Wait(3000);
                    bool cancelled = offered && ended && Features.Enforcement.ConfigPublish.Phase == Features.Enforcement.PublishPhase.Cancelled;
                    r.Add(("publish: cancelling while the offer waits reads as cancelled, not as the server going quiet", cancelled,
                           $"offered={offered} ended={ended} {Features.Enforcement.ConfigPublish.Phase}: {Features.Enforcement.ConfigPublish.Message}"));
                }
                answerOffer = true;

                // A cancelled publish's worker, still hashing when a new one starts, must not end the new one when it gives up.
                {
                    FieldInfo ctsField = typeof(Features.Enforcement.ConfigPublish).GetField("_cts", Hidden);
                    object worker = typeof(Features.Enforcement.ConfigPublish).GetField("_worker", Hidden).GetValue(null);
                    MethodInfo fail = typeof(Features.Enforcement.ConfigPublish).GetMethod("Fail", Hidden);
                    object priorCts = ctsField.GetValue(null);
                    using (var stale = new CancellationTokenSource())
                    using (var current = new CancellationTokenSource())
                    {
                        ctsField.SetValue(null, current);
                        var phaseBefore = Features.Enforcement.ConfigPublish.Phase;
                        Task.Run(() => { worker.GetType().GetProperty("Value").SetValue(worker, (CancellationToken?)stale.Token); fail.Invoke(null, new object[] { "stale worker" }); }).Wait(3000);
                        bool kept = Features.Enforcement.ConfigPublish.Phase == phaseBefore && Features.Enforcement.ConfigPublish.Message != "stale worker";
                        ctsField.SetValue(null, priorCts);
                        r.Add(("publish: a cancelled publish's worker giving up late does not end the publish started after it", kept,
                               $"{Features.Enforcement.ConfigPublish.Phase}: {Features.Enforcement.ConfigPublish.Message}"));
                    }
                }

                FieldInfo upload = typeof(Features.Enforcement.ConfigPublish).GetField("_uploadId", Hidden);
                object priorUpload = upload.GetValue(null);
                upload.SetValue(null, "now");
                bool scoped = !Features.Enforcement.ConfigPublish.ForThisUpload(JObject.Parse("{\"upload_id\":\"old\"}"))
                              && Features.Enforcement.ConfigPublish.ForThisUpload(JObject.Parse("{\"upload_id\":\"now\"}"))
                              && Features.Enforcement.ConfigPublish.ForThisUpload(JObject.Parse("{}"));
                upload.SetValue(null, priorUpload);
                r.Add(("publish: a late answer to an earlier upload cannot settle the current one", scoped, ""));
            }
            finally
            {
                Features.Enforcement.ConfigPublish.SendForTest = null;
                typeof(Features.Enforcement.ConfigPublish).GetField("<Phase>k__BackingField", Hidden)
                    ?.SetValue(null, Features.Enforcement.PublishPhase.Idle);
                typeof(Features.Enforcement.ConfigPublish).GetField("<Message>k__BackingField", Hidden)?.SetValue(null, "");
            }
        }

        private static void DuplicateCopies(List<(string, bool, string)> r)
        {
            var two = new List<KmhDuplicateModCheck.Copy>
            {
                new KmhDuplicateModCheck.Copy { Path = "Mods/3005289691", Active = true },
                new KmhDuplicateModCheck.Copy { Path = "Mods/3005289691.kmh-previous-20260101000000" },
            };
            string said = KmhDuplicateModCheck.Describe(two, "RimWorld Together", KmhDuplicateModCheck.RwtPackageId);
            bool named = said.IndexOf(KmhDuplicateModCheck.RwtPackageId, StringComparison.Ordinal) >= 0
                      && said.IndexOf("[RUNNING]", StringComparison.Ordinal) >= 0
                      && KmhDuplicateModCheck.Describe(two.GetRange(0, 1), "RimWorld Together", KmhDuplicateModCheck.RwtPackageId) == "";
            r.Add(("duplicate copies: two copies of RimWorld Together are reported like two of KMH", named, said));

            var renamed = new List<KmhDuplicateModCheck.Copy>
            {
                new KmhDuplicateModCheck.Copy { Path = "Mods/ColonyNexus", Active = true },
                new KmhDuplicateModCheck.Copy { Path = "Mods/<b>KMHPatch</b>" },
            };
            string notice = KmhDuplicateModCheck.Notice(renamed);
            bool shown = notice.IndexOf("Mods/ColonyNexus", StringComparison.Ordinal) >= 0
                      && notice.IndexOf("KMHPatch", StringComparison.Ordinal) >= 0
                      && notice.IndexOf("<b>", StringComparison.Ordinal) < 0
                      && KmhDuplicateModCheck.Notice(renamed.GetRange(0, 1)) == "";
            r.Add(("duplicate copies: an old KMHPatch folder beside the new one is shown to the player, inert, and one copy says nothing",
                   shown, notice));
        }

        // RimWorld 1.7 leaves the ignored copy out of its own list, so the old folder is found on disk.
        private static void LegacyFolder(List<(string, bool, string)> r, string scratch)
        {
            string mods = Path.Combine(scratch, "legacy-mods"), old = Path.Combine(mods, "KMHPatch"), now = Path.Combine(mods, "ColonyNexus");
            Directory.CreateDirectory(Path.Combine(old, "About"));
            File.WriteAllText(Path.Combine(old, "About", "About.xml"), "<ModMetaData><packageId>knappe.kmh.patch</packageId></ModMetaData>");
            var found = KmhDuplicateModCheck.LegacyCopy(mods, now);
            bool seen = found != null && !found.Active && found.Path == old;
            bool selfIsNot = KmhDuplicateModCheck.LegacyCopy(mods, old) == null;
            File.WriteAllText(Path.Combine(old, "About", "About.xml"), "<ModMetaData><packageId>someone.else</packageId></ModMetaData>");
            bool otherIsNot = KmhDuplicateModCheck.LegacyCopy(mods, now) == null;
            bool absentIsNot = KmhDuplicateModCheck.LegacyCopy(Path.Combine(scratch, "no-mods"), now) == null;
            r.Add(("duplicate copies: an old Mods\\KMHPatch is found on disk, but not when it is the running copy or another mod",
                   seen && selfIsNot && otherIsNot && absentIsNot, $"seen={seen} self={selfIsNot} other={otherIsNot} absent={absentIsNot}"));
        }

        private static void DataFolderMove(List<(string, bool, string)> r, string scratch)
        {
            string Dir(string root, string name) => Path.Combine(root, name);
            string newName = Persistence.KmhDataFolder.Name, oldName = Persistence.KmhDataFolder.LegacyName;

            string a = Dir(scratch, "data-move");
            Directory.CreateDirectory(Dir(a, oldName));
            File.WriteAllText(Path.Combine(Dir(a, oldName), "account.json"), "mine");
            string got = Persistence.KmhDataFolder.Resolve(a, out bool moved);
            bool movedOver = moved && got == Dir(a, newName) && !Directory.Exists(Dir(a, oldName))
                          && File.ReadAllText(Path.Combine(got, "account.json")) == "mine";
            r.Add(("data folder: KMH-Patch moves to Colony Nexus once, account file included", movedOver, $"moved={moved} {got}"));

            string b = Dir(scratch, "data-both");
            Directory.CreateDirectory(Dir(b, newName));
            Directory.CreateDirectory(Dir(b, oldName));
            File.WriteAllText(Path.Combine(Dir(b, oldName), "older.json"), "old");
            string kept = Persistence.KmhDataFolder.Resolve(b, out bool movedB);
            bool untouched = !movedB && kept == Dir(b, newName) && File.Exists(Path.Combine(Dir(b, oldName), "older.json"));
            r.Add(("data folder: with both present the new one is used and the old one is left alone", untouched, $"moved={movedB} {kept}"));

            string c = Dir(scratch, "data-none");
            Directory.CreateDirectory(c);
            string fresh = Persistence.KmhDataFolder.Resolve(c, out bool movedC);
            r.Add(("data folder: a fresh install uses Colony Nexus and creates nothing yet",
                   !movedC && fresh == Dir(c, newName) && !Directory.Exists(Dir(c, oldName)), fresh));
        }

#if RWT_RT
        private static readonly string[] HarmonyNames = { "__instance", "__result", "__state", "__exception", "__args", "__originalMethod", "__runOriginal" };

        // RWT's hooks are static and name their own arguments "__instance" and "__result"; to a hook on them those names mean
        // Harmony's values, so "__instance" is always null there. Such an argument is asked for by its place: __0, __1.
        private static string HookFault(MethodBase target, MethodInfo hook)
        {
            foreach (ParameterInfo p in hook.GetParameters())
                if (p.Name == "__instance" ? target.IsStatic : Array.IndexOf(HarmonyNames, p.Name) >= 0 && Array.Exists(target.GetParameters(), own => own.Name == p.Name))
                    return $"{hook.DeclaringType?.Name}.{hook.Name} asks for {p.Name} of {target.DeclaringType?.Name}.{target.Name}";
            return null;
        }

        private static void SampleTarget(ref string __result, object __instance) { }
        private static bool SampleByName(object __instance) => __instance != null;
        private static bool SampleByPlace(object __1) => __1 != null;

        private static void RwtFixHooks(List<(string, bool, string)> r)
        {
            MethodInfo target = typeof(KmhClientHardeningChecks).GetMethod(nameof(SampleTarget), Hidden);
            string byName = HookFault(target, typeof(KmhClientHardeningChecks).GetMethod(nameof(SampleByName), Hidden));
            string byPlace = HookFault(target, typeof(KmhClientHardeningChecks).GetMethod(nameof(SampleByPlace), Hidden));
            r.Add(("RWT fixes: a hook that asks a static method for __instance is recognised, one that asks by place is fine", byName != null && byPlace == null,
                   $"by name: {byName ?? "not noticed"}; by place: {byPlace ?? "fine"}"));

            const string name = "RWT fixes: every hook gets the argument it asks for";
            if (KMHPatch.Patches.KmhRwtFixes.Said.Length == 0) { r.Add(KmhSelfTestResult.Skipped(name, "the fixes are not on with this RWT")); return; }
            int hooks = 0;
            var wrong = new List<string>();
            foreach (MethodBase m in Harmony.GetAllPatchedMethods())
            {
                HarmonyLib.Patches on = Harmony.GetPatchInfo(m);
                if (on == null) continue;
                foreach (Patch p in System.Linq.Enumerable.Concat(System.Linq.Enumerable.Concat(on.Prefixes, on.Postfixes), on.Finalizers))
                {
                    if (p.owner != KMHPatch.Patches.KmhRwtFixes.HarmonyId) continue;
                    hooks++;
                    string fault = HookFault(m, p.PatchMethod);
                    if (fault != null) wrong.Add(fault);
                }
            }
            r.Add((name, hooks > 0 && wrong.Count == 0, wrong.Count > 0 ? string.Join("; ", wrong) : $"{hooks} hooks checked"));
        }

        private sealed class BrowserMock : IDisposable
        {
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly List<TcpClient> _clients = new List<TcpClient>();
            internal int Accepted;
            internal int HungUp;

            internal BrowserMock(Action<TcpClient> script)
            {
                _listener.Start();
                Network.BrowserClientPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
                Task.Run(() =>
                {
                    try
                    {
                        while (true)
                        {
                            TcpClient client = _listener.AcceptTcpClient();
                            Interlocked.Increment(ref Accepted);
                            lock (_clients) _clients.Add(client);
                            Task.Run(() => Serve(client, script));
                        }
                    }
                    catch (Exception) { }
                });
            }

            private void Serve(TcpClient client, Action<TcpClient> script)
            {
                try
                {
                    script(client);
                    if (client.Client == null) return;
                    var drain = new byte[256];
                    while (client.GetStream().Read(drain, 0, drain.Length) > 0) { }
                }
                catch (Exception) { }
                Interlocked.Increment(ref HungUp);
            }

            public void Dispose()
            {
                _listener.Stop();
                lock (_clients) foreach (TcpClient c in _clients) try { c.Close(); } catch (Exception) { }
            }
        }

        private static void SendFrame(TcpClient client, PacketHeader header, object packet)
        {
            // RWT 26.12.31.1 picks the key by the packet header; before it there was one key.
            MethodInfo encrypt = HarmonyLib.AccessTools.GetDeclaredMethods(typeof(Encryptor)).Find(m => m.Name == "Encrypt");
            byte[] plain = Serializer.ConvertObjectToBytes<object>(packet);
            byte[] body = (byte[])encrypt.Invoke(null, encrypt.GetParameters().Length == 1 ? new object[] { plain } : new object[] { plain, header });
            NetworkStream stream = client.GetStream();
            stream.WriteByte((byte)header);
            stream.Write(BitConverter.GetBytes(body.Length), 0, 4);
            stream.Write(body, 0, body.Length);
        }

        private static void SkipFrame(TcpClient client)
        {
            NetworkStream stream = client.GetStream();
            byte[] head = new byte[5];
            FillFrom(stream, head);
            FillFrom(stream, new byte[BitConverter.ToInt32(head, 1)]);
        }

        private static void FillFrom(Stream stream, byte[] into)
        {
            for (int got = 0; got < into.Length;)
            {
                int n = stream.Read(into, got, into.Length - got);
                if (n == 0) throw new EndOfStreamException();
                got += n;
            }
        }

        private static bool PumpUntil(Func<bool> done, int milliseconds)
        {
            MethodInfo drain = AccessTools.Method(typeof(MainThreadManager), "ExecuteAllQueue");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds)
            {
                drain.Invoke(MainThreadManager.Instance, null);
                if (done()) return true;
                Thread.Sleep(5);
            }
            return done();
        }

        private static Verse.Dialog_MessageBox BrowserError()
            => Verse.Find.WindowStack.WindowOfType<Verse.Dialog_MessageBox>();

        private static bool WaitOpen => Verse.Find.WindowStack.IsOpen<DLG_Wait>();

        private static void CloseBrowserWindows()
        {
            foreach (Verse.Window w in new List<Verse.Window>(Verse.Find.WindowStack.Windows))
                if (w is DLG_Wait || w is DLG_Message || w is DLG_ServerBrowser || w is Verse.Dialog_MessageBox) w.Close(false);
        }

        // RWT's network thread queues every packet; a job holding the main thread (a save) must not stop it.
        private static void RwtJobQueue(List<(string, bool, string)> r)
        {
            const string free = "rwt job queue: another thread can queue while a job runs, so a long save keeps the connection alive";
            if (MainThreadManager.Instance == null) { r.Add(KmhSelfTestResult.Skipped(free, "needs the running game")); return; }
            r.Add(("rwt job queue: the patch is on this RWT's queue", Patch_RwtMainThreadQueue.Applied, "see the RWT job queue line in the log"));
            if (!Patch_RwtMainThreadQueue.Applied) return;
            MainThreadManager rwt = MainThreadManager.Instance;
            bool queuedMeanwhile = false;
            rwt.Enqueue(() =>
            {
                var other = new Thread(() => rwt.Enqueue(() => { })) { IsBackground = true };
                other.Start();
                queuedMeanwhile = other.Join(2000);
            });
            Patch_RwtMainThreadQueue.Target.Invoke(rwt, null);
            r.Add((free, queuedMeanwhile, $"queued while the job ran: {queuedMeanwhile}"));

            var order = new List<string>();
            rwt.Enqueue(() => { order.Add("a"); rwt.Enqueue(() => order.Add("c")); });
            rwt.Enqueue(() => order.Add("b"));
            Patch_RwtMainThreadQueue.Target.Invoke(rwt, null);
            string first = string.Join("", order);
            Patch_RwtMainThreadQueue.Target.Invoke(rwt, null);
            r.Add(("rwt job queue: jobs run in RWT's order, one pass takes only what was queued when it began",
                   first == "ab" && string.Join("", order) == "abc", $"first pass {first}, then {string.Join("", order)}"));
        }

        // The real ServerBrowserManager, WAIT and window stack; only the master is a loopback mock.
        private static void RwtBrowser(List<(string, bool, string)> r)
        {
            const string wired = "rwt browser: the guard is hooked into this RWT's browser flow";
            if (MainThreadManager.Instance == null || Verse.Find.WindowStack == null) { r.Add(KmhSelfTestResult.Skipped(wired, "needs the running game")); return; }
            // It swaps RWT's endpoint and closes dialogs, which would disturb a live session.
            if (Verse.Current.ProgramState != Verse.ProgramState.Entry) { r.Add(KmhSelfTestResult.Skipped(wired, "a game is loaded; run from the main menu")); return; }
            Type manager = typeof(MainThreadManager).Assembly.GetType("RTClient.Managers.ServerBrowserManager");
            if (manager == null || AccessTools.Method(manager, "TryConnect") == null) { r.Add(KmhSelfTestResult.Skipped(wired, "this RWT has no such browser flow")); return; }
            r.Add((wired, Patch_RwtBrowserGuard.Applied, "see the RWT browser guard line in the log"));
            if (!Patch_RwtBrowserGuard.Applied) return;

            MethodInfo tryConnect = Patch_RwtBrowserGuard.TryConnectMethod;
            object listing = Enum.ToObject(tryConnect.GetParameters()[0].ParameterType, 0);
            void Open() => tryConnect.Invoke(null, new[] { listing });

            void Accept(TcpClient c)
            {
                SkipFrame(c);
                SendFrame(c, PacketHeader.Handshake, new PKT_Handshake { CurrentMode = PKT_Handshake.StepMode.Accept });
            }
            void LikeMaster(TcpClient c)
            {
                Thread.Sleep(60);
                c.Client.Shutdown(SocketShutdown.Send);
                Thread.Sleep(10);
                c.LingerState = new LingerOption(true, 0);
                c.Close();
            }
            void AfterRequest(TcpClient c) { Accept(c); SkipFrame(c); c.Close(); }
            void Valid(TcpClient c)
            {
                Accept(c);
                SkipFrame(c);
                SendFrame(c, PacketHeader.ServerBrowserListing, new PKT_ServerInformation { TotalServerCount = 0 });
                c.Close();
            }
            void Deny(TcpClient c)
            {
                SkipFrame(c);
                SkipFrame(c);
                SendFrame(c, PacketHeader.Handshake, new PKT_Handshake { CurrentMode = PKT_Handshake.StepMode.Deny });
                SendFrame(c, PacketHeader.Disconnect, new PKT_Disconnect());
                c.Close();
            }
            void Garbage(TcpClient c)
            {
                SkipFrame(c);
                var noise = new byte[64];
                new Random(7).NextBytes(noise);
                NetworkStream stream = c.GetStream();
                stream.WriteByte((byte)PacketHeader.Handshake);
                stream.Write(BitConverter.GetBytes(noise.Length), 0, 4);
                stream.Write(noise, 0, noise.Length);
            }
            void Failing(string name, Action<TcpClient> script, RwtBrowserOutcome expected)
            {
                using (new BrowserMock(script))
                {
                    Open();
                    bool waited = WaitOpen;
                    bool told = PumpUntil(() => BrowserError() != null, 4000);
                    RwtBrowserOutcome got = RwtBrowserGuard.Current.Outcome;
                    bool says = BrowserError()?.text.ToString() == Patch_RwtBrowserGuard.FailureText(expected);
                    // Told only from RWT's disconnect callback, so the link is down; clearing its endpoint is RWT's (26.10.15.1 never does).
                    r.Add(($"rwt browser: {name}: WAIT closes and the player is told why",
                           waited && told && !WaitOpen && got == expected && says,
                           $"waited={waited} told={told} wait={WaitOpen} outcome={got} says={says}"));
                    CloseBrowserWindows();
                }
            }

            string ip = Network.MultipurposeIP;
            int port = Network.BrowserClientPort;
            double seconds = RwtBrowserGuard.AnswerSeconds;
            try
            {
                Network.MultipurposeIP = "127.0.0.1";
                RwtBrowserGuard.AnswerSeconds = 1.0;

                Failing("a close like the live master's", LikeMaster, RwtBrowserOutcome.Closed);
                Failing("a close after the request", AfterRequest, RwtBrowserOutcome.Closed);
                Failing("a connection that never answers", _ => { }, RwtBrowserOutcome.TimedOut);
                Failing("an unreadable reply", Garbage, RwtBrowserOutcome.Unreadable);

                using (new BrowserMock(Valid))
                {
                    Open();
                    bool opened = PumpUntil(() => Verse.Find.WindowStack.IsOpen<DLG_ServerBrowser>(), 4000);
                    r.Add(("rwt browser: a good reply opens the browser, closes WAIT and raises no error",
                           opened && !WaitOpen && BrowserError() == null && RwtBrowserGuard.Current.Outcome == RwtBrowserOutcome.Answered,
                           $"opened={opened} wait={WaitOpen} outcome={RwtBrowserGuard.Current.Outcome}"));
                    CloseBrowserWindows();
                }

                using (new BrowserMock(Deny))
                {
                    Open();
                    bool shown = PumpUntil(() => Verse.Find.WindowStack.IsOpen<DLG_Message>() && !WaitOpen, 4000);
                    r.Add(("rwt browser: a denied handshake leaves RWT's own message and no second dialog",
                           shown && BrowserError() == null && RwtBrowserGuard.Current.Outcome == RwtBrowserOutcome.Denied,
                           $"shown={shown} wait={WaitOpen} outcome={RwtBrowserGuard.Current.Outcome}"));
                    CloseBrowserWindows();
                }

                // A 1 s timeout could close this WAIT before a slow frame counts it.
                RwtBrowserGuard.AnswerSeconds = 30.0;
                using (var mock = new BrowserMock(_ => { }))
                {
                    Open();
                    RwtBrowserAttempt attempt = RwtBrowserGuard.Current;
                    Open();
                    Open();
                    bool bound = PumpUntil(() => attempt.Rules != null && mock.Accepted > 0, 2000);
                    int waits = 0;
                    foreach (Verse.Window w in Verse.Find.WindowStack.Windows) if (w is DLG_Wait) waits++;
                    r.Add(("rwt browser: repeats while one runs add no second WAIT or connection",
                           bound && waits == 1 && mock.Accepted == 1 && RwtBrowserGuard.Current == attempt, $"waits={waits} connections={mock.Accepted}"));

                    Patch_RwtBrowserGuard.Cancel(attempt);
                    bool hungUp = PumpUntil(() => mock.HungUp > 0, 2000);
                    r.Add(("rwt browser: Cancel closes WAIT and the socket with no error",
                           hungUp && !WaitOpen && BrowserError() == null && attempt.Outcome == RwtBrowserOutcome.Cancelled, $"hungUp={hungUp} wait={WaitOpen} outcome={attempt.Outcome}"));
                    CloseBrowserWindows();
                }

                using (new BrowserMock(LikeMaster))
                {
                    Open();
                    PumpUntil(() => BrowserError() != null, 4000);
                    using (new BrowserMock(Valid))
                    {
                        Verse.Dialog_MessageBox error = BrowserError();
                        error?.buttonAAction?.Invoke();
                        error?.Close(false);
                        bool recovered = PumpUntil(() => Verse.Find.WindowStack.IsOpen<DLG_ServerBrowser>(), 4000);
                        r.Add(("rwt browser: Try again works after a failure", error != null && recovered && !WaitOpen, $"error={error != null} recovered={recovered} wait={WaitOpen}"));
                    }
                    CloseBrowserWindows();
                }
            }
            finally
            {
                Network.MultipurposeIP = ip;
                Network.BrowserClientPort = port;
                RwtBrowserGuard.AnswerSeconds = seconds;
                CloseBrowserWindows();
            }
        }
#endif
    }
}
