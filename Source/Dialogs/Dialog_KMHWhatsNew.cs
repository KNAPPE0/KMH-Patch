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
            KmhText.Get("KMH_WhatsNew_1401b_Video", "Videos in any common format play in chat: server chat, Global chat, direct messages and Discord attachments. A server updated to build rel-308 converts a video your game could not play as posted."),
            KmhText.Get("KMH_WhatsNew_1401b_Sites", "Sites: assign several colonists to one site (three by default), Recall all brings every one of them home, and a colonist moves in only once the server has accepted them."),
            KmhText.Get("KMH_WhatsNew_1401b_QuestSites", "On a server updated to build rel-308, every player's quest sites show on the world map, each naming its owner: only the owner can enter one. Your game blocks settling on its tile, and the server refuses Colony Nexus sites, outposts, guild halls and RimWorld Together settlements there. Finishing a quest site no longer disconnects you on an older server."),
            KmhText.Get("KMH_WhatsNew_1401b_GlobalChat", "Global Chat: the main menu button shows how many players are in it, your messages stay when you switch servers, a message that could not be sent says so and goes back into the box, unread lines are remembered until you read them, a busy chat no longer notifies you of every line, and it can be joined to the official Colony Nexus Discord channel once the server team switches that relay on."),
            KmhText.Get("KMH_WhatsNew_Auth_SignIn", "Colony Nexus servers now admit only players signed in with Steam. Sign in once under Account & links and Colony Nexus keeps you signed in on this PC. Single-player RimWorld is not affected."),
            KmhText.Get("KMH_WhatsNew_Auth_Session", "While you play on a Colony Nexus server, your game confirms your session to Colony Nexus Global, so player counts and rankings show real players. Hiding your online status from friends does not turn this off; PRIVACY.md lists what is sent."),
            KmhText.Get("KMH_WhatsNew_1401_Sites", "Quest sites stay: RimWorld Together no longer removes your Gravcore sites, ancient structures and other quest locations when you log in, and quests that already lost their site are closed so new ones can come."),
            KmhText.Get("KMH_WhatsNew_1401_Gravship", "Gravship moves are safe: a takeoff can no longer leave your colony with no map and no gravship, your game is saved right after each takeoff and landing, and a colony in orbit is no longer mistaken for a surface tile."),
            KmhText.Get("KMH_WhatsNew_1401_PocketMaps", "Ancient stockpiles, labyrinths and other pocket maps of your colony now stay when you quit, as they do in single player."),
            KmhText.Get("KMH_WhatsNew_1401_Sync", "World changes from other players that arrive while your world loads now wait for it instead of being lost, and another player's removal only takes RimWorld Together's own copy, never your quest site, caravan or open map."),
            KmhText.Get("KMH_WhatsNew_1401_Saves", "On a v1.4.0.1 server, saves over 16 MB go through, a long upload no longer drops you, a server restart asks your game to save first, and market silver or a bought item is kept until your game has saved it."),
            KmhText.Get("KMH_WhatsNew_Speed", "A fourth game speed: a fourth button beside the time controls, or key 4, on servers that allow it."),
            KmhText.Get("KMH_WhatsNew_Keys", "Key 6 opens Colony Nexus chat where you left it. Change it, or give the Colony Nexus tab a key of its own, in RimWorld's keyboard settings."),
            KmhText.Get("KMH_WhatsNew_DiscordLink", "Link Discord once, under Account & links, and confirm it in your browser and here in game. Each server asks before it uses it, and you can revoke any server there."),
            KmhText.Get("KMH_WhatsNew_BrowserCopy", "In the server browser, click an address to copy it, copy a server's mod list, or double-click a server to join. My reports now opens from the Report window too."),
            KmhText.Get("KMH_WhatsNew_Performance", "v1.4.0 is lighter on your game: joining a server sends each board once instead of three or four times, an open window asks again without downloading a board that has not changed, and chat and notices are handled off the game's thread."),
            KmhText.Get("KMH_WhatsNew_Deposits", "Your goods are safer in transit: a deposit the server approved is completed for you even if it arrives late, exactly once, and it only counts as done once your game's save really holds it."),
            KmhText.Get("KMH_WhatsNew_Rwt", "Works with RimWorld Together 26.11.21.1 and 26.11.2.1, and includes v1.3.1.2: a long save no longer drops you, and other players' ancient complexes and work sites no longer limit your own."),
            KmhText.Get("KMH_WhatsNew_ReportPrivacy", "A report meant only for the developers goes through Colony Nexus Global or the server you wrote it on, never another server."),
            KmhText.Get("KMH_WhatsNew_Fixes", "Many fixes from a full review of Colony Nexus: trading, guilds, sites, chat, Discord, the server browser and Config Enforcement."),
            KmhText.Get("KMH_WhatsNew_Update_Auth", "Colony Nexus v1.4.0.1 speaks protocol v4: servers and players must both be on v1.4.0.1, and its servers admit only players signed in with Steam. An older copy of the mod is asked to update."),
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

            string subtitle = KmhText.Get("KMH_WhatsNew_Subtitle_1401b", "Build rel-308: videos in chat, a livelier Global Chat, several colonists per site and quest sites on everyone's world map. Also included: Steam sign-in on Colony Nexus servers, the v1.4.0.1 sync fixes and everything new in v1.4.0.");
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