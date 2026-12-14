using System.Text;
using HarmonyLib;
using RimWorld.Planet;
using Verse;

namespace KMHPatch.Features.Sites
{
    // Another player's quest site holds its tile: no settling, no gravship or pod landing to found a colony, and no new
    // quest site of this game's own lands on it. Vanilla's tile finder asks this for every candidate tile.
    [HarmonyPatch(typeof(TileFinder), nameof(TileFinder.IsValidTileForNewSettlement))]
    internal static class Patch_TileFinder_QuestSiteTiles
    {
        [HarmonyPostfix]
        internal static void Postfix(PlanetTile __0, StringBuilder __1, ref bool __result)
        {
            if (!__result || !KmhQuestSites.Reserved(__0)) return;
            __result = false;
            __1?.Append("TileOccupied".Translate());
        }
    }
}
