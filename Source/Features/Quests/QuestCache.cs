using System;
using KMHPatch.Features.Quests.Dto;

namespace KMHPatch.Features.Quests
{
    public static class QuestCache
    {
        private static readonly KmhSnapshotCache<QuestSnapshot> _c = new KmhSnapshotCache<QuestSnapshot>("Quest", s => s.Revision, MakeInert);

        public static QuestSnapshot Snapshot       => _c.Snapshot;
        public static DateTime      LastUpdatedUtc => _c.LastUpdatedUtc;
        public static bool          HasSnapshot    => _c.HasSnapshot;
        public static event Action Updated { add => _c.Updated += value; remove => _c.Updated -= value; }

        internal static void Apply(QuestSnapshot snapshot) => _c.Apply(snapshot);
        internal static void Clear() => _c.Clear();

        // Written by players and drawn as rich text, so markup is neutralised once here; key fields stay raw.
        internal static QuestSnapshot MakeInert(QuestSnapshot s)
        {
            if (s?.Quests == null) return s;
            foreach (QuestEntry q in s.Quests)
            {
                if (q == null) continue;
                q.Title                   = UI.KmhDisplayText.Inert(q.Title);
                q.Description             = UI.KmhDisplayText.Inert(q.Description);
                q.EscortTargetDescription = UI.KmhDisplayText.Inert(q.EscortTargetDescription);
                q.ProofText               = UI.KmhDisplayText.Inert(q.ProofText);
                q.ReviewNote              = UI.KmhDisplayText.Inert(q.ReviewNote);
                // Def names never hold '<' or '>', so auto-verify matches the same text.
                q.BuildStructureDefName   = UI.KmhDisplayText.Inert(q.BuildStructureDefName);
                q.HuntTargetDefName       = UI.KmhDisplayText.Inert(q.HuntTargetDefName);
            }
            return s;
        }
    }
}
