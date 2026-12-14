namespace KMHPatch.Features.Delivery
{
    // What the player is told when a grant cannot land in full; shared by the immediate and the held path.
    internal static class KmhGrantNotice
    {
        private static readonly System.Collections.Generic.HashSet<string> _blockedShown = new System.Collections.Generic.HashSet<string>();

        private static bool FirstThisSession(string desc, string deliveryId)
        {
            lock (_blockedShown) return _blockedShown.Add(string.IsNullOrEmpty(deliveryId) ? desc : deliveryId);
        }

        // From the session reset, which may run off the main thread: a new session may say each one again.
        internal static void ResetSession()
        {
            lock (_blockedShown) _blockedShown.Clear();
        }

        // Nothing was placed and nothing is lost: the server keeps owing it, so it is said once a session, not as an alarm.
        public static void Blocked(string desc, string why, string deliveryId)
        {
            if (!FirstThisSession(desc, deliveryId)) return;
            Notifications.KmhNotifications.Rejected(UI.KmhText.Get("KMH_Grant_Blocked",
                "{0} could not arrive. {1} It stays owed to you and arrives when you join with that content active.", desc, why));
        }

        // Only an older server sends more than one delivery holds; said once a session.
        public static void TooLarge(string desc, string deliveryId)
        {
            if (!FirstThisSession(desc, deliveryId)) return;
            Notifications.KmhNotifications.Rejected(UI.KmhText.Get("KMH_Grant_TooLarge",
                "{0} is more than one delivery can carry ({1} stacks), so nothing was placed and it stays owed to you. Take a " +
                "screenshot and tell the server owner.", desc, UI.ColonyGoods.MaxStacksPerDelivery));
        }

        // Nothing landed and nothing is lost: the delivery stays owed and the server sends it again on the next join.
        public static void NotPlaced(string desc)
            => Notifications.KmhNotifications.Rejected(UI.KmhText.Get("KMH_Grant_NotPlaced",
                "{0} could not be placed in your colony. Nothing was lost: it stays owed to you and arrives again when you next join.", desc));

        // Some of it landed before a stack failed: recorded as received so a replay cannot place it again.
        public static void PartlyDelivered(string desc, string failed)
            => Notifications.KmhNotifications.Alert(UI.KmhText.Get("KMH_Grant_PartlyTitle", "Withdrawal partly delivered"),
                UI.KmhText.Get("KMH_Grant_PartlyBody", "Colony Nexus delivered part of {0}, but {1} could not be placed. It is not sent again, so nothing is " +
                "duplicated. Take a screenshot and ask the server owner to restore what is missing.", desc, failed));
    }

    // A grant is acknowledged once anything of it landed, so a replay never places it twice; nothing placed stays owed.
    internal static class KmhGrantDecision
    {
        public static bool RecordsReceipt(UI.ColonyGoods.PayloadDelivery landed)
            => landed == UI.ColonyGoods.PayloadDelivery.Delivered || landed == UI.ColonyGoods.PayloadDelivery.Partial;

        // Shared by the immediate and the held path: one place decides what a landing means.
        public static void Report(UI.ColonyGoods.PayloadDelivery landed, string desc, string deliveryId, string failed,
                                  System.Action received, System.Action notPlaced)
        {
            if (RecordsReceipt(landed)) GameComponent_KMHDeliveryReceipts.RecordDelivered(deliveryId);
            if (landed == UI.ColonyGoods.PayloadDelivery.Delivered) received();
            else if (landed == UI.ColonyGoods.PayloadDelivery.Partial) KmhGrantNotice.PartlyDelivered(desc, failed ?? desc);
            else notPlaced();
        }
    }
}
