using System;
using System.Collections.Generic;
using KMHPatch.Features.Guilds;
using KMHPatch.Features.Guilds.Dto;
using KMHPatch.Features.LinkedAccounts;
using KMHPatch.Features.PlayerStats;
using UnityEngine;
using Verse;

namespace KMHPatch.UI
{
    // One picker for a guild invite (guildless players) and a recipient (every ranked player, online or not).
    public sealed class Dialog_KMHPlayerPicker : Window_KMHBase
    {
        public override Vector2 InitialSize => DialogLayout.FitToScreen(460f, 540f);

        private readonly string _title, _note, _pickLabel;
        private readonly Func<object> _source;
        private readonly Func<object, string, List<(string Name, string Label)>> _build;
        private readonly Func<object, string> _empty;
        private readonly Action<string> _onPick;
        private readonly KmhFilteredView<(string Name, string Label)> _view = new KmhFilteredView<(string Name, string Label)>();
        private Vector2 _scroll;
        private string _search = "";

        private Dialog_KMHPlayerPicker(string title, string note, string pickLabel, Func<object> source,
                                       Func<object, string, List<(string Name, string Label)>> build, Func<object, string> empty,
                                       Action<string> onPick)
        {
            _title = title; _note = note; _pickLabel = pickLabel;
            _source = source; _build = build; _empty = empty; _onPick = onPick;
            doCloseX                = true;
            absorbInputAroundWindow = true;
            forcePause              = false;
            draggable               = true;
        }

        // Offline players keep the invite until they respond; a name nobody lists can still be typed.
        public static void Invite(Action<string> onPick)
        {
            var d = new Dialog_KMHPlayerPicker(KmhText.Get("KMH_Picker_InviteTitle", "Invite a player"),
                                               KmhText.Get("KMH_Picker_InviteNote", "Players not in a guild. Offline players keep the invite until they respond."),
                                               KmhText.Get("KMH_Fed_Invite", "Invite"), () => GuildHandler.Invitables, Invitables, s => EmptyLine(s as List<InvitablePlayerDto>), onPick);
            d.EnableAutoRefresh(() => GuildHandler.RequestInvitables());
            Find.WindowStack.Add(d);
        }

        public static void Recipient(string title, Action<string> onPick)
        {
            try { PlayerStatsHandler.RequestSnapshot(); } catch { }
            Find.WindowStack.Add(new Dialog_KMHPlayerPicker(title, null, null, () => PlayerStatsCache.Entries, Ranked,
                                                            s => s == null ? LoadingPlayers : KmhText.Get("KMH_Picker_NoMatch", "No players match."), onPick));
        }

        protected override void DrawContents(Rect rect)
        {
            float y = DialogLayout.DrawTitle(rect, _title);
            if (_note == null) DialogLayout.DrawSectionDivider(rect, ref y);
            else y += DialogLayout.LabelWrapped(0f, y, rect.width, "<color=#A9AFB9>" + _note + "</color>") + 4f;

            bool byName = _pickLabel != null;
            _search = DialogLayout.SearchField(new Rect(0f, y, byName ? rect.width - 118f : rect.width, 28f), _search, KmhText.Get("KMH_Picker_Search", "Search players"));
            if (byName && Widgets.ButtonText(new Rect(rect.width - 110f, y, 110f, 28f), KmhText.Get("KMH_Picker_ByName", "By name")))
                Find.WindowStack.Add(new Dialog_KMHTextInput(title: KmhText.Get("KMH_Picker_ByNameTitle", "Invite by exact name"), confirmLabel: _pickLabel, initial: _search ?? "",
                                                             maxChars: 64, rejectEmpty: true, onConfirm: Pick));
            y += 34f;

            object src = _source();
            string q = (_search ?? "").Trim();
            List<(string Name, string Label)> rows = _view.Get(src, q, () => _build(src, q));
            Rect box = new Rect(0f, y, rect.width, DialogLayout.BodyHeight(rect, y));
            Widgets.DrawMenuSection(box);
            // Only rows in view are drawn: a big server lists hundreds of players.
            DialogLayout.ScrollList(box, ref _scroll, rows.Count, 30f, (i, row) => DrawRow(row, rows[i]),
                                    rows.Count == 0 ? "<color=#A9AFB9>" + _empty(src) + "</color>" : null);

            if (DialogLayout.DrawCloseButton(rect)) Close();
        }

        private void DrawRow(Rect row, (string Name, string Label) p)
        {
            Rect inner = row.ContractedBy(4f);
            float button = _pickLabel == null ? 0f : 84f;
            DialogLayout.LabelTrunc(new Rect(inner.x, inner.y, inner.width - button, inner.height), p.Label, TextAnchor.MiddleLeft);
            bool picked = _pickLabel == null ? Widgets.ButtonInvisible(row)
                                             : Widgets.ButtonText(new Rect(inner.xMax - 80f, inner.y, 80f, inner.height), _pickLabel);
            if (picked) Pick(p.Name);
        }

        private void Pick(string name)
        {
            _onPick?.Invoke(name);
            Close();
        }

        private static string LoadingPlayers => KmhText.Get("KMH_Picker_Loading", "Loading players…");

        internal static string EmptyLine(List<InvitablePlayerDto> all)
            => all == null ? LoadingPlayers
             : all.Count == 0 ? KmhText.Get("KMH_Picker_AllInGuild", "Everyone this server knows is already in a guild.")
             : KmhText.Get("KMH_Picker_NoGuildless", "No guildless player matches that search.");

        private static List<(string Name, string Label)> Invitables(object src, string q)
        {
            var rows = new List<(string Name, string Label)>();
            if (src is List<InvitablePlayerDto> all)
                foreach (InvitablePlayerDto p in all)
                    if (!string.IsNullOrEmpty(p?.Username) && (q.Length == 0 || p.Username.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                        rows.Add((p.Username, (p.Online ? "<color=#4cc38a>●</color> " : "<color=#A9AFB9>●</color> ")
                                              + KmhDisplayText.InertLine(p.Username, 48) + (p.Online ? "" : "  <color=#A9AFB9>(offline)</color>")));
            return rows;
        }

        // A name or the linked Discord name matches; this player is left out of their own list.
        private static List<(string Name, string Label)> Ranked(object src, string q)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var names = new List<string>();
            string me = KmhSession.Me, flt = q.ToLowerInvariant();
            if (src is List<Features.PlayerStats.Dto.PlayerLeaderboardEntry> entries)
                foreach (var e in entries)
                {
                    string u = e?.Username;
                    if (string.IsNullOrEmpty(u) || KmhSession.Same(u, me) || !seen.Add(u)) continue;
                    if (flt.Length > 0 && !u.ToLowerInvariant().Contains(flt)
                        && !(LinkedAccountsCache.DiscordNameFor(u) ?? "").ToLowerInvariant().Contains(flt)) continue;
                    names.Add(u);
                }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names.ConvertAll(u => (u, LinkedAccountsCache.Format(u)));
        }
    }
}
