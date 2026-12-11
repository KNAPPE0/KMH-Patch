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
    // RWT applies another player's removal to the first object on that tile, whatever it is: a quest site, a caravan, a map in use.
    internal static class Patch_RwtRelayedRemovals
    {
        private static MethodInfo _setBypass, _generating, _rtSettlementAt;
        internal static bool Applied { get; private set; }
        internal static int Redirected { get; private set; }

        public static void TryApply(Harmony harmony)
        {
            try
            {
                string ns = RwtCompat.ClientNsRoot;
                Type wo = RwtCompat.ResolveType(ns, "PM_WorldObject", ns + ".PacketManagers.PM_WorldObject");
                Type settlements = RwtCompat.ResolveType(ns, "PM_Settlements", ns + ".PacketManagers.PM_Settlements");
                Type finder = RwtCompat.ResolveType(ns, "Finder", ns + ".Misc.Finder");
                Type session = RwtCompat.ResolveType(ns, "SessionManager", ns + ".Managers.SessionManager", ns + ".Values.SessionManager");
                MethodInfo removeWo = wo == null ? null : AccessTools.Method(wo, "RemoveWorldObject");
                MethodInfo removeSettlement = settlements == null ? null : AccessTools.Method(settlements, "RemoveSingleSettlement");
                _setBypass = wo == null ? null : AccessTools.Method(wo, "SetBypass", new[] { typeof(bool) });
                _generating = session == null ? null : AccessTools.PropertyGetter(session, "IsGeneratingFreshWorld");
                _rtSettlementAt = finder == null ? null : AccessTools.Method(finder, "GetRTSettlementFromTile");
                int hooked = 0;
                if (removeWo != null && removeWo.GetParameters().Length == 1 && _setBypass != null)
                {
                    harmony.Patch(removeWo, prefix: new HarmonyMethod(typeof(Patch_RwtRelayedRemovals).GetMethod(nameof(RemoveCopyOnly), BindingFlags.NonPublic | BindingFlags.Static)));
                    hooked++;
                }
                if (removeSettlement != null && removeSettlement.GetParameters().Length == 1 && _rtSettlementAt != null)
                {
                    harmony.Patch(removeSettlement, prefix: new HarmonyMethod(typeof(Patch_RwtRelayedRemovals).GetMethod(nameof(KeepMappedSettlement), BindingFlags.NonPublic | BindingFlags.Static)));
                    hooked++;
                }
                Applied = hooked == 2;
                KmhLog.Info(hooked == 0 ? "Relayed removals: this RWT build has neither removal handler - nothing to guard."
                    : $"Relayed removals: another player's removal now takes only RWT's own copy, never a quest site, caravan or open map ({hooked} of 2 handlers).");
            }
            catch (Exception ex) { KmhLog.Warn($"Relayed removals setup threw: {ex.Message}"); }
        }

        private static bool RemoveCopyOnly(object __0)
        {
            try
            {
                if (__0 == null || Find.WorldObjects == null || (_generating != null && (bool)_generating.Invoke(null, null))) return true;
                int tile = Convert.ToInt32(Read(__0, "Tile"));
                int type = Convert.ToInt32(Read(__0, "Type"));
                List<WorldObject> all = Find.WorldObjects.AllWorldObjects;
                WorldObject rwtPick = all.FirstOrDefault(o => o != null && o.Tile.tileId == tile && Patch_RwtWorldSweep.OnSurface(o.Tile));
                WorldObject copy = PickCopy(all, tile, type, Read(__0, "FactionDefName") as string);
                if (copy == rwtPick) return true;
                _setBypass.Invoke(null, new object[] { true });
                try { if (copy != null) Find.WorldObjects.Remove(copy); }
                finally { _setBypass.Invoke(null, new object[] { false }); }
                Redirected++;
                KmhLog.Info(copy == null
                    ? $"Relayed removals: another player removed the record at tile {tile}; nothing here is RWT's copy of it, so {rwtPick?.def?.defName} stays."
                    : $"Relayed removals: another player removed the record at tile {tile}; took RWT's copy ({copy.def?.defName}) and left {rwtPick?.def?.defName}.");
                return false;
            }
            catch (Exception ex)
            {
                KmhLog.Warn($"Relayed removals: world object check threw ({ex.GetType().Name}: {ex.Message}) - RWT handles it.");
                return true;
            }
        }

        // RWT's copy of a record: on that surface tile, of the record's kind, not the player's, no quest, no open map.
        internal static WorldObject PickCopy(IEnumerable<WorldObject> all, int tile, int type, string factionDef)
        {
            WorldObjectDef def = type == 0 ? WorldObjectDefOf.Settlement : type == 1 ? WorldObjectDefOf.Site : null;
            if (def == null) return null;
            List<WorldObject> fits = all.Where(o => o != null && o.Tile.tileId == tile && Patch_RwtWorldSweep.OnSurface(o.Tile) && o.def == def
                                                 && !(o.Faction?.IsPlayer ?? false) && o.questTags.NullOrEmpty() && !(o is MapParent mp && mp.HasMap)).ToList();
            return fits.FirstOrDefault(o => factionDef != null && o.Faction?.def?.defName == factionDef) ?? (fits.Count == 1 ? fits[0] : null);
        }

        // The owner left or flew off while this player raids or visits that colony: the map stays until they leave it.
        private static bool KeepMappedSettlement(object __0)
        {
            try
            {
                if (__0 == null) return true;
                int tile = Convert.ToInt32(Read(__0, "Tile"));
                if (!(_rtSettlementAt.Invoke(null, new object[] { tile }) is MapParent s) || !s.HasMap) return true;
                Redirected++;
                KmhLog.Info($"Relayed removals: the colony at tile {tile} was removed by its owner while a map of yours is open there - kept until you leave it.");
                return false;
            }
            catch (Exception ex)
            {
                KmhLog.Warn($"Relayed removals: settlement check threw ({ex.GetType().Name}: {ex.Message}) - RWT handles it.");
                return true;
            }
        }

        private static object Read(object o, string name)
        {
            Type t = o.GetType();
            PropertyInfo p = AccessTools.Property(t, name);
            if (p != null) return p.GetValue(o);
            return AccessTools.Field(t, name)?.GetValue(o);
        }
    }
}
