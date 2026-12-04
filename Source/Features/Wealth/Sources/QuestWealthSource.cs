using System;
using System.Collections.Generic;
using KMHPatch.Features.Quests;
using KMHPatch.Features.Quests.Dto;

namespace KMHPatch.Features.Wealth.Sources
{
    // Unsettled bounty escrow returns on cancel or expiry, so it counts; settled states are already paid or refunded.
    internal sealed class QuestWealthSource : IKmhWealthSource
    {
        public string Name => "Quests";

        public float SilverValue()
        {
            List<QuestEntry> quests = QuestCache.Snapshot?.Quests;
            string me = UI.KmhSession.Me;
            if (quests == null || string.IsNullOrEmpty(me)) return 0f;

            float v = 0f;
            foreach (QuestEntry q in quests)
            {
                if (q == null || !HoldsEscrow(q)) continue;
                if (!string.Equals(q.PosterUsername, me, StringComparison.OrdinalIgnoreCase)) continue;

                v += q.BountySilver + KmhWealthValue.Keyed(q.BountyItems);
            }
            return v;
        }

        // Mirrors the server's QuestStore.HoldsEscrow: pre-settlement states still hold the bounty.
        private static bool HoldsEscrow(QuestEntry q)
            => q.State == QuestEntry.StateOpen || q.State == QuestEntry.StateClaimed
            || q.State == QuestEntry.StateSubmitted || q.State == QuestEntry.StatePendingReview;
    }
}
