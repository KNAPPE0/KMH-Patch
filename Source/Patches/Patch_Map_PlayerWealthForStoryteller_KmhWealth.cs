using HarmonyLib;
using KMHPatch.Features.Wealth;
using Verse;

namespace KMHPatch.Patches
{
    // Storyteller path only: KMH-parked wealth cannot dodge raid points, and the Wealth tab keeps showing on-map value.
    [HarmonyPatch(typeof(Map), nameof(Map.PlayerWealthForStoryteller), MethodType.Getter)]
    internal static class Patch_Map_PlayerWealthForStoryteller_KmhWealth
    {
        // Only one home map carries it, or every quest site map draws colony-sized raids.
        [HarmonyPostfix]
        private static void Postfix(Map __instance, ref float __result)
        {
            try { if (__instance != null && __instance == Find.AnyPlayerHomeMap) __result += KmhWealthLedger.Total(); }
            catch { /* never let wealth injection break the storyteller's wealth read */ }
        }
    }
}
