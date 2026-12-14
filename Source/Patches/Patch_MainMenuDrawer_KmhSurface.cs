using HarmonyLib;
using KMHPatch.Diagnostics;
using KMHPatch.Dialogs;
using KMHPatch.SubProtocol;
using RimWorld;
using Verse;

namespace KMHPatch.Patches
{
    // The single main-menu hook: separate postfixes ran in Harmony's registration order.
    [HarmonyPatch(typeof(MainMenuDrawer), nameof(MainMenuDrawer.MainMenuOnGUI))]
    internal static class Patch_MainMenuDrawer_KmhSurface
    {
        private static bool _faulted, _greeted;

        [HarmonyPostfix]
        private static void Postfix()
        {
            KmhDuplicateModCheck.ShowPending();
            if (!_greeted) { _greeted = true; Greet(); }
            // The card stops after one fault: this runs every frame, and a throw each frame would cost the menu its frame rate.
            if (_faulted) { UI.KmhMainMenuSurface.DrawRecoveryOnly(); return; }
            try { UI.KmhMainMenuSurface.Draw(); }
            catch (System.Exception ex)
            {
                _faulted = true;
                KmhLog.Warn($"KMH main menu draw failed, and is not retried this session: {ex}");
            }
        }

        // The welcome chains after What's New so the two never stack.
        private static void Greet()
        {
            KMHPatchSettings s = KMHPatchMod.Settings;
            (bool welcomeWanted, bool whatsNewWanted) = Wanted(s?.ShowWelcomeOnLaunch ?? true, s?.WelcomeSeen ?? false,
                                                               s?.ShowWhatsNewOnUpdate ?? true, s?.WhatsNewSeen ?? "", Dialogs.Dialog_KMHWhatsNew.SeenKey);
            // A new player gets the welcome; the changelog is for those who knew the previous version.
            if (s != null && welcomeWanted && s.WhatsNewSeen != Dialogs.Dialog_KMHWhatsNew.SeenKey) { s.WhatsNewSeen = Dialogs.Dialog_KMHWhatsNew.SeenKey; KMHPatchMod.SaveSettings(); }
            if (!whatsNewWanted && !welcomeWanted) return;

            LongEventHandler.ExecuteWhenFinished(() =>
            {
                if (Find.WindowStack == null) return;
                if (whatsNewWanted)
                {
                    Find.WindowStack.Add(new Dialog_KMHWhatsNew(chainWelcome: welcomeWanted));
                    KmhLog.Info($"What's-new dialog opened for build {Dialogs.Dialog_KMHWhatsNew.SeenKey}");
                }
                else Find.WindowStack.Add(new Dialog_KMHWelcome());
            });
        }

        // Welcome once ever, What's New once per version and never on a first launch, or a new player gets four windows.
        internal static (bool welcome, bool whatsNew) Wanted(bool showWelcome, bool welcomeSeen, bool showWhatsNew, string whatsNewSeen, string build)
            => (showWelcome && !welcomeSeen,
                showWhatsNew && (welcomeSeen || !showWelcome) && !string.Equals(whatsNewSeen ?? "", build ?? "", System.StringComparison.Ordinal));
    }
}
