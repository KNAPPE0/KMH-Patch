using KMHPatch.Features.Seasons.Dto;
using KMHPatch.SubProtocol;

namespace KMHPatch.Features.Seasons
{
    internal static class SeasonHandler
    {
        public static void Register() => KmhDispatcher.RegisterHandler(KmhProtocol.Kind.SeasonArchive, OnSnapshot);

        public static bool RequestSnapshot() => KmhDispatcher.Send(KmhProtocol.Kind.SeasonArchiveRequest, null);

        private static void OnSnapshot(KmhEnvelope env)
        {
            SeasonArchiveSnapshot snap = env?.DataAs<SeasonArchiveSnapshot>();
            if (snap == null) return;
            MakeInert(snap);
            SeasonArchiveCache.Apply(snap);
        }

        // A record's category and detail are server text drawn as rich text in several views, so made inert once, here.
        internal static void MakeInert(SeasonArchiveSnapshot snap)
        {
            void Fix(System.Collections.Generic.List<SeasonRecordDto> records)
            {
                if (records == null) return;
                foreach (SeasonRecordDto r in records)
                    if (r != null) { r.Category = UI.KmhDisplayText.InertLine(r.Category, 60); r.Detail = UI.KmhDisplayText.InertLine(r.Detail, 160); }
            }
            Fix(snap.Current);
            Fix(snap.ServerRecords);
            if (snap.Past != null) foreach (SeasonArchiveDto p in snap.Past) Fix(p?.Records);
        }
    }
}
