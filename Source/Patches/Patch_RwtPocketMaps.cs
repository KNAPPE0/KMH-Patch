using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KMHPatch.Diagnostics;
using RimWorld.Planet;
using Verse;

namespace KMHPatch.Patches
{
    // RWT's quit drops every map that is not a home with DeinitAndRemoveMap, pocket maps too, which leaves their world entry
    // with no map; when their source map goes later (gravship takeoff, abandon) RimWorld throws on that entry halfway through.
    internal static class Patch_RwtPocketMaps
    {
        internal static bool Applied { get; private set; }
        internal static int KeptAtQuit { get; private set; }
        internal static int EntriesDropped { get; private set; }
        internal static int OrphansCleared { get; private set; }

        public static void TryApply(Harmony harmony)
        {
            try
            {
                MethodInfo deinit = AccessTools.Method(typeof(Game), nameof(Game.DeinitAndRemoveMap));
                MethodInfo finalize = AccessTools.Method(typeof(Game), nameof(Game.FinalizeInit));
                if (deinit == null || finalize == null)
                {
                    KmhLog.Info("Pocket maps: this RimWorld has no map removal to guard.");
                    return;
                }
                harmony.Patch(deinit, prefix: Hm(nameof(DropEntry)));
                harmony.Patch(finalize, postfix: Hm(nameof(AfterLoad)));
                string ns = RwtCompat.ClientNsRoot;
                Type manager = RwtCompat.ResolveType(ns, "RimworldManager", ns + ".Managers.RimworldManager");
                MethodInfo foreign = manager == null ? null : AccessTools.Method(manager, "GetLoadedForeignMaps");
                bool quit = foreign != null && foreign.ReturnType == typeof(Map[]);
                if (quit) harmony.Patch(foreign, postfix: Hm(nameof(KeepOwnPocketMaps)));
                Applied = true;
                KmhLog.Info("Pocket maps: a removed pocket map takes its world entry with it, and entries left without a map are cleared at load"
                            + (quit ? "; RWT's quit keeps the pocket maps of your own colonies." : "."));
            }
            catch (Exception ex) { KmhLog.Warn($"Pocket maps setup threw: {ex.Message}"); }
        }

        private static HarmonyMethod Hm(string name) => new HarmonyMethod(typeof(Patch_RwtPocketMaps).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));

        // What PocketMapUtility.DestroyPocketMap does first; RWT's quit and other callers skip it.
        private static void DropEntry(Map __0)
        {
            Map map = __0;
            try
            {
                if (map?.Parent is PocketMapParent entry && Find.World?.pocketMaps != null && Find.World.pocketMaps.Remove(entry))
                {
                    EntriesDropped++;
                    KmhLog.Info($"Pocket maps: {map.generatorDef?.defName ?? "a pocket map"} was removed without its world entry - removed that too.");
                }
            }
            catch (Exception ex) { KmhLog.Warn($"Pocket maps: removing the entry threw: {ex.Message}"); }
        }

        // RWT keeps them in every autosave already; only its quit dropped them, with whatever and whoever was inside.
        private static void KeepOwnPocketMaps(ref Map[] __result)
        {
            try
            {
                if (__result == null || __result.Length == 0) return;
                Map[] kept = __result.Where(OwnPocketMap).ToArray();
                if (kept.Length == 0) return;
                __result = __result.Except(kept).ToArray();
                KeptAtQuit += kept.Length;
                KmhLog.Info($"Pocket maps: kept {string.Join(", ", kept.Select(m => m.generatorDef?.defName ?? "a pocket map"))} through RWT's quit - it belongs to your colony.");
            }
            catch (Exception ex) { KmhLog.Warn($"Pocket maps: checking RWT's quit list threw: {ex.Message}"); }
        }

        // A pocket map whose chain of source maps ends at one of the player's homes.
        internal static bool OwnPocketMap(Map map)
        {
            var seen = new HashSet<Map>();
            Map at = map;
            while (at?.Parent is PocketMapParent entry && seen.Add(at)) at = entry.sourceMap;
            return at != null && at != map && at.IsPlayerHome;
        }

        private static void AfterLoad()
        {
            try { ClearOrphans(Find.World?.pocketMaps); }
            catch (Exception ex) { KmhLog.Warn($"Pocket maps: clearing entries without a map threw: {ex.Message}"); }
        }

        // An entry with no map can never be entered again and only breaks the removal of its source map.
        internal static List<PocketMapParent> ClearOrphans(List<PocketMapParent> entries)
        {
            var cleared = new List<PocketMapParent>();
            if (entries == null) return cleared;
            foreach (PocketMapParent e in entries.ToList())
            {
                if (e == null || e.Map != null) continue;
                entries.Remove(e);
                cleared.Add(e);
            }
            if (cleared.Count == 0) return cleared;
            OrphansCleared += cleared.Count;
            KmhLog.Info($"Pocket maps: cleared {cleared.Count} pocket map entr{(cleared.Count == 1 ? "y" : "ies")} left without a map by an earlier RWT quit"
                        + " - their source map can now be left or abandoned safely.");
            return cleared;
        }
    }
}
