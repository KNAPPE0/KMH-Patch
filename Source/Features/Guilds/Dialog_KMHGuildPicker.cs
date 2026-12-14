using System;
using System.Collections.Generic;
using KMHPatch.Features.Guilds.Dto;
using KMHPatch.UI;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Guilds
{
    public class Dialog_KMHGuildPicker : Window_KMHBase
    {
        public override Vector2 InitialSize => KMHPatch.UI.DialogLayout.FitToScreen(480f, 560f);

        private string  _search = "";
        private readonly UI.KmhFilteredView<GuildLeaderboardEntry> _view = new UI.KmhFilteredView<GuildLeaderboardEntry>();
        private Vector2 _scroll;

        public Dialog_KMHGuildPicker()
        {
            doCloseX                = true;
            absorbInputAroundWindow = true;
            forcePause              = false;
            draggable               = true;

            EnableAutoRefresh(() => GuildHandler.RequestLeaderboard());
        }

        protected override void DrawContents(Rect rect)
        {
            float y = DialogLayout.DrawTitle(rect, KmhText.Get("KMH_GH_JoinGuild", "Join a guild"));

            // Never promises "instantly": an owner can require proximity to the hall, and that rule is not on the snapshot.
            y += DialogLayout.LabelWrapped(0f, y, rect.width,
                "<color=#A9AFB9>" + KmhText.Get("KMH_GuildPick_Intro", "Open guilds take you without an invite; invite-only guilds need one from a guild Moderator or above. " +
                "Some servers also require you to be near the guild's hall.") + "</color>") + 4f;

            _search = DialogLayout.SearchField(new Rect(0f, y, rect.width, 28f), _search, KmhText.Get("KMH_GuildPick_Search", "Search guilds"));
            y += 34f;

            List<GuildLeaderboardEntry> all = GuildLeaderboardCache.Snapshot?.Guilds;
            string q = (_search ?? "").Trim();
            List<GuildLeaderboardEntry> shown = _view.Get(all, q, () =>
            {
                List<GuildLeaderboardEntry> outList = new List<GuildLeaderboardEntry>();
                if (all != null)
                    foreach (GuildLeaderboardEntry g in all)
                        if (q.Length == 0 || g.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                            outList.Add(g);
                outList.Sort((a, b) => a.OpenJoin != b.OpenJoin ? (a.OpenJoin ? -1 : 1) : b.MemberCount.CompareTo(a.MemberCount));
                return outList;
            });

            Rect view = new Rect(0f, y, rect.width, DialogLayout.BodyHeight(rect, y));
            float rowH = 34f;
            Rect inner = new Rect(0f, 0f, view.width - 16f, Math.Max(shown.Count * rowH, view.height));
            Widgets.BeginScrollView(view, ref _scroll, inner);
            float yy = 0f;
            foreach (GuildLeaderboardEntry g in shown)
            {
                Rect row = new Rect(0f, yy, inner.width, rowH - 2f);
                if (yy % (rowH * 2) < rowH) Widgets.DrawLightHighlight(row);

                string tag = g.OpenJoin ? "<color=#4cc38a>" + KmhText.Get("KMH_GuildPick_TagOpen", "open") + "</color>"
                                        : "<color=#A9AFB9>" + KmhText.Get("KMH_GuildPick_TagInvite", "invite-only") + "</color>";
                string members = g.MemberCount == 1 ? KmhText.Get("KMH_GuildPick_MemberOne", "({0} member)", g.MemberCount)
                                                    : KmhText.Get("KMH_GuildPick_MemberMany", "({0} members)", g.MemberCount);
                DialogLayout.LabelTrunc(new Rect(6f, yy + 6f, inner.width - 100f, 22f),
                    $"<b>{KmhDisplayText.GuildName(g.Name)}</b>  <color=#A9AFB9>{members}</color>  {tag}");
                if (g.OpenJoin)
                {
                    if (Widgets.ButtonText(new Rect(inner.width - 84f, yy + 3f, 80f, 26f), KmhText.Get("KMH_Browser_Join", "Join")))
                    {
                        GuildHandler.TryJoin(g.Name);
                        Close();
                    }
                }
                yy += rowH;
            }
            if (shown.Count == 0)
                DialogLayout.LabelTrunc(new Rect(6f, 4f, inner.width - 12f, 22f), EmptyLabel(all));
            Widgets.EndScrollView();

            if (DialogLayout.DrawCloseButton(rect)) Close();
        }

        // Null means still loading; reading Count on it would throw and swap the dialog for the error panel.
        internal static string EmptyLabel(List<GuildLeaderboardEntry> all)
            => all == null ? "<color=#A9AFB9>" + KmhText.Get("KMH_GuildPick_Loading", "Loading guilds…") + "</color>"
             : all.Count == 0 ? "<color=#A9AFB9>" + KmhText.Get("KMH_Guild_PickerNone", "No guilds on this server yet. Create one in the Guild Hall.") + "</color>"
             : "<color=#A9AFB9>" + KmhText.Get("KMH_GuildPick_NoMatch", "No guild matches that search.") + "</color>";
    }
}
