using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KMHPatch.Diagnostics;
using KMHPatch.Features.Guilds;
using KMHPatch.Features.Standings;
using KMHPatch.SubProtocol;
using Verse;

namespace KMHPatch.Patches
{
    // RWT's own guild list and leaderboard open the Colony Nexus window instead, on a KMH server.
    // By hand, not by attribute: these types are absent or renamed in some RWT builds, and a typed reference throws at scan time.
    internal static class Patch_DLG_KmhRedirect
    {
        private static readonly Dictionary<Type, (Func<Window> Open, string Feature)> _replacement = new Dictionary<Type, (Func<Window>, string)>();

        public static void TryApply(Harmony harmony)
        {
            string ns = RwtCompat.ClientNsRoot + ".Dialogs";
            // Matched by shape, not by RWT's member type names, and one ctor only so chained ones cannot double-fire.
            Arm(harmony, "Guild", () => RwtCompat.ResolveType(ns, "DLG_GuildList", ns + ".DLG_GuildList", ns + ".Guild.DLG_GuildList"),
                ps => ps.Length == 1 && ps[0].ParameterType.IsGenericType && ps[0].ParameterType.GetGenericTypeDefinition() == typeof(List<>),
                () => new Dialog_KMHGuildHall(), "the Colony Nexus tab's Guild Hall", "guilds");
            Arm(harmony, "Standings", () => RwtCompat.ResolveType(ns, "DLG_Leaderboard", ns + ".DLG_Leaderboard"),
                ps => ps.Length == 1, () => new Dialog_KMHStandings(), "the Colony Nexus tab's Server Standings", "standings");
        }

        // A server with the feature off drops its requests unanswered, so RWT's own window stays.
        internal static bool ShouldRedirect(bool kmhServer, string feature) => kmhServer && Features.KmhFeatures.IsEnabled(feature);

        private static void Arm(Harmony harmony, string what, Func<Type> find, Func<ParameterInfo[], bool> shape, Func<Window> open, string instead, string feature)
        {
            try
            {
                Type t = find();
                ConstructorInfo target = null;
                if (t != null)
                    foreach (ConstructorInfo c in t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                        if (shape(c.GetParameters())) { target = c; break; }
                if (target == null)
                {
                    KmhLog.Info($"{what} redirect: no matching RWT dialog in this build - skipped (use {instead}).");
                    return;
                }
                _replacement[t] = (open, feature);
                harmony.Patch(target, postfix: new HarmonyMethod(typeof(Patch_DLG_KmhRedirect)
                    .GetMethod(nameof(RedirectPostfix), BindingFlags.NonPublic | BindingFlags.Static)));
                KmhLog.Info($"{what} redirect: armed on {t.Name}.");
            }
            catch (Exception ex) { KmhLog.Warn($"{what} redirect setup threw: {ex.Message}"); }
        }

        // __instance as object (no compile-time RWT reference); RWT's dialogs are Verse windows, so Close works through the base.
        private static void RedirectPostfix(object __instance, MethodBase __originalMethod)
        {
            if (!(__instance is Window win) || __originalMethod?.DeclaringType == null
                || !_replacement.TryGetValue(__originalMethod.DeclaringType, out var r)
                || !ShouldRedirect(KmhDispatcher.IsKmhServer, r.Feature)) return;
            Func<Window> open = r.Open;

            // Queued, not ExecuteWhenFinished: outside a long event that runs before RWT adds the window.
            KmhMainThread.Later(() =>
            {
                try
                {
                    win.Close(doCloseSound: false);
                    Find.WindowStack.Add(open());
                    KmhLog.Info($"Redirected RWT {win.GetType().Name} to Colony Nexus");
                }
                catch (Exception ex) { KmhLog.Warn($"RWT dialog redirect threw: {ex.Message}"); }
            });
        }
    }
}
