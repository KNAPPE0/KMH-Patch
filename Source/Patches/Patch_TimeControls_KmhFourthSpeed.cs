using System;
using HarmonyLib;
using RimWorld;
using UnityEngine;

namespace KMHPatch.Patches
{
    // A prefix with the rect by ref: RimWorld's own loop still draws its four buttons; this adds the fourth speed beside them.
    [HarmonyPatch(typeof(TimeControls), nameof(TimeControls.DoTimeControlsGUI))]
    internal static class Patch_TimeControls_KmhFourthSpeed
    {
        [HarmonyPrefix]
        private static void Prefix(ref Rect timerRect)
        {
            try { Features.Speed.KmhFourthSpeed.BeforeTimeControls(ref timerRect); }
            catch (Exception ex) { Diagnostics.KmhLog.WarnOnce("fourth speed", $"Colony Nexus fourth speed could not draw and is reported once: {ex.Message}"); }
        }
    }
}
