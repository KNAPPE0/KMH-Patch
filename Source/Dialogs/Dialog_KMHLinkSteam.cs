using KMHPatch.Features.Account;
using KMHPatch.UI;
using UnityEngine;
using Verse;

namespace KMHPatch.Dialogs
{
    public class Dialog_KMHLinkSteam : Window_KMHBase
    {
        protected override bool ClosesOnSessionEnd => false;

        public override Vector2 InitialSize => DialogLayout.FitToScreen(460f, 300f);

        public Dialog_KMHLinkSteam()
        {
            doCloseX = true;
            forcePause = false;
            absorbInputAroundWindow = true;
            closeOnClickedOutside = false;
        }

        protected override void DrawContents(Rect inRect)
        {
            Listing_Standard listing = DialogLayout.OneColumnListing();
            listing.Begin(inRect);

            Text.Font = GameFont.Medium;
            listing.Label(KmhText.Get("KMH_Steam_KmhAccount", "Colony Nexus Account"));
            Text.Font = GameFont.Small;

            listing.Gap(8f);
            listing.Label(KmhText.Get("KMH_Steam_SignInRequired", "Colony Nexus servers admit only players signed in with Steam. Sign in once and Colony Nexus keeps you signed in on this PC."));
            listing.Gap(4f);
            listing.Label(KmhText.Get("KMH_Steam_AnySteamAccount", "<color=#9AA4B2>A GOG or standalone copy of RimWorld signs in with any Steam account in your browser. Single-player and RimWorld Together are not affected.</color>"));

            listing.Gap(14f);
            if (listing.ButtonText(KmhText.Get("KMH_Steam_SignIn", "Sign in with Steam")))
            {
                KmhAccountPrompt.SuppressForSession();
                Close();
                Dialog_KMHAccount.Open(startLink: true);
            }

            listing.Gap(6f);
            if (listing.ButtonText(KmhText.Get("KMH_Steam_NotNow", "Not now")))
            {
                KmhAccountPrompt.SuppressForSession();
                Close();
            }

            listing.End();
        }

        public override void PostClose()
        {
            base.PostClose();
            KmhAccountPrompt.SuppressForSession();
        }
    }
}
