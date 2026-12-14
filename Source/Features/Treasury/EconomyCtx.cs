using System.Collections.Generic;
using System.Linq;
using KMHPatch.UI;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace KMHPatch.Features.Treasury
{
    // Game state the standalone server can't see; every probe fails open rather than locking the player out.
    internal static class EconomyCtx
    {
        public static void AddContext(Dictionary<string, object> data)
        {
            if (data == null) return;
            data["ctx_known"]              = true;
            data["ctx_has_colony"]         = HasColony();
            data["ctx_has_caravan"]        = CaravanReader.GetSelectedCaravan() != null;
            data["ctx_in_raid"]            = InRaid();
            data["ctx_hostile_event"]      = HostileEvent();
            data["ctx_near_guild_hall"]    = NearGuildHall();
            data["ctx_caravan_near_hall"]  = CaravanNearGuildHall();
            // No site grants treasury access yet, but TreasurySiteRequired must see the field, not infer from absence.
            data["ctx_near_treasury_site"] = false;
        }

        public static Dictionary<string, object> With(Dictionary<string, object> fields)
        {
            Dictionary<string, object> d = fields ?? new Dictionary<string, object>();
            AddContext(d);
            return d;
        }

        private static bool HasColony()
        {
            try { return Find.AnyPlayerHomeMap != null; } catch { return false; }
        }

        // A Guild Hall's tile: the selected caravan's, else a home on the surface; off the surface there is none and offSurface says why.
        public static int CurrentTile(out string offSurface)
        {
            offSurface = null;
            try
            {
                Caravan car = CaravanReader.GetSelectedCaravan();
                if (car != null) return HallTile(car.Tile, PlanetTile.Invalid, null, out offSurface);
                return HallTile(PlanetTile.Invalid, Find.AnyPlayerHomeMap?.Tile ?? PlanetTile.Invalid,
                                Find.Maps?.Where(m => m != null && m.IsPlayerHome).Select(m => m.Tile), out offSurface);
            }
            catch { return -1; }
        }

        internal static int HallTile(PlanetTile caravan, PlanetTile home, IEnumerable<PlanetTile> homes, out string offSurface)
        {
            if (caravan.Valid) return Sites.KmhWorldPlacement.TileId(caravan, out offSurface);
            int at = Sites.KmhWorldPlacement.TileId(home, out offSurface);
            if (at >= 0 || homes == null) return at;
            foreach (PlanetTile t in homes)
            {
                int other = Sites.KmhWorldPlacement.TileId(t, out _);
                if (other >= 0) { offSurface = null; return other; }
            }
            return -1;
        }

        // True when the guild has no hall: nothing to be near isn't a restriction, so hall-less guilds keep working.
        private static bool NearGuildHall()
        {
            try
            {
                Features.Guilds.Dto.GuildHallDto hall = Features.Guilds.GuildCache.Guild?.Hall;
                if (hall == null || !hall.HasHall || hall.Tile < 0) return true;
                RimWorld.Planet.WorldGrid grid = Find.WorldGrid;
                if (grid == null) return true;
                int radius = System.Math.Max(0, hall.RadiusTiles);

                RimWorld.Planet.Caravan car = CaravanReader.GetSelectedCaravan();
                if (car != null && Within(grid, car.Tile.tileId, hall.Tile, radius)) return true;

                System.Collections.Generic.List<Map> maps = Find.Maps;
                if (maps != null)
                    foreach (Map m in maps)
                        if (m != null && m.IsPlayerHome && Within(grid, m.Tile.tileId, hall.Tile, radius)) return true;
                return false;
            }
            catch { return true; }
        }

        // Caravan only: NearGuildHall also counts a colony, which would pass with the caravan a world away.
        private static bool CaravanNearGuildHall()
        {
            try
            {
                Features.Guilds.Dto.GuildHallDto hall = Features.Guilds.GuildCache.Guild?.Hall;
                if (hall == null || !hall.HasHall || hall.Tile < 0) return true;
                RimWorld.Planet.WorldGrid grid = Find.WorldGrid;
                if (grid == null) return true;
                RimWorld.Planet.Caravan car = CaravanReader.GetSelectedCaravan();
                return car != null && Within(grid, car.Tile.tileId, hall.Tile, System.Math.Max(0, hall.RadiusTiles));
            }
            catch { return true; }
        }

        private static bool Within(RimWorld.Planet.WorldGrid grid, int a, int b, int radius)
        {
            if (a < 0 || b < 0) return false;
            if (a == b) return true;
            try { return grid.ApproxDistanceInTiles(a, b) <= radius; } catch { return false; }
        }

        private static bool InRaid()
        {
            try
            {
                List<Map> maps = Find.Maps;
                if (maps == null) return false;
                foreach (Map m in maps)
                    if (m != null && m.IsPlayerHome && GenHostility.AnyHostileActiveThreatToPlayer(m)) return true;
            }
            catch { }
            return false;
        }

        // GameConditionDef has no "isBad" flag, so match by name; benign events (aurora, eclipse) stay off this list.
        private static readonly string[] AdverseConditionMarkers =
        {
            "toxic", "volcanic", "flashstorm", "heatwave", "coldsnap", "noxious", "deadlife", "smokecloud",
            "psychicdrone", "psychicsuppression", "darkness",
        };

        private static bool HostileEvent()
        {
            try
            {
                List<Map> maps = Find.Maps;
                if (maps == null) return false;
                foreach (Map m in maps)
                {
                    if (m == null || !m.IsPlayerHome || m.gameConditionManager == null) continue;
                    foreach (GameCondition c in m.gameConditionManager.ActiveConditions)
                    {
                        string d = c?.def?.defName?.ToLowerInvariant();
                        if (string.IsNullOrEmpty(d)) continue;
                        foreach (string k in AdverseConditionMarkers) if (d.Contains(k)) return true;
                    }
                }
            }
            catch { }
            return false;
        }
    }
}
