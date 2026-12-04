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

        // This release only; each line is something a player can see or do.
        internal static string[] Highlights() => new[]
        {
            KmhText.Get("KMH_WhatsNew_Speed", "A fourth game speed: a fourth button beside the time controls, or key 4, on servers that allow it."),
            KmhText.Get("KMH_WhatsNew_Keys", "Key 6 opens Colony Nexus chat where you left it. Change it, or give the Colony Nexus tab a key of its own, in RimWorld's keyboard settings."),
            KmhText.Get("KMH_WhatsNew_DiscordLink", "Link Discord once, under Account & links, and confirm it in your browser and here in game. Each server asks before it uses it, and you can revoke any server there."),
            KmhText.Get("KMH_WhatsNew_BrowserCopy", "In the server browser, click an address to copy it, copy a server's mod list, or double-click a server to join. My reports now opens from the Report window too."),
            KmhText.Get("KMH_WhatsNew_Performance", "v1.4.0 is lighter on your game: joining a server sends each board once instead of three or four times, an open window asks again without downloading a board that has not changed, and chat and notices are handled off the game's thread."),
            KmhText.Get("KMH_WhatsNew_Deposits", "Your goods are safer in transit: a deposit the server approved is completed for you even if it arrives late, exactly once, and it only counts as done once your game's save really holds it."),
            KmhText.Get("KMH_WhatsNew_Rwt", "Works with RimWorld Together 26.11.21.1 and 26.11.2.1, and includes v1.3.1.2: a long save no longer drops you, and other players' ancient complexes and work sites no longer limit your own."),
            KmhText.Get("KMH_WhatsNew_ReportPrivacy", "A report meant only for the developers goes through Colony Nexus Global or the server you wrote it on, never another server."),
            KmhText.Get("KMH_WhatsNew_Fixes", "Many fixes from a full review of Colony Nexus: trading, guilds, sites, chat, Discord, the server browser and Config Enforcement."),
            KmhText.Get("KMH_WhatsNew_Update", "Mixed versions keep working: v1.4.0 still speaks protocol v3, so v1.3.1 players and servers can play alongside it while everyone updates."),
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
            if (KMHPatchMod.Settings != null && KMHPatchMod.Settings.WhatsNewSeen != KmhProtocol.DisplayVersion)
            {
                KMHPatchMod.Settings.WhatsNewSeen = KmhProtocol.DisplayVersion;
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

            string subtitle = KmhText.Get("KMH_WhatsNew_Subtitle", "A fourth speed, a chat key, one Discord link for every server, and less work for your game.");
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