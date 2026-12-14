using System;
using System.Collections.Generic;
using KMHPatch.Features.LinkedAccounts;
using KMHPatch.Features.Quests.Dto;
using KMHPatch.Features.Reputation;
using KMHPatch.UI;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Quests
{
    public class Dialog_KMHQuestBoard : Window_KMHBase
    {
        public override Vector2 InitialSize => KMHPatch.UI.DialogLayout.FitToScreen(900f, 620f);

        private Vector2  _scroll;

        private string _filter        = "";
        private bool   _onlyMine      = false;
        private bool   _onlyOpen      = true;
        private bool   _onlyGuild     = false;
        private bool   _onlyPersonal  = false;

        private List<QuestEntry> _visible;
        private object           _visibleSource;
        private string           _visibleFilter;
        private bool             _vcMine, _vcOpen, _vcGuild, _vcPersonal;

        public Dialog_KMHQuestBoard()
        {
            doCloseX                = true;
            absorbInputAroundWindow = true;
            forcePause              = false;
            draggable               = true;
            resizeable              = true;

            EnableAutoRefresh(() => { QuestHandler.RequestSnapshot(); Features.World.WorldHandler.RequestSnapshot(); });
            ReputationCache.RequestSnapshot();
            QuestCache.Updated += OnSnapshotUpdated;
        }

        public override void PostClose()
        {
            base.PostClose();
            QuestCache.Updated -= OnSnapshotUpdated;
        }

        private void OnSnapshotUpdated()
        {
            _visible = null;
            MarkRefreshed();
        }

        protected override Features.Discord.KmhActivity PresenceActivity => Features.Discord.KmhActivity.Quests;

        protected override void DrawContents(Rect rect)
        {
            float y = DialogLayout.DrawTitle(rect, KmhText.Get("KMH_Tab_QuestBoard", "Quest Board"), DialogLayout.LiveBadgeReserve);
            DialogLayout.DrawLiveBadge(rect, SecondsSinceRefresh, HasReceivedData, 0f);
            DialogLayout.DrawSectionDivider(rect, ref y);

            if (!QuestCache.HasSnapshot)
            {
                DialogLayout.LabelTrunc(new Rect(0f, y + 4f, rect.width, 20f),
                    "<color=#A9AFB9>" + LoadingText("quests", KmhText.Get("KMH_QuestB_Loading", "Loading quest board…")) + "</color>");
                if (DialogLayout.DrawCloseButton(rect)) Close();
                return;
            }

            QuestSnapshot s = QuestCache.Snapshot;

            Color oldCol = GUI.color;
            GUI.color = DialogLayout.MutedColor;
            DialogLayout.LabelTrunc(new Rect(0f, y, rect.width, 20f),
                KmhText.Get("KMH_QuestB_Stats", "Posted: {0}  |  Completed: {1}  |  Lifetime bounty: {2}",
                    s.LifetimeQuestsPosted, s.LifetimeQuestsCompleted, SilverFmt.Format(s.LifetimeBountySilverPaid)));
            GUI.color = oldCol;
            y += 24f;

            // Filter width is clamped, not fixed: against right-anchored buttons it overlaps below about 540px.
            string refresh = KmhText.Get("KMH_GH_Refresh", "Refresh"), postQuest = KmhText.Get("KMH_QuestB_PostQuest", "Post Quest");
            float toolbarBtnW = Mathf.Max(IconButton.WidthFor(refresh, false), IconButton.WidthFor(postQuest, true));
            float filterW = Mathf.Clamp(rect.width - toolbarBtnW * 2f - 12f, 120f, 320f);
            _filter = DialogLayout.SearchField(new Rect(0f, y, filterW, 28f), _filter, KmhText.Get("KMH_QuestB_Filter", "Filter by title, item, poster"));
            if (IconButton.Draw(new Rect(rect.width - toolbarBtnW, y, toolbarBtnW - 4f, 28f), KMHTextures.Post, postQuest))
            {
                Find.WindowStack.Add(new Dialog_KMHPostQuest());
            }
            if (Widgets.ButtonText(new Rect(rect.width - toolbarBtnW * 2f, y, toolbarBtnW - 4f, 28f), refresh))
            {
                QuestHandler.RequestSnapshot();
            }
            y += 32f;

            float cbx = 0f;
            cbx = DialogLayout.DrawTightCheckbox(cbx, y + 4f, KmhText.Get("KMH_QuestB_Mine", "My quests"),         ref _onlyMine);
            cbx = DialogLayout.DrawTightCheckbox(cbx, y + 4f, KmhText.Get("KMH_QuestB_OpenOnly", "Open only"),     ref _onlyOpen);
            cbx = DialogLayout.DrawTightCheckbox(cbx, y + 4f, KmhText.Get("KMH_QuestB_GuildOnly", "Guild only"),   ref _onlyGuild);
            cbx = DialogLayout.DrawTightCheckbox(cbx, y + 4f, KmhText.Get("KMH_QuestB_PersonalOnly", "Personal only"), ref _onlyPersonal);
            y += DialogLayout.ToolbarRowH;

            y = DrawGlobalQuests(rect, y);

            Rect listBox = new Rect(0f, y, rect.width, DialogLayout.BodyHeight(rect, y));
            Widgets.DrawMenuSection(listBox);
            DrawQuestList(listBox, s);

            if (DialogLayout.DrawCloseButton(rect)) Close();
        }

        private float DrawGlobalQuests(Rect rect, float y)
        {
            List<Features.World.Dto.ServerQuestDto> gqs = Features.World.WorldCache.ActiveServerQuests();
            if (gqs.Count == 0) return y;

            // Asked, never copied: a local duplicate of this height clips every banner row.
            float rowH   = Features.World.GlobalQuestRow.Height;
            int   shown  = Mathf.Min(gqs.Count, 3);
            float panelH = 24f + shown * (rowH + 2f) + 4f;
            Rect  panel  = new Rect(0f, y, rect.width, panelH);
            Widgets.DrawMenuSection(panel);

            float px = panel.x + 8f, pw = panel.width - 16f, py = panel.y + 4f;
            Color old = GUI.color;
            GUI.color = new Color(0.886f, 0.757f, 0.420f);
            DialogLayout.LabelTrunc(new Rect(px, py, Mathf.Max(0f, pw - 90f), DialogLayout.TextRowH),
                "<b>" + KmhText.Get("KMH_World_GlobalQuests", "Global Quests") + "</b>"
                + (gqs.Count > shown ? "  <color=#A9AFB9>" + KmhText.Get("KMH_QuestB_More", "(+{0} more)", gqs.Count - shown) + "</color>" : ""));
            GUI.color = old;

            if (Widgets.ButtonText(new Rect(px + pw - 86f, py - 2f, 86f, 20f), KmhText.Get("KMH_QuestB_AllInWorld", "All in World")))
                Find.WindowStack.Add(new Features.World.Dialog_KMHWorld());
            py += 22f;

            string me  = KmhSession.Me;
            long   now = DateTime.UtcNow.Ticks;
            for (int i = 0; i < shown; i++)
            {
                Features.World.GlobalQuestRow.Draw(new Rect(px, py, pw, rowH), gqs[i], me, now);
                py += rowH + 2f;
            }
            return y + panelH + 6f;
        }

        private void DrawQuestList(Rect box, QuestSnapshot s)
        {
            float rowH = DialogLayout.TextRowsH(3, 10f);

            string mine        = KmhSession.Me;
            string filterLower = (_filter ?? "").Trim().ToLower();

            bool inputsChanged =
                _visible == null
                || !ReferenceEquals(_visibleSource, s.Quests)
                || _visibleFilter != filterLower
                || _vcMine        != _onlyMine
                || _vcOpen        != _onlyOpen
                || _vcGuild       != _onlyGuild
                || _vcPersonal    != _onlyPersonal;

            if (inputsChanged)
            {
                List<QuestEntry> source = s.Quests ?? new List<QuestEntry>();
                List<QuestEntry> filtered = new List<QuestEntry>(source.Count);

                for (int j = 0; j < source.Count; j++)
                {
                    QuestEntry q = source[j];
                    if (q == null) continue;

                    if (_onlyMine)
                    {
                        bool isPoster  = KmhSession.Same(q.PosterUsername,    mine);
                        bool isClaimer = KmhSession.Same(q.ClaimedByUsername, mine);
                        if (!isPoster && !isClaimer) continue;
                    }
                    if (_onlyOpen && q.State != QuestEntry.StateOpen) continue;

                    bool isGuildPosted = IsGuildPosted(q);
                    if (_onlyGuild    && !isGuildPosted) continue;
                    if (_onlyPersonal &&  isGuildPosted) continue;

                    if (filterLower.Length > 0)
                    {
                        string title  = (q.Title             ?? "").ToLower();
                        string item   = (q.TargetItemDefName ?? "").ToLower();
                        string poster = (q.PosterUsername    ?? "").ToLower();
                        if (!title.Contains(filterLower) && !item.Contains(filterLower) && !poster.Contains(filterLower))
                            continue;
                    }

                    filtered.Add(q);
                }

                filtered.Sort((a, b) =>
                {
                    bool aOpen = a.State == QuestEntry.StateOpen;
                    bool bOpen = b.State == QuestEntry.StateOpen;
                    if (aOpen != bOpen) return aOpen ? -1 : 1;
                    return b.PostedUtcTicks.CompareTo(a.PostedUtcTicks);
                });

                _visible       = filtered;
                _visibleSource = s.Quests;
                _visibleFilter = filterLower;
                _vcMine        = _onlyMine;
                _vcOpen        = _onlyOpen;
                _vcGuild       = _onlyGuild;
                _vcPersonal    = _onlyPersonal;
            }

            List<QuestEntry> rows = _visible;
            long now = DateTime.UtcNow.Ticks;

            string empty = (s.Quests == null || s.Quests.Count == 0)
                ? "<color=#A9AFB9>" + KmhText.Get("KMH_QuestB_NoneYet", "No quests posted yet. Be the first!") + "</color>"
                : "<color=#A9AFB9>" + KmhText.Get("KMH_QuestB_NoMatch", "No quests match the filter.") + "</color>";

            DialogLayout.ScrollList(box, ref _scroll, rows.Count, rowH,
                (i, row) => DrawQuestRow(row, rows[i], now, mine), empty);
        }

        private static void DrawQuestRow(Rect row, QuestEntry q, long nowTicks, string mine)
        {
            Rect inner = row.ContractedBy(6f);
            const float reservedRight = 110f;
            float textW = inner.width - reservedRight;

            string stateTag = StateTag(q.State);
            string kindTag  = KindTag(q.Kind);

            string ownership = IsGuildPosted(q)
                ? $"<color=#82acff>{KmhDisplayText.GuildName(q.PosterTreasuryKey)}</color>"
                : "<color=#c4cad6>" + KmhText.Get("KMH_QuestB_Personal", "personal") + "</color>";
            string visTag = q.Visibility == QuestEntry.VisibilityGuildOnly
                ? "  <color=#f0c04f>" + KmhText.Get("KMH_GH_GuildOnly", "guild-only") + "</color>"
                : "";

            string poster = LinkedAccountsCache.Format(q.PosterUsername);   // Format() already renders empty as "(unknown)"

            Rect titleR = new Rect(inner.x, inner.y, textW, DialogLayout.TextRowH);
            DialogLayout.LabelTrunc(titleR,
                $"<b>#{q.Id}  {q.Title}</b>  {stateTag}{visTag}  <color=#A9AFB9>" + KmhText.Get("KMH_QuestB_KindBy", "{0} • by", kindTag)
                + $"</color> {poster}{ReputationCache.Badge(q.PosterUsername)} <color=#A9AFB9>•</color> {ownership}");
            if (!KmhSession.IsMe(q.PosterUsername)) KmhPlayerMenu.LinkRegion(titleR, q.PosterUsername);

            string detail;
            switch (q.Kind)
            {
                case QuestEntry.KindDeliverItem:
                    detail = KmhText.Get("KMH_QuestB_DetailDeliver", "Deliver {0}× {1}", q.TargetItemQty, ItemLabels.ResolveLabel(q.TargetItemDefName)) +
                             (q.TargetQualityIndex > 0 ? " (" + KmhText.Get("KMH_Want_QualityOrBetter", "{0} or better", UI.ItemKeys.QualityName(q.TargetQualityIndex)) + ")" : "");
                    if (!string.IsNullOrEmpty(q.TargetTreasuryKey)) detail += $"  →  {KmhDisplayText.GuildName(q.TargetTreasuryKey)}";
                    break;
                case QuestEntry.KindEscort:
                    detail = KmhText.Get("KMH_QuestB_DetailEscort", "Escort {0}  (tile {1} → {2})",
                        !string.IsNullOrEmpty(q.EscortTargetDescription) ? q.EscortTargetDescription : KmhText.Get("KMH_QuestB_EscortTarget", "target"),
                        q.EscortPickupTile, q.EscortDropoffTile);
                    break;
                case QuestEntry.KindDefend:
                    detail = KmhText.Get("KMH_QuestB_DetailDefend", "Defend tile {0} for {1} day(s)", q.DefendColonyTile, q.DefendDurationGameTicks / 60000L);
                    break;
                case QuestEntry.KindHunt:
                    detail = KmhText.Get("KMH_QuestB_DetailHunt", "Hunt {0}× {1}", q.HuntTargetCount, KmhDisplayText.Inert(q.HuntTargetDefName));
                    break;
                case QuestEntry.KindBuild:
                    detail = KmhText.Get("KMH_QuestB_DetailBuild", "Build {0}× {1} at tile {2}", q.BuildCount, q.BuildStructureDefName, q.BuildAtTile);
                    break;
                case QuestEntry.KindCustom:
                    detail = q.ReviewState == QuestEntry.ReviewPending ? KmhText.Get("KMH_QuestB_CustomPending", "Custom · proof submitted, awaiting review")
                                                                       : KmhText.Get("KMH_QuestB_CustomReviewed", "Custom · poster-reviewed");
                    break;
                default:
                    detail = KmhText.Get("KMH_QuestB_KindBounty", "Bounty");
                    break;
            }
            string desc = q.Description ?? "";
            if (desc.Length > 0)
            {
                string trimmed = desc.Length > 90 ? desc.Substring(0, 90) + "…" : desc;
                detail += "  ·  " + trimmed;
            }
            Color oldCol = GUI.color;
            GUI.color = new Color(0.85f, 0.85f, 0.85f);
            DialogLayout.LabelTrunc(new Rect(inner.x, inner.y + DialogLayout.TextRowH, textW, DialogLayout.TextRowH), detail);
            GUI.color = oldCol;

            string bounty = q.BountySilver > 0 ? $"<color=yellow>{SilverFmt.Format(q.BountySilver)}</color>"
                                               : "<color=#A9AFB9>" + KmhText.Get("KMH_QuestB_NoSilver", "no silver") + "</color>";
            int extraItems = q.BountyItems?.Count ?? 0;
            if (extraItems > 0) bounty += " + " + KmhText.Get("KMH_QuestB_ItemTypes", "{0} item type(s)", extraItems);

            string claimedBy = !string.IsNullOrEmpty(q.ClaimedByUsername)
                ? "  •  " + KmhText.Get("KMH_QuestB_ClaimedBy", "claimed by {0}", LinkedAccountsCache.Format(q.ClaimedByUsername))
                : "";
            string time = q.State == QuestEntry.StateOpen
                ? "  •  " + KmhText.Get("KMH_QuestB_ExpiresIn", "expires in {0}", DialogLayout.TimeRemainingShort(q.ExpiresUtcTicks, nowTicks))
                : "";

            GUI.color = DialogLayout.MutedColor;
            DialogLayout.LabelTrunc(new Rect(inner.x, inner.y + DialogLayout.TextRowH * 2f, textW, DialogLayout.TextRowH),
                KmhText.Get("KMH_QuestB_BountyLine", "Bounty: {0}", bounty) + claimedBy + time);
            GUI.color = oldCol;

            // These only fire mutation envelopes; authoritative state lands in the next snapshot push.
            float btnW = 100f;
            float btnsX = inner.xMax - btnW;
            Rect topBtn    = new Rect(btnsX, inner.y + 4f, btnW, 24f);
            Rect bottomBtn = new Rect(btnsX, inner.y + 32f, btnW, 24f);

            bool isPoster  = KmhSession.Same(q.PosterUsername,   mine);
            bool isClaimer = KmhSession.Same(q.ClaimedByUsername, mine);

            if (q.State == QuestEntry.StateOpen)
            {
                if (!isPoster)
                {
                    if (IconButton.Draw(topBtn, KMHTextures.Claim, KmhText.Get("KMH_QuestB_Claim", "Claim"))) QuestHandler.TryClaim(q.Id);
                }
                else
                {
                    if (IconButton.Draw(topBtn, KMHTextures.Cancel, KmhText.Get("KMH_Common_Cancel", "Cancel"))) QuestHandler.TryCancel(q.Id);
                }
            }
            else if (isClaimer && (q.State == QuestEntry.StateClaimed
                                   || q.State == QuestEntry.StateSubmitted
                                   || q.State == QuestEntry.StatePendingReview))
            {
                if (q.State == QuestEntry.StateClaimed)
                {
                    switch (q.Kind)
                    {
                        case QuestEntry.KindDeliverItem:
                        case QuestEntry.KindBounty:
                            if (IconButton.Draw(topBtn, KMHTextures.Submit, KmhText.Get("KMH_QuestB_Submit", "Submit"))) QuestHandler.TrySubmit(q.Id);
                            break;
                        case QuestEntry.KindCustom:
                            if (IconButton.Draw(topBtn, KMHTextures.Submit, KmhText.Get("KMH_QuestB_Proof", "Proof")))
                                Find.WindowStack.Add(new Dialog_KMHMultilineTextInput(
                                    title:        KmhText.Get("KMH_QuestB_ProofTitle", "Submit proof for review"),
                                    confirmLabel: KmhText.Get("KMH_QuestB_Submit", "Submit"),
                                    initial:      "",
                                    maxChars:     1024,
                                    rejectEmpty:  true,
                                    onConfirm:    s => QuestHandler.TrySubmitProof(q.Id, s, "")));
                            break;
                        default:
                            if (IconButton.Draw(topBtn, KMHTextures.Submit, KmhText.Get("KMH_QuestB_Report", "Report"))) QuestHandler.TryVerify(q.Id);
                            break;
                    }
                }
                // Abandoning costs reputation, server-side.
                if (IconButton.Draw(bottomBtn, KMHTextures.Cancel, KmhText.Get("KMH_QuestB_Abandon", "Abandon"))) QuestHandler.TryAbandon(q.Id);
            }
            else if (isPoster && (q.State == QuestEntry.StatePendingReview
                                  || (q.State == QuestEntry.StateSubmitted && q.Kind == QuestEntry.KindBounty)))
            {
                // Rejecting reopens the quest and costs the claimer reputation; left unreviewed, it reopens unpaid on timeout.
                if (IconButton.Draw(topBtn, KMHTextures.Approve, KmhText.Get("KMH_Quest_Review", "Review")))
                {
                    long id = q.Id;
                    bool submittedBounty = q.State == QuestEntry.StateSubmitted;
                    Find.WindowStack.Add(new FloatMenu(new List<FloatMenuOption>
                    {
                        new FloatMenuOption(KmhText.Get("KMH_Quest_ApprovePay", "Approve & pay bounty"), () =>
                        {
                            if (submittedBounty) QuestHandler.TryApprove(id); else QuestHandler.TryReview(id, true, "");
                        }),
                        new FloatMenuOption(KmhText.Get("KMH_Quest_RejectWithNote", "Reject (with note)"), () =>
                            Find.WindowStack.Add(new Dialog_KMHMultilineTextInput(
                                title:        KmhText.Get("KMH_Quest_RejectReason", "Reason for rejection"),
                                confirmLabel: KmhText.Get("KMH_Quest_Reject", "Reject"),
                                initial:      "",
                                maxChars:     256,
                                rejectEmpty:  false,
                                onConfirm:    s => QuestHandler.TryReview(id, false, s)))),
                    }));
                }
            }
        }

        private static bool IsGuildPosted(QuestEntry q)
            => !string.IsNullOrEmpty(q.PosterTreasuryKey)
            && !q.PosterTreasuryKey.StartsWith("_personal:", StringComparison.OrdinalIgnoreCase);

        private static string StateTag(string state)
        {
            switch (state)
            {
                case QuestEntry.StateOpen:      return "<color=#4cc38a>" + KmhText.Get("KMH_QuestB_StOpen", "OPEN") + "</color>";
                case QuestEntry.StateClaimed:   return "<color=yellow>" + KmhText.Get("KMH_QuestB_StClaimed", "CLAIMED") + "</color>";
                case QuestEntry.StateSubmitted: return "<color=cyan>" + KmhText.Get("KMH_QuestB_StSubmitted", "SUBMITTED") + "</color>";
                case QuestEntry.StateCompleted: return "<color=#A9AFB9>" + KmhText.Get("KMH_QuestB_StDone", "DONE") + "</color>";
                case QuestEntry.StateCancelled: return "<color=#A9AFB9>" + KmhText.Get("KMH_QuestB_StCancelled", "CANCELLED") + "</color>";
                case QuestEntry.StateExpired:   return "<color=#A9AFB9>" + KmhText.Get("KMH_QuestB_StExpired", "EXPIRED") + "</color>";
                case QuestEntry.StatePendingReview: return "<color=#f0c04f>" + KmhText.Get("KMH_QuestB_StReview", "REVIEW") + "</color>";
                default:                        return string.IsNullOrEmpty(state) ? "?" : state.ToUpper();
            }
        }

        private static string KindTag(string kind)
        {
            switch (kind)
            {
                case QuestEntry.KindBounty: return KmhText.Get("KMH_QuestB_KindBounty", "Bounty");
                case QuestEntry.KindEscort: return KmhText.Get("KMH_QuestB_KindEscort", "Escort");
                case QuestEntry.KindDefend: return KmhText.Get("KMH_QuestB_KindDefend", "Defend");
                case QuestEntry.KindHunt:   return KmhText.Get("KMH_QuestB_KindHunt", "Hunt");
                case QuestEntry.KindBuild:  return KmhText.Get("KMH_QuestB_KindBuild", "Build");
                case QuestEntry.KindCustom: return KmhText.Get("KMH_QuestB_KindCustom", "Custom");
                default:                    return KmhText.Get("KMH_Want_Deliver", "Deliver");
            }
        }
    }
}
