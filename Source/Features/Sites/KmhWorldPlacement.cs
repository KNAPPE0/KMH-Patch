using RimWorld.Planet;

namespace KMHPatch.Features.Sites
{
    // Site and Guild Hall records keep a bare tile number the server reads as a surface tile, so another layer's tile would land elsewhere.
    internal static class KmhWorldPlacement
    {
        internal static int TileId(PlanetTile t, out string offSurface)
        {
            offSurface = null;
            if (!t.Valid) return -1;
            if (KMHPatch.Patches.Patch_RwtWorldSweep.OnSurface(t)) return t.tileId;
            offSurface = UI.KmhText.Get("KMH_Place_OffSurface", "it is not on the planet's surface");
            return -1;
        }
    }
}
