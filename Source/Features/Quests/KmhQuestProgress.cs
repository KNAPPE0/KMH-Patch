using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace KMHPatch.Features.Quests
{
    // What a hunt or build quest has achieved since it was first seen; shared by player and server quests.
    internal static class KmhQuestProgress
    {
        // Exact, then case-insensitive: the server has no def database, so a "sandbags" typo still tracks.
        internal static ThingDef ResolveThingDef(string defName)
            => string.IsNullOrEmpty(defName) ? null
             : DefDatabase<ThingDef>.GetNamedSilentFail(defName)
               ?? DefDatabase<ThingDef>.AllDefsListForReading.Find(d => string.Equals(d.defName, defName, StringComparison.OrdinalIgnoreCase));

        // Own colonies only: a visited player's map shows their structures as Faction.OfPlayer too.
        internal static int CountStanding(ThingDef def)
        {
            int count = 0;
            List<Map> maps = Find.Maps;
            for (int i = 0; i < maps.Count; i++)
            {
                Map map = maps[i];
                if (map?.listerThings == null || !map.IsPlayerHome) continue;
                List<Thing> things = map.listerThings.ThingsOfDef(def);
                for (int j = 0; j < things.Count; j++)
                {
                    Thing t = things[j];
                    if (t != null && t.Spawned && t.Faction == Faction.OfPlayer) count++;
                }
            }
            return count;
        }

        // Counted from the figure at first sight, so kills or structures that came before the quest never count.
        internal static int Since(Dictionary<long, int> baselines, long id, int now)
        {
            if (!baselines.TryGetValue(id, out int baseline)) { baselines[id] = now; baseline = now; }
            return Math.Max(0, now - baseline);
        }

        internal static void Prune<T>(Dictionary<long, T> map, HashSet<long> keep)
        {
            if (map.Count == 0) return;
            List<long> drop = null;
            foreach (long id in map.Keys)
                if (!keep.Contains(id)) (drop ?? (drop = new List<long>())).Add(id);
            if (drop != null) foreach (long id in drop) map.Remove(id);
        }
    }
}
