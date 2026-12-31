using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace KMHPatch.UI
{
    // Vanilla API only, depending on no RWT helper, so this stays clean-room.
    internal static class CaravanReader
    {
        // Vanilla's selector rather than RWT session state, which can lag the player's latest selection. A player with no map
        // at all has only a caravan, so theirs is used without selecting it first.
        public static Caravan GetSelectedCaravan()
        {
            try
            {
                if (Current.Game?.World == null) return null;
                List<WorldObject> sel = Find.WorldSelector?.SelectedObjects;
                if (sel != null)
                {
                    for (int i = 0; i < sel.Count; i++)
                    {
                        if (sel[i] is Caravan c) return c;
                    }
                }
                if (Find.CurrentMap == null && Find.AnyPlayerHomeMap == null)
                    foreach (Caravan c in Find.WorldObjects.Caravans)
                        if (c != null && c.IsPlayerControlled) return c;
            }
            catch { /* fall through */ }
            return null;
        }

        public static Dictionary<string, int> ReadInventory(Caravan caravan)
        {
            Dictionary<string, int> result = new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
            if (caravan == null) return result;

            try
            {
                IEnumerable<Thing> items = CaravanInventoryUtility.AllInventoryItems(caravan);
                foreach (Thing t in items)
                {
                    if (t?.def == null) continue;
                    // composed key so different material/quality stacks never merge
                    string key = ItemKeys.KeyFor(t);
                    if (!result.TryGetValue(key, out int cur)) cur = 0;
                    result[key] = cur + t.stackCount;
                }
            }
            catch
            {
                // An empty picker beats a dialog that throws on open from an odd container.
            }
            return result;
        }
    }
}
