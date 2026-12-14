using System;
using HarmonyLib;
using KMHPatch.Diagnostics;
using Verse;

namespace KMHPatch.Patches
{
    // Root.Update is core RimWorld, always present, runs on the main thread every frame, and still runs on the landing-site
    // page and the paused world, where WorldComponentTick does not.
    [HarmonyPatch(typeof(Root), nameof(Root.Update))]
    internal static class Patch_Root_Update_KmhPump
    {
        // One table, so a step can never lose its name or be left out: the runner stops at the shorter of two lists.
        private static readonly (string Name, Action Step)[] Table =
        {
            ("main-thread pump", KmhMainThread.Pump),
            ("chat images", Features.Chat.ChatImageCache.Tick),
            ("chat video", Features.Chat.ChatVideoPlayer.Tick),
            ("watch links", Features.Chat.ChatYouTube.Tick),
            ("chat video prepare", Features.Chat.ChatVideoPrepare.Tick),
            ("activity", Features.PlayerStats.KmhActivity.Tick),
            ("debug uplink", KmhDebugUplink.Pump),
            ("debug consent", KmhDebugConsent.PumpPrompt),      // main thread: the prompt touches the window stack
            ("discord presence", Features.Discord.KmhRichPresence.Tick),
            ("steam presence", Features.Discord.KmhSteamPresence.Tick),
            ("steam join", Features.Discord.KmhSteamJoinBoot.Tick),
            ("global account", Features.Account.KmhAccountClient.Watch),
            ("join ticket", Features.Global.KmhJoinTicketClient.Tick),
            ("global presence", Features.Friends.KmhPresenceReporter.Tick),
            // Driven here, not by the Comms window, or a cross-server DM shows nothing until Comms is opened.
            ("global dms", Features.Global.KmhGlobalDmClient.PollIfDue),
            ("join preparation", Features.Mods.KmhJoinPreparation.Tick),
            ("tick rate", SampleTickRate),
            ("game log watch", Features.Reports.KmhGameLogWatch.Tick),
            ("report outbox", Features.Reports.KmhReportClient.Tick),
            ("report status", Features.Reports.KmhMyReports.Tick),
            ("error offer", Features.Reports.KmhErrorOffer.Tick),
            ("notice letters", Features.OfflineNotices.NotificationHandler.FlushHeld),
            ("join hydration", SubProtocol.KmhHandshakeHandler.RetryPendingHydration),
            ("world packets", Patch_RwtWorldHold.Pump),
            ("transfers", Patch_RwtTransfers.Pump),
            ("saves", Patch_RwtSaves.Pump),
            ("settlement icons", Patch_RwtSettlementIcon.Preload),
            // Both check for a world themselves; neither may change it while a load or generation runs on another thread.
            ("site markers", () => { if (!LongEventHandler.AnyEventNowOrWaiting) Features.Sites.WorldComponent_KMHSiteMarkers.TryReconcile(0.5f); }),
            ("roads", () => { if (!LongEventHandler.AnyEventNowOrWaiting) Features.Roadworks.WorldComponent_KMHRoads.TryReconcile(0.5f); }),
        };

        internal static readonly string[] Names = Array.ConvertAll(Table, t => t.Name);
        internal static readonly Action[] Steps = Array.ConvertAll(Table, t => t.Step);

        private static readonly long[] Timings = new long[Steps.Length];

        [HarmonyPostfix]
        private static void Postfix()
        {
            KmhPerfSampler.Frame(UnityEngine.Time.unscaledDeltaTime);
            KmhFrameSteps.Run(Names, Steps, Timings);
            KmhPerfSampler.Steps(Names, Timings);
        }

        private static void SampleTickRate()
        {
            TickManager ticks = Current.ProgramState == ProgramState.Playing ? Current.Game?.tickManager : null;
            if (ticks == null) { KmhPerfSampler.NoGame(); return; }
            KmhPerfSampler.Ticks(ticks.TicksGame, ticks.TickRateMultiplier, ticks.Paused);
        }
    }
}
