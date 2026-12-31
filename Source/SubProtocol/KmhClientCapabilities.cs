using System.Collections.Generic;

namespace KMHPatch.SubProtocol
{
    // What THIS client can do, declared in the hello ack - the opposite direction from KmhCapabilities.
    internal static class KmhClientCapabilities
    {
        // The client stores queued notices and acknowledges them, so the server can hold them until it hears back.
        public const string DurableNotifications = "durable_notifications";

        // Session start requests every snapshot (KmhRefresh.All), so the server need not push the same ones at the ack.
        public const string SelfHydrates = "self_hydrates";

        // The client reads RWT packets past RWT's 16 MiB cap, so the server may keep a save that large for it.
        public const string LargePackets = "large_packets";

        // The client acknowledges RWT gifts it holds, places or returns, and asks for undelivered ones when its game is up.
        public const string RwtTransfers = "rwt_transfers";

        // The client waits for the server to hand over an accepted counter-offer, so a trade happens on both sides or on neither.
        public const string TradeDelivery = "trade_delivery";

        // Declared only when the market hooks applied; otherwise the server would undo a placed delivery.
        public const string RwtMarket = "rwt_market";

        // The client sends its own quest sites' tiles and draws everyone else's, so the server sends it their list.
        public const string QuestSites = "quest_sites";

        // Sent verbatim; a server that does not know a token simply never asks for it.
        public static List<string> All
        {
            get
            {
                var all = new List<string> { DurableNotifications, Features.Enforcement.EnforcementAdmission.Capability, SelfHydrates, LargePackets, QuestSites };
                // A game whose transfer hooks failed cannot answer announcements or confirm saves, so the server sends it RWT's way.
                if (Patches.Patch_RwtTransfers.Applied) { all.Add(RwtTransfers); all.Add(TradeDelivery); }
                if (Patches.Patch_RwtMarket.Applied) all.Add(RwtMarket);
                return all;
            }
        }
    }
}
