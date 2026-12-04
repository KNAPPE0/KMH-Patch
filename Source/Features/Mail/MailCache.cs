using System;
using KMHPatch.Features.Mail.Dto;

namespace KMHPatch.Features.Mail
{
    public static class MailCache
    {
        private static readonly KmhSnapshotCache<MailSnapshot> _c = new KmhSnapshotCache<MailSnapshot>("Mail", s => s.Revision, MakeInert);

        public static MailSnapshot Snapshot       => _c.Snapshot;
        public static DateTime     LastUpdatedUtc => _c.LastUpdatedUtc;
        public static bool         HasSnapshot    => _c.HasSnapshot;
        public static int          Unread         => Snapshot?.Unread ?? 0;
        public static event Action Updated { add => _c.Updated += value; remove => _c.Updated -= value; }

        internal static void Apply(MailSnapshot snapshot) => _c.Apply(snapshot);
        internal static void Clear() => _c.Clear();

        // Widgets.Label renders rich text, so a subject or body carrying tags is neutralised once here, not at each label.
        private static MailSnapshot MakeInert(MailSnapshot s)
        {
            Inert(s.Messages);
            Inert(s.Outgoing);
            return s;
        }

        private static void Inert(System.Collections.Generic.List<MailMessage> list)
        {
            if (list == null) return;
            foreach (MailMessage m in list)
            {
                if (m == null) continue;
                m.From    = UI.KmhDisplayText.Inert(m.From);
                m.To      = UI.KmhDisplayText.Inert(m.To);
                m.Subject = UI.KmhDisplayText.Inert(m.Subject);
                m.Body    = UI.KmhDisplayText.Inert(m.Body);
            }
        }
    }
}
