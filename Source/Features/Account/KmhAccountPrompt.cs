using KMHPatch.Features.Global;
using Verse;

namespace KMHPatch.Features.Account
{
    // Sign-in is required, so this asks at every launch until it is done; once per session, never while Global is unreachable.
    internal static class KmhAccountPrompt
    {
        private static bool _suppressedThisSession;
        private static bool _shown;

        public static void SuppressForSession() => _suppressedThisSession = true;

        public static bool ShouldOffer()
        {
            if (_shown || _suppressedThisSession) return false;
            if (KmhAccountStore.HasStoredToken(GlobalHttp.BaseUrl)) return false;

            KmhGlobalCapabilities.EnsureProbed();
            return KmhGlobalCapabilities.Online && KmhGlobalCapabilities.PlayerLinking;
        }

        public static void OfferOnce()
        {
            if (!ShouldOffer()) return;
            _shown = true;
            if (Find.WindowStack == null) return;
            Find.WindowStack.Add(new Dialogs.Dialog_KMHLinkSteam());
        }

        internal static void ResetForTest()
        {
            _shown = false;
            _suppressedThisSession = false;
        }

    }
}
