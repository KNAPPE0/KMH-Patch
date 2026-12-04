using HarmonyLib;
using KMHPatch.Diagnostics;
using KMHPatch.Features.Treasury;
using RimWorld;
using Verse;

namespace KMHPatch.Patches
{
    // Every save (autosave and RimWorld Together's included) passes here. SaveGame logs a failed write and returns as if it
    // worked, so the file itself is read back for this generation before any deposit is confirmed.
    [HarmonyPatch(typeof(GameDataSaveLoader), nameof(GameDataSaveLoader.SaveGame))]
    internal static class Patch_GameDataSaveLoader_KmhDepositConfirm
    {
        [HarmonyPrefix]
        private static void Prefix(out System.DateTime __state) => __state = System.DateTime.UtcNow;

        [HarmonyPostfix]
        private static void Postfix(string fileName, System.DateTime __state)
        {
            try
            {
                GameComponent_KMHDepositLedger ledger = GameComponent_KMHDepositLedger.Instance;
                // Nothing awaiting a durable save: reading the file back on every autosave would only stall the game.
                if (ledger == null || !ledger.HasUnverified) return;
                ledger.SaveLanded(GameComponent_KMHDepositLedger.Landed(GenFilePaths.FilePathForSavedGame(fileName), ledger.Epoch, ledger.LedgerId, __state),
                                  "SaveGame");
            }
            catch (System.Exception ex) { KmhLog.Warn($"Deposit post-save check threw: {ex.Message}"); }
        }
    }

    // Permadeath saves outside RWT's force-save used the colony name, so RWT's upload read a missing or stale file.
    [HarmonyPatch(typeof(GameDataSaveLoader), nameof(GameDataSaveLoader.SaveGame))]
    [HarmonyPriority(Priority.First)]
    internal static class Patch_GameDataSaveLoader_RwtSaveName
    {
        [HarmonyPrefix]
        private static void Prefix(ref string fileName)
        {
            try
            {
                string chosen = KmhSaveNow.SaveNameFor(fileName, KmhSaveNow.OnlineSaveName());
                if (chosen == fileName) return;
                KmhLog.Info($"Save: writing '{chosen}', the file RimWorld Together uploads, instead of '{fileName}'.");
                fileName = chosen;
                if (Find.GameInfo != null && Find.GameInfo.permadeathMode) Find.GameInfo.permadeathModeUniqueName = chosen;
            }
            catch (System.Exception ex) { KmhLog.Warn($"Save name check threw: {ex.Message}"); }
        }

        internal static string PrefixForTest(string fileName) { Prefix(ref fileName); return fileName; }
    }
}
