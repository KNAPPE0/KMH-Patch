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
            KmhText.Get("KMH_WhatsNew_Caravans", "Caravans have all their buttons again. In v1.4.1 they were missing, so a shuttle could not take off a second time. Nothing in a stuck caravan is lost."),
            KmhText.Get("KMH_WhatsNew_Trades", "Trades and gifts can carry colonists, prisoners and animals. They arrive without ties to the other world, and a trade is all or nothing: if it is called off, both sides get their own things back. Both players and the server need v1.4.1."),
            KmhText.Get("KMH_WhatsNew_Chunks", "Stone chunks and other single items share one row in the treasury. With Discard items you can destroy what you no longer want in your vault (v1.4.1 server)."),
            KmhText.Get("KMH_WhatsNew_Underground", "Deposits and deliveries also work in the underground of your colony when you store goods there. With only a caravan and no colony, the treasury uses that caravan."),
            KmhText.Get("KMH_WhatsNew_Joining", "Large colonies finish downloading on slow connections. If the connection ends while your colony loads, you return to the menu with the reason."),
            KmhText.Get("KMH_WhatsNew_World", "New players get exactly the planet the host made, also with mods that change how a world is created. This needs a world created with v1.4.1."),
            KmhText.Get("KMH_WhatsNew_Saves", "A save that could not be written completely never replaces your last good one."),
            KmhText.Get("KMH_WhatsNew_Repairs", "Works with RimWorld Together 26.12.31.1, 26.11.21.1 and 26.10.15.1, and repairs several of its errors: lost gifts, aid, market goods and more. Use the same RimWorld Together release as the server."),
            KmhText.Get("KMH_WhatsNew_ClientProtocol", "Client v{0} uses protocol v{1}. It works on servers from v1.4.0.1 rel-310 on; a v1.4.1 server needs this version.", KmhProtocol.DisplayVersion, KmhProtocol.CurrentVersion),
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

            string subtitle = KmhText.Get("KMH_WhatsNew_ChatTitle", "{0} · Trading, treasury, joining and worlds", KmhProtocol.UiBuildTag);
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