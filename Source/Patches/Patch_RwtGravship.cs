using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KMHPatch.Diagnostics;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace KMHPatch.Patches
{
    // RWT sends tiles as bare numbers, so an orbit colony lands in the registry as the surface tile with that number.
    internal static class Patch_RwtGravship
    {
        private static MethodInfo _register;
        internal static bool Applied { get; private set; }
        internal static int Skipped { get; private set; }
        internal static int Saves { get; private set; }

        public static void TryApply(Harmony harmony)
        {
            try
            {
                string ns = RwtCompat.ClientNsRoot;
                Type settlements = RwtCompat.ResolveType(ns, "PM_Settlements", ns + ".PacketManagers.PM_Settlements");
                Type maps = RwtCompat.ResolveType(ns, "PM_Map", ns + ".PacketManagers.PM_Map");
                _register = settlements == null ? null : AccessTools.Method(settlements, "SendNewPlayerSettlement", new[] { typeof(int) });
                MethodInfo upload = maps == null ? null : AccessTools.Method(maps, "SendMapToServer", new[] { typeof(Map) });
                if (_register == null || upload == null)
                {
                    KmhLog.Info("Gravship sync: this RWT build has no settlement registry - nothing to guard.");
                    return;
                }
                harmony.Patch(_register, prefix: Hm(nameof(SurfaceOnlyRegister)));
                harmony.Patch(upload, prefix: Hm(nameof(SurfaceOnlyUpload)));
                MethodInfo abandon = AccessTools.Method(typeof(GravshipUtility), "AbandonMap");
                if (abandon != null) harmony.Patch(abandon, finalizer: Hm(nameof(KeepTakeoffGoing)));
                MethodInfo arriveNew = AccessTools.Method(typeof(GravshipUtility), "ArriveNewMap");
                MethodInfo arriveExisting = AccessTools.Method(typeof(GravshipUtility), "ArriveExistingMap");
                MethodInfo takeoffEnded = AccessTools.Method(typeof(WorldComponent_GravshipController), "TakeoffEnded");
                if (arriveNew != null) harmony.Patch(arriveNew, postfix: Hm(nameof(AfterLanding)));
                if (arriveExisting != null) harmony.Patch(arriveExisting, postfix: Hm(nameof(AfterLandingOnMap)));
                if (takeoffEnded != null) harmony.Patch(takeoffEnded, postfix: Hm(nameof(AfterTakeoff)));
                Applied = true;
                KmhLog.Info("Gravship sync: orbit colonies stay out of RWT's surface registry; takeoffs and landings are saved"
                            + (arriveExisting != null ? ", and a landing on a map of yours is registered." : "."));
            }
            catch (Exception ex) { KmhLog.Warn($"Gravship sync setup threw: {ex.Message}"); }
        }

        private static HarmonyMethod Hm(string name) => new HarmonyMethod(typeof(Patch_RwtGravship).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));

        // Only when this player's home with that number is off the surface and none on the surface has it.
        internal static bool OrbitOnly(int tile, IEnumerable<PlanetTile> homes)
        {
            bool orbit = false;
            foreach (PlanetTile h in homes)
            {
                if (!h.Valid || h.tileId != tile) continue;
                if (Patch_RwtWorldSweep.OnSurface(h)) return false;
                orbit = true;
            }
            return orbit;
        }

        private static bool SurfaceOnlyRegister(int __0)
        {
            try
            {
                if (Find.Maps == null || !OrbitOnly(__0, Find.Maps.Where(m => m != null && m.IsPlayerHome).Select(m => m.Tile))) return true;
                Skipped++;
                KmhLog.Info($"Gravship sync: your colony at tile {__0} is off the surface - not registered, as RWT would mark surface tile {__0} instead.");
                return false;
            }
            catch (Exception) { return true; }
        }

        private static bool SurfaceOnlyUpload(Map __0)
        {
            if (__0 == null || Patch_RwtWorldSweep.OnSurface(__0.Tile)) return true;
            Skipped++;
            return false;
        }

        // The takeoff leaves the old map before it puts the gravship in flight: a throw in between (RWT's own report with the
        // connection gone, or 1.7's null pocket map) leaves the colony with no map and no gravship.
        internal static int TakeoffsKept { get; private set; }
        internal static int TakeoffsFailed { get; private set; }
        private static readonly FieldInfo FlyingShip = AccessTools.Field(typeof(WorldComponent_GravshipController), "gravship");
        private static readonly FieldInfo LandingTile = AccessTools.Field(typeof(WorldComponent_GravshipController), "landingTile");

        private static Exception KeepTakeoffGoing(Exception __exception, Map __0)
        {
            if (__exception == null) return null;
            if (!KnownFault(__exception.GetType(), __exception.StackTrace, RwtCompat.ClientNsRoot) || !TakeoffCanGoOn(__0))
            {
                TakeoffsFailed++;
                KmhLog.Warn($"Gravship sync: leaving the old map threw {__exception.GetType().Name}: {__exception.Message} - not a fault Colony Nexus knows to be safe, so RimWorld handles it.");
                return __exception;
            }
            TakeoffsKept++;
            KmhLog.Warn($"Gravship sync: leaving the old map threw {__exception.GetType().Name}: {__exception.Message} after the map was gone - the gravship takes off anyway. {__exception.StackTrace}");
            return null;
        }

        // RWT's abandon report (it runs after the map is gone), or the null-map read in DeinitAndRemoveMap's own body.
        internal static bool KnownFault(Type type, string stack, string rwtNs)
        {
            if (string.IsNullOrEmpty(stack)) return false;
            string[] lines = stack.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (type == typeof(NullReferenceException) && lines.Length > 0 && lines[0].Contains("DeinitAndRemoveMap")) return true;
            return System.Text.RegularExpressions.Regex.IsMatch(stack, @"(^|[\s<(])" + System.Text.RegularExpressions.Regex.Escape(rwtNs) + @"\.");
        }

        // The old map is gone and the controller still holds a gravship with somewhere to go.
        internal static bool TakeoffCanGoOn(Map map)
        {
            try
            {
                if (map != null && Find.Maps != null && Find.Maps.Contains(map)) return false;
                WorldComponent_GravshipController controller = Find.World?.GetComponent<WorldComponent_GravshipController>();
                if (controller == null || FlyingShip == null || LandingTile == null) return false;
                return FlyingShip.GetValue(controller) != null && LandingTile.GetValue(controller) is PlanetTile landing && landing.Valid;
            }
            catch (Exception) { return false; }
        }

        private static void AfterLanding() => SaveSoon("gravship landed");

        private static void AfterTakeoff() => SaveSoon("gravship took off");

        // RWT registers only new maps; a landing on a map the player already holds would otherwise leave the colony unlisted.
        private static void AfterLandingOnMap(Gravship __0)
        {
            try
            {
                PlanetTile t = __0?.destinationTile ?? PlanetTile.Invalid;
                Map map = t.Valid ? Find.WorldObjects.MapParentAt(t)?.Map : null;
                if (map != null && map.IsPlayerHome && Patch_RwtWorldSweep.OnSurface(t) && RwtCompat.NetworkState == "Connected")
                    _register.Invoke(null, new object[] { t.tileId });
            }
            catch (Exception ex) { KmhLog.Warn($"Gravship sync: registering the landing threw: {ex.Message}"); }
            SaveSoon("gravship landed");
        }

        // Next frame and after any long event, so the save never runs inside a tick or the landing's map generation.
        private static void SaveSoon(string why)
        {
            KmhMainThread.Later(() => LongEventHandler.ExecuteWhenFinished(() =>
            {
                if (Features.Treasury.KmhSaveNow.SaveForWorldChange(why)) Saves++;
            }));
        }
    }
}
