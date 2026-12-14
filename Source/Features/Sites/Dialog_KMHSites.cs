using System;
using System.Collections.Generic;
using System.Linq;
using KMHPatch.Features.Guilds;
using KMHPatch.Features.LinkedAccounts;
using KMHPatch.Features.Sites.Dto;
using KMHPatch.UI;
using RimWorld;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Sites
{
    // Every production stat comes straight from the server snapshot.
    public class Dialog_KMHSites : Window_KMHBase
    {
        public override Vector2 InitialSize => KMHPatch.UI.DialogLayout.FitToScreen(820f, 600f);

        private Vector2 _scroll;

        public Dialog_KMHSites()
        {
            doCloseX = true; absorbInputAroundWindow = true; draggable = true; resizeable = true;
            // The base ticks this once per frame; a countdown in the draw runs twice a frame and over-polls.
            EnableAutoRefresh(() => SiteHandler.RequestSnapshot());
        }

        protected override Features.Discord.KmhActivity PresenceActivity => Features.Discord.KmhActivity.Sites;

        // Before the first snapshot nothing says sites are off, so the button stays.
        internal static bool OffersBuild(SiteSnapshot snap) => snap == null || snap.AllowCustomSites;

        internal static bool OutputBlocked(SiteEntry s) => s != null && !s.IsProducing && (s.BlockedOutput || s.PausedReason == "output_blocked");

        protected override void DrawContents(Rect rect)
        {
            float y = DialogLayout.DrawTitle(rect, KmhText.Get("KMH_Tab_Sites", "Sites"));

            SiteSnapshot snap = SiteCache.Snapshot;
            string buildHere = KmhText.Get("KMH_SitesUi_BuildHere", "Build site here"), refresh = KmhText.Get("KMH_GH_Refresh", "Refresh");
            float tbW = Mathf.Max(IconButton.WidthFor(refresh, false), IconButton.WidthFor(buildHere, true));
            // A server with custom sites off refuses every build, so the button would only lead to a refusal.
            if (OffersBuild(snap) && IconButton.Draw(new Rect(rect.width - tbW, y, tbW - 4f, 28f), KMHTextures.Post, buildHere))
                Find.WindowStack.Add(new Dialog_KMHBuildSite());
            if (Widgets.ButtonText(new Rect(rect.width - tbW * 2f, y, tbW - 4f, 28f), refresh))
                SiteHandler.RequestSnapshot();
            y += 34f;
            DialogLayout.DrawSectionDivider(rect, ref y);

            if (snap == null)
            {
                DialogLayout.LabelTrunc(new Rect(0f, y, rect.width, 24f), WaitedTooLong
                    ? KmhText.Get("KMH_Sites_NoAnswer", "The server has not sent its sites yet. Press Refresh; if nothing comes, reconnect.")
                    : KmhText.Get("KMH_SitesUi_Loading", "Loading sites…"));
                return;
            }
            if (!snap.AllowCustomSites)
            {
                DialogLayout.LabelTrunc(new Rect(0f, y, rect.width, 22f), "<color=#f0c04f>" + KmhText.Get("KMH_SitesUi_CustomOff", "Custom sites are disabled on this server.") + "</color>");
                y += 22f;
            }
            else
            {
                // Wrapped and measured: fixed one-line labels cut the sentence off in a normal-sized window.
                string intro = "<color=#A9AFB9>" + KmhText.Get("KMH_SitesUi_Intro", "Send a caravan to a site's tile and assign a colonist: they work there, away from "
                             + "your colony, and earn real skill XP. Recall brings them back to a caravan at the tile. "
                             + "Buildings add production, housing or storage to a site you own.") + "</color>";
                Text.Font = GameFont.Small;
                float introH = Text.CalcHeight(intro, rect.width);
                Widgets.Label(new Rect(0f, y, rect.width, introH), intro);
                y += introH + 2f;
            }

            if (snap.Sites.Count == 0)
            {
                DialogLayout.LabelTrunc(new Rect(0f, y + 24f, rect.width, 24f), snap.AllowCustomSites
                    ? KmhText.Get("KMH_SitesUi_NoneYet", "No sites visible to you yet. Build one with the button above.")
                    : KmhText.Get("KMH_Sites_NoneDisabled", "No sites visible to you, and this server does not let players build new ones."));
                return;
            }

            string mine = KmhSession.Me;
            List<SiteEntry> sites = Ordered(snap, mine);
            // Five text lines, floored at the button stack so a small font cannot shrink the row under its buttons.
            float stackH = AnyRowNeedsFifthSlot(sites, mine, PerPlayerLimit) ? ButtonStackH + BtnPitch : ButtonStackH;
            float rowH = Mathf.Max(DialogLayout.TextRowsH(5, 10f), stackH);
            Rect view = new Rect(0f, y, rect.width, Mathf.Max(DialogLayout.MinBodyHeight, rect.height - y - 6f));
            Rect content = new Rect(0f, 0f, Mathf.Max(1f, view.width - DialogLayout.ScrollbarReserveWidth), sites.Count * rowH);
            Widgets.BeginScrollView(view, ref _scroll, content);
            DialogLayout.VisibleRange(_scroll, view.height, rowH, sites.Count, out int first, out int last);
            for (int i = first; i < last; i++)
            {
                DrawRow(new Rect(0f, i * rowH, content.width, rowH - 4f), sites[i], mine);
            }
            Widgets.EndScrollView();
        }

        private List<SiteEntry> _ordered;
        private SiteSnapshot _orderedFor;
        private string _orderedMine;

        private List<SiteEntry> Ordered(SiteSnapshot snap, string mine)
        {
            if (_ordered != null && ReferenceEquals(snap, _orderedFor) && _orderedMine == mine) return _ordered;
            _orderedFor = snap; _orderedMine = mine;
            _ordered = snap.Sites.Select((s, i) => (s, i))
                .OrderBy(t => string.Equals(t.s.OwnerUsername, mine, StringComparison.OrdinalIgnoreCase) ? 0 : SiteWorkerKey.Works(t.s, mine) ? 1 : 2)
                .ThenBy(t => t.i).Select(t => t.s).ToList();
            return _ordered;
        }

        private void DrawRow(Rect r, SiteEntry s, string mine)
        {
            Widgets.DrawMenuSection(r);
            Rect inner = r.ContractedBy(8f);

            bool isOwner  = SiteOwnershipClient.CanManage(s, mine);
            // Held pawn first: tile-authoritative, so it survives a reload or a username mismatch.
            bool heldHere      = WorkerHolding?.IsHoldingAtTile(s.Tile) == true;
            WorkerProgressDto myWp = SiteWorkerKey.Any(s, mine);
            bool wpHasPawn     = myWp != null && myWp.PawnLoadId > 0 && !myWp.Legacy;
            bool serverListsMe = SiteWorkerKey.Works(s, mine);
            bool hasPawnLink   = heldHere || wpHasPawn;
            bool isWorker      = hasPawnLink || serverListsMe;

            if (SiteLabels.IsOutpost(s) && !SiteOwnershipClient.IsPlayerControlled(s))
            { DrawOutpostRow(inner, s); return; }

            // A just-captured outpost produces nothing yet, so the ordinary row would read as an empty broken site.
            if (SiteLabels.IsOutpost(s) && s.OutpostState == SiteEntry.OutpostCaptured && string.IsNullOrEmpty(s.ItemDefName))
            { DrawCapturedSetupRow(inner, s, isOwner); return; }

            // Measured from the button column, so text can never run under it.
            float textW = Mathf.Max(60f, inner.width - BtnW - 12f);

            string owner = SiteLabels.Controller(s);
            DialogLayout.LabelTrunc(new Rect(inner.x, inner.y, textW, DialogLayout.TextRowH),
                $"<b>{SiteLabels.Kind(s)}</b> <color=#A9AFB9>·</color> {ItemLabels.ResolveLabel(s.ItemDefName)} <color=#A9AFB9>· {KmhText.Get("KMH_SitesUi_RowTierTileBy", "T{0} · tile {1} · by", s.OutputTier, s.Tile)}</color> {owner}  {AccessTag(s.AccessMode)}");
            string heritage = SiteLabels.HeritageLine(s);
            if (!string.IsNullOrEmpty(heritage))
                DialogLayout.LabelTrunc(new Rect(inner.x, inner.y + DialogLayout.TextRowH * 4f, textW, DialogLayout.TextRowH), heritage);

            // Paused sites never show a bogus cycle time.
            bool blocked = OutputBlocked(s);
            string pausedHint = s.IsProducing ? null
                : blocked ? KmhText.Get("KMH_Sites_PausedBlockedHint", "This server's rules no longer allow what this site produces. Its owner can pick another output.")
                : KmhText.Get("KMH_Sites_PausedHint", "Send a caravan to tile {0} and assign a colonist.", s.Tile);
            string prodLine = !s.IsProducing
                ? $"<color=#f0c04f>{(blocked ? KmhText.Get("KMH_Sites_PausedBlocked", "Paused, output not allowed") : KmhText.Get("KMH_SitesWork_PausedNoWorkers", "Paused, no workers"))}</color> <color=#A9AFB9>· {KmhText.Get("KMH_SitesWork_PausedStats", "{0}/cycle · {1}/{2} workers", s.BaseAmountPerCycle, s.ActiveWorkerCount, s.MaxWorkers)}</color>"
                : $"<color=#c4cad6>{KmhText.Get("KMH_SitesWork_ProducingStats", "{0}/cycle × {1}{2} · ~{3} min/cycle · {4}/{5} workers", s.BaseAmountPerCycle, s.ProductionMultiplier.ToString("0.00"), OutputCapTag(s), s.EffectiveCycleMinutes.ToString("0"), s.ActiveWorkerCount, s.MaxWorkers)}</color>";
            Rect prodRect = new Rect(inner.x, inner.y + DialogLayout.TextRowH, textW, DialogLayout.TextRowH);
            DialogLayout.LabelTrunc(prodRect, prodLine);
            if (s.IsProducing && Mouse.IsOver(prodRect)) TooltipHandler.TipRegion(prodRect, OutputTip(s));   // build on hover only
            else if (pausedHint != null) TooltipHandler.TipRegion(prodRect, pausedHint);

            string myPawn = WorkerPawn(s, mine);
            if (string.IsNullOrEmpty(myPawn) && heldHere) myPawn = WorkerHolding.HeldPawnAtTile(s.Tile)?.Name?.ToStringShort ?? "";
            string who = string.IsNullOrEmpty(myPawn) ? KmhText.Get("KMH_SitesWork_YourColonist", "Your colonist") : myPawn;
            int perPlayer = PerPlayerLimit;
            int onRoll = OnRoll(s, mine);
            bool several = onRoll > 1;
            string tally = perPlayer > 0 && onRoll > 0 ? " · " + KmhText.Get("KMH_SitesWork_Tally", "{0}/{1} yours", onRoll, perPlayer) : "";
            bool paused = myWp != null && !string.IsNullOrEmpty(myWp.BlockedReason);
            string roleLine;
            if (hasPawnLink)
                roleLine = paused
                    ? "<color=#f0c04f>" + (several
                        ? KmhText.Get("KMH_SitesWork_AwayMany", "{0} and {1} more are away at this site (paused) · {2}", who, onRoll - 1, DestLabel(WorkerDest(s, mine)))
                        : KmhText.Get("KMH_SitesWork_AwayOne", "{0} is away at this site (paused) · {1}", who, DestLabel(WorkerDest(s, mine)))) + tally + "</color>"
                    : "<color=#82acff>" + (several
                        ? KmhText.Get("KMH_SitesWork_WorkingMany", "{0} and {1} more are working at this site (away from home) · lvl {2} · {3}", who, onRoll - 1, WorkerLevel(s, mine), DestLabel(WorkerDest(s, mine)))
                        : KmhText.Get("KMH_SitesWork_WorkingOne", "{0} is working at this site (away from home) · lvl {1} · {2}", who, WorkerLevel(s, mine), DestLabel(WorkerDest(s, mine)))) + tally + "</color>";
            else if (serverListsMe)
                roleLine = "<color=#f0c04f>" + KmhText.Get("KMH_SitesUi_ClaimCleanup", "Worker claim needs cleanup - no pawn is here. Use Clear claim.") + "</color>";
            else
                roleLine = isOwner ? "<color=#4cc38a>" + KmhText.Get("KMH_SitesUi_YouOwn", "You own this") + "</color>" : "";
            DialogLayout.LabelTrunc(new Rect(inner.x, inner.y + DialogLayout.TextRowH * 2f, textW, DialogLayout.TextRowH), roleLine);

            string roster = WorkerRoster(s);
            Rect rosterRect = new Rect(inner.x, inner.y + DialogLayout.TextRowH * 3f, textW, DialogLayout.TextRowH);
            if (!string.IsNullOrEmpty(roster))
                DialogLayout.LabelTrunc(rosterRect, "<color=#A9AFB9>" + KmhText.Get("KMH_SitesUi_Workers", "Workers: {0}", roster) + "</color>");
            // Its own line when the roster leaves it free, rather than the cut-off tail of the production line.
            else if (pausedHint != null)
                DialogLayout.LabelTrunc(rosterRect, $"<color=#A9AFB9>{pausedHint}</color>");

            // Four slots: an owner working their own site needs Recall, Reward, Buildings and Remove at once.
            float bx = inner.xMax - BtnW;
            Rect r0 = new Rect(bx, inner.y, BtnW, BtnH);
            Rect r1 = new Rect(bx, inner.y + BtnPitch, BtnW, BtnH);
            Rect r2 = new Rect(bx, inner.y + BtnPitch * 2f, BtnW, BtnH);
            Rect r3 = new Rect(bx, inner.y + BtnPitch * 3f, BtnW, BtnH);

            if (isWorker)
            {
                // Both labels drop the server claim; only the Recall path also returns a held pawn.
                string label = hasPawnLink ? RowButton(0) : RowButton(1);
                if (IconButton.Draw(r0, KMHTextures.Cancel, label)) RecallWorker(s);
                if (IconButton.Draw(r1, KMHTextures.Treasury, RowButton(2))) ShowDestMenu(s.Tile, s, mine);
                if (isOwner)
                {
                    if (IconButton.Draw(r2, KMHTextures.Post, RowButton(3))) OpenBuildings(s.Tile);
                    if (IconButton.Draw(r3, KMHTextures.Cancel, RowButton(4))) RequestRemoveSite(s);
                }
            }
            else if (isOwner)
            {
                if (IconButton.Draw(r1, KMHTextures.Post, RowButton(3))) OpenBuildings(s.Tile);
                if (IconButton.Draw(r2, KMHTextures.Cancel, RowButton(4))) RequestRemoveSite(s);
            }

            bool canAssign = (isOwner || s.AccessMode != SiteEntry.AccessPrivate) && AssignRefusal(s, mine, perPlayer).Length == 0;
            int slot = AssignSlot(isWorker, isOwner, canAssign, inner.height >= BtnPitch * 4f + BtnH - 0.5f);
            if (slot >= 0 && IconButton.Draw(new Rect(bx, inner.y + BtnPitch * slot, BtnW, BtnH), KMHTextures.Claim, RowButton(5)))
                PickWorkerPawn(s);
        }

        // Where Assign goes, or -1. A player already working the site keeps it until one of the server's limits is reached.
        internal static int AssignSlot(bool isWorker, bool isOwner, bool canAssign, bool fifthSlotFits)
            => !canAssign ? -1
             : !isWorker ? 0
             : !isOwner ? 2
             : fifthSlotFits ? 4 : -1;

        // -1 when the server is too old to say; it still refuses past its own limit, with its own reason.
        private static int PerPlayerLimit => SiteCache.Snapshot?.WorkersPerPlayerPerSite ?? -1;

        // The server's MineCount: every row of this player's on the roll, away and legacy ones included.
        internal static int OnRoll(SiteEntry s, string user)
        {
            if (s?.Workers == null || string.IsNullOrEmpty(user)) return 0;
            int n = 0;
            foreach (string w in s.Workers) if (SiteWorkerKey.IsOwnedBy(w, user)) n++;
            return n;
        }

        // JoinWorker's limit checks in its order and words; "" means the server would take this colonist.
        internal static string AssignRefusal(SiteEntry s, string user, int perPlayer, int pawnLoadId = -1)
        {
            if (s == null) return KmhText.Get("KMH_SitesWork_NoSite", "No site on that tile.");
            WorkerProgressDto own = null;
            if (pawnLoadId > 0) s.WorkerProgress?.TryGetValue(SiteWorkerKey.For(user, pawnLoadId), out own);
            // A colonist already on the roll keeps its own place, so only a free slot matters for its return.
            if (own != null)
                return own.IsActivePawnWorker || s.ActiveWorkerCount < s.MaxWorkers ? ""
                     : KmhText.Get("KMH_SitesWork_FullWaits", "This site is full ({0} workers) - your colonist waits until a slot frees.", s.MaxWorkers);
            if (perPlayer > 0 && OnRoll(s, user) >= perPlayer) return KmhText.Get("KMH_SitesWork_PerPlayer", "You already have {0} colonist(s) on this site.", perPlayer);
            if (s.ActiveWorkerCount >= s.MaxWorkers) return KmhText.Get("KMH_SitesWork_Full", "This site is full ({0} workers).", s.MaxWorkers);
            return "";
        }

        // An owner working their own site who may still add a colonist needs Recall, Reward, Buildings, Remove and Assign.
        private static bool AnyRowNeedsFifthSlot(List<SiteEntry> sites, string mine, int perPlayer)
        {
            foreach (SiteEntry s in sites)
                if (SiteWorkerKey.Works(s, mine) && SiteOwnershipClient.CanManage(s, mine) && AssignRefusal(s, mine, perPlayer).Length == 0)
                    return true;
            return false;
        }

        private static void OpenBuildings(int tile) => Find.WindowStack.Add(new Dialog_KMHSiteBuildings(tile));

        // Shared by the row measurement and the row draw so the two cannot drift apart.
        private const float BtnH = 22f, BtnPitch = 26f;
        private const float ButtonStackH = BtnPitch * 3f + BtnH + 20f;

        private static readonly (string Key, string English)[] RowButtonLabels =
        {
            ("KMH_SitesRow_RecallPawn", "Recall pawn"), ("KMH_SitesRow_ClearClaim", "Clear claim"), ("KMH_SitesRow_RewardTo", "Reward to"),
            ("KMH_SitesRow_Buildings", "Buildings"), ("KMH_SitesRow_RemoveSite", "Remove site"), ("KMH_SitesRow_AssignPawn", "Assign pawn"),
        };

        private static string RowButton(int i) => KmhText.Get(RowButtonLabels[i].Key, RowButtonLabels[i].English);

        // Sized from the widest label, once: Text.CalcSize is OnGUI-only and this runs per row per frame.
        private static float _btnW;
        private static float BtnW
        {
            get
            {
                if (_btnW <= 0f)
                {
                    float w = 0f;
                    for (int i = 0; i < RowButtonLabels.Length; i++) w = Mathf.Max(w, IconButton.WidthFor(RowButton(i)));
                    _btnW = Mathf.Clamp(Mathf.Ceil(w), 100f, 190f);
                }
                return _btnW;
            }
        }

        private static WorldComponent_KMHSiteWorkers WorkerHolding => WorldComponent_KMHSiteWorkers.Instance;

        // The server's refusals the client can already see, asked before anyone is recalled for nothing.
        internal static string RemoveRefusal(SiteEntry s, string myGuildRank)
        {
            if (s?.StoredItems != null && s.StoredItems.Values.Any(q => q > 0))
                return KmhText.Get("KMH_SitesWork_RemoveStored", "Collect this site's stored goods before removing it.");
            // An unknown rank (guild not loaded yet) is left to the server.
            if (s != null && SiteOwnershipClient.KindOf(s) == SiteEntry.OwnerGuildKind && !string.IsNullOrEmpty(myGuildRank)
                && !OfficerOrAbove(myGuildRank))
                return KmhText.Get("KMH_SitesWork_RemoveOfficer", "Only a guild officer or above can remove a guild site.");
            return "";
        }

        private static bool OfficerOrAbove(string rank)
            => string.Equals(rank, Guilds.Dto.GuildMemberDto.RankOfficer, StringComparison.OrdinalIgnoreCase)
            || string.Equals(rank, Guilds.Dto.GuildMemberDto.RankAdmin, StringComparison.OrdinalIgnoreCase)
            || string.Equals(rank, Guilds.Dto.GuildMemberDto.RankOwner, StringComparison.OrdinalIgnoreCase);

        private static string MyGuildRank()
        {
            string mine = KmhSession.Me;
            if (string.IsNullOrEmpty(mine) || GuildCache.Guild?.Members == null) return null;
            foreach (Guilds.Dto.GuildMemberDto m in GuildCache.Guild.Members)
                if (m != null && KmhSession.Same(m.Username, mine)) return m.Rank;
            return null;
        }

        private static void RequestRemoveSite(SiteEntry s)
        {
            string refusal = RemoveRefusal(s, MyGuildRank());
            if (refusal.Length > 0) { Notifications.KmhNotifications.Rejected(refusal); return; }
            ConfirmRemoveSite(s.Tile);
        }

        private static void ConfirmRemoveSite(int tile)
            => Find.WindowStack.Add(Verse.Dialog_MessageBox.CreateConfirmation(
                KmhText.Get("KMH_SitesUi_RemoveConfirm", "Remove this site? Any colonist working inside is recalled to a caravan at the site tile first."),
                () =>
                {
                    // A colonist still inside keeps the site: removing it would leave that colonist with nowhere to return from.
                    if (RecallMineAt(tile).Count > 0) return;
                    SiteHandler.TryCancel(tile);
                }));

        // Tile-based, not username-based, so it still works when a reconnect changed the session name.
        // Returns the colonists that could not come out; their claims must stay.
        private static List<int> RecallMineAt(int tile)
        {
            string where = "";
            List<int> stuck = new List<int>();
            int back = WorkerHolding?.RecallAllAtTile(tile, out where, out stuck) ?? 0;
            if (back == 1) Notifications.KmhNotifications.Positive(KmhText.Get("KMH_SitesWork_BackOne", "Your colonist returned to {0}.", where));
            else if (back > 1) Notifications.KmhNotifications.Positive(KmhText.Get("KMH_SitesWork_BackMany", "{0} colonists returned to {1}.", back, where));
            if (stuck.Count > 0)
                Notifications.KmhNotifications.Negative(KmhText.Get("KMH_SitesWork_StuckMany", "{0} colonist(s) could not leave the site yet and keep working there - try again.", stuck.Count));
            return stuck ?? new List<int>();
        }

        // Every claim of mine here except those whose colonist is still inside.
        private static void LeaveAllBut(SiteEntry s, string mine, List<int> stuck)
        {
            if (stuck.Count == 0) { SiteHandler.TryLeave(s.Tile); return; }
            foreach (KeyValuePair<string, WorkerProgressDto> kv in SiteWorkerKey.Mine(s, mine))
                if (!stuck.Contains(kv.Value.PawnLoadId)) SiteHandler.TryLeave(s.Tile, kv.Value.PawnLoadId);
        }

        // One colonist or all of them: recalling the whole crew by accident is not recoverable in one click.
        private static void RecallWorker(SiteEntry s)
        {
            string mine = KmhSession.Me;
            List<KeyValuePair<string, WorkerProgressDto>> rows = SiteWorkerKey.Mine(s, mine);
            if (rows.Count <= 1)
            {
                LeaveAllBut(s, mine, RecallMineAt(s.Tile));
                return;
            }

            var opts = new List<FloatMenuOption>();
            foreach (KeyValuePair<string, WorkerProgressDto> kv in rows)
            {
                WorkerProgressDto wp = kv.Value;
                string who = string.IsNullOrEmpty(wp.PawnName) ? KmhText.Get("KMH_SitesWork_Unnamed", "Unnamed colonist") : PawnName(wp);
                int loadId = wp.PawnLoadId;
                opts.Add(new FloatMenuOption(KmhText.Get("KMH_SitesWork_RecallOne", "Recall {0}", who), () => RecallOne(s, mine, loadId)));
            }
            opts.Add(new FloatMenuOption(KmhText.Get("KMH_SitesWork_RecallAll", "Recall all {0}", rows.Count), () => LeaveAllBut(s, mine, RecallMineAt(s.Tile))));
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private static void RecallOne(SiteEntry s, string mine, int pawnLoadId)
        {
            Pawn pawn = null;
            foreach (Pawn p in WorkerHolding?.HeldPawnsFor(s.Tile, mine) ?? new List<Pawn>())
                if (p != null && p.thingIDNumber == pawnLoadId) { pawn = p; break; }
            // Held but not brought out: the claim stays, or the colonist would sit inside a site that no longer counts it.
            if (pawn != null)
            {
                if (WorkerHolding?.Recall(s.Tile, mine, out string where, pawn) != true)
                {
                    Notifications.KmhNotifications.Negative(KmhText.Get("KMH_SitesWork_StuckOne", "{0} could not leave the site yet and keeps working there - try again.",
                        pawn.Name?.ToStringShort ?? KmhText.Get("KMH_SitesWork_YourColonist", "Your colonist")));
                    return;
                }
                if (!string.IsNullOrEmpty(where))
                    Notifications.KmhNotifications.Positive(KmhText.Get("KMH_SitesWork_BackNamed", "{0} returned to {1}.",
                        pawn.Name?.ToStringShort ?? KmhText.Get("KMH_SitesWork_YourColonist", "Your colonist"), where));
            }
            SiteHandler.TryLeave(s.Tile, pawnLoadId);
        }

        // No account-level fallback: a site needs a real pawn that arrived by caravan.
        private static void PickWorkerPawn(SiteEntry s)
        {
            List<Pawn> pawns = PawnsAtSiteTile(s.Tile);
            if (pawns.Count == 0)
            {
                Notifications.KmhNotifications.Rejected(KmhText.Get("KMH_SitesUi_SendCaravan", "Send a caravan to this site's tile (world tile {0}), then assign a colonist.", s.Tile));
                return;
            }
            SkillDef skill = DefDatabase<SkillDef>.GetNamedSilentFail(s.RelevantSkillDef);
            List<FloatMenuOption> opts = new List<FloatMenuOption>();
            foreach (Pawn p in pawns)
            {
                Pawn pawn = p;
                int lvl = skill != null ? (pawn.skills?.GetSkill(skill)?.Level ?? 0) : 0;
                string name = pawn.Name?.ToStringShort ?? pawn.LabelShortCap;
                opts.Add(new FloatMenuOption($"{name}  ({s.RelevantSkillDef} {lvl})", () => AssignWorker(s, pawn, lvl, name)));
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        // If holding the pawn fails, the tag-only assignment still stands so the worker keeps counting.
        private static void AssignWorker(SiteEntry s, Pawn pawn, int level, string name)
        {
            string mine = KmhSession.Me;
            // The server owns both caps; this only saves a pointless round trip, and the pawn stays in its caravan.
            string refusal = AssignRefusal(s, mine, PerPlayerLimit, pawn.thingIDNumber);
            if (refusal.Length > 0)
            {
                Notifications.KmhNotifications.Rejected(refusal);
                return;
            }

            // Asked first, moved inside on the server's yes (SiteAssignments): a refusal or a lost request strands nobody.
            if (!SiteHandler.TryJoin(s.Tile, level, name, pawn.thingIDNumber, present: true)) return;
            SiteAssignments.Expect(s.Tile, mine, pawn, name, Time.realtimeSinceStartup);
            Notifications.KmhNotifications.Neutral(KmhText.Get("KMH_SitesWork_Assigning", "Assigning {0}…", name));
        }

        private static List<Pawn> PawnsAtSiteTile(int tile)
        {
            List<Pawn> outList = new List<Pawn>();
            try
            {
                foreach (RimWorld.Planet.Caravan car in Find.WorldObjects.Caravans)
                {
                    if (car == null || !car.IsPlayerControlled || car.Tile != tile) continue;
                    foreach (Pawn p in car.PawnsListForReading)
                        if (p?.IsColonist == true && !p.Dead) outList.Add(p);
                }
            }
            catch { }
            return outList;
        }

        private static string WorkerPawn(SiteEntry s, string user)
        {
            var names = new List<string>();
            foreach (KeyValuePair<string, WorkerProgressDto> kv in SiteWorkerKey.Mine(s, user))
                if (!string.IsNullOrEmpty(kv.Value.PawnName)) names.Add(PawnName(kv.Value));
            return string.Join(", ", names);
        }

        // Named by the worker's own client and shown to everyone looking at the site.
        internal static string PawnName(WorkerProgressDto wp) => UI.KmhDisplayText.Inert(wp?.PawnName ?? "", 48);

        private static string WorkerRoster(SiteEntry s)
        {
            if (s?.Workers == null || s.Workers.Count == 0) return "";
            List<string> names = new List<string>();
            foreach (string u in s.Workers)
            {
                WorkerProgressDto wp = null;
                s.WorkerProgress?.TryGetValue(u, out wp);
                if (wp != null && (wp.Legacy || !string.IsNullOrEmpty(wp.BlockedReason)))
                {
                    string why = wp.Legacy ? KmhText.Get("KMH_SitesUi_LegacyReassign", "legacy - reassign a pawn") : wp.BlockedReason;
                    string who = string.IsNullOrEmpty(wp.PawnName) ? LinkedAccountsCache.Format(SiteWorkerKey.AccountOf(u)) : PawnName(wp);
                    names.Add("<color=#f0c04f>" + KmhText.Get("KMH_SitesUi_WorkerDisabled", "{0} (disabled: {1})", who, why) + "</color>");
                    continue;
                }
                string acct = LinkedAccountsCache.Format(SiteWorkerKey.AccountOf(u));
                string pawn = PawnName(wp);
                names.Add(string.IsNullOrEmpty(pawn) ? acct : $"{pawn} <color=#A9AFB9>({acct})</color>");
            }
            return string.Join(", ", names);
        }

        // An owner-worker needs both scopes, or the worker branch wins and site output can never be redirected.
        private static void ShowDestMenu(int tile, SiteEntry s, string mine)
        {
            bool isWorker = SiteWorkerKey.Any(s, mine) != null;
            bool canDirectSite = SiteOwnershipClient.CanManage(s, mine);
            bool hasStorage = StorageSlots(s) > 0;

            bool guildSite = SiteOwnershipClient.KindOf(s) == SiteEntry.OwnerGuildKind;
            var opts = new List<FloatMenuOption>();
            // The server stores only the share paid to the site's own account: a player owner's, never another worker's.
            bool ownShareStorable = !guildSite && string.Equals(s?.OwnerUsername, mine, System.StringComparison.OrdinalIgnoreCase);
            if (isWorker && canDirectSite)
            {
                AddDestOptions(opts, tile, KmhText.Get("KMH_SitesUi_MyShare", "My share"), SiteStore_ScopeMine, hasStorage, false, ownShareStorable);
                AddDestOptions(opts, tile, KmhText.Get("KMH_SitesUi_SiteOutput", "Site output"), SiteStore_ScopeSite, hasStorage, guildSite);
            }
            else
            {
                bool site = !isWorker;
                AddDestOptions(opts, tile, null, site ? SiteStore_ScopeSite : SiteStore_ScopeMine, hasStorage, site && guildSite, site || ownShareStorable);
            }
            Find.WindowStack.Add(new FloatMenu(opts));
        }

        private const string SiteStore_ScopeMine = "mine";
        private const string SiteStore_ScopeSite = "site";

        // Guild output may only go somewhere the guild owns (server-enforced); other choices only get refused.
        internal static List<(string Label, string Dest)> DestChoices(bool guildOutput, bool hasStorage, bool storable = true)
        {
            var outp = new List<(string, string)>();
            if (guildOutput) outp.Add((KmhText.Get("KMH_SitesUi_DestGuildVault", "Guild vault"), SiteEntry.DestTreasury));
            else
            {
                outp.Add((KmhText.Get("KMH_SitesUi_DestTreasury", "Treasury"), SiteEntry.DestTreasury));
                outp.Add((KmhText.Get("KMH_SitesUi_DestColony", "Colony (delivered in-game)"), SiteEntry.DestCaravan));
                outp.Add((KmhText.Get("KMH_SitesUi_DestMarket", "Marketplace (auto-list)"), SiteEntry.DestMarketplace));
            }
            if (storable)
                outp.Add((hasStorage ? KmhText.Get("KMH_SitesUi_DestStorage", "Site storage (collect it there later)")
                                     : KmhText.Get("KMH_SitesUi_DestStorageNone", "Site storage - build a storage building first"),
                          SiteEntry.DestStorage));
            return outp;
        }

        private static void AddDestOptions(List<FloatMenuOption> opts, int tile, string prefix, string scope, bool hasStorage, bool guildOutput,
                                           bool storable = true)
        {
            string p = string.IsNullOrEmpty(prefix) ? "" : prefix + " → ";
            foreach ((string label, string dest) in DestChoices(guildOutput, hasStorage, storable))
            {
                string d = dest;
                bool open = d != SiteEntry.DestStorage || hasStorage;
                opts.Add(new FloatMenuOption(p + label,
                    open ? (Action)(() => SiteHandler.TrySetDestination(tile, d, scope)) : null));
            }
        }

        private static int StorageSlots(SiteEntry s)
        {
            int n = 0;
            if (s?.Buildings == null) return 0;
            foreach (SiteBuilding b in s.Buildings)
                if (b != null && b.Kind == SiteBuilding.KindStorage && b.State == SiteBuilding.StateOperational) n++;
            return n;
        }

        // Highest of that player's colonists: the row has room for one number.
        private static int WorkerLevel(SiteEntry s, string user)
        {
            int best = 0;
            foreach (KeyValuePair<string, WorkerProgressDto> kv in SiteWorkerKey.Mine(s, user))
                if (kv.Value.CurrentLevel > best) best = kv.Value.CurrentLevel;
            return best;
        }

        // The server keeps every row of a player's on one destination, so the first is it.
        private static string WorkerDest(SiteEntry s, string user)
            => SiteWorkerKey.Any(s, user)?.Destination ?? SiteEntry.DestTreasury;

        // 0 means an older addon did not report a cap (a real one is always >= 1.0), so the tier rule is inferred.
        private static double OutputCap(SiteEntry s)
            => s.TierMaxOutputMultiplier > 0 ? s.TierMaxOutputMultiplier
             : s.OutputTier >= 3 ? 1.0 : s.OutputTier == 2 ? 1.25 : 1.5;

        private static double SpeedCap(SiteEntry s)
            => s.TierMaxSpeedMultiplier > 0 ? s.TierMaxSpeedMultiplier
             : s.OutputTier >= 4 ? 1.25 : s.OutputTier == 3 ? 1.5 : s.OutputTier == 2 ? 1.75 : 2.0;

        private static bool OutputCapped(SiteEntry s)
        {
            double cap = OutputCap(s);
            return cap > 0 && s.ProductionMultiplier >= cap - 0.001;
        }

        private static string OutputCapTag(SiteEntry s)
            => OutputCapped(s) ? " <color=#A9AFB9>(T" + s.OutputTier + " cap)</color>" : "";

        private static string OutputTip(SiteEntry s)
        {
            double outCap = OutputCap(s), spdCap = SpeedCap(s);
            string speed = KmhText.Get("KMH_SitesUi_TipSpeed", "Workers set speed (T{0} cap ×{1}); skill sets output (cap ×{2}).",
                s.OutputTier, spdCap.ToString("0.00"), outCap.ToString("0.00"));
            return outCap <= 1.0
                ? speed + "\n\n" + KmhText.Get("KMH_SitesUi_TipNoSkillGain", "This tier's output cap is ×1.00, so colonist skill does not raise yield here at any level. Add workers to shorten the cycle instead.")
                : speed + (OutputCapped(s) ? "\n\n" + KmhText.Get("KMH_SitesUi_TipAtCap", "Output is at this tier's cap - more skill will not raise it further.") : "");
        }

        // Reading "Derelict" under a location someone already captured is worse than saying nothing at all.
        internal static string OutpostLine(SiteEntry s, int claimMinutesLeft)
        {
            switch (s?.OutpostState)
            {
                case SiteEntry.OutpostClaimable:
                {
                    if (claimMinutesLeft <= 0) return "<color=#f0c04f>" + KmhText.Get("KMH_SitesUi_ClaimClosed", "The claim window has closed.") + "</color>";
                    // Naming the winner up front beats letting someone find out by clicking Claim and being refused.
                    string earned = string.IsNullOrEmpty(s.ClaimEligibleUsername)
                        ? "" : " <color=#A9AFB9>· " + KmhText.Get("KMH_SitesUi_EarnedBy", "earned by {0}", LinkedAccountsCache.Format(s.ClaimEligibleUsername)) + "</color>";
                    return "<color=#4cc38a>" + KmhText.Get("KMH_SitesUi_Unclaimed", "Restored and unclaimed") + "</color> <color=#A9AFB9>· "
                         + KmhText.Get("KMH_SitesUi_ClosesIn", "closes in ~{0} min", claimMinutesLeft) + "</color>" + earned;
                }
                case SiteEntry.OutpostHostile:
                    return "<color=#ff9c6b>" + KmhText.Get("KMH_SitesUi_Hostile", "Held against you. It must be defeated before it can be restored.") + "</color>";
                case SiteEntry.OutpostDefeated:
                    return "<color=#A9AFB9>" + KmhText.Get("KMH_SitesUi_Cleared", "Cleared. A Frontier Operation must restore it before it can be claimed.") + "</color>";
                case SiteEntry.OutpostCaptured:
                    return string.IsNullOrEmpty(s.ItemDefName)
                        ? "<color=#f0c04f>" + KmhText.Get("KMH_SitesUi_CapturedNotSetUp", "Captured and not yet set up") + "</color> <color=#A9AFB9>· "
                          + KmhText.Get("KMH_SitesUi_ChooseOutput", "choose what it produces") + "</color>"
                        : "<color=#A9AFB9>" + KmhText.Get("KMH_SitesUi_CapturedProducing", "Captured and in production.") + "</color>";
                case SiteEntry.OutpostDormant:
                    return "<color=#A9AFB9>" + KmhText.Get("KMH_SitesUi_Dormant", "Dormant. Nobody claimed it in time - it may be reactivated later.") + "</color>";
                default:
                    return "<color=#A9AFB9>" + KmhText.Get("KMH_SitesUi_Derelict", "Derelict. A Frontier Operation must restore it before it can be claimed.") + "</color>";
            }
        }

        private void DrawCapturedSetupRow(Rect inner, SiteEntry s, bool isOwner)
        {
            DialogLayout.LabelTrunc(new Rect(inner.x, inner.y, inner.width - 120f, DialogLayout.TextRowH),
                $"<b>{SiteLabels.Name(s)}</b> <color=#A9AFB9>· " + KmhText.Get("KMH_SitesUi_TileHeldBy", "tile {0} · held by {1}", s.Tile, SiteLabels.Controller(s)) + "</color>");
            DialogLayout.LabelTrunc(new Rect(inner.x, inner.y + DialogLayout.TextRowH, inner.width - 120f, DialogLayout.TextRowH),
                OutpostLine(s, 0));
            DialogLayout.LabelTrunc(new Rect(inner.x, inner.y + DialogLayout.TextRowH * 2f, inner.width - 120f, DialogLayout.TextRowH),
                "<color=#c4cad6>" + KmhText.Get("KMH_SitesUi_Condition", "Condition {0}%", s.Stability) + "</color>");

            if (!isOwner) return;
            if (Widgets.ButtonText(new Rect(inner.xMax - 110f, inner.y, 110f, 22f), KmhText.Get("KMH_SitesUi_SetUpSite", "Set up site")))
                Find.WindowStack.Add(new Dialog_KMHBuildSite(s.Tile));
        }

        private void DrawOutpostRow(Rect inner, SiteEntry s)
        {
            DialogLayout.LabelTrunc(new Rect(inner.x, inner.y, inner.width - 220f, DialogLayout.TextRowH),
                $"<b>{SiteLabels.Name(s)}</b> <color=#A9AFB9>· " + KmhText.Get("KMH_SitesUi_TileTemplateHeldBy", "tile {0} · {1} · held by {2}", s.Tile, KmhMarkerArt.TemplateWord(s.OutpostTemplate), SiteLabels.Controller(s)) + " · </color>" + SiteLabels.StateLabel(s));

            int mins = SiteLabels.ClaimMinutesLeft(s);
            string line = OutpostLine(s, mins);
            DialogLayout.LabelTrunc(new Rect(inner.x, inner.y + DialogLayout.TextRowH, inner.width - 220f, DialogLayout.TextRowH), line);

            DialogLayout.LabelTrunc(new Rect(inner.x, inner.y + DialogLayout.TextRowH * 2f, inner.width - 220f, DialogLayout.TextRowH),
                "<color=#c4cad6>" + KmhText.Get("KMH_SitesUi_Condition", "Condition {0}%", s.Stability) + "</color>");

            // The server decides who may claim and says so in the snapshot; this only draws what it was told.
            if (!s.CanClaim) return;
            if (Widgets.ButtonText(new Rect(inner.xMax - 100f, inner.y, 100f, 22f), KmhText.Get("KMH_SitesUi_Claim", "Claim")))
            {
                var opts = new List<FloatMenuOption>
                {
                    new FloatMenuOption(KmhText.Get("KMH_SitesUi_ClaimMyself", "Claim for myself"), () => SiteHandler.ClaimOutpost(s.Tile, false)),
                };
                // Cosmetic gate only; the server checks membership and rank regardless.
                if (GuildCache.InGuild && !string.IsNullOrEmpty(GuildCache.Guild?.Name))
                    opts.Add(new FloatMenuOption(KmhText.Get("KMH_SitesUi_ClaimFor", "Claim for {0}", KmhDisplayText.GuildName(GuildCache.Guild.Name)), () => SiteHandler.ClaimOutpost(s.Tile, true)));
                else
                    opts.Add(new FloatMenuOption(KmhText.Get("KMH_SitesUi_ClaimNoGuild", "Claim for my guild (you're not in a guild)"), null));
                Find.WindowStack.Add(new FloatMenu(opts));
            }
        }

        private static string AccessTag(string a)
            => a == SiteEntry.AccessPublic ? "<color=#4cc38a>[" + KmhText.Get("KMH_SitesUi_TagPublic", "public") + "]</color>"
             : a == SiteEntry.AccessPrivate ? "<color=#A9AFB9>[" + KmhText.Get("KMH_SitesUi_TagPrivate", "private") + "]</color>"
             : "<color=#f0c04f>[" + KmhText.Get("KMH_SitesUi_TagGuild", "guild") + "]</color>";
        // Every destination DestChoices offers has its word here, or a choice reads back as another.
        internal static string DestLabel(string d)
            => "→ " + (d == SiteEntry.DestMarketplace ? KmhText.Get("KMH_SitesUi_ToMarket", "marketplace")
             : d == SiteEntry.DestCaravan ? KmhText.Get("KMH_SitesUi_ToColony", "colony")
             : d == SiteEntry.DestStorage ? KmhText.Get("KMH_SitesUi_ToStorage", "site storage")
             : KmhText.Get("KMH_SitesUi_ToTreasury", "treasury"));
    }
}
