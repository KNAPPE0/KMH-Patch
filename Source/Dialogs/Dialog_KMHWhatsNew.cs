using KMHPatch.SubProtocol;
using KMHPatch.UI;
using UnityEngine;
using Verse;

namespace KMHPatch.Dialogs
{
    public class Dialog_KMHWhatsNew : Window_KMHBase
    {
        protected override bool ClosesOnSessionEnd => false;

        public override Vector2 InitialSize => KMHPatch.UI.DialogLayout.FitToScreen(580f, 520f);

        private Vector2 _scroll;

        // A later build of the same version has news too, so What's New is marked seen per build, not per version.
        internal static string SeenKey => KmhProtocol.ClientBuild;

        // This release only; each line is something a player can see or do.
        internal static string[] Highlights() => new[]
        {
            KmhText.Get("KMH_WhatsNew_Stacks", "Treasury, guild vault and market rows now combine stacks RimWorld would stack: five stacks of 75 wood show as one row of 375. Items that differ in material, quality, ingredients or mod content stay apart."),
            KmhText.Get("KMH_WhatsNew_Amount", "Choose exactly how many to withdraw or buy: drag, use the arrows (with RimWorld's Shift and Ctrl multipliers) or type a number. Click i to see an item's real stock, stack limit, condition, seller and unit price."),
            KmhText.Get("KMH_WhatsNew_ExactBuy", "A market purchase on a v1.4.0.2 server buys exactly the amount and price you chose. If the listing changed, nothing is charged and the market refreshes. Older servers may fill a smaller amount, and the buy window says so."),
            KmhText.Get("KMH_WhatsNew_Preview", "Global Chat can show images, animated GIFs and supported Discord attachments. Click an image to zoom or see it at 1:1. Choose your preview size in Mod settings. Global Chat media needs Colony Nexus Global rel-314 or later."),
            KmhText.Get("KMH_WhatsNew_DevMark", "The Colony Nexus developer now carries a gold shield and a gold name in Global Chat and on official servers. Only Colony Nexus Global can grant it, checked against the account's Steam sign-in, so nobody can copy it with a name."),
            KmhText.Get("KMH_WhatsNew_Quality", "Videos use the best available quality by default. Set a lower limit to save data. In-game playback needs a connected server with video support."),
            KmhText.Get("KMH_WhatsNew_Download", "Track or cancel video downloads in chat. Playback starts when the download finishes. Hover over a playing video to see its resolution."),
            KmhText.Get("KMH_WhatsNew_ServerVersion", "The dashboard now shows the full version reported by the server. Hover over the version to see both build tags."),
            KmhText.Get("KMH_WhatsNew_ClientProtocol", "Client v{0} uses protocol v{1}. It works on v1.4.0.1 rel-310 and v1.4.0.2 rel-317 servers; a v1.4.0.2 server needs this version.", KmhProtocol.DisplayVersion, KmhProtocol.CurrentVersion),
            KmhText.Get("KMH_WhatsNew_Auth_SignIn", "Colony Nexus servers now admit only players signed in with Steam. Sign in once under Account & links and Colony Nexus keeps you signed in on this PC. Single-player RimWorld is not affected."),
            KmhText.Get("KMH_WhatsNew_Auth_Session", "While you play on a Colony Nexus server, your game confirms your session to Colony Nexus Global, so player counts and rankings show real players. Hiding your online status from friends does not turn this off; PRIVACY.md lists what is sent."),
        };

        // Chained on close rather than opened together, or all three popups stack on the main menu.
        private readonly bool _chainWelcome;

        public Dialog_KMHWhatsNew(bool chainWelcome = false)
        {
            _chainWelcome = chainWelcome;
            doCloseX = true;
            absorbInputAroundWindow = true;
            forcePause = false;
            closeOnClickedOutside = false;
        }

