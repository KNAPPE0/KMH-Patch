using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace KMHPatch.Patches
{
    // RWT shows other players' quest sites on this world as copies; vanilla rules that count every site treat them as the player's own.
    internal static class RwtSyncedSites
    {
        internal static bool InRwtSession()
        {
            try { return SessionHandler.CurrentNetworkState == ClientNetworkState.Connected; }
            catch { return false; }
        }

        // The player's own quest tags its site; RWT builds its copies with SiteMaker and no quest tags.
        internal static bool IsOwn(Site site) => site != null && !site.questTags.NullOrEmpty();

        internal static bool IsAncientComplex(WorldObject wo)
            => wo is Site site && site.parts != null && site.parts.Any(p => p.def == SitePartDefOf.AncientComplex);

        internal static bool IsWorkSite(Site site) => site?.MainSitePartDef?.tags != null && site.MainSitePartDef.tags.Contains("WorkSite");

        // Vanilla's check, counting only the player's own complexes.
        internal static AcceptanceReport AncientComplexAllowed(IEnumerable<WorldObject> objects, IEnumerable<Quest> quests, Func<bool> canRun)
        {
            if (objects.Any(o => IsAncientComplex(o) && IsOwn((Site)o)))
                return "RitualAttachedOutcomeCantApply_AncientComplexIsPresent".Translate();
            if (quests.Any(q => q.root == QuestScriptDefOf.AncientComplex_Mission && !q.Historical))
                return "RitualAttachedOutcomeCantApply_AncientComplexIsPresent".Translate();
            if (!canRun()) return "RitualAttachedOutcomeCantApply_NotAvailableRightNow".Translate();
            return true;
        }

        private static SimpleCurve _campCurve;
        private static bool _campCurveRead;

        internal static float WorkSiteScale(int all, int own)
        {
            if (!_campCurveRead)
            {
                _campCurveRead = true;
                _campCurve = AccessTools.Field(typeof(QuestNode_Root_WorkSite), "ExistingCampsAppearanceFrequencyMultiplier")?.GetValue(null) as SimpleCurve;
            }
            if (_campCurve == null || own == all) return 1f;
            float a = _campCurve.Evaluate(all);
            return a > 0f ? _campCurve.Evaluate(own) / a : 1f;
        }
    }

    [HarmonyPatch(typeof(RitualAttachableOutcomeEffectWorker_DiscoverAncientComplex), nameof(RitualAttachableOutcomeEffectWorker_DiscoverAncientComplex.CanApplyNow))]
    internal static class Patch_DiscoverAncientComplex_OwnSites
    {
        // Vanilla allows one complex in the whole world, so another player's complex blocked every other player's ritual.
        [HarmonyPrefix]
        private static bool Prefix(Map map, ref AcceptanceReport __result)
        {
            if (!UsesOwnRule(RwtSyncedSites.InRwtSession(), Find.WorldObjects.AllWorldObjects)) return true;
            __result = RwtSyncedSites.AncientComplexAllowed(Find.WorldObjects.AllWorldObjects, Find.QuestManager.QuestsListForReading,
                () => QuestScriptDefOf.OpportunitySite_AncientComplex.CanRun(StorytellerUtility.DefaultThreatPointsNow(map), map));
            return false;
        }

        internal static bool UsesOwnRule(bool inRwtSession, IEnumerable<WorldObject> objects)
            => inRwtSession && objects.Any(o => RwtSyncedSites.IsAncientComplex(o) && !RwtSyncedSites.IsOwn((Site)o));
    }

    [HarmonyPatch(typeof(QuestNode_Root_WorkSite), nameof(QuestNode_Root_WorkSite.AppearanceFrequency))]
    internal static class Patch_WorkSiteFrequency_OwnSites
    {
        // Vanilla makes work-site quests rarer as work sites pile up in the world; other players' copies counted too.
        [HarmonyPostfix]
        private static void Postfix(ref float __result)
        {
            if (__result <= 0f || !RwtSyncedSites.InRwtSession()) return;
            int all = 0, own = 0;
            foreach (Site site in Find.WorldObjects.Sites)
            {
                if (!RwtSyncedSites.IsWorkSite(site)) continue;
                all++;
                if (RwtSyncedSites.IsOwn(site)) own++;
            }
            __result *= RwtSyncedSites.WorkSiteScale(all, own);
        }
    }

    // RWT records each new quest site and every other player gets a lootable copy of it, rebuilt at each of their logins.
    // A quest site stays on its own world. Its removal is reported only where the server listed a site at login, which
    // clears records made before this: a v1.4.0 or stock RWT server disconnects a player removing a site it never had.
    internal static class Patch_RwtPrivateQuestSites
    {
        internal static bool Applied { get; private set; }
        internal static int KeptPrivate { get; private set; }
        internal static int RemovalsKept { get; private set; }

        public static void TryApply(Harmony harmony)
        {
            try
            {
                string ns = RwtCompat.ClientNsRoot;
                Type add = RwtCompat.ResolveType(ns, "Patch_WorldObjectsHolder_Add", ns + ".Patches.Patch_WorldObjectsHolder_Add");
                System.Reflection.MethodInfo post = add == null ? null : AccessTools.Method(add, "DoPost");
                if (post == null || post.GetParameters().Length != 1 || post.GetParameters()[0].ParameterType != typeof(WorldObject))
                {
                    Diagnostics.KmhLog.Info("Quest sites: this RWT build reports no new world objects - nothing to keep private.");
                    return;
                }
                Type remove = RwtCompat.ResolveType(ns, "Patch_WorldObjectsHolder_Remove", ns + ".Patches.Patch_WorldObjectsHolder_Remove");
                System.Reflection.MethodInfo removed = remove == null ? null : AccessTools.Method(remove, "DoPost");
                if (removed == null || removed.GetParameters().Length != 1 || removed.GetParameters()[0].ParameterType != typeof(WorldObject))
                {
                    Diagnostics.KmhLog.Info("Quest sites: this RWT build reports no removed world objects - new quest sites stay as RWT sends them.");
                    return;
                }
                harmony.Patch(post, prefix: new HarmonyMethod(typeof(Patch_RwtPrivateQuestSites).GetMethod(nameof(KeepPrivate), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)));
                harmony.Patch(removed, prefix: new HarmonyMethod(typeof(Patch_RwtPrivateQuestSites).GetMethod(nameof(ReportRemoval), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)));
                Applied = true;
                Diagnostics.KmhLog.Info("Quest sites: your new quest sites are not sent to the server, so no other player gets a copy to loot; a finished one is reported only if the server has it.");
            }
            catch (Exception ex) { Diagnostics.KmhLog.Warn($"Quest sites setup threw: {ex.Message}"); }
        }

        private static bool KeepPrivate(WorldObject __0)
        {
            if (!IsPrivate(__0)) return true;
            KeptPrivate++;
            return false;
        }

        private static bool ReportRemoval(WorldObject __0)
        {
            if (ReportsRemoval(__0, IsPrivate(__0) ? ServerSiteTiles() : null)) return true;
            RemovalsKept++;
            return false;
        }

        internal static bool IsPrivate(WorldObject o) => o is Site site && RwtSyncedSites.IsOwn(site);

        // Unreadable records report nothing: an old record left behind costs less than a disconnect.
        internal static bool ReportsRemoval(WorldObject o, ICollection<int> serverSiteTiles)
            => !IsPrivate(o) || (serverSiteTiles != null && serverSiteTiles.Contains(o.Tile.tileId));

        internal static HashSet<int> ServerSiteTiles()
        {
            List<(int Tile, int Type, string Faction)> records = Patch_RwtWorldSweep.ServerRecords();
            return records == null ? null : new HashSet<int>(records.Where(r => r.Type == 1).Select(r => r.Tile));
        }
    }
}
