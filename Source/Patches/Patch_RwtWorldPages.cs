using System;
using System.Collections;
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
    // RWT hangs its world creation on the buttons of RimWorld's own page. A mod with a page of its own never presses them: the host
    // sends no world, and a joining player is sent back to that page again and again. Both steps are taken where every page ends up.
    internal static class Patch_RwtWorldPages
    {
        private static PropertyInfo _fresh, _world;
        private static MethodInfo _generate, _setValues;
        internal static bool Applied { get; private set; }

        public static void TryApply(Harmony harmony)
        {
            try
            {
                Type session = AccessTools.TypeByName("RTClient.Managers.SessionManager"), world = AccessTools.TypeByName("RTClient.PacketManagers.PM_World");
                _fresh = session == null ? null : AccessTools.Property(session, "IsGeneratingFreshWorld");
                _world = session == null ? null : AccessTools.Property(session, "CurrentWorld");
                _generate = world == null ? null : AccessTools.Method(world, "GenerateNormalWorld");
                _setValues = world == null ? null : AccessTools.Method(world, "SetValuesFromGame");
                MethodInfo make = AccessTools.GetDeclaredMethods(typeof(WorldGenerator)).FirstOrDefault(m => m.Name == nameof(WorldGenerator.GenerateWorld));
                if (_fresh == null || _world == null || _generate == null || _generate.GetParameters().Length != 0 || make == null)
                {
                    KmhLog.Info("World pages: this RWT build makes worlds differently; it is left as it is.");
                    return;
                }
                harmony.Patch(AccessTools.Method(typeof(WindowStack), nameof(WindowStack.Add)), prefix: Mine(nameof(SkipForJoiner)));
                if (_setValues != null) harmony.Patch(make, prefix: Mine(nameof(NoteHostWorld)));
                MethodInfo send = AccessTools.Method(world, "PopulateWorldValues");
                if (send != null) harmony.Patch(send, postfix: Mine(nameof(AddPlanet)));
                harmony.Patch(make, postfix: new HarmonyMethod(typeof(Patch_RwtWorldPages).GetMethod(nameof(UsePlanet), BindingFlags.NonPublic | BindingFlags.Static)) { priority = Priority.Last });
                Applied = true;
            }
            catch (Exception ex) { KmhLog.Warn($"World pages setup threw: {ex.Message}"); }
        }

        private static HarmonyMethod Mine(string name)
            => new HarmonyMethod(typeof(Patch_RwtWorldPages).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)) { priority = Priority.First };

        private static bool Online => RwtCompat.NetworkState == "Connected" && Current.ProgramState == ProgramState.Entry;

        // The server already has a world, so there is nothing to choose on this page or on one put in its place.
        private static bool SkipForJoiner(Window __0)
        {
            if (!(__0 is Page_CreateWorldParams) || !Online || _fresh.GetValue(null) is true || _world.GetValue(null) == null) return true;
            KmhLog.Info("World pages: making the server's world, without the world page.");
            _generate.Invoke(null, null);
            return false;
        }

        private static void AddPlanet()
        {
            try { KmhPlanet.AddTo(_world.GetValue(null), Find.World); }
            catch (Exception ex) { KmhLog.Warn($"Planet: the terrain could not be sent ({(ex.InnerException ?? ex).Message}); new players make it from the seed."); }
        }

        private static void UsePlanet(World __result)
        {
            if (__result == null || !Online || _fresh.GetValue(null) is true) return;
            try
            {
                string packed = KmhPlanet.TakeFrom(_world.GetValue(null));
                if (string.IsNullOrEmpty(packed)) return;
                string why = KmhPlanet.Unpack(__result, packed, out bool changed);
                if (why == null) KmhLog.Info(changed ? "Planet: this game made other terrain than the server's; it now has the server's." : "Planet: the same terrain as the server's.");
                else
                {
                    KmhLog.Warn($"Planet: the server's terrain does not fit this game: {why}.");
                    Messages.Message(UI.KmhText.Get("KMH_Planet_Differs", "Your planet may look different from the other players': your mods or their settings are not the server's."), MessageTypeDefOf.CautionInput, false);
                }
            }
            catch (Exception ex) { KmhLog.Warn($"Planet: the server's terrain could not be read ({(ex.InnerException ?? ex).Message})."); }
        }

        // The values the world is really made from, whichever page they came from; RWT's own factions go in as its button does it.
        private static void NoteHostWorld(object[] __args, MethodBase __originalMethod)
        {
            try
            {
                if (!Online || !(_fresh.GetValue(null) is true)) return;
                var given = new Dictionary<string, object>();
                ParameterInfo[] from = __originalMethod.GetParameters();
                for (int i = 0; i < from.Length; i++) given[from[i].Name] = __args[i];
                if (!(given.TryGetValue("factions", out object f) && f is List<FactionDef> factions)) { KmhLog.Warn("World pages: no faction list came with this world; RWT's own way stands."); return; }
                Type own = AccessTools.TypeByName("RTClient.Defs.RTFactionDefOf");
                foreach (string name in new[] { "RTNeutral", "RTAlly", "RTEnemy", "RTFaction" })
                    if (AccessTools.Field(own, name)?.GetValue(null) is FactionDef def && !factions.Contains(def)) factions.Add(def);
                ParameterInfo[] to = _setValues.GetParameters();
                var values = new object[to.Length];
                for (int i = 0; i < to.Length; i++)
                {
                    string name = to[i].Name == "rainfall" ? "overallRainfall" : to[i].Name == "temperature" ? "overallTemperature" : to[i].Name == "density" ? "landmarkDensity" : to[i].Name;
                    if (!given.TryGetValue(name, out values[i]) && !given.TryGetValue(to[i].Name, out values[i])) { KmhLog.Warn($"World pages: '{to[i].Name}' was not given; RWT's own way stands."); return; }
                }
                _setValues.Invoke(null, values);
                KmhLog.Info("World pages: the server gets the values this world is made from.");
            }
            catch (Exception ex) { KmhLog.Warn($"World pages: noting the world's values threw ({(ex.InnerException ?? ex).Message})."); }
        }
    }
}