        public override void PostClose()
        {
            base.PostClose();
            if (KMHPatchMod.Settings != null && KMHPatchMod.Settings.WhatsNewSeen != SeenKey)
            {
                KMHPatchMod.Settings.WhatsNewSeen = SeenKey;
                KMHPatchMod.SaveSettings();
            }
            if (_chainWelcome && KMHPatchMod.Settings?.ShowWelcomeOnLaunch == true && !KMHPatchMod.Settings.WelcomeSeen)
                Find.WindowStack.Add(new Dialog_KMHWelcome());
        }

        protected override void DrawContents(Rect rect)
        {
            float y = 0f;

            // Measured, not fixed: a wrapped header loses its lower line and offsets every control below it.
            string title = KmhText.Get("KMH_WhatsNew_Title", "What's new in {0} v{1}", Constants.BrandName, KmhProtocol.DisplayVersion);
            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.UpperCenter;
            float titleH = Mathf.Max(40f, Text.CalcHeight(title, rect.width));
            Widgets.Label(new Rect(0f, y, rect.width, titleH), title);
            y += titleH + 4f;

            Widgets.DrawLineHorizontal(0f, y, rect.width);
            y += 10f;

            string subtitle = KmhText.Get("KMH_WhatsNew_ChatTitle", "{0} · Trading, chat media and server versions", KmhProtocol.UiBuildTag);
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.UpperCenter;
            float subH = Text.CalcHeight(subtitle, rect.width);
            Widgets.Label(new Rect(0f, y, rect.width, subH), subtitle);
            y += subH + 8f;

            const float linkRowH = 44f, okRowH = 44f;

            Rect viewArea = new Rect(0f, y, rect.width,
                Mathf.Max(DialogLayout.MinBodyHeight, rect.height - y - linkRowH - okRowH));
            float innerWidth = Mathf.Max(1f, viewArea.width - DialogLayout.ScrollbarReserveWidth);
            float textW      = Mathf.Max(1f, innerWidth - 16f);

            Text.Anchor = TextAnchor.UpperLeft;

            string[] lines = Highlights();
            float[] heights = new float[lines.Length];
            float contentHeight = 0f;
            for (int i = 0; i < lines.Length; i++)
            {
                lines[i] = "- " + lines[i];
                heights[i] = Text.CalcHeight(lines[i], textW);
                contentHeight += heights[i] + 8f;
            }

            Widgets.BeginScrollView(viewArea, ref _scroll,
                new Rect(0f, 0f, innerWidth, Mathf.Max(contentHeight, viewArea.height)));

            float yy = 0f;
            for (int i = 0; i < lines.Length; i++)
            {
                Widgets.Label(new Rect(8f, yy, textW, heights[i]), lines[i]);
                yy += heights[i] + 8f;
            }

            Widgets.EndScrollView();

            // Buttons share the row and shrink; fixed widths drove the centring maths to a negative left edge.
            const float linkHeight = 36f, gap = 12f;
            float linkY  = rect.height - linkRowH - okRowH + 4f;
            float linkW  = Mathf.Min(250f, (rect.width - gap - 16f) / 2f);
            float left   = (rect.width - linkW * 2f - gap) / 2f;

            DrawLinkButton(new Rect(left, linkY, linkW, linkHeight),
                KmhText.Get("KMH_WhatsNew_FullNotes", "Colony Nexus Discord / full notes"), Constants.DiscordUrl);
            DrawLinkButton(new Rect(left + linkW + gap, linkY, linkW, linkHeight),
                KmhText.Get("KMH_WhatsNew_GitHub", "Colony Nexus on GitHub"), Constants.GitHubUrl);

            float okW = Mathf.Min(160f, rect.width - 16f);
            Rect okRect = new Rect((rect.width - okW) / 2f, rect.height - 40f, okW, 36f);
            if (Widgets.ButtonText(okRect, KmhText.Get("KMH_WhatsNew_GotIt", "Got it")))
            {
                Close();
            }

            Text.Anchor = TextAnchor.UpperLeft;
        }

        private static void DrawLinkButton(Rect rect, string label, string url)
        {
            if (Widgets.ButtonText(rect, label)) Dialog_KMHWelcome.OpenUrl(url);
        }
    }
}