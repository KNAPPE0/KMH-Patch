using System;
using HarmonyLib;
using RimWorld;

namespace KMHPatch.Patches
{
    // Where RimWorld reads its own low-priority shortcuts: after the windows, so a key typed into a field never gets here.
    [HarmonyPatch(typeof(MainButtonsRoot), nameof(MainButtonsRoot.HandleLowPriorityShortcuts))]
    internal static class Patch_MainButtonsRoot_KmhChatHotkey
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            try { Features.Comms.KmhChatHotkey.OnLowPriorityShortcuts(); }
            catch (Exception ex) { Diagnostics.KmhLog.WarnOnce("chat hotkey", $"Colony Nexus chat shortcut failed and is reported once: {ex.Message}"); }
        }
    }

    [HarmonyPatch(typeof(Dialog_KeyBindings), MethodType.Constructor)]
    internal static class Patch_DialogKeyBindings_KmhTexts
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            try { Features.Comms.KmhChatHotkey.ApplyTexts(); }
            catch (Exception ex) { Diagnostics.KmhLog.WarnOnce("chat hotkey texts", $"Colony Nexus shortcut names could not be translated: {ex.Message}"); }
        }
    }
}
