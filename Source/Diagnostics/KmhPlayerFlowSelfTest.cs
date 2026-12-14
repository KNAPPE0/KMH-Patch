using System;
using System.Collections.Generic;
using KMHPatch.Features.Federation;
using KMHPatch.Features.Federation.Dto;
using KMHPatch.Features.Global;
using KMHPatch.Features.Guilds;
using KMHPatch.Features.Guilds.Dto;
using KMHPatch.Features.Quests.Dto;
using KMHPatch.Features.Sites;
using KMHPatch.Features.Sites.Dto;
using Newtonsoft.Json;

namespace KMHPatch.Diagnostics
{
    internal static class KmhPlayerFlowSelfTest
    {
        public static List<(string, bool, string)> Run()
        {
            var r = new List<(string, bool, string)>();
            void Check(string name, Func<(bool ok, string detail)> probe)
            {
                try { (bool ok, string detail) = probe(); r.Add((name, ok, detail)); }
                catch (Exception ex) { r.Add((name, false, ex.GetType().Name + ": " + ex.Message)); }
            }

            Check("typed numbers: '1,5' and '1.5' are one and a half, '1000' a thousand, '0.125' kept", () =>
            {
                bool Is(string s, decimal want) => UI.KmhNumberInput.TryParse(s, out decimal v, out bool amb) && !amb && v == want;
                bool ok = Is("1,5", 1.5m) && Is("1.5", 1.5m) && Is("1000", 1000m) && Is(" 12 ", 12m) && Is("0.125", 0.125m) && Is("0,55", 0.55m);
                return (ok, "1,5 / 1.5 / 1000 / 12 / 0.125 / 0,55");
            });

            Check("typed numbers: '1,000' and '1.000' are refused as ambiguous, never read as 1", () =>
            {
                bool Refused(string s) => !UI.KmhNumberInput.TryParse(s, out decimal v, out bool amb) && amb;
                bool ok = Refused("1,000") && Refused("1.000") && Refused("12.500") && Refused("1,000.50") && Refused("1.000,5");
                return (ok, "1,000 / 1.000 / 12.500 / 1,000.50 / 1.000,5");
            });

            // A want must take a decimal price where a listing does, such as 0.55.
            Check("want board: a price per unit takes 0.55 where the server does, whole silver where it does not, and the escrow rounds up", () =>
            {
                bool dec = Features.WantBoard.Dialog_KMHPostWant.TryParsePrice("0,55", true, out int m1, out _);
                bool whole = Features.WantBoard.Dialog_KMHPostWant.TryParsePrice("12", false, out int m2, out _);
                bool oldServer = Features.WantBoard.Dialog_KMHPostWant.TryParsePrice("0.55", false, out _, out string why);
                bool zero = Features.WantBoard.Dialog_KMHPostWant.TryParsePrice("0", true, out _, out _);
                long escrow = Features.WantBoard.Dialog_KMHPostWant.EscrowFor(550, 7);
                var saved = SubProtocol.KmhCapabilities.SaveForTest();
                bool offered, notOffered;
                try
                {
                    SubProtocol.KmhCapabilities.Apply(SubProtocol.KmhCapabilities.WantDecimalPrices + ",federation", present: true);
                    offered = Features.WantBoard.Dialog_KMHPostWant.Decimals;
                    SubProtocol.KmhCapabilities.Apply("federation", present: true);
                    notOffered = !Features.WantBoard.Dialog_KMHPostWant.Decimals;
                }
                finally { SubProtocol.KmhCapabilities.RestoreForTest(saved); }
                if (!offered || !notOffered) return (false, $"decimals offered with the capability={offered}, withheld without it={notOffered}");
                var legacy = new Features.WantBoard.Dto.WantDto { UnitPriceSilver = 3 };
                var exact = new Features.WantBoard.Dto.WantDto { UnitPriceSilver = 1, UnitPriceMilli = 550 };
                bool ok = dec && m1 == 550 && whole && m2 == 12000 && !oldServer && !string.IsNullOrEmpty(why) && !zero && escrow == 4
                       && legacy.EffectiveMilli == 3000 && exact.EffectiveMilli == 550 && UI.SilverFmt.FormatMilli(3000) == UI.SilverFmt.Format(3);
                return (ok, $"0,55 -> {m1}, 12 -> {m2}, 0.55 on an older server refused={!oldServer} ({why}), 0 refused={!zero}, 7 x 0.55 escrows {escrow}, "
                          + $"older want {legacy.EffectiveMilli}, exact {exact.EffectiveMilli}");
            });

            Check("guild vault: the snapshot's goods are read, counted and named largest first, inert", () =>
            {
                GuildSnapshot g = JsonConvert.DeserializeObject<GuildSnapshot>(
                    "{\"guild_items\":{\"Steel\":80,\"Gold\":5,\"Plasteel\":12},"
                    + "\"guild_payloads\":[{\"def_name\":\"MedicineIndustrial\",\"stack_count\":30,\"fingerprint\":\"fp\"}]}");
                string two = Dialog_KMHGuildHall.VaultItemsSummary(g, k => k == "Gold" ? "<color=red>Gold</color>" : k, 2);
                string all = Dialog_KMHGuildHall.VaultItemsSummary(g, k => k == "Gold" ? "<color=red>Gold</color>" : k, int.MaxValue);
                string none = Dialog_KMHGuildHall.VaultItemsSummary(new GuildSnapshot(), k => k, 4);
                bool ok = Dialog_KMHGuildHall.VaultUnits(g) == 127
                          && two.IndexOf("80× Steel", StringComparison.Ordinal) >= 0 && two.IndexOf("30× MedicineIndustrial", StringComparison.Ordinal) >= 0
                          && two.Contains(UI.KmhText.Get("KMH_GH_PlusMore", "(+{0} more)", 2)) && !two.Contains("Plasteel")
                          && all.Contains("12× Plasteel") && !all.Contains("<color=red>") && none.Contains(UI.KmhText.Get("KMH_GH_None", "none"));
                return (ok, $"units={Dialog_KMHGuildHall.VaultUnits(g)} two='{two}' all='{all}'");
            });

            Check("guild vault: the summary and its tooltip are built once per snapshot, and the tooltip is bounded", () =>
            {
                var items = new Dictionary<string, int>();
                for (int i = 0; i < 40; i++) items["Item" + i] = 100 - i;
                var g = new GuildSnapshot { GuildItems = items };
                int labels = 0;
                Func<string, string> labelFor = k => { labels++; return k; };
                var view = new Dialog_KMHGuildHall.VaultView();
                view.Refresh(g, labelFor);
                int first = labels;
                view.Refresh(g, labelFor);
                bool once = first > 0 && labels == first;
                view.Refresh(new GuildSnapshot { GuildItems = new Dictionary<string, int> { ["Steel"] = 5 } }, labelFor);
                bool rebuilt = view.Units == 5 && view.Line.Contains("5× Steel");
                var fresh = new Dialog_KMHGuildHall.VaultView();
                fresh.Refresh(g, labelFor);
                bool bounded = fresh.Tip.Contains(UI.KmhText.Get("KMH_GH_PlusMore", "(+{0} more)", 40 - Dialog_KMHGuildHall.VaultView.TipRows))
                               && !fresh.Tip.Contains("Item39");
                return (once && rebuilt && bounded, $"labels first={first} again={labels - first} rebuilt={rebuilt} bounded={bounded}");
            });

            Check("guild vault: the withdraw button follows the server's rank rule - a rank capped at 0 cannot take goods", () =>
            {
                var s = new GuildSettingsDto { MemberDailyWithdrawCap = 0, OfficerDailyWithdrawCap = 100, ModeratorDailyWithdrawCap = 0, AdminDailyWithdrawCap = 0 };
                var g = new GuildSnapshot { Settings = s };
                string got = string.Join(",", new[]
                {
                    Dialog_KMHGuildHall.MayWithdrawFromVault(g, GuildMemberDto.RankOwner),
                    Dialog_KMHGuildHall.MayWithdrawFromVault(g, GuildMemberDto.RankAdmin),
                    Dialog_KMHGuildHall.MayWithdrawFromVault(g, GuildMemberDto.RankModerator),
                    Dialog_KMHGuildHall.MayWithdrawFromVault(g, GuildMemberDto.RankOfficer),
                    Dialog_KMHGuildHall.MayWithdrawFromVault(g, GuildMemberDto.RankMember),
                    Dialog_KMHGuildHall.MayWithdrawFromVault(g, null),
                });
                // Mutation: draw the silver Withdraw button without the MayWithdrawFromVault gate.
                bool silverGated = KmhIlReader.CallsMadeBy("KMHPatch.Features.Guilds.Dialog_KMHGuildHall", "DrawContents").Contains("DrawDisabled");
                return (got == "True,False,False,True,False,False" && silverGated, got + $"; silver button gated={silverGated}");
            });

            // A proposal must show at the guild it was sent to, and its sender must not be offered "Accept".
            Check("guild hall: a proposal to this guild shows with its sender, ours shows as sent, and a rival reads as a label", () =>
            {
                GuildSnapshot g = JsonConvert.DeserializeObject<GuildSnapshot>(
                    "{\"relationships\":{\"Sent\":\"allied_requested\",\"Ally\":\"allied\",\"Foe\":\"hostile\"},\"incoming_proposals\":[\"Asker\"]}");
                string line = Dialog_KMHGuildHall.FormatDiplomacy(g.Relationships, g.IncomingProposals);
                bool ok = Dialog_KMHGuildHall.RelationLabel(g, "Asker") == UI.KmhText.Get("KMH_Guild_RelIncoming", "proposes an alliance to you")
                          && Dialog_KMHGuildHall.RelationLabel(g, "sent") == UI.KmhText.Get("KMH_Guild_RelSent", "proposal sent")
                          && Dialog_KMHGuildHall.RelationLabel(g, "Foe") == UI.KmhText.Get("KMH_Guild_RelRival", "rival")
                          && Dialog_KMHGuildHall.RelationLabel(g, "Nobody") == ""
                          && line.Contains("Asker") && line.Contains(UI.KmhText.Get("KMH_Guild_DipIncoming", "Proposals to you:"))
                          && line.Contains(UI.KmhText.Get("KMH_Guild_DipSent", "Proposal sent:")) && !line.Contains("Hostile")
                          && new GuildSnapshot().IncomingProposals != null;
                return (ok, line);
            });

            Check("federation window: the sync line names the player's real state, and 'not read yet' only for a linked guild", () =>
            {
                const long now = 1700100000L;
                FederationSnapshot Snap(bool inGuild, bool linked, long synced, bool stale, bool available, long until) => new FederationSnapshot
                {
                    InGuild = inGuild, Linked = linked, SyncedAt = synced, Stale = stale, Available = available,
                    Unavailable = available ? "" : "global.unreachable", BenefitsUntil = until,
                    Link = new FederationLink { LinkId = linked ? "link-self" : "", State = linked ? "Active" : "" },
                };
                string noGuild = FederationText.SyncLine(Snap(false, false, 0, false, true, 0), now);
                string unlinked = FederationText.SyncLine(Snap(true, false, 0, false, true, 0), now);
                string notRead = FederationText.SyncLine(Snap(true, true, 0, false, true, 0), now);
                string fresh = FederationText.SyncLine(Snap(true, true, now - 300, false, true, now + 3600), now);
                string down = FederationText.SyncLine(Snap(true, true, now - 7200, true, false, now + 250000), now);
                string paused = FederationText.SyncLine(Snap(true, true, now - 400000, true, false, now - 100), now);
                string never = UI.KmhText.Get("KMH_Fed_NotSynced", "Not read from Colony Nexus Global yet");
                bool ok = noGuild == UI.KmhText.Get("KMH_Fed_SyncNoGuild", "Join a guild first")
                          && unlinked == UI.KmhText.Get("KMH_Fed_SyncNotLinked", "Your guild is not in a federation")
                          && notRead == never && fresh != never && fresh.Contains("5")
                          && down.Contains(FederationText.When(now + 250000)) && paused != down && !paused.Contains(FederationText.When(now - 100));
                return (ok, $"{noGuild} | {unlinked} | {notRead} | {fresh} | {down} | {paused}");
            });

            Check("federation window: 'You can' follows the server's may_manage and may_lead, and says what does not count yet", () =>
            {
                var live = new FederationLink { LinkId = "link-self", State = "Active" };
                var lead = new FederationSnapshot { InGuild = true, Linked = true, Link = live, MayManage = true, MayLead = true, Verified = true };
                var member = new FederationSnapshot { InGuild = true, Linked = true, Link = live, ManageWhyCode = "rank.manage" };
                List<string> leadCan = Dialog_KMHFederation.YouCan(lead), memberCan = Dialog_KMHFederation.YouCan(member);
                List<string> leadNot = Dialog_KMHFederation.NotYet(lead), memberNot = Dialog_KMHFederation.NotYet(member);
                string leads = UI.KmhText.Get("KMH_Fed_CanLead", "Lead it: edit the profile, remove member servers, hand over leadership or disband");
                string counts = UI.KmhText.Get("KMH_Fed_NotCounting", "What you do does not count toward a federation until Colony Nexus Global confirms who you are on this server.");
                bool ok = leadCan.Contains(leads) && leadCan.Count == 4 && leadNot.Count == 0
                          && memberCan.Count == 1 && !memberCan.Contains(leads)
                          && memberNot.Contains(FederationText.Why("rank.manage", "")) && memberNot.Contains(counts);
                return (ok, $"lead can {leadCan.Count}/not {leadNot.Count}; member can {memberCan.Count}/not {memberNot.Count}");
            });

            Check("join ticket: loopback, private, link-local and carrier-grade NAT addresses read as local; public ones do not", () =>
            {
                string[] local = { "127.0.0.1:25555", "192.168.1.5:25555", "10.0.0.2:1", "172.20.1.1:1", "100.64.0.1:1",
                                   "169.254.0.1:1", "localhost:25555", "box.lan:1", "[::1]:25555", "[fd00::1]:1", "[fe80::1]:1" };
                string[] remote = { "8.8.8.8:25555", "rwt.knappe0.games:25555", "172.32.0.1:1", "100.128.0.1:1", "[2001:db8::1]:1", "" };
                var wrong = new List<string>();
                foreach (string a in local) if (!KmhJoinTicketClient.IsLocalAddress(a)) wrong.Add("local " + a);
                foreach (string a in remote) if (KmhJoinTicketClient.IsLocalAddress(a)) wrong.Add("remote " + a);
                return (wrong.Count == 0, wrong.Count == 0 ? $"{local.Length} local, {remote.Length} not" : string.Join(", ", wrong));
            });

            Check("join ticket: a refusal keeps Global's code, the words name both addresses for a local connection, and a server with no public address sends the player to its owner", () =>
            {
                string code = KmhJoinTicketClient.RefusalCode(new GlobalHttp.Result { Status = 409, ErrorCode = KmhJoinTicketClient.EndpointMismatch });
                string down = KmhJoinTicketClient.RefusalCode(new GlobalHttp.Result { Status = 0 });
                string bare = KmhJoinTicketClient.RefusalCode(new GlobalHttp.Result { Status = 404 });
                string local = KmhJoinTicketClient.ProblemText(code, "", "127.0.0.1:25555", "rwt.knappe0.games:25555");
                string unknownPublic = KmhJoinTicketClient.ProblemText(code, "", "192.168.0.9:25555", "");
                string other = KmhJoinTicketClient.ProblemText(code, "", "203.0.113.7:25555", "rwt.knappe0.games:25555");
                string signedOut = KmhJoinTicketClient.ProblemText(KmhJoinTicketClient.SignedOut, "", "", "");
                bool ok = code == "KMH-SRV-321" && down == KmhJoinTicketClient.Unreachable && bare == "http.404"
                          && local.Contains("local address (127.0.0.1:25555)") && local.Contains("(rwt.knappe0.games:25555)")
                          && unknownPublic.Contains("192.168.0.9:25555") && unknownPublic.Contains("owner") && unknownPublic.IndexOf("browser", StringComparison.OrdinalIgnoreCase) < 0
                          && other.Contains("203.0.113.7:25555") && !other.Contains("local address")
                          && signedOut.Contains("not signed in") && KmhJoinTicketClient.ProblemText("", "", "x", "y") == "";
                return (ok, $"code={code} down={down} bare={bare} | {local} | {unknownPublic} | {other}");
            });

            Check("join ticket: Global's per-address limit waits its Retry-After without a word to the holding server", () =>
            {
                var busy = KmhJoinTicketClient.AfterRefusal(new GlobalHttp.Result { Status = 429, ErrorCode = "KMH-SEC-501", RetryAfter = TimeSpan.FromSeconds(41) });
                var bare = KmhJoinTicketClient.AfterRefusal(new GlobalHttp.Result { Status = 429 });
                var down = KmhJoinTicketClient.AfterRefusal(new GlobalHttp.Result { Status = 0 });
                var no = KmhJoinTicketClient.AfterRefusal(new GlobalHttp.Result { Status = 403, ErrorCode = "KMH-PLY-999" });
                var calls = KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.KmhJoinTicketClient", "RunAsync");
                bool ok = !busy.tell && busy.wait == TimeSpan.FromSeconds(41) && !bare.tell && bare.wait == TimeSpan.Zero
                          && down.tell && no.tell && no.wait == TimeSpan.Zero && calls.Contains("AfterRefusal");
                return (ok, $"429 tell={busy.tell} wait={busy.wait.TotalSeconds}s; bare 429 tell={bare.tell}; down tell={down.tell}; 403 tell={no.tell}; RunAsync calls AfterRefusal={calls.Contains("AfterRefusal")}");
            });

            Check("join ticket: a sign-in Global no longer takes (401) is dropped and the server told signed out; a 409 or an outage is not", () =>
            {
                bool dead = KmhJoinTicketClient.TokenIsDead(new GlobalHttp.Result { Status = 401, ErrorCode = "KMH-LNK-705" });
                bool changed = KmhJoinTicketClient.TokenIsDead(new GlobalHttp.Result { Status = 409, ErrorCode = GlobalHttp.IdentityChangedCode });
                bool down = KmhJoinTicketClient.TokenIsDead(new GlobalHttp.Result { Status = 503 }) || KmhJoinTicketClient.TokenIsDead(new GlobalHttp.Result { Status = 0 });
                bool keepsOther = !Features.Account.KmhAccountClient.ForgetRefusedToken("selftest-not-the-stored-token", "KMH-LNK-705");
                bool wired = KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.KmhJoinTicketClient", "RunAsync").Contains("TokenIsDead");
                bool ok = dead && !changed && !down && keepsOther && wired;
                return (ok, $"401 dead={dead} 409 dead={changed} outage dead={down} other token kept={keepsOther} wired={wired}");
            });

            Check("account: opening Account & links asks Global for a Discord link finished while the window was closed", () =>
            {
                bool opens = KmhIlReader.CallsMadeBy("KMHPatch.Dialogs.Dialog_KMHAccount", "PreOpen").Contains("RefreshOnOpen");
                bool asks = KmhIlReader.CallsMadeBy("KMHPatch.Features.Account.KmhDiscordLinkClient", "RefreshOnOpen").Contains("Refresh");
                return (opens && asks, $"window asks={opens} refreshes={asks}");
            });

            Check("join ticket: the server hears only which kind of unverified, never an address", () =>
            {
                string got = string.Join(",", new[]
                {
                    KmhJoinTicketClient.ServerClass(KmhJoinTicketClient.SignedOut, ""),
                    KmhJoinTicketClient.ServerClass(KmhJoinTicketClient.EndpointMismatch, "127.0.0.1:1"),
                    KmhJoinTicketClient.ServerClass(KmhJoinTicketClient.EndpointMismatch, "203.0.113.7:1"),
                    KmhJoinTicketClient.ServerClass(KmhJoinTicketClient.Unreachable, ""),
                    KmhJoinTicketClient.ServerClass("KMH-PLY-999", "127.0.0.1:1"),
                });
                return (got == "signed_out,local_address,other_address,unconfirmed,unconfirmed", got);
            });

            Check("join ticket: the signed-out notice is queued past the hello, so it follows the ack and is not dropped", () =>
            {
                List<string> calls = KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.KmhJoinTicketClient", "TellServer");
                bool ok = calls.Contains("Later") && !calls.Contains("Post");
                return (ok, ok ? "queued with KmhMainThread.Later" : "TellServer calls: " + string.Join(", ", calls));
            });

            Check("join ticket: a refusal is retried on a growing delay, and a sign-in mid-session presents at once", () =>
            {
                var delays = new List<double>();
                for (int n = 1; n <= 9; n++) delays.Add(KmhJoinTicketClient.Backoff(n).TotalSeconds);
                bool growing = true;
                for (int i = 1; i < delays.Count; i++) if (delays[i] < delays[i - 1]) growing = false;
                DateTime now = DateTime.UtcNow, later = now.AddSeconds(30);
                bool due = !KmhJoinTicketClient.RetryDue("", true, now, now)
                           && KmhJoinTicketClient.RetryDue(KmhJoinTicketClient.SignedOut, true, now, DateTime.MaxValue)
                           && !KmhJoinTicketClient.RetryDue(KmhJoinTicketClient.SignedOut, false, now, now)
                           && !KmhJoinTicketClient.RetryDue(KmhJoinTicketClient.EndpointMismatch, true, now, later)
                           && KmhJoinTicketClient.RetryDue(KmhJoinTicketClient.EndpointMismatch, true, later, later)
                           && !KmhJoinTicketClient.RetryDue(KmhJoinTicketClient.EndpointMismatch, false, later, later);
                bool ok = delays[0] == 15 && delays[1] == 30 && delays[delays.Count - 1] == 600 && growing && due;
                return (ok, $"delays={string.Join("/", delays)} retryRules={due}");
            });

            Check("federation: a reason code is shown in the player's words, the server's English kept for a code this build lacks", () =>
            {
                string local = FederationText.Why("account.local_address", "server words");
                string rank = FederationText.Why("rank.manage", "server words");
                string unknown = FederationText.Why("account.something_new", "server words");
                string none = FederationText.Why("", "server words");
                string off = FederationText.Why("global.off", "server words");
                var s = new FederationSnapshot { VerifiedWhyCode = "account.signed_out", VerifiedWhy = "server says sign in" };
                string fromClient = Dialog_KMHFederation.UnverifiedWhy(s, "client knows better");
                string fromServer = Dialog_KMHFederation.UnverifiedWhy(s, "");
                bool ok = local.Contains("local or private address") && rank.Contains("Admin") && unknown == "server words"
                          && none == "server words" && off == FederationText.Unavailable("global.off")
                          && fromClient == "client knows better" && fromServer.Contains("Account") && fromServer != "server says sign in";
                return (ok, $"local='{local}' unknown='{unknown}' fromServer='{fromServer}'");
            });

            Check("account: this server's verification reads as the server's acceptance, as the client's reason, or as waiting", () =>
            {
                string yes = Dialogs.Dialog_KMHAccount.ServerVerificationText(true, "ignored");
                string why = Dialogs.Dialog_KMHAccount.ServerVerificationText(false, "because local");
                string wait = Dialogs.Dialog_KMHAccount.ServerVerificationText(false, "");
                bool ok = yes.Contains("This server accepted") && why == "because local" && wait.Contains("Waiting");
                return (ok, $"'{yes}' / '{why}' / '{wait}'");
            });

            Check("account: signed out, the Account window points at its own Steam section, not at itself; other reasons pass through", () =>
            {
                string general = KmhJoinTicketClient.ProblemText(KmhJoinTicketClient.SignedOut, "", "", "");
                string here = Dialogs.Dialog_KMHAccount.ProblemInThisWindow(KmhJoinTicketClient.SignedOut, general);
                string other = Dialogs.Dialog_KMHAccount.ProblemInThisWindow("something.else", "because local");
                bool ok = general.Contains("under Account") && !here.Contains("under Account") && here.Contains("this window")
                          && other == "because local";
                return (ok, $"here='{here}' other='{other}'");
            });

            Check("dashboard: a poster's quest awaiting review counts as theirs and as awaiting review", () =>
            {
                var qs = new List<QuestEntry>
                {
                    new QuestEntry { State = QuestEntry.StateOpen, PosterUsername = "me" },
                    new QuestEntry { State = QuestEntry.StatePendingReview, Kind = QuestEntry.KindCustom, PosterUsername = "me", ClaimedByUsername = "bob" },
                    new QuestEntry { State = QuestEntry.StateSubmitted, Kind = QuestEntry.KindBounty, PosterUsername = "me", ClaimedByUsername = "bob" },
                    new QuestEntry { State = QuestEntry.StateClaimed, Kind = QuestEntry.KindBounty, PosterUsername = "me", ClaimedByUsername = "bob" },
                    new QuestEntry { State = QuestEntry.StatePendingReview, Kind = QuestEntry.KindCustom, PosterUsername = "ann", ClaimedByUsername = "me" },
                    new QuestEntry { State = QuestEntry.StateCompleted, PosterUsername = "me" },
                    null,
                };
                var (open, inFlight, posted, review) = UI.KMHDashboard.QuestCounts(qs, "me");
                bool ok = open == 1 && inFlight == 1 && posted == 4 && review == 2;
                return (ok, $"open={open} inFlight={inFlight} posted={posted} awaitingReview={review}");
            });

            Check("sites: a guild site's own output is offered only the guild vault and storage, named as the guild's", () =>
            {
                var guild = Dialog_KMHSites.DestChoices(guildOutput: true, hasStorage: true);
                var own = Dialog_KMHSites.DestChoices(guildOutput: false, hasStorage: false);
                string g = string.Join(",", guild.ConvertAll(c => c.Dest));
                string o = string.Join(",", own.ConvertAll(c => c.Dest));
                bool ok = g == SiteEntry.DestTreasury + "," + SiteEntry.DestStorage && guild[0].Label == "Guild vault"
                          && o == string.Join(",", SiteEntry.DestTreasury, SiteEntry.DestCaravan, SiteEntry.DestMarketplace, SiteEntry.DestStorage)
                          && own[0].Label == "Treasury" && own[3].Label.Contains("build a storage");
                return (ok, $"guild=[{g}] own=[{o}]");
            });

            // A3: consent needs an approval Global's own answer names; an approval list that did not load is never "approved before".
            Check("discord offer: Use counts as approved only when Global's answer names this server, and a failed list never as approved before", () =>
            {
                const string Srv = "0123456789abcdef0123456789abcdef";
                GlobalHttp.Result Listed(params string[] ids)
                {
                    var rows = new Newtonsoft.Json.Linq.JArray();
                    foreach (string id in ids) rows.Add(new Newtonsoft.Json.Linq.JObject { ["server_id"] = id });
                    return new GlobalHttp.Result { Ok = true, Status = 200, Body = new Newtonsoft.Json.Linq.JObject { ["servers"] = rows } };
                }
                var down = new GlobalHttp.Result { Ok = false, Status = 0 };
                var bare = new GlobalHttp.Result { Ok = true, Status = 200 };
                var noJoin = new GlobalHttp.Result { Ok = false, Status = 409, ErrorCode = Features.Account.KmhDiscordLinkClient.CodeNoRecentJoin };
                string none = Features.Account.KmhDiscordLinkClient.CodeNoAnswer;
                (string listFailed, bool listFailedBefore) = Features.Account.KmhDiscordLinkClient.ApprovalOutcome(Srv, down, Listed(Srv));
                (string known, bool knownBefore) = Features.Account.KmhDiscordLinkClient.ApprovalOutcome(Srv, Listed(Srv), Listed(Srv));
                (string fresh, bool freshBefore) = Features.Account.KmhDiscordLinkClient.ApprovalOutcome(Srv, Listed("other"), Listed("other", Srv));
                (string unnamed, bool unnamedBefore) = Features.Account.KmhDiscordLinkClient.ApprovalOutcome(Srv, Listed(Srv), bare);
                (string elsewhere, _) = Features.Account.KmhDiscordLinkClient.ApprovalOutcome(Srv, down, Listed("other"));
                (string refused, _) = Features.Account.KmhDiscordLinkClient.ApprovalOutcome(Srv, down, noJoin);
                (string unreachable, _) = Features.Account.KmhDiscordLinkClient.ApprovalOutcome(Srv, down, down);
                bool ok = listFailed == "" && !listFailedBefore && known == "" && knownBefore && fresh == "" && !freshBefore
                       && unnamed == none && !unnamedBefore && elsewhere == none
                       && refused == Features.Account.KmhDiscordLinkClient.CodeNoRecentJoin && unreachable == none;
                return (ok, $"listFailed=('{listFailed}',before={listFailedBefore}) known=('{known}',{knownBefore}) fresh=('{fresh}',{freshBefore}) "
                          + $"answerWithoutServer=('{unnamed}',{unnamedBefore}) answerNamesAnother='{elsewhere}' noRecentJoin='{refused}' unreachable='{unreachable}'");
            });

            // Owner decision 11-25: a server with Discord off never asks, so its page section offers nothing either.
            Check("discord account page: a server with Discord off says so and offers no code; an older server and a Discord-on one keep theirs", () =>
            {
                bool off = Dialogs.Dialog_KMHAccount.ServerHasNoDiscord(joinTicketV2: true, discordLinks: false);
                bool on = !Dialogs.Dialog_KMHAccount.ServerHasNoDiscord(joinTicketV2: true, discordLinks: true);
                bool older = !Dialogs.Dialog_KMHAccount.ServerHasNoDiscord(joinTicketV2: false, discordLinks: false);
                bool asked = KmhIlReader.CallsMadeBy("KMHPatch.Dialogs.Dialog_KMHAccount", "DrawDiscordOnThisServer").Contains("ServerHasNoDiscord");
                bool sameToken = SubProtocol.KmhCapabilities.DiscordLinks == "discord_links";
                return (off && on && older && asked && sameToken, $"offSaysSo={off} onKeeps={on} olderKeepsCode={older} pageAsks={asked} token={sameToken}");
            });

            // The mod can ship before Global: an older Global only links in the browser, which this client never finishes.
            Check("discord account page: an older Global without in-game confirmation gets no Connect button; a v2 or not yet probed one does", () =>
            {
                var state = Features.Account.KmhGlobalCapabilities.State;
                bool v2 = Features.Account.KmhGlobalCapabilities.DiscordLinkV2;
                try
                {
                    bool Offered(Features.Account.KmhGlobalCapabilities.ProbeState s, bool has)
                    {
                        Features.Account.KmhGlobalCapabilities.SeedDiscordForTest(s, has);
                        Features.Account.KmhDiscordLinkClient.Apply(new Newtonsoft.Json.Linq.JObject { ["linked"] = false, ["available"] = true });
                        return Features.Account.KmhDiscordLinkClient.Available;
                    }
                    bool older = Offered(Features.Account.KmhGlobalCapabilities.ProbeState.Online, false);
                    bool current = Offered(Features.Account.KmhGlobalCapabilities.ProbeState.Online, true);
                    bool unprobed = Offered(Features.Account.KmhGlobalCapabilities.ProbeState.Unknown, false);
                    return (!older && current && unprobed, $"olderGlobalOffered={older} v2Offered={current} notYetProbedOffered={unprobed}");
                }
                finally
                {
                    Features.Account.KmhGlobalCapabilities.SeedDiscordForTest(state, v2);
                    Features.Account.KmhDiscordLinkClient.Reset();
                }
            });

            // In game the offer arrived while the colony loaded and was lost (NullReferenceException, no window).
            Check("discord offer: an offer that arrives while the game loads waits for the loaded game, and a loaded or new game shows it", () =>
            {
                bool http = GlobalHttp.SuppressForTest;
                try
                {
                    GlobalHttp.SuppressForTest = true;
                    Features.LinkedAccounts.LinkedAccountsHandler.ForgetOffer();
                    Features.LinkedAccounts.LinkedAccountsHandler.UiReadyForTest = () => false;
                    string threw = "";
                    try { Features.LinkedAccounts.LinkedAccountsHandler.ShowOffer(); }
                    catch (Exception ex) { threw = ex.GetType().Name; }
                    bool waits = Features.LinkedAccounts.LinkedAccountsHandler.OfferWaitingForGameForTest == SubProtocol.KmhDispatcher.SessionGeneration;
                    List<string> onLoad = KmhIlReader.CallsMadeBy("KMHPatch.Features.PlayerStats.GameComponent_KMHColonyReporter", "LoadedGame");
                    List<string> onNew = KmhIlReader.CallsMadeBy("KMHPatch.Features.PlayerStats.GameComponent_KMHColonyReporter", "StartedNewGame");
                    bool hooked = onLoad.Contains("ShowOfferAfterLoad") && onNew.Contains("ShowOfferAfterLoad");
                    bool asksPlayingState = KmhIlReader.CallsMadeBy("KMHPatch.Features.LinkedAccounts.LinkedAccountsHandler", "ShowOffer").Contains("get_ProgramState");
                    bool ok = threw == "" && waits && hooked && asksPlayingState;
                    return (ok, $"threw='{threw}' waitsForGame={waits} loadedAndNewGameShowIt={hooked} readsProgramState={asksPlayingState}");
                }
                finally
                {
                    Features.LinkedAccounts.LinkedAccountsHandler.UiReadyForTest = null;
                    Features.LinkedAccounts.LinkedAccountsHandler.ForgetOffer();
                    GlobalHttp.SuppressForTest = http;
                }
            });

            // The Account page said "no server can see your Discord" when the list had simply not loaded.
            Check("discord account page: a server list Global did not answer says so and offers a retry, never 'no server can see your Discord'", () =>
            {
                bool http = GlobalHttp.SuppressForTest;
                string root = Features.Account.KmhAccountStore.RootOverrideForTest;
                Func<System.Net.Http.HttpRequestMessage, System.Net.Http.HttpResponseMessage> prior = GlobalHttp.RespondForTest;
                int status = 503;
                try
                {
                    GlobalHttp.SuppressForTest = true;
                    Features.Account.KmhAccountStore.RootOverrideForTest = System.IO.Path.Combine(
                        System.IO.Path.GetTempPath(), "kmh-dsc-list-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Features.Account.KmhAccountStore.ResetForTest();
                    Features.Account.KmhAccountStore.Save(GlobalHttp.BaseUrl, "test-token", new string('f', 32), "me");
                    GlobalHttp.RespondForTest = req => new System.Net.Http.HttpResponseMessage((System.Net.HttpStatusCode)status)
                        { Content = new System.Net.Http.StringContent(status == 200 ? "{\"servers\":[]}" : "{}", System.Text.Encoding.UTF8, "application/json") };
                    Features.Account.KmhDiscordLinkClient.Reset();
                    string Shown()
                    {
                        Features.Account.KmhDiscordLinkClient.RefreshApprovals();
                        for (int i = 0; i < 300 && Features.Account.KmhDiscordLinkClient.ApprovalsBusy; i++) System.Threading.Thread.Sleep(10);
                        return Dialogs.Dialog_KMHAccount.ApprovalsLabel(Features.Account.KmhDiscordLinkClient.ViewOfApprovals(
                            Features.Account.KmhDiscordLinkClient.ApprovalsLoaded, Features.Account.KmhDiscordLinkClient.ApprovalsFailed,
                            Features.Account.KmhDiscordLinkClient.Approvals.Count));
                    }
                    string checking = Dialogs.Dialog_KMHAccount.ApprovalsLabel(Features.Account.KmhDiscordLinkClient.ViewOfApprovals(false, false, 0));
                    string failed = Shown();
                    status = 200;
                    string none = Shown();
                    bool ok = failed.Contains("did not answer") && !failed.Contains("No server can see")
                           && checking.Contains("Checking") && !checking.Contains("No server can see")
                           && none.Contains("No server can see") && !Features.Account.KmhDiscordLinkClient.ApprovalsFailed;
                    return (ok, $"failed='{failed}' beforeAnswer='{checking}' answeredEmpty='{none}'");
                }
                finally
                {
                    GlobalHttp.RespondForTest = prior;
                    GlobalHttp.SuppressForTest = http;
                    Features.Account.KmhAccountStore.RootOverrideForTest = root;
                    Features.Account.KmhAccountStore.ResetForTest();
                    Features.Account.KmhDiscordLinkClient.Reset();
                }
            });

            // Linked in game, the server heard nothing until the next join; confirming now asks it straight away.
            Check("discord account page: confirming a Discord link asks the server in play to offer it, and a refused confirm asks nothing", () =>
            {
                bool http = GlobalHttp.SuppressForTest;
                string root = Features.Account.KmhAccountStore.RootOverrideForTest;
                Func<System.Net.Http.HttpRequestMessage, System.Net.Http.HttpResponseMessage> prior = GlobalHttp.RespondForTest;
                Action after = Features.Account.KmhDiscordLinkClient.AfterLinked;
                int status = 200, asked = 0;
                try
                {
                    GlobalHttp.SuppressForTest = true;
                    Features.Account.KmhAccountStore.RootOverrideForTest = System.IO.Path.Combine(
                        System.IO.Path.GetTempPath(), "kmh-dsc-again-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Features.Account.KmhAccountStore.ResetForTest();
                    Features.Account.KmhAccountStore.Save(GlobalHttp.BaseUrl, "test-token", new string('f', 32), "me");
                    GlobalHttp.RespondForTest = req => new System.Net.Http.HttpResponseMessage((System.Net.HttpStatusCode)status)
                        { Content = new System.Net.Http.StringContent(status == 200
                            ? "{\"linked\":true,\"discord_id\":\"123456789012345678\",\"username\":\"selftest\"}" : "{}", System.Text.Encoding.UTF8, "application/json") };
                    Features.Account.KmhDiscordLinkClient.AfterLinked = () => asked++;
                    // An older link waits for one confirmation too, through ConfirmExisting rather than Confirm.
                    int Confirmed(bool older)
                    {
                        Features.Account.KmhDiscordLinkClient.Reset();
                        Features.Account.KmhDiscordLinkClient.Apply(Newtonsoft.Json.Linq.JObject.Parse(older
                            ? "{\"linked\":true,\"needs_reconfirm\":true,\"discord_id\":\"123456789012345678\",\"username\":\"selftest\"}"
                            : "{\"linked\":false,\"pending\":{\"discord_id\":\"123456789012345678\",\"username\":\"selftest\",\"expires_at\":"
                              + DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds() + "}}"));
                        int before = asked;
                        if (older) Features.Account.KmhDiscordLinkClient.ConfirmExisting(); else Features.Account.KmhDiscordLinkClient.Confirm();
                        for (int i = 0; i < 300 && Features.Account.KmhDiscordLinkClient.Busy; i++) System.Threading.Thread.Sleep(10);
                        KmhMainThread.PumpForTest();
                        return asked - before;
                    }
                    int linked = Confirmed(false), reconfirmed = Confirmed(true);
                    status = 409;
                    int refused = Confirmed(false), refusedOlder = Confirmed(true);
                    return (linked == 1 && reconfirmed == 1 && refused == 0 && refusedOlder == 0,
                            $"asked after a confirm={linked}, a reconfirm={reconfirmed} (want 1 each); after refused ones={refused},{refusedOlder} (want 0)");
                }
                finally
                {
                    Features.Account.KmhDiscordLinkClient.AfterLinked = after;
                    GlobalHttp.RespondForTest = prior;
                    GlobalHttp.SuppressForTest = http;
                    Features.Account.KmhAccountStore.RootOverrideForTest = root;
                    Features.Account.KmhAccountStore.ResetForTest();
                    Features.Account.KmhDiscordLinkClient.Reset();
                }
            });

            Check("join ticket: after a Discord link, a fresh ticket goes only to the server that verified this session, and its refusal keeps the session verified", () =>
            {
                var had = Features.Global.KmhJoinTicketClient.SaveForTest();
                bool hadSent = Features.Global.KmhJoinTicketClient.TicketSentForTest;
                string hadNonce = Features.Global.KmhJoinTicketClient.SessionNonce, hadServer = SubProtocol.KmhDispatcher.ServerId;
                var sent = new List<string>();
                const string Srv = "selftest-again", Nonce = "n0nce-again-0123456789";
                Newtonsoft.Json.Linq.JObject Ticket(string server, string nonce)
                    => Newtonsoft.Json.Linq.JObject.Parse($"{{\"version\":2,\"server_id\":\"{server}\",\"session_nonce\":\"{nonce}\"}}");
                Features.Global.KmhJoinTicketClient.SendAgainForTest = t => sent.Add((string)t["server_id"]);
                Features.Global.KmhJoinTicketClient.FreshTicketForTest = s => System.Threading.Tasks.Task.FromResult(Ticket(s, Nonce));
                try
                {
                    int session = SubProtocol.KmhDispatcher.SessionGeneration;
                    SubProtocol.KmhDispatcher.ServerId = Srv;
                    Features.Global.KmhJoinTicketClient.SessionNonce = Nonce;
                    Features.Global.KmhJoinTicketClient.RestoreForTest((session, false, Srv));
                    bool unverified = Features.Global.KmhJoinTicketClient.PresentAgainForDiscord();
                    Features.Global.KmhJoinTicketClient.RestoreForTest((session, true, "another-server"));
                    bool elsewhere = Features.Global.KmhJoinTicketClient.PresentAgainForDiscord();
                    Features.Global.KmhJoinTicketClient.RestoreForTest((session, true, Srv));
                    bool here = Features.Global.KmhJoinTicketClient.PresentAgainForDiscord();
                    for (int i = 0; i < 200 && sent.Count == 0; i++) { KmhMainThread.PumpForTest(); System.Threading.Thread.Sleep(10); }
                    bool reached = sent.Count == 1 && sent[0] == Srv;
                    bool otherNonce = !Features.Global.KmhJoinTicketClient.SendAgain(session, Srv, Ticket(Srv, "another-nonce-0000000"));
                    bool oldSession = !Features.Global.KmhJoinTicketClient.SendAgain(session - 1, Srv, Ticket(Srv, Nonce));
                    Features.Global.KmhJoinTicketClient.TicketSentForTest = true;
                    Features.Global.KmhJoinTicketClient.SendAgain(session, Srv, Ticket(Srv, Nonce));
                    Features.Global.KmhJoinTicketClient.ApplyVerdict(false, false, "selftest refusal", "");
                    bool kept = Features.Global.KmhJoinTicketClient.ApprovableServer(session) == Srv;
                    bool ok = !unverified && !elsewhere && here && reached && otherNonce && oldSession && kept;
                    return (ok, $"unverified={unverified} otherServer={elsewhere} (want false); verifiedHere={here} sent={string.Join(",", sent)}; "
                              + $"otherNonceRefused={otherNonce} oldSessionRefused={oldSession}; verifiedAfterRefusal={kept}");
                }
                finally
                {
                    Features.Global.KmhJoinTicketClient.SendAgainForTest = null;
                    Features.Global.KmhJoinTicketClient.FreshTicketForTest = null;
                    Features.Global.KmhJoinTicketClient.TicketSentForTest = hadSent;
                    Features.Global.KmhJoinTicketClient.SessionNonce = hadNonce;
                    Features.Global.KmhJoinTicketClient.RestoreForTest(had);
                    SubProtocol.KmhDispatcher.ServerId = hadServer;
                }
            });

            Check("join ticket: a Discord change the server could not be told of is retried at Global's pace, a few times, never for ever", () =>
            {
                TimeSpan W(int attempt, double seconds) => Features.Global.KmhJoinTicketClient.DiscordRetryWait(attempt, TimeSpan.FromSeconds(seconds));
                bool permanentStops = W(1, 0) == TimeSpan.Zero;
                bool backsOff = W(1, 1) == TimeSpan.FromSeconds(15) && W(2, 1) == TimeSpan.FromSeconds(30) && W(4, 1) == TimeSpan.FromSeconds(120);
                bool keepsGlobalsWait = W(1, 200) == TimeSpan.FromSeconds(200);
                bool bounded = W(Features.Global.KmhJoinTicketClient.DiscordRefreshAttempts, 1) == TimeSpan.Zero && W(1, 3600) == TimeSpan.Zero;
                bool ok = permanentStops && backsOff && keepsGlobalsWait && bounded;
                return (ok, $"permanent stops {permanentStops}, backs off {backsOff}, keeps Global's wait {keepsGlobalsWait}, bounded {bounded}");
            });

            Check("join ticket: a verified join says which outage key it holds only in the server's stored form, never the key", () =>
            {
                string key = string.Concat(System.Linq.Enumerable.Repeat("ab", 32));
                string held = Features.Global.KmhJoinTicketClient.HeldResumeHash(key);
                bool ok = held == "7774c4f24019c67750d03229f781bda64591ecf18d33e8d5b53e073589ffa077"
                       && !held.Contains(key) && Features.Global.KmhJoinTicketClient.HeldResumeHash("") == "";
                return (ok, held);
            });

            Check("join ticket: the first ticket and a fresh one after a Discord link both tell the server which outage key this game holds", () =>
            {
                bool first = KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.KmhJoinTicketClient", "RunAsync").Contains("HeldResumeHash");
                bool again = KmhIlReader.CallsMadeBy("KMHPatch.Features.Global.KmhJoinTicketClient", "SendAgain").Contains("HeldResumeHash");
                return (first && again, $"first ticket {first}, fresh ticket {again}");
            });

            Social(Check);
            ColonyStats(Check);
            Standings(Check);
            QuickAdd(Check);
            Feedback(Check);
            FourthSpeed(Check);
            ChatKey(Check);
            ItemFacts(Check);
            return r;
        }

        private const string NeedsGame = KmhSelfTestResult.SkipPrefix + "needs a loaded game";

        private static void ItemFacts(Action<string, Func<(bool ok, string detail)>> Check)
        {
            int RotStart(string def) => Verse.DefDatabase<Verse.ThingDef>.GetNamed(def).GetCompProperties<RimWorld.CompProperties_Rottable>().TicksToRotStart;
            string Plain(string s) => UI.DialogLayout.StripTags(s ?? "");

            Check("item facts: a meal row names what it is made of and the range of its stacks' freshness; the search finds an ingredient", () =>
            {
                int start = RotStart("MealSimple");
                var f = new Items.KmhItemFacts { Ingredients = new List<string> { "RawPotatoes", "RawCorn" }, RotMin = 0, RotMax = start / 2 };
                string brief = Plain(UI.KmhItemFactsText.Brief("MealSimple", f)), tip = UI.KmhItemFactsText.Tip("MealSimple", f);
                string potato = UI.ItemLabels.ResolveLabel("RawPotatoes"), corn = UI.ItemLabels.ResolveLabel("RawCorn");
                bool names = brief.Contains(potato) && brief.Contains(corn) && tip.Contains(potato + ", " + corn);
                string mixed = UI.KmhText.Get("KMH_Item_FreshnessMixed", "Mixed freshness: some spoil in {0}, some in {1} unrefrigerated.",
                    RimWorld.GenDate.ToStringTicksToPeriod(start - start / 2, false, false, true, false, false),
                    RimWorld.GenDate.ToStringTicksToPeriod(start, false, false, true, false, false));
                bool range = brief.Contains("-") && tip.Contains(mixed);
                bool search = UI.KmhItemFactsText.Search("MealSimple", f).Contains(corn.ToLowerInvariant())
                              && UI.KmhItemFactsText.Search("MealSimple", f).Contains("rawpotatoes")
                              && !UI.KmhItemFactsText.Search("MealSimple", f).Contains("steel");
                var one = new Items.KmhItemFacts { RotMin = 600, RotMax = 600 };
                bool single = !Plain(UI.KmhItemFactsText.Brief("MealSimple", one)).Contains("-");
                return (names && range && search && single, $"brief='{brief}' names={names} range={range} search={search} single={single}");
            });

            Check("item facts: a rotting stack says so; an unknown ingredient name is drawn inert; goods with nothing to tell add nothing", () =>
            {
                int start = RotStart("MealSimple");
                string rotting = Plain(UI.KmhItemFactsText.Brief("MealSimple", new Items.KmhItemFacts { RotMin = start + 1, RotMax = start + 1 }));
                string odd = UI.KmhItemFactsText.Brief("MealSimple", new Items.KmhItemFacts { Ingredients = new List<string> { "<color=red>x</color>" } });
                bool ok = rotting.Contains(Verse.Translator.Translate("RotStateRotting").ToString())
                          && !odd.Contains("<color=red>")
                          && UI.KmhItemFactsText.Brief("Steel", null) == "" && UI.KmhItemFactsText.Brief("Steel", new Items.KmhItemFacts()) == ""
                          && UI.KmhItemFactsText.Tip("Steel", new Items.KmhItemFacts { RotMin = 5, RotMax = 5 }) == "";
                return (ok, $"rotting='{rotting}' odd='{odd}'");
            });

            Check("item facts: v1.4.0 and reward entries (no saved state) of food show as made fresh; other goods and keyed goods show nothing", () =>
            {
                Items.KmhItemFacts meal = UI.KmhItemFactsText.ForPlainKey("MealSimple");
                string brief = Plain(UI.KmhItemFactsText.Brief("MealSimple", meal));
                string expect = UI.KmhText.Get("KMH_Item_SpoilsBrief", "spoils in {0}",
                    RimWorld.GenDate.ToStringTicksToPeriod(RotStart("MealSimple"), false, true, true, false, true));
                bool ok = meal != null && meal.RotMin == 0 && meal.RotMax == 0 && (meal.Ingredients == null || meal.Ingredients.Count == 0)
                          && brief.Contains(expect) && ReferenceEquals(meal, UI.KmhItemFactsText.ForPlainKey("MealSimple"))
                          && UI.KmhItemFactsText.ForPlainKey("Steel") == null && UI.KmhItemFactsText.ForPlainKey("MealSimple|x|2") == null
                          && UI.KmhItemFactsText.ForPlainKey("NoSuchDef_kmh") == null;
                return (ok, $"brief='{brief}' expect='{expect}'");
            });

            Check("item facts: a listing takes the server's facts; a plain listing is made fresh; a stateful listing from an older server shows none", () =>
            {
                var f = new Items.KmhItemFacts { RotMin = 3, RotMax = 9 };
                bool ok = ReferenceEquals(UI.KmhItemFactsText.ForListing("MealSimple", "fp", f), f)
                          && UI.KmhItemFactsText.ForListing("MealSimple", "fp", null) == null
                          && UI.KmhItemFactsText.ForListing("MealSimple", "", null)?.RotMin == 0
                          && UI.KmhItemFactsText.ForListing("Steel", "", null) == null;
                return (ok, "server facts / older server / plain meal / plain steel");
            });

            Check("item facts: the guild vault's tooltip names each stack's ingredients; its one-line summary stays short", () =>
            {
                var meal = new Items.KmhThingPayload
                {
                    DefName = "MealSimple", StackCount = 6, Fingerprint = "m",
                    Facts = new Items.KmhItemFacts { Ingredients = new List<string> { "RawCorn" }, RotMin = 0, RotMax = 0 },
                };
                var view = new Dialog_KMHGuildHall.VaultView();
                view.Refresh(new GuildSnapshot { GuildPayloads = new List<Items.KmhThingPayload> { meal } }, k => k);
                string corn = UI.ItemLabels.ResolveLabel("RawCorn");
                return (view.Tip.Contains(corn) && !view.Line.Contains(corn), $"line='{view.Line}' tip='{view.Tip}'");
            });

            Check("item facts: the texts are built once per snapshot's facts, not every frame", () =>
            {
                var f = new Items.KmhItemFacts { Ingredients = new List<string> { "RawCorn" }, RotMin = 0, RotMax = 0 };
                string a = UI.KmhItemFactsText.Tip("MealSimple", f), b = UI.KmhItemFactsText.Tip("MealSimple", f);
                string s1 = UI.KmhItemFactsText.Search("MealSimple", f), s2 = UI.KmhItemFactsText.Search("MealSimple", f);
                return (a.Length > 0 && ReferenceEquals(a, b) && ReferenceEquals(s1, s2), $"tip cached={ReferenceEquals(a, b)} search cached={ReferenceEquals(s1, s2)}");
            });

            Check("item facts: payloads, listings and auctions read them off the wire; a deposit sends none", () =>
            {
                const string facts = "{\"ingredients\":[\"RawCorn\"],\"rot_min\":10,\"rot_max\":20}";
                var p = JsonConvert.DeserializeObject<Items.KmhThingPayload>("{\"def_name\":\"MealSimple\",\"stack_count\":4,\"facts\":" + facts + "}");
                var l = JsonConvert.DeserializeObject<Features.Marketplace.Dto.MarketplaceListing>("{\"id\":1,\"item_facts\":" + facts + "}");
                var a = JsonConvert.DeserializeObject<Features.Auctions.Dto.AuctionDto>("{\"id\":2,\"item_facts\":" + facts + "}");
                var old = JsonConvert.DeserializeObject<Items.KmhThingPayload>("{\"def_name\":\"MealSimple\",\"stack_count\":4}");
                string sent = JsonConvert.SerializeObject(new Items.KmhThingPayload { DefName = "MealSimple", StackCount = 4 });
                bool read = p.Facts?.Ingredients?[0] == "RawCorn" && p.Facts.RotMin == 10 && p.Facts.RotMax == 20
                            && l.ItemFacts?.RotMax == 20 && a.ItemFacts?.Ingredients?.Count == 1 && old.Facts == null;
                bool none = !sent.Contains("facts") && !sent.Contains("rot_min");
                return (read && none, $"read={read} depositClean={none}");
            });

            Check("item facts: Treasury, guild vault, item picker, Marketplace, auctions and mail all show them; the searches match ingredients", () =>
            {
                var missing = new List<string>();
                int places = 0;
                // Each row, tooltip, confirmation and search where goods are shown, by the method that draws or filters it.
                void Uses(string type, string method, params string[] calls)
                {
                    places++;
                    var made = new HashSet<string>();
                    foreach (System.Reflection.MethodBase m in KmhIlReader.MethodsCalledBy(type, method))
                        if (m.DeclaringType == typeof(UI.KmhItemFactsText)) made.Add(m.Name);
                    foreach (string c in calls) if (!made.Contains(c)) missing.Add(type.Substring(type.LastIndexOfAny(new[] { '.', '+' }) + 1) + "." + method + ":" + c);
                }
                const string F = "KMHPatch.Features.";
                Uses(F + "Treasury.Dialog_KMHTreasury", "DrawItemsList", "Brief", "Tip", "ForPlainKey");
                Uses("KMHPatch.UI.KmhItemRow", "Draw", "Brief", "Tip", "ForPlainKey");
                Uses("KMHPatch.UI.KmhItemRow", "DrawPayload", "Brief", "Tip");
                Uses("KMHPatch.UI.Dialog_KMHItemPicker", "DrawList", "Brief");
                Uses("KMHPatch.UI.Dialog_KMHItemPicker", "Build", "Search");
                Uses(F + "Marketplace.Dialog_KMHMarketplace+RowTextCache", "TextFor", "Brief");
                Uses(F + "Marketplace.Dialog_KMHMarketplace", "DrawRows", "Brief", "Tip", "Search");
                Uses(F + "Marketplace.Dialog_KMHMarketplace", "FactsOf", "ForListing");
                Uses(F + "Auctions.Dialog_KMHAuctions", "DrawRow", "Brief", "Tip");
                Uses(F + "Auctions.Dialog_KMHAuctions", "Build", "Search");
                Uses(F + "Auctions.Dialog_KMHAuctions", "FactsOf", "ForListing");
                Uses(F + "Mail.MailPanel", "GearLine", "Brief");
                Uses(F + "Mail.MailPanel", "ItemsLine", "Brief", "ForPlainKey");
                Uses(F + "Guilds.Dialog_KMHGuildHall", "VaultItemsSummary", "Brief", "ForPlainKey");
                return (missing.Count == 0, missing.Count == 0 ? $"all {places} places" : "missing " + string.Join(", ", missing));
            });
        }

        private static void FourthSpeed(Action<string, Func<(bool ok, string detail)>> Check)
        {
            const string Speed = "KMHPatch.Features.Speed.KmhFourthSpeed";
            List<string> Calls(string type, string method) => KmhIlReader.CallsMadeBy(type, method);
            Features.Speed.KmhFourthSpeed.Policy P(bool kmh, string caps, string disabled)
            {
                SubProtocol.KmhDispatcher.IsKmhServer = kmh;
                UI.KmhDashboardState.ResetForNewConnection();
                SubProtocol.KmhCapabilities.Apply(caps, present: true);
                if (disabled != null) Features.KmhFeatures.SetDisabled(disabled);
                return Features.Speed.KmhFourthSpeed.Now;
            }

            Check("fourth speed: the server decides - RimWorld's rule off Colony Nexus and on an older one, off where switched off, on otherwise", () =>
            {
                var caps = SubProtocol.KmhCapabilities.SaveForTest();
                var dash = UI.KmhDashboardState.SaveForTest();
                bool wasKmh = SubProtocol.KmhDispatcher.IsKmhServer;
                try
                {
                    var stock   = P(false, "fourth_speed", "");
                    var older   = P(true, "decimal_prices,federation", "");
                    var unheard = P(true, "fourth_speed,decimal_prices", null);
                    var on      = P(true, "fourth_speed,decimal_prices", "connected");
                    var off     = P(true, "fourth_speed,decimal_prices", "connected,fourth_speed");
                    bool ok = stock == Features.Speed.KmhFourthSpeed.Policy.NotKmh && older == Features.Speed.KmhFourthSpeed.Policy.Unsupported
                              && unheard == Features.Speed.KmhFourthSpeed.Policy.Unsupported && on == Features.Speed.KmhFourthSpeed.Policy.On
                              && off == Features.Speed.KmhFourthSpeed.Policy.Off;
                    return (ok, $"stock={stock} older={older} before-the-list={unheard} on={on} off={off}");
                }
                finally
                {
                    SubProtocol.KmhCapabilities.RestoreForTest(caps);
                    UI.KmhDashboardState.RestoreForTest(dash);
                    SubProtocol.KmhDispatcher.IsKmhServer = wasKmh;
                }
            });

            Check("fourth speed: a player gets it only where the server allows it, and development mode stays RimWorld Together's admin path", () =>
            {
                bool player = Features.Speed.KmhFourthSpeed.Usable(Features.Speed.KmhFourthSpeed.Policy.On, false)
                           && !Features.Speed.KmhFourthSpeed.Usable(Features.Speed.KmhFourthSpeed.Policy.Off, false)
                           && !Features.Speed.KmhFourthSpeed.Usable(Features.Speed.KmhFourthSpeed.Policy.Unsupported, false)
                           && !Features.Speed.KmhFourthSpeed.Usable(Features.Speed.KmhFourthSpeed.Policy.NotKmh, true);
                bool admin = Features.Speed.KmhFourthSpeed.Usable(Features.Speed.KmhFourthSpeed.Policy.Off, true);
                bool shown = Features.Speed.KmhFourthSpeed.ShowsButton(Features.Speed.KmhFourthSpeed.Policy.On)
                          && Features.Speed.KmhFourthSpeed.ShowsButton(Features.Speed.KmhFourthSpeed.Policy.Off)
                          && !Features.Speed.KmhFourthSpeed.ShowsButton(Features.Speed.KmhFourthSpeed.Policy.Unsupported)
                          && !Features.Speed.KmhFourthSpeed.ShowsButton(Features.Speed.KmhFourthSpeed.Policy.NotKmh);
                return (player && admin && shown, $"player={player} admin={admin} button={shown}");
            });

            Check("fourth speed: its button sits right of RimWorld's four and the controls keep their right edge", () =>
            {
                var given = new UnityEngine.Rect(1000f, 500f, 150f, 24f);
                UnityEngine.Rect grown = Features.Speed.KmhFourthSpeed.Widened(given, out UnityEngine.Rect b);
                float w = RimWorld.TimeControls.TimeButSize.x;
                bool ok = UnityEngine.Mathf.Approximately(b.xMax, given.x + 4f * w) && UnityEngine.Mathf.Approximately(b.x, grown.x + 4f * w)
                          && UnityEngine.Mathf.Approximately(grown.width, given.width + w) && b.width == w && b.y == given.y;
                return (ok, $"vanilla right edge {given.x + 4f * w}, button {b.x}-{b.xMax}, controls from {grown.x}");
            });

            Check("fourth speed: RimWorld's time controls carry the hook, and it reads the key, draws the button and sets the speed through RimWorld", () =>
            {
                var target = HarmonyLib.AccessTools.Method(typeof(RimWorld.TimeControls), nameof(RimWorld.TimeControls.DoTimeControlsGUI));
                bool patched = Ours(HarmonyLib.Harmony.GetPatchInfo(target)?.Prefixes);
                List<string> before = Calls(Speed, "BeforeTimeControls");
                bool wired = before.Contains("HandleKey") && before.Contains("Widened") && before.Contains("DrawButton");
                bool setter = Calls(Speed, "Select").Contains("set_CurTimeSpeed");
                return (patched && wired && setter, $"patched={patched} key+layout+button={wired} through-the-setter={setter}");
            });

            Check("fourth speed: the 4 key gives a player fourth speed where allowed, is refused with a message where off, and stays RimWorld's own in development mode", () =>
            {
                Verse.TickManager tm = Verse.Current.Game?.tickManager;
                if (tm == null || Verse.Find.WindowStack == null) return (false, NeedsGame);
                UnityEngine.KeyCode key = Verse.KeyPrefs.KeyPrefsData.GetBoundKeyCode(RimWorld.KeyBindingDefOf.TimeSpeed_Ultrafast, Verse.KeyPrefs.BindingSlot.A);
                if (key == UnityEngine.KeyCode.None) return (false, KmhSelfTestResult.SkipPrefix + "no key is bound to fourth speed in this profile");
                // As for keys 1-3, an open window that pauses the game holds the speed, so the key cannot be tried now.
                if (Verse.Find.WindowStack.WindowsForcePause) return (false, KmhSelfTestResult.SkipPrefix + "a window that pauses the game is open");
                UnityEngine.Event was = UnityEngine.Event.current;
                Verse.TimeSpeed speedWas = tm.CurTimeSpeed, preWas = tm.prePauseTimeSpeed;
                try
                {
                    UnityEngine.Event Press(UnityEngine.KeyCode k) { var e = new UnityEngine.Event { type = UnityEngine.EventType.KeyDown, keyCode = k }; UnityEngine.Event.current = e; return e; }
                    bool Try(Features.Speed.KmhFourthSpeed.Policy p, bool dev, out UnityEngine.Event e, UnityEngine.KeyCode k)
                    {
                        tm.CurTimeSpeed = Verse.TimeSpeed.Normal;
                        e = Press(k);
                        return Features.Speed.KmhFourthSpeed.HandleKey(p, e, dev);
                    }
                    bool onUsed = Try(Features.Speed.KmhFourthSpeed.Policy.On, false, out UnityEngine.Event on, key);
                    bool reached = onUsed && on.type == UnityEngine.EventType.Used && tm.CurTimeSpeed == Verse.TimeSpeed.Ultrafast;
                    bool offUsed = Try(Features.Speed.KmhFourthSpeed.Policy.Off, false, out UnityEngine.Event off, key);
                    bool refused = offUsed && off.type == UnityEngine.EventType.Used && tm.CurTimeSpeed == Verse.TimeSpeed.Normal
                                   && LiveMessage("This server's owner has turned fourth speed off.");
                    bool olderUsed = Try(Features.Speed.KmhFourthSpeed.Policy.Unsupported, false, out UnityEngine.Event older, key);
                    bool olderRefused = olderUsed && tm.CurTimeSpeed == Verse.TimeSpeed.Normal
                                        && LiveMessage("This server runs an older Colony Nexus that does not offer fourth speed.");
                    bool devLeft = !Try(Features.Speed.KmhFourthSpeed.Policy.Off, true, out UnityEngine.Event dev, key)
                                   && dev.type == UnityEngine.EventType.KeyDown && tm.CurTimeSpeed == Verse.TimeSpeed.Normal;
                    UnityEngine.KeyCode other = key == UnityEngine.KeyCode.Alpha9 ? UnityEngine.KeyCode.Alpha8 : UnityEngine.KeyCode.Alpha9;
                    bool otherLeft = !Try(Features.Speed.KmhFourthSpeed.Policy.On, false, out UnityEngine.Event o, other) && tm.CurTimeSpeed == Verse.TimeSpeed.Normal;
                    bool ok = reached && refused && olderRefused && devLeft && otherLeft;
                    return (ok, $"key {key}: allowed->{(reached ? "fourth" : "not fourth")}, off refused={refused}, older refused={olderRefused}, dev mode left to RimWorld={devLeft}, another key ignored={otherLeft}");
                }
                finally { UnityEngine.Event.current = was; tm.CurTimeSpeed = speedWas; tm.prePauseTimeSpeed = preWas; }
            });

            Check("fourth speed: a server that turns it off takes a running game back to third speed, the paused one too, and the hello is what tells it", () =>
            {
                bool wired = Calls("KMHPatch.SubProtocol.KmhHandshakeHandler", "OnHello").Contains("PolicyChanged")
                          && Calls("KMHPatch.SubProtocol.KmhApiClient", "ServeOnce").Contains("PolicyChanged");
                Verse.TickManager tm = Verse.Current.Game?.tickManager;
                if (tm == null) return wired ? (false, NeedsGame) : (false, "a hello does not re-apply the policy");
                Verse.TimeSpeed speedWas = tm.CurTimeSpeed, preWas = tm.prePauseTimeSpeed;
                try
                {
                    void Set(Verse.TimeSpeed cur, Verse.TimeSpeed pre) { tm.CurTimeSpeed = cur; tm.prePauseTimeSpeed = pre; }
                    Set(Verse.TimeSpeed.Ultrafast, Verse.TimeSpeed.Ultrafast);
                    bool keptOn = !Features.Speed.KmhFourthSpeed.Enforce(tm, Features.Speed.KmhFourthSpeed.Policy.On, false) && tm.CurTimeSpeed == Verse.TimeSpeed.Ultrafast;
                    bool keptDev = !Features.Speed.KmhFourthSpeed.Enforce(tm, Features.Speed.KmhFourthSpeed.Policy.Off, true) && tm.CurTimeSpeed == Verse.TimeSpeed.Ultrafast;
                    bool dropped = Features.Speed.KmhFourthSpeed.Enforce(tm, Features.Speed.KmhFourthSpeed.Policy.Off, false)
                                   && tm.CurTimeSpeed == Verse.TimeSpeed.Superfast && tm.prePauseTimeSpeed == Verse.TimeSpeed.Superfast;
                    Set(Verse.TimeSpeed.Paused, Verse.TimeSpeed.Ultrafast);
                    bool paused = Features.Speed.KmhFourthSpeed.Enforce(tm, Features.Speed.KmhFourthSpeed.Policy.Unsupported, false)
                                  && tm.CurTimeSpeed == Verse.TimeSpeed.Paused && tm.prePauseTimeSpeed == Verse.TimeSpeed.Superfast;
                    bool ok = wired && keptOn && keptDev && dropped && paused;
                    return (ok, $"hello wired={wired}, allowed kept={keptOn}, dev kept={keptDev}, off dropped to third={dropped}, paused resumes third={paused}");
                }
                finally { tm.CurTimeSpeed = speedWas; tm.prePauseTimeSpeed = preWas; }
            });

            Check("game pace: a retry counted in game ticks never polls the server faster than at third speed, so fourth speed adds no traffic", () =>
            {
                const int T = 1800;
                bool third = Features.Speed.KmhGamePace.Due(T, 5f, T);
                bool fourth = !Features.Speed.KmhGamePace.Due(T, 2f, T) && !Features.Speed.KmhGamePace.Due(T, 0.2f, T);
                bool ticks = !Features.Speed.KmhGamePace.Due(T - 1, 1000f, T);
                bool quest = !Features.Quests.QuestAutoVerify.RetryDue(T, 4.9f) && Features.Quests.QuestAutoVerify.RetryDue(T, 5f)
                             && Calls("KMHPatch.Features.Quests.QuestAutoVerify", "Scan").Contains("RetryDue");
                bool site = !Features.Sites.GameComponent_KMHSiteWorkerSync.ShouldReport(true, true, 300, 200, 10f, 20f)
                            && Features.Sites.GameComponent_KMHSiteWorkerSync.ShouldReport(true, true, 300, 200, 20f, 20f)
                            && Calls("KMHPatch.Features.Sites.GameComponent_KMHSiteWorkerSync", "ReportPresence").Contains("ThirdSpeedSeconds");
                bool ok = third && fourth && ticks && quest && site;
                return (ok, $"third speed due={third}, fourth held={fourth}, ticks still count={ticks}, quest verify={quest}, site rejoin={site}");
            });

            Check("fourth speed and chat key: their per-frame paths allocate nothing", () =>
            {
                System.Reflection.MethodInfo m = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
                if (m == null) return (false, KmhSelfTestResult.SkipPrefix + "this runtime cannot count allocations");
                // A delegate, not Invoke: a boxed result would be the only allocation measured.
                var Alloc = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), m);
                long probe = Alloc(); object[] sink = new object[64]; long calibrated = Alloc() - probe;
                if (calibrated <= 0 || sink.Length == 0) return (false, KmhSelfTestResult.SkipPrefix + "this runtime does not count allocations");
                var caps = SubProtocol.KmhCapabilities.SaveForTest();
                var dash = UI.KmhDashboardState.SaveForTest();
                bool wasKmh = SubProtocol.KmhDispatcher.IsKmhServer;
                UnityEngine.Event was = UnityEngine.Event.current;
                try
                {
                    P(true, "fourth_speed,decimal_prices", "connected");
                    UnityEngine.Event.current = new UnityEngine.Event { type = UnityEngine.EventType.Repaint };
                    Features.Speed.KmhFourthSpeed.RefreshTips();
                    Features.Comms.KmhChatHotkey.OnLowPriorityShortcuts();
                    const int N = 20000;
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    long before = Alloc();
                    int on = 0;
                    for (int i = 0; i < N; i++)
                    {
                        if (Features.Speed.KmhFourthSpeed.Now == Features.Speed.KmhFourthSpeed.Policy.On) on++;
                        Features.Speed.KmhFourthSpeed.RefreshTips();
                        Features.Comms.KmhChatHotkey.OnLowPriorityShortcuts();
                    }
                    long bytes = Alloc() - before;
                    double ns = sw.Elapsed.TotalMilliseconds * 1e6 / N;
                    return (bytes == 0 && on == N, $"{bytes} bytes over {N} passes, {ns:0} ns a pass (policy, tooltip cache, chat key)");
                }
                finally
                {
                    UnityEngine.Event.current = was;
                    SubProtocol.KmhCapabilities.RestoreForTest(caps);
                    UI.KmhDashboardState.RestoreForTest(dash);
                    SubProtocol.KmhDispatcher.IsKmhServer = wasKmh;
                }
            });
        }

        private static bool Ours(IEnumerable<HarmonyLib.Patch> patches)
        {
            if (patches != null) foreach (HarmonyLib.Patch p in patches) if (p.owner == Constants.HarmonyId) return true;
            return false;
        }

        private static bool LiveMessage(string text)
        {
            var live = HarmonyLib.AccessTools.Field(typeof(Verse.Messages), "liveMessages")?.GetValue(null) as System.Collections.IEnumerable;
            if (live == null) return false;
            foreach (object m in live)
                if (HarmonyLib.Traverse.Create(m).Field("text").GetValue() as string == text) return true;
            return false;
        }

        private static void ChatKey(Action<string, Func<(bool ok, string detail)>> Check)
        {
            Check("chat key: a rebindable Colony Nexus binding defaults to a key RimWorld and its expansions leave free, and warns on a clash", () =>
            {
                Verse.KeyBindingDef def = Features.Comms.KmhChatHotkey.Binding;
                Verse.KeyBindingCategoryDef cat = Features.Comms.KmhChatHotkey.Category;
                if (def == null || cat == null) return (false, "the KMH_OpenChat binding or its category did not load");
                UnityEngine.KeyCode dflt = def.defaultKeyCodeA;
                var clash = new List<string>();
                foreach (Verse.KeyBindingDef d in Verse.DefDatabase<Verse.KeyBindingDef>.AllDefsListForReading)
                    if (d != def && d.modContentPack != null && d.modContentPack.IsOfficialMod && (d.defaultKeyCodeA == dflt || d.defaultKeyCodeB == dflt))
                        clash.Add(d.defName);
                foreach (RimWorld.MainButtonDef b in Verse.DefDatabase<RimWorld.MainButtonDef>.AllDefsListForReading)
                    if (b.modContentPack != null && b.modContentPack.IsOfficialMod && b.defaultHotKey == dflt) clash.Add(b.defName);
                bool rebindable = def.category == cat && Verse.KeyPrefs.KeyPrefsData.keyPrefs.ContainsKey(def);
                bool warns = cat.isGameUniversal;
                foreach (string c in new[] { "Game", "MainTabs", "GameMapCamera", "SelectionMisc" })
                    if (!cat.checkForConflicts.Exists(x => x.defName == c)) warns = false;
                bool ok = dflt != UnityEngine.KeyCode.None && clash.Count == 0 && rebindable && warns;
                return (ok, $"default {dflt}, official clashes [{string.Join(",", clash)}], rebindable={rebindable}, conflict warnings={warns}");
            });

            Check("chat key: it toggles like a main tab - an open hub closes, a pop-out gets the caret, else chat opens where it was left", () =>
            {
                var S = Features.Comms.KmhChatHotkey.Surface.Hub; var Pp = Features.Comms.KmhChatHotkey.Surface.Popout;
                bool decide = Features.Comms.KmhChatHotkey.Decide(true, true, Pp, true) == Features.Comms.KmhChatHotkey.Step.CloseHub
                           && Features.Comms.KmhChatHotkey.Decide(false, true, S, true) == Features.Comms.KmhChatHotkey.Step.FocusPopout
                           && Features.Comms.KmhChatHotkey.Decide(false, false, Pp, true) == Features.Comms.KmhChatHotkey.Step.OpenPopout
                           && Features.Comms.KmhChatHotkey.Decide(false, false, Pp, false) == Features.Comms.KmhChatHotkey.Step.OpenHub
                           && Features.Comms.KmhChatHotkey.Decide(false, false, S, true) == Features.Comms.KmhChatHotkey.Step.OpenHub;
                Verse.WindowStack ws = Verse.Find.WindowStack;
                if (ws == null || ws.IsOpen<Features.Comms.Dialog_KMHComms>() || ws.IsOpen<Features.Comms.Dialog_KMHChatPopout>())
                    return decide ? (false, KmhSelfTestResult.SkipPrefix + "needs a window stack with no chat window open") : (false, "decisions wrong");
                var saved = Features.Comms.KmhChatHotkey.SaveForTest();
                try
                {
                    Features.Comms.KmhChatHotkey.LastOpened = S;
                    var first = Features.Comms.KmhChatHotkey.Activate();
                    bool opened = ws.IsOpen<Features.Comms.Dialog_KMHComms>();
                    var second = Features.Comms.KmhChatHotkey.Activate();
                    bool closed = !ws.IsOpen<Features.Comms.Dialog_KMHComms>();
                    bool ok = decide && first == Features.Comms.KmhChatHotkey.Step.OpenHub && opened && second == Features.Comms.KmhChatHotkey.Step.CloseHub && closed;
                    return (ok, $"decisions={decide}, first press {first} (open={opened}), second press {second} (closed={closed})");
                }
                finally
                {
                    ws.WindowOfType<Features.Comms.Dialog_KMHComms>()?.Close(false);
                    Features.Comms.KmhChatHotkey.RestoreForTest(saved);
                }
            });

            Check("chat key: whatever Keyboard config binds it to, a key or a mouse button, opens and closes chat, and the old binding stops", () =>
            {
                Verse.KeyBindingDef def = Features.Comms.KmhChatHotkey.Binding;
                Verse.WindowStack ws = Verse.Find.WindowStack;
                if (def == null || !Verse.KeyPrefs.KeyPrefsData.keyPrefs.TryGetValue(def, out Verse.KeyBindingData data)) return (false, "the KMH_OpenChat binding did not load");
                if (ws == null || ws.IsOpen<Features.Comms.Dialog_KMHComms>() || ws.IsOpen<Features.Comms.Dialog_KMHChatPopout>())
                    return (false, KmhSelfTestResult.SkipPrefix + "needs a window stack with no chat window open");
                UnityEngine.KeyCode a0 = data.keyBindingA, b0 = data.keyBindingB;
                UnityEngine.Event e0 = UnityEngine.Event.current;
                var saved = Features.Comms.KmhChatHotkey.SaveForTest();
                bool Press(UnityEngine.Event ev)
                {
                    UnityEngine.Event.current = ev;
                    Features.Comms.KmhChatHotkey.OnLowPriorityShortcuts();
                    return ws.IsOpen<Features.Comms.Dialog_KMHComms>();
                }
                try
                {
                    Features.Comms.KmhChatHotkey.LastOpened = Features.Comms.KmhChatHotkey.Surface.Hub;
                    data.keyBindingA = UnityEngine.KeyCode.Mouse4; data.keyBindingB = UnityEngine.KeyCode.None;
                    bool mouseOpens = Press(new UnityEngine.Event { type = UnityEngine.EventType.MouseDown, button = 4 });
                    data.keyBindingA = UnityEngine.KeyCode.F12;
                    bool oldIgnored = Press(new UnityEngine.Event { type = UnityEngine.EventType.MouseDown, button = 4 });
                    bool keyCloses = !Press(new UnityEngine.Event { type = UnityEngine.EventType.KeyDown, keyCode = UnityEngine.KeyCode.F12 });
                    bool defaultIgnored = !Press(new UnityEngine.Event { type = UnityEngine.EventType.KeyDown, keyCode = def.defaultKeyCodeA });
                    return (mouseOpens && oldIgnored && keyCloses && defaultIgnored,
                            $"bound to Mouse4, its press opened chat={mouseOpens}; rebound to F12, Mouse4 changed nothing={oldIgnored}, F12 closed it={keyCloses}, the default key did nothing={defaultIgnored}");
                }
                finally
                {
                    data.keyBindingA = a0; data.keyBindingB = b0;
                    UnityEngine.Event.current = e0;
                    ws.WindowOfType<Features.Comms.Dialog_KMHComms>()?.Close(false);
                    Features.Comms.KmhChatHotkey.RestoreForTest(saved);
                }
            });

            Check("chat key: it resumes the conversation that was open - Global anywhere, this server's only here, a guild only while in it, never mail", () =>
            {
                string g = Features.Chat.ChatChannels.Guild("Ironclad"), dm = Features.Chat.ChatChannels.Dm("ann", "bob");
                string Resume(string ch, string on, bool server, string now, string guild) => Features.Comms.KmhChatHotkey.Resume(ch, on, server, now, guild);
                bool global = Resume(Features.Chat.ChatChannels.Global, "a", false, "", null) == Features.Chat.ChatChannels.Global;
                bool here = Resume(dm, "a", true, "a", null) == dm && Resume(Features.Chat.ChatChannels.Server, "a", true, "a", null) == Features.Chat.ChatChannels.Server;
                bool elsewhere = Resume(dm, "a", true, "b", null) == null && Resume(dm, "a", false, "", null) == null;
                bool guild = Resume(g, "a", true, "a", g) == g && Resume(g, "a", true, "a", Features.Chat.ChatChannels.Guild("Other")) == null;
                bool mail = Resume("\0mail", "a", true, "a", null) == null && Resume(null, "a", true, "a", null) == null;
                return (global && here && elsewhere && guild && mail, $"global={global} this server={here} another server={elsewhere} guild={guild} mail/none={mail}");
            });

            Check("chat key: a key a text field already took never opens chat; only an untaken press does, after every window has seen it", () =>
            {
                Verse.WindowStack ws = Verse.Find.WindowStack;
                UnityEngine.KeyCode key = Features.Comms.KmhChatHotkey.BoundKey();
                var hook = HarmonyLib.AccessTools.Method(typeof(RimWorld.MainButtonsRoot), nameof(RimWorld.MainButtonsRoot.HandleLowPriorityShortcuts));
                bool hooked = Ours(HarmonyLib.Harmony.GetPatchInfo(hook)?.Postfixes);
                List<string> root = KmhIlReader.CallsMadeBy(HarmonyLib.AccessTools.Method(typeof(RimWorld.UIRoot_Play), nameof(RimWorld.UIRoot_Play.UIRootOnGUI)));
                bool afterWindows = root.IndexOf("WindowStackOnGUI") >= 0 && root.IndexOf("WindowStackOnGUI") < root.IndexOf("HandleLowPriorityShortcuts");
                if (ws == null || key == UnityEngine.KeyCode.None || ws.IsOpen<Features.Comms.Dialog_KMHComms>() || ws.IsOpen<Features.Comms.Dialog_KMHChatPopout>())
                    return hooked && afterWindows ? (false, KmhSelfTestResult.SkipPrefix + "needs a bound key and no chat window open") : (false, $"hooked={hooked} after windows={afterWindows}");
                UnityEngine.Event was = UnityEngine.Event.current;
                var saved = Features.Comms.KmhChatHotkey.SaveForTest();
                try
                {
                    Features.Comms.KmhChatHotkey.LastOpened = Features.Comms.KmhChatHotkey.Surface.Hub;
                    UnityEngine.Event.current = new UnityEngine.Event { type = UnityEngine.EventType.Used, keyCode = key };
                    Features.Comms.KmhChatHotkey.OnLowPriorityShortcuts();
                    bool taken = !ws.IsOpen<Features.Comms.Dialog_KMHComms>();
                    var press = new UnityEngine.Event { type = UnityEngine.EventType.KeyDown, keyCode = key };
                    UnityEngine.Event.current = press;
                    Features.Comms.KmhChatHotkey.OnLowPriorityShortcuts();
                    bool opened = ws.IsOpen<Features.Comms.Dialog_KMHComms>() && press.type == UnityEngine.EventType.Used;
                    bool ok = hooked && afterWindows && taken && opened;
                    return (ok, $"key {key}: hooked={hooked} after windows={afterWindows}, a taken key ignored={taken}, a free press opens={opened}");
                }
                finally
                {
                    UnityEngine.Event.current = was;
                    ws.WindowOfType<Features.Comms.Dialog_KMHComms>()?.Close(false);
                    Features.Comms.KmhChatHotkey.RestoreForTest(saved);
                }
            });
        }

        private static void QuickAdd(Action<string, Func<(bool ok, string detail)>> Check)
        {
            Check("friends: Quick Add sends a code as a target and an ID as an ID, says sent only on Global's yes, and says why on a no", () =>
            {
                Features.Friends.KmhFriendsClient.Saved saved = Features.Friends.KmhFriendsClient.SaveForTest();
                bool http = GlobalHttp.SuppressForTest, muted = Notifications.KmhNotifications.Muted;
                bool noSteam = Features.Account.KmhSteamPersona.AssumeNoSteamForTest;
                string root = Features.Account.KmhAccountStore.RootOverrideForTest;
                Func<System.Net.Http.HttpRequestMessage, System.Net.Http.HttpResponseMessage> prior = GlobalHttp.RespondForTest;
                var gate = new System.Threading.ManualResetEventSlim(false);
                string sentBody = "", answer = ""; int status = 200;
                string bea = new string('b', 32);
                Features.Friends.KmhFriendsClient.AddStage Settle()
                {
                    for (int i = 0; i < 200 && Features.Friends.KmhFriendsClient.AddState == Features.Friends.KmhFriendsClient.AddStage.Sending; i++)
                        System.Threading.Thread.Sleep(10);
                    for (int i = 0; i < 100 && Features.Friends.KmhFriendsClient.Busy; i++) System.Threading.Thread.Sleep(10);
                    return Features.Friends.KmhFriendsClient.AddState;
                }
                try
                {
                    GlobalHttp.SuppressForTest = true;
                    Notifications.KmhNotifications.Muted = true;
                    Features.Account.KmhSteamPersona.AssumeNoSteamForTest = true;
                    Features.Account.KmhAccountStore.RootOverrideForTest = System.IO.Path.Combine(
                        System.IO.Path.GetTempPath(), "kmh-quickadd-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Features.Account.KmhAccountStore.ResetForTest();
                    Features.Account.KmhAccountStore.Save(GlobalHttp.BaseUrl, "test-token", new string('f', 32), "me");
                    GlobalHttp.RespondForTest = req =>
                    {
                        sentBody = req.Content?.ReadAsStringAsync().Result ?? "";
                        gate.Wait(2000);
                        return new System.Net.Http.HttpResponseMessage((System.Net.HttpStatusCode)status)
                            { Content = new System.Net.Http.StringContent(answer, System.Text.Encoding.UTF8, "application/json") };
                    };
                    Features.Friends.KmhFriendsClient.ForgetForTest();

                    answer = "{\"outgoing\":[{\"player_global_id\":\"" + bea + "\",\"username\":\"bea\",\"state\":\"Pending\"}],"
                           + "\"resolved\":{\"player_global_id\":\"" + bea + "\",\"shown\":\"bea\"}}";
                    gate.Reset();
                    bool went = Features.Friends.KmhFriendsClient.QuickAdd(" kx7p-2m9q ");
                    var during = Features.Friends.KmhFriendsClient.AddState;
                    gate.Set();
                    var after = Settle();
                    string msg = Features.Friends.KmhFriendsClient.AddMessage, codeBody = sentBody;

                    // A pasted 32-character ID goes as an ID, which every Global understands.
                    gate.Set();
                    Features.Friends.KmhFriendsClient.ClearAdd();
                    Features.Friends.KmhFriendsClient.QuickAdd(bea.ToUpperInvariant());
                    Settle();
                    string idBody = sentBody;

                    status = 404; answer = "{\"error\":{\"code\":\"KMH-FRD-752\"}}";
                    Features.Friends.KmhFriendsClient.ClearAdd();
                    Features.Friends.KmhFriendsClient.QuickAdd("nobody-here");
                    var refused = Settle();
                    string why = Features.Friends.KmhFriendsClient.AddMessage;

                    status = 503; answer = "";
                    Features.Friends.KmhFriendsClient.ClearAdd();
                    Features.Friends.KmhFriendsClient.QuickAdd("someone");
                    var failed = Settle();
                    bool kept = Features.Friends.KmhFriendsClient.Outgoing.Count == 1 && Features.Friends.KmhFriendsClient.Offline;

                    bool ok = went && during == Features.Friends.KmhFriendsClient.AddStage.Sending
                              && after == Features.Friends.KmhFriendsClient.AddStage.Sent && msg.Contains("bea")
                              && codeBody.Contains("\"target\":\"kx7p-2m9q\"") && !codeBody.Contains("player_global_id")
                              && idBody.Contains("\"player_global_id\":\"" + bea + "\"")
                              && refused == Features.Friends.KmhFriendsClient.AddStage.Refused && why.Contains("friend code or username")
                              && failed == Features.Friends.KmhFriendsClient.AddStage.Failed && kept;
                    return (ok, $"during={during} after={after} '{msg}' code={codeBody} id={idBody} refused={refused} '{why}' failed={failed} kept={kept}");
                }
                finally
                {
                    gate.Set();
                    GlobalHttp.RespondForTest = prior;
                    GlobalHttp.SuppressForTest = http;
                    Notifications.KmhNotifications.Muted = muted;
                    Features.Account.KmhSteamPersona.AssumeNoSteamForTest = noSteam;
                    Features.Account.KmhAccountStore.RootOverrideForTest = root;
                    Features.Account.KmhAccountStore.ResetForTest();
                    Features.Friends.KmhFriendsClient.RestoreForTest(saved);
                    Features.Friends.KmhFriendsClient.ClearAdd();
                }
            });

            // A first launch must not stack What's New, the welcome pages and the link prompt every time.
            Check("first run: the welcome once, What's New only after an update (a later build of the same version included), and a turned-off welcome does not hide it", () =>
            {
                var fresh   = Patches.Patch_MainMenuDrawer_KmhSurface.Wanted(true, false, true, "", "1.3.1");
                var again   = Patches.Patch_MainMenuDrawer_KmhSurface.Wanted(true, true, true, "1.3.1", "1.3.1");
                var updated = Patches.Patch_MainMenuDrawer_KmhSurface.Wanted(true, true, true, "1.3.0", "1.3.1");
                var noWelc  = Patches.Patch_MainMenuDrawer_KmhSurface.Wanted(false, false, true, "1.3.0", "1.3.1");
                string key = Dialogs.Dialog_KMHWhatsNew.SeenKey;
                var nextBuild = Patches.Patch_MainMenuDrawer_KmhSurface.Wanted(true, true, true, SubProtocol.KmhProtocol.DisplayVersion, key);
                var sameBuild = Patches.Patch_MainMenuDrawer_KmhSurface.Wanted(true, true, true, key, key);
                bool ok = fresh == (true, false) && again == (false, false) && updated == (false, true) && noWelc == (false, true)
                          && nextBuild == (false, true) && sameBuild == (false, false);
                return (ok, $"fresh={fresh} again={again} updated={updated} welcomeOff={noWelc} laterBuild={nextBuild} sameBuild={sameBuild} (key {key})");
            });

            // A card that throws once must not take the config recovery panel, and its "menu reached" mark, with it.
            Check("main menu: the config recovery panel is drawn before the card and still drawn after the card faults", () =>
            {
                List<string> draw = KmhIlReader.CallsMadeBy("KMHPatch.UI.KmhMainMenuSurface", "Draw");
                bool first = draw.IndexOf("DrawRecoveryOnly") >= 0 && draw.IndexOf("DrawRecoveryOnly") < draw.IndexOf("DrawCard");
                bool afterFault = KmhIlReader.CallsMadeBy("KMHPatch.Patches.Patch_MainMenuDrawer_KmhSurface", "Postfix").Contains("DrawRecoveryOnly");
                return (first && afterFault, $"drawnFirst={first} drawnAfterFault={afterFault}");
            });

            Check("friends: Quick Add reads a typed value back before it is sent", () =>
            {
                string id = Dialogs.Dialog_KMHFriends.Hint("0123456789abcdef0123456789ABCDEF");
                string part = Dialogs.Dialog_KMHFriends.Hint("0123456789abcdef0123");
                string code = Dialogs.Dialog_KMHFriends.Hint("KX7P-2M9Q");
                string name = Dialogs.Dialog_KMHFriends.Hint("Ada_Lovelace");
                bool ok = id.Contains("player ID") && part.Contains("20") && code.Contains("friend code") && name.Contains("username")
                          && Dialogs.Dialog_KMHFriends.Hint("  ") == ""
                          && Features.Friends.KmhFriendsClient.FormatCode("kx7p2m9q") == "KX7P-2M9Q";
                return (ok, $"{id} | {part} | {code} | {name}");
            });
        }

        private static void Standings(Action<string, Func<(bool ok, string detail)>> Check)
        {
            Check("standings: a profile's ranks come best first from player boards only", () =>
            {
                var snap = new Features.Leaderboards.Dto.LeaderboardsSnapshot();
                Features.Leaderboards.Dto.LeaderboardBoard Board(string title, string scope, string source, int rank)
                {
                    var b = new Features.Leaderboards.Dto.LeaderboardBoard { Title = title, Scope = scope, Source = source, Total = 9 };
                    b.Rows.Add(new Features.Leaderboards.Dto.LeaderboardRow { Rank = rank, Name = "Ada" });
                    return b;
                }
                snap.Boards.Add(Board("Economy score", "player", "verified", 4));
                snap.Boards.Add(Board("Guild members", "guild", "verified", 1));
                snap.Boards.Add(Board("Kills", "player", "reported", 2));
                var ranks = Features.PlayerStats.PlayerProfilePanel.RanksFor(snap, "ada");
                bool ok = ranks.Count == 2 && ranks[0].title == "Kills" && ranks[0].reported && ranks[1].rank == 4;
                return (ok, string.Join(", ", ranks.ConvertAll(k => $"#{k.rank} {k.title}")));
            });

            // At 1280x720 the board keeps its width and the profile docks as a window; at 1920 it sits beside the board.
            Check("standings: the profile drawer opens only where the board keeps 720px", () =>
                (!Features.Standings.ProfileDrawer.Fits(1038f) && Features.Standings.ProfileDrawer.Fits(1330f),
                 $"drawer at 1330 = {Features.Standings.ProfileDrawer.Width(1330f)}"));
        }

        private static void Social(Action<string, Func<(bool ok, string detail)>> Check)
        {
            string Plan(UI.KmhPlayerMenu.Facts f)
                => string.Join(",", UI.KmhPlayerMenu.Plan(f).ConvertAll(c => c.ToString()));
            string id = new string('a', 32);

            Check("player menu: a name on this server gets profile, server DM, mail and a server block; adding says it needs their ID", () =>
            {
                string got = Plan(new UI.KmhPlayerMenu.Facts
                {
                    LocalName = "bob", NameIsPlayer = true, Linked = true, OnServer = true, ChatOn = true, MailOn = true, BlockingOn = true,
                });
                return (got == "Profile+,AddFriend-NoGlobalId,Message+ServerDm,Mail+,BlockHere+", got);
            });

            Check("player menu: a Global account is added, messaged and blocked on Global, never as a name on this server", () =>
            {
                string got = Plan(new UI.KmhPlayerMenu.Facts
                {
                    GlobalId = id, Linked = true, OnServer = true, ChatOn = true, MailOn = true, BlockingOn = true,
                });
                return (got == "AddFriend+,Message+GlobalDm,BlockEverywhere+,CopyId+", got);
            });

            Check("player menu: unlinked, every Global action says to link first and messaging falls back to this server", () =>
            {
                string both = Plan(new UI.KmhPlayerMenu.Facts
                {
                    LocalName = "bob", NameIsPlayer = true, GlobalId = id, OnServer = true, ChatOn = true, MailOn = true, BlockingOn = true,
                });
                string globalOnly = Plan(new UI.KmhPlayerMenu.Facts { GlobalId = id });
                string mailOnly = Plan(new UI.KmhPlayerMenu.Facts
                {
                    LocalName = "bob", NameIsPlayer = true, OnServer = true, MailOn = true, BlockingOn = true,
                });
                bool ok = both == "Profile+,AddFriend-NotLinked,Message+ServerDm,Mail+,BlockHere+,BlockEverywhere-NotLinked,CopyId+"
                          && globalOnly == "AddFriend-NotLinked,Message-NotLinked,BlockEverywhere-NotLinked,CopyId+"
                          && mailOnly == "Profile+,AddFriend-NotLinked,Message+Mail,BlockHere+";
                return (ok, $"both={both} | globalOnly={globalOnly} | mailOnly={mailOnly}");
            });

            Check("player menu: friendship state, a block, yourself and a relayed name each change what is offered", () =>
            {
                string friend = Plan(new UI.KmhPlayerMenu.Facts { GlobalId = id, Linked = true, Friendship = "friend" });
                string asked = Plan(new UI.KmhPlayerMenu.Facts { GlobalId = id, Linked = true, Friendship = "incoming" });
                string blocked = Plan(new UI.KmhPlayerMenu.Facts { GlobalId = id, Linked = true, BlockedEverywhere = true });
                string self = Plan(new UI.KmhPlayerMenu.Facts { LocalName = "me", NameIsPlayer = true, IsSelf = true, OnServer = true });
                string relayed = Plan(new UI.KmhPlayerMenu.Facts { LocalName = "disc", OnServer = true, BlockingOn = true });
                bool ok = friend == "RemoveFriend+,Message+GlobalDm,BlockEverywhere+,CopyId+"
                          && asked == "AcceptFriend+,DeclineFriend+,Message+GlobalDm,BlockEverywhere+,CopyId+"
                          && blocked == "AddFriend-YouBlocked,Message-YouBlocked,UnblockEverywhere+,CopyId+"
                          && self == "Profile+,Self-" && relayed == "NotAPlayer-,BlockHere+";
                return (ok, $"{friend} | {asked} | {blocked} | {self} | {relayed}");
            });

            // Owner decision C-D2: with blocking off the server keeps the lists and still allows an unblock.
            Check("player menu: with blocking off a kept block can be removed, and a new one waits", () =>
            {
                string kept = Plan(new UI.KmhPlayerMenu.Facts { LocalName = "disc", OnServer = true, BlockedHere = true });
                string fresh = Plan(new UI.KmhPlayerMenu.Facts { LocalName = "disc", OnServer = true });
                bool ok = kept == "NotAPlayer-,UnblockHere+" && fresh == "NotAPlayer-,BlockHere-BlockingOff";
                return (ok, $"{kept} | {fresh}");
            });

            // A server with standings off drops the stats request unanswered; the profile then waited for ever.
            Check("player menu: with standings off, View profile is greyed out and says why", () =>
            {
                string got = Plan(new UI.KmhPlayerMenu.Facts
                {
                    LocalName = "bob", NameIsPlayer = true, Linked = true, OnServer = true, ChatOn = true, MailOn = true, BlockingOn = true,
                    StandingsOff = true,
                });
                return (got == "Profile-StandingsOff,AddFriend-NoGlobalId,Message+ServerDm,Mail+,BlockHere+", got);
            });

            Check("feature switches: RWT's guild and leaderboard windows stay theirs, and waits say so, when the server turned the feature off", () =>
            {
                var saved = UI.KmhDashboardState.SaveForTest();
                try
                {
                    UI.KmhDashboardState.ApplyDisabled("guilds,auctions", true);
                    bool redirect = Patches.Patch_DLG_KmhRedirect.ShouldRedirect(true, "guilds")
                                    || !Patches.Patch_DLG_KmhRedirect.ShouldRedirect(true, "standings")
                                    || Patches.Patch_DLG_KmhRedirect.ShouldRedirect(false, "standings");
                    string off = Window_KMHBase.FeatureOff("auctions");
                    string loading = "loading", offWait = Window_KMHBase.WaitingText("auctions", false, loading);
                    string lateWait = Window_KMHBase.WaitingText("marketplace", true, loading);
                    string onWait = Window_KMHBase.WaitingText("marketplace", false, loading);
                    bool ok = !redirect && off != null && Window_KMHBase.FeatureOff("marketplace") == null
                              && offWait == off && lateWait != loading && lateWait != off && onWait == loading;
                    return (ok, $"redirectWrong={redirect} off='{offWait}' late='{lateWait}' on='{onWait}'");
                }
                finally { UI.KmhDashboardState.RestoreForTest(saved); }
            });

            Check("notices: a second letter within a minute is held for one combined letter, not shown at once", () =>
            {
                DateTime now = new DateTime(2026, 12, 12, 1, 0, 0, DateTimeKind.Utc);
                bool ok = Features.OfflineNotices.NotificationHandler.HoldForNow(now.AddSeconds(-10), now)
                          && !Features.OfflineNotices.NotificationHandler.HoldForNow(now.AddSeconds(-61), now)
                          && !Features.OfflineNotices.NotificationHandler.HoldForNow(DateTime.MinValue, now);
                return (ok, $"gap {Features.OfflineNotices.NotificationHandler.LetterGapSeconds} s");
            });

            Check("global chat: the sender's Global id survives the bridge, a relayed line carries none, and the menu acts on that account", () =>
            {
                string owner = new string('0', 32);
                Features.Chat.Dto.ChatMessage own = Features.Chat.GlobalChatBridge.ToMessage(new GlobalChatEntry
                    { MessageId = "m1", UserId = id, Username = "ann", SentAtUnix = 1789200000 });
                Features.Chat.Dto.ChatMessage relayed = Features.Chat.GlobalChatBridge.ToMessage(new GlobalChatEntry
                    { MessageId = "m2", UserId = owner, Username = "disc", RelaySource = "discord", SentAtUnix = 1789200000 });
                var g = UI.KmhPlayerMenu.TargetFor(own, Features.Chat.ChatChannels.Global);
                var rg = UI.KmhPlayerMenu.TargetFor(relayed, Features.Chat.ChatChannels.Global);
                var s = UI.KmhPlayerMenu.TargetFor(new Features.Chat.Dto.ChatMessage { FromUsername = "ann" }, Features.Chat.ChatChannels.Server);
                bool ok = own.SenderGlobalId == id && relayed.SenderGlobalId == ""
                          && g.GlobalId == id && string.IsNullOrEmpty(g.LocalName)
                          && string.IsNullOrEmpty(rg.GlobalId) && string.IsNullOrEmpty(rg.LocalName)
                          && s.LocalName == "ann" && string.IsNullOrEmpty(s.GlobalId) && s.NameIsPlayer;
                return (ok, $"own={own.SenderGlobalId} relayed='{relayed.SenderGlobalId}' global=({g.LocalName}|{g.GlobalId}) server=({s.LocalName}|{s.GlobalId})");
            });

            Check("friends: the presence answer fills the request lists and the tab count, and announces only a new request", () =>
            {
                Features.Friends.KmhFriendsClient.Saved saved = Features.Friends.KmhFriendsClient.SaveForTest();
                bool http = GlobalHttp.SuppressForTest, muted = Notifications.KmhNotifications.Muted;
                bool noSteam = Features.Account.KmhSteamPersona.AssumeNoSteamForTest;
                string root = Features.Account.KmhAccountStore.RootOverrideForTest;
                Func<System.Net.Http.HttpRequestMessage, System.Net.Http.HttpResponseMessage> prior = GlobalHttp.RespondForTest;
                var told = new List<string>();
                string answer = "";
                string Row(char c, string name)
                    => "{\"player_global_id\":\"" + new string(c, 32) + "\",\"username\":\"" + name + "\",\"state\":\"Pending\"}";
                try
                {
                    // In process only, as nobody: an empty account root, no Steam, and a responder for the answer.
                    GlobalHttp.SuppressForTest = true;
                    Notifications.KmhNotifications.Muted = true;
                    Features.Account.KmhSteamPersona.AssumeNoSteamForTest = true;
                    Features.Account.KmhAccountStore.RootOverrideForTest = System.IO.Path.Combine(
                        System.IO.Path.GetTempPath(), "kmh-presence-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Features.Account.KmhAccountStore.ResetForTest();
                    GlobalHttp.RespondForTest = req => new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
                        { Content = new System.Net.Http.StringContent(answer, System.Text.Encoding.UTF8, "application/json") };
                    Features.Friends.KmhFriendsClient.ForgetForTest();
                    Features.Friends.KmhFriendsClient.Announce = fresh => { lock (told) foreach (var d in fresh) told.Add(d.Username); };

                    answer = "{\"incoming\":[" + Row('a', "ann") + "]}";
                    bool done = Features.Friends.KmhPresenceReporter.ReportForTest("");
                    int first = Features.KmhUnread.FriendRequests(), toldFirst = told.Count;

                    answer = "{\"incoming\":[" + Row('a', "ann") + "," + Row('b', "bea") + "],\"outgoing\":[" + Row('c', "cid") + "]}";
                    long older = Features.Friends.KmhFriendsClient.NextRead();
                    done &= Features.Friends.KmhPresenceReporter.ReportForTest("");
                    int second = Features.KmhUnread.FriendRequests(), outgoing = Features.Friends.KmhFriendsClient.Outgoing.Count;
                    done &= Features.Friends.KmhPresenceReporter.ReportForTest("");

                    // An answer to a request that left before the newest applied one must not replace it.
                    Features.Friends.KmhFriendsClient.ApplyPresence(Newtonsoft.Json.Linq.JObject.Parse("{\"incoming\":[]}"), older);
                    int stale = Features.KmhUnread.FriendRequests();

                    bool ok = done && first == 1 && toldFirst == 0 && second == 2 && outgoing == 1
                              && told.Count == 1 && told[0] == "bea" && stale == 2;
                    return (ok, $"first={first} told={toldFirst} second={second} out={outgoing} announced=[{string.Join(",", told)}] afterStale={stale}");
                }
                finally
                {
                    GlobalHttp.RespondForTest = prior;
                    GlobalHttp.SuppressForTest = http;
                    Notifications.KmhNotifications.Muted = muted;
                    Features.Account.KmhSteamPersona.AssumeNoSteamForTest = noSteam;
                    Features.Account.KmhAccountStore.RootOverrideForTest = root;
                    Features.Account.KmhAccountStore.ResetForTest();
                    Features.Friends.KmhFriendsClient.RestoreForTest(saved);
                }
            });

            Check("friends: a pasted player ID is taken whole in any case or spacing, anything else is refused, and yours is shown whole", () =>
            {
                string mixed = "0123456789abcdef0123456789ABCDEF";
                string norm = Features.Friends.KmhFriendsClient.NormalizeId("  " + mixed + " ");
                string shown = Dialogs.Dialog_KMHAccount.PlayerIdText(norm);
                bool ok = norm == mixed.ToLowerInvariant()
                          && Features.Friends.KmhFriendsClient.NormalizeId(mixed.Substring(1)) == ""
                          && Features.Friends.KmhFriendsClient.NormalizeId(mixed + "0") == ""
                          && Features.Friends.KmhFriendsClient.NormalizeId("0123456789abcdef0123456789abcdeg") == ""
                          && shown.Contains(norm);
                return (ok, $"norm={norm} shown='{shown}'");
            });

            Check("friends: Steam matching reports only friendships it made, and the tab names the requests waiting", () =>
            {
                var state = Features.Friends.KmhSteamDiscoveryClient.State;
                int added = Features.Friends.KmhSteamDiscoveryClient.LastAdded;
                try
                {
                    Features.Friends.KmhSteamDiscoveryClient.SetResultForTest(Features.Friends.SteamDiscoveryState.Done, 2);
                    string some = Features.Friends.KmhSteamDiscoveryClient.Summary();
                    Features.Friends.KmhSteamDiscoveryClient.SetResultForTest(Features.Friends.SteamDiscoveryState.Done, 0);
                    string none = Features.Friends.KmhSteamDiscoveryClient.Summary();
                    // One number only: Global never sends a pending count, so a second one would always read 0.
                    int numbers = System.Text.RegularExpressions.Regex.Matches(some, @"\d+").Count;
                    string tab = Tabs.MainTabWindow_KMH.FriendsLabel(3), plain = Tabs.MainTabWindow_KMH.FriendsLabel(0);
                    bool ok = numbers == 1 && some.Contains("2") && none.Length > 0
                              && Features.Friends.KmhSteamDiscoveryClient.Explain().Length > 0
                              && tab.Contains("3") && !System.Text.RegularExpressions.Regex.IsMatch(plain, @"\d");
                    return (ok, $"some='{some}' none='{none}' tab='{tab}' plain='{plain}'");
                }
                finally { Features.Friends.KmhSteamDiscoveryClient.SetResultForTest(state, added); }
            });
        }

        private static void ColonyStats(Action<string, Func<(bool ok, string detail)>> Check)
        {
            const string Reporter = "KMHPatch.Features.PlayerStats.GameComponent_KMHColonyReporter";
            List<string> Calls(string type, string method) => KmhIlReader.CallsMadeBy(type, method);

            Check("colony report: the roster is the true top ten - most kills, then longest service - not the first ten in map order", () =>
            {
                var all = new List<Features.PlayerStats.Dto.ColonistEntry>();
                for (int i = 0; i < 12; i++) all.Add(new Features.PlayerStats.Dto.ColonistEntry { Name = "C" + i, Kills = i, Days = 100 - i });
                all.Add(new Features.PlayerStats.Dto.ColonistEntry { Name = "Vet", Kills = 11, Days = 400 });
                var top = Features.PlayerStats.GameComponent_KMHColonyReporter.TopRoster(all, Features.PlayerStats.GameComponent_KMHColonyReporter.RosterMax);
                string got = string.Join(",", top.ConvertAll(c => c.Name));
                bool used = Calls(Reporter, "BuildRoster").Contains("TopRoster");
                return (got == "Vet,C11,C10,C9,C8,C7,C6,C5,C4,C3" && used, $"{got} (report uses it: {used})");
            });

            Check("colony kills: a fallen colonist's kills stay counted, one raised again is not counted twice, and the report adds them", () =>
            {
                var tally = new Patches.GameComponent_KMHKillTally(null);
                tally.RecordFallen(new Patches.GameComponent_KMHKillTally.FallenColonist { Id = "Human1", Name = "Ada", Kills = 5, Humanlike = 3, Animal = 2 });
                tally.RecordFallen(new Patches.GameComponent_KMHKillTally.FallenColonist { Id = "Human2", Name = "Bo", Kills = 4, Mechanoid = 4 });
                var none = tally.FallenKills(new HashSet<string>());
                var raised = tally.FallenKills(new HashSet<string> { "Human2" });
                tally.RecordFallen(new Patches.GameComponent_KMHKillTally.FallenColonist { Id = "Human2", Name = "Bo", Kills = 6, Mechanoid = 6 });
                var again = tally.FallenKills(new HashSet<string>());
                bool adds = Calls(Reporter, "BuildReport").Contains("FallenKills");
                bool ok = none.Kills == 9 && none.Humanlike == 3 && none.Mechanoid == 4 && none.Animal == 2 && raised.Kills == 5
                          && again.Kills == 11 && tally.FallenCount == 2 && tally.ColonistDeaths == 3 && adds;
                return (ok, $"all={none.Kills} raised={raised.Kills} diedAgain={again.Kills} rows={tally.FallenCount} deaths={tally.ColonistDeaths} reportAdds={adds}");
            });

            Check("colony kills: past the cap the oldest fallen fold into a total, so no kill is lost", () =>
            {
                var tally = new Patches.GameComponent_KMHKillTally(null);
                int n = Patches.GameComponent_KMHKillTally.MaxFallen + 3;
                for (int i = 0; i < n; i++) tally.RecordFallen(new Patches.GameComponent_KMHKillTally.FallenColonist { Id = "Human" + i, Kills = 1 });
                long total = tally.FallenKills(new HashSet<string>()).Kills;
                bool ok = tally.FallenCount == Patches.GameComponent_KMHKillTally.MaxFallen && total == n;
                return (ok, $"rows={tally.FallenCount} kills={total}/{n}");
            });

            Check("colonists: population, deaths and kills share one rule, RimWorld's IsColonist", () =>
            {
                bool rule = Calls(Reporter, "IsCountedColonist").Contains("get_IsColonist");
                bool living = Calls(Reporter, "LivingColonists").Contains("IsCountedColonist");
                bool death = Calls("KMHPatch.Patches.Patch_Pawn_Kill_HuntTally", "Prefix").Contains("IsCountedColonist");
                return (rule && living && death, $"rule={rule} population={living} deaths={death}");
            });

            Check("colonists: counted on every map, in caravans and transporters, aboard a gravship and at KMH site work", () =>
            {
                List<string> c = Calls(Reporter, "LivingColonists");
                bool ok = c.Contains("get_AllMapsCaravansAndTravellingTransporters_Alive_Colonists") && c.Contains("get_CurrentGravship")
                          && c.Contains("AppendHeldPawns");
                return (ok, string.Join(",", c.FindAll(x => x.StartsWith("get_All") || x.Contains("Gravship") || x.Contains("Held"))));
            });

            Check("playtime: RimWorld's own per-game interacting time, not a clock that kept running idle and across games", () =>
            {
                bool ok = Calls(Reporter, "BuildReport").Contains("PlayedHours") && Calls(Reporter, "PlayedHours").Contains("get_RealPlayTimeInteracting");
                return (ok, ok ? "" : "the report's hours are not RimWorld's RealPlayTimeInteracting");
            });

            Check("recent combat: a colonist's own kills, newest first, bounded, inert where written and where received", () =>
            {
                var tally = new Patches.GameComponent_KMHKillTally(null);
                for (int i = 0; i < 45; i++) tally.NoteCombat(i % 2 == 0 ? "Human1" : "Human2", $"Killed <color=red>Raider{i}</color> · day {i}", i);
                List<string> mine = tally.RecentCombatOf("Human1", 8);
                bool shipped = Calls(Reporter, "BuildColonistProfile").Contains("RecentCombatOf");
                bool received = Calls("KMHPatch.Features.PlayerStats.PlayerStatsHandler", "OnColonistProfile").Contains("Inert");
                bool ok = tally.CombatCount == Patches.GameComponent_KMHKillTally.MaxCombatEvents && mine.Count == 8
                          && mine[0].Contains("Raider44") && mine[1].Contains("Raider42") && !mine.Exists(s => s.Contains("<"))
                          && tally.RecentCombatOf("nobody", 8).Count == 0 && shipped && received;
                return (ok, $"kept={tally.CombatCount} first='{(mine.Count > 0 ? mine[0] : "")}' shipped={shipped} received={received}");
            });

            Check("colonist profile: a profile sent with null lists arrives with empty ones, so no tab throws", () =>
            {
                var d = JsonConvert.DeserializeObject<Features.PlayerStats.Dto.ColonistProfile>(
                    "{\"traits\":null,\"skills\":null,\"incapable\":null,\"capacities\":[null,{\"name\":\"Sight\",\"pct\":90}],\"conditions\":null,\"recent_combat\":null}");
                bool nullsArrive = d.Skills == null && d.Capacities.Count == 2;
                Features.PlayerStats.PlayerStatsHandler.Normalized(d);
                bool ok = nullsArrive && d.Traits != null && d.Skills != null && d.Incapable != null && d.Conditions != null
                          && d.RecentCombat != null && d.Capacities.Count == 1 && d.Capacities[0].Name == "Sight"
                          && Calls("KMHPatch.Features.PlayerStats.PlayerStatsHandler", "OnColonistProfile").Contains("Normalized");
                return (ok, $"nullsArrive={nullsArrive} skills={(d.Skills == null ? "null" : d.Skills.Count.ToString())} capacities={d.Capacities?.Count}");
            });

            Check("traffic: a window asks for a colony report only while this connection has none", () =>
            {
                bool fresh = Features.PlayerStats.GameComponent_KMHColonyReporter.UiMaySend(-1, 3);
                bool sent = !Features.PlayerStats.GameComponent_KMHColonyReporter.UiMaySend(3, 3);
                bool next = Features.PlayerStats.GameComponent_KMHColonyReporter.UiMaySend(3, 4);
                bool gated = Calls(Reporter, "SendNow").Contains("UiMaySend");
                return (fresh && sent && next && gated, $"fresh={fresh} alreadySent={sent} newConnection={next} gated={gated}");
            });

            Check("traffic: the enforcement poll counts real seconds, not game ticks, and a snapshot that just arrived counts as asked", () =>
            {
                const long F = 1000, T = 1_000_000;
                bool first = Features.Enforcement.GameComponent_KMHEnforcementPoll.Due(T, 0, 0, F);
                bool soon = !Features.Enforcement.GameComponent_KMHEnforcementPoll.Due(T + 59 * F, T, 0, F);
                bool after = Features.Enforcement.GameComponent_KMHEnforcementPoll.Due(T + 60 * F, T, 0, F);
                bool pushed = !Features.Enforcement.GameComponent_KMHEnforcementPoll.Due(T + 90 * F, T, T + 50 * F, F);
                bool noTick = typeof(Features.Enforcement.GameComponent_KMHEnforcementPoll).GetMethod("GameComponentTick",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly) == null;
                bool stamped = Calls("KMHPatch.Features.Enforcement.EnforcementHandler", "OnSnapshot").Contains("GetTimestamp")
                               && Calls("KMHPatch.Features.Enforcement.GameComponent_KMHEnforcementPoll", "GameComponentUpdate").Contains("get_LastSnapshotStamp");
                bool ok = first && soon && after && pushed && noTick && stamped;
                return (ok, $"first={first} soon={soon} after={after} pushedCounts={pushed} offGameTicks={noTick} snapshotStamped={stamped}");
            });
        }

        private static void Feedback(Action<string, Func<(bool ok, string detail)>> Check)
        {
            List<string> Calls(string type, string method) => KmhIlReader.CallsMadeBy(type, method);

            Check("leave notice: a refused admission is explained at the main menu, a declined one is not", () =>
            {
                Action<string> had = Features.Enforcement.EnforcementAdmission.FailureForTest;
                try
                {
                    Features.Enforcement.EnforcementAdmission.FailureForTest = _ => { };
                    Features.Enforcement.EnforcementAdmission.Fail("RimWorld must restart to load this server's settings.");
                    string restart = Notifications.KmhNotifications.LastLeaveNotice ?? "";
                    Features.Enforcement.EnforcementAdmission.Fail("Mod order refused: <b>x</b>");
                    string generic = Notifications.KmhNotifications.LastLeaveNotice ?? "";
                    Notifications.KmhNotifications.AfterLeaving("sentinel");
                    Features.Enforcement.EnforcementAdmission.Fail("Player declined config enforcement.", declined: true);
                    bool declinedQuiet = Notifications.KmhNotifications.LastLeaveNotice == "sentinel";
                    bool shown = Calls("KMHPatch.UI.KmhMainMenuSurface", "Draw").Contains("ShowLeaveNotice");
                    // A game still needing config recovery is told that instead, whatever the reason.
                    bool recovery = Features.Enforcement.EnforcementProfileApplier.RecoveryRequired;
                    bool ok = restart.Contains("restart") && restart.Contains("join again") && declinedQuiet && shown
                              && (recovery ? generic.Contains("Restore my original configs")
                                           : generic.Contains("Mod order refused") && !generic.Contains("<b>") && generic.Contains("Report"));
                    return (ok, $"restart='{restart}' generic='{generic}' declinedQuiet={declinedQuiet} shownOnMenu={shown}");
                }
                finally { Features.Enforcement.EnforcementAdmission.FailureForTest = had; }
            });

            // Mutations: drop the ExplainIfUnadmitted call from the disconnect postfix, or make it return at once.
            Check("leave notice: a connection closed while still held for admission is explained once at the main menu; a declined or unheld one is not", () =>
            {
                if (Features.Enforcement.EnforcementAdmission.Pending || Features.Enforcement.EnforcementAdmission.Verified
                    || Features.Enforcement.EnforcementAdmission.IdentityHeld)
                    return (false, KmhSelfTestResult.SkipPrefix + "an admission is live in this game");
                Action<string> had = Features.Enforcement.EnforcementAdmission.FailureForTest;
                bool wasMuted = Notifications.KmhNotifications.Muted;
                Notifications.KmhNotifications.Muted = false;
                void Held()
                {
                    Features.Enforcement.EnforcementAdmission.Reset();
                    Features.Enforcement.EnforcementAdmission.Begin(SubProtocol.KmhEnvelope.TryParse(new SubProtocol.KmhEnvelope(SubProtocol.KmhProtocol.Kind.Hello,
                        new { admission_required = true, enforcement_enabled = true, settings_enforced = false }).Serialize()));
                    Notifications.KmhNotifications.ClearLeaveNoticeForTest();
                }
                try
                {
                    Features.Enforcement.EnforcementAdmission.FailureForTest = _ => { };
                    Notifications.KmhNotifications.AfterLeaving("sentinel");
                    Held();
                    Features.Enforcement.EnforcementAdmission.ExplainIfUnadmitted();
                    bool explained = Notifications.KmhNotifications.LeaveNoticePending && Notifications.KmhNotifications.LastLeaveNotice != "sentinel";
                    Notifications.KmhNotifications.ClearLeaveNoticeForTest();
                    Features.Enforcement.EnforcementAdmission.ExplainIfUnadmitted();
                    bool once = !Notifications.KmhNotifications.LeaveNoticePending;
                    Held();
                    Features.Enforcement.EnforcementAdmission.Fail("Player declined config enforcement.", declined: true);
                    Notifications.KmhNotifications.ClearLeaveNoticeForTest();
                    Features.Enforcement.EnforcementAdmission.ExplainIfUnadmitted();
                    bool declinedQuiet = !Notifications.KmhNotifications.LeaveNoticePending;
                    Features.Enforcement.EnforcementAdmission.Reset();
                    Features.Enforcement.EnforcementAdmission.ExplainIfUnadmitted();
                    bool unheldQuiet = !Notifications.KmhNotifications.LeaveNoticePending;
                    // Mutation: drop the version-mismatch branch - the menu then blames sign-in or settings.
                    Held();
                    var statusWas = SubProtocol.KmhTransport.Status; string textWas = SubProtocol.KmhHandshakeHandler.LastRefusalText;
                    SubProtocol.KmhTransport.Status = SubProtocol.KmhTransportStatus.VersionMismatch;
                    SubProtocol.KmhHandshakeHandler.LastRefusalText = "selftest older server";
                    Features.Enforcement.EnforcementAdmission.ExplainIfUnadmitted();
                    bool mismatchNamed = Notifications.KmhNotifications.LastLeaveNotice == "selftest older server";
                    SubProtocol.KmhTransport.Status = statusWas; SubProtocol.KmhHandshakeHandler.LastRefusalText = textWas;
                    Notifications.KmhNotifications.ClearLeaveNoticeForTest();
                    bool wired = Calls("KMHPatch.Patches.Patch_DisconnectionManager_KmhDisconnect", "Postfix").Contains("ExplainIfUnadmitted");
                    bool ok = explained && once && declinedQuiet && unheldQuiet && mismatchNamed && wired;
                    return (ok, $"explained={explained} once={once} declinedQuiet={declinedQuiet} unheldQuiet={unheldQuiet} mismatchNamed={mismatchNamed} wired={wired}");
                }
                finally
                {
                    Features.Enforcement.EnforcementAdmission.Reset();
                    Notifications.KmhNotifications.ClearLeaveNoticeForTest();
                    Notifications.KmhNotifications.Muted = wasMuted;
                    Features.Enforcement.EnforcementAdmission.FailureForTest = had;
                }
            });

            Check("version refusal: names both releases and who updates, never 'the server's log'", () =>
            {
                string newer = SubProtocol.KmhHandshakeHandler.MismatchText(SubProtocol.KmhProtocol.CurrentVersion + 1, "9.9.9");
                string older = SubProtocol.KmhHandshakeHandler.MismatchText(SubProtocol.KmhProtocol.CurrentVersion - 1, "1.0.0");
                string same = SubProtocol.KmhHandshakeHandler.MismatchText(SubProtocol.KmhProtocol.CurrentVersion, "");
                bool ok = newer.Contains("9.9.9") && newer.Contains(SubProtocol.KmhProtocol.DisplayVersion) && newer.Contains("Workshop")
                          && older.Contains("1.0.0") && older.Contains("server owner")
                          && !same.Contains("log") && same.Contains("Report");
                return (ok, $"newer='{newer}' older='{older}' same='{same}'");
            });

            Check("browser: the mod list copies in load order with Workshop links, offline servers hidden from All are counted, and double-click joins only where Join would", () =>
            {
                var profile = new Features.Global.ModProfileDto
                {
                    ServerId = "s",
                    Order = new List<string> { "core.a", "mod.b" },
                    Entries = new List<Features.Global.ModEntryDto>
                    {
                        new Features.Global.ModEntryDto { Name = "Mod B", PackageId = "mod.b", Kind = Features.Global.ModKindNames.Workshop, Id = "2009463077", Role = Features.Global.ModRoleNames.Optional },
                        new Features.Global.ModEntryDto { Name = "Core A", PackageId = "core.a", Kind = Features.Global.ModKindNames.Expansion },
                    },
                };
                string text = Features.Global.Dialog_KMHServerBrowser.ModListText("Test Server", profile);
                bool ordered = text.IndexOf("Core A", StringComparison.Ordinal) >= 0 && text.IndexOf("Core A", StringComparison.Ordinal) < text.IndexOf("Mod B", StringComparison.Ordinal);
                bool linked = text.Contains("https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077") && text.Contains("(optional)") && text.Contains("(DLC)")
                              && text.Contains("[mod.b]") && text.Contains("Test Server");
                bool hidden = Features.Global.Dialog_KMHServerBrowser.HidesOffline(Features.Global.BrowserTab.All, "Offline", "", false)
                              && !Features.Global.Dialog_KMHServerBrowser.HidesOffline(Features.Global.BrowserTab.All, "Offline", "x", false)
                              && !Features.Global.Dialog_KMHServerBrowser.HidesOffline(Features.Global.BrowserTab.All, "Offline", "", true)
                              && !Features.Global.Dialog_KMHServerBrowser.HidesOffline(Features.Global.BrowserTab.Official, "Offline", "", false);
                bool counted = Features.Global.Dialog_KMHServerBrowser.OfflineNote(0) == null && (Features.Global.Dialog_KMHServerBrowser.OfflineNote(3) ?? "").Contains("3");
                bool doubleClick = Features.Global.Dialog_KMHServerBrowser.JoinsOnDoubleClick(Features.Global.CompatState.Ready, false)
                                   && !Features.Global.Dialog_KMHServerBrowser.JoinsOnDoubleClick(Features.Global.CompatState.GameVersionMismatch, false)
                                   && !Features.Global.Dialog_KMHServerBrowser.JoinsOnDoubleClick(Features.Global.CompatState.Ready, true);
                const string B = "KMHPatch.Features.Global.Dialog_KMHServerBrowser";
                bool wired = Calls(B, "Visible").Contains("HidesOffline") && Calls(B, "Visible").Contains("OfflineNote")
                             && Calls(B, "DrawCard").Contains("JoinsOnDoubleClick") && Calls(B, "DrawDetails").Contains("ModListText");
                // The second restart an enforcing server makes after the first join is announced before Prepare starts.
                bool restartNote = Features.Global.Dialog_KMHPrepareJoin.WarnsOfEnforcementRestart(new Features.Global.ModProfileDto { EnforceSettings = true })
                                   && !Features.Global.Dialog_KMHPrepareJoin.WarnsOfEnforcementRestart(new Features.Global.ModProfileDto())
                                   && !Features.Global.Dialog_KMHPrepareJoin.WarnsOfEnforcementRestart(null)
                                   && Calls("KMHPatch.Features.Global.Dialog_KMHPrepareJoin", "DrawReview").Contains("WarnsOfEnforcementRestart");
                return (ordered && linked && hidden && counted && doubleClick && wired && restartNote,
                        $"ordered={ordered} linked={linked} hidden={hidden} counted={counted} doubleClick={doubleClick} wired={wired} restartNote={restartNote} text='{text.Replace("\n", " / ")}'");
            });

            Check("tab: Auctions, Want Board and Mail have their own tiles that follow the server's switches, and the Guild Hall tile counts invites", () =>
            {
                var saved = UI.KmhDashboardState.SaveForTest();
                try
                {
                    Features.KmhFeatures.SetDisabled("auctions,mail");
                    var tiles = Tabs.MainTabWindow_KMH.FeatureTiles();
                    Tabs.MainTabWindow_KMH.Tile Find(string label) => tiles.Find(t => t.Label == label);
                    var auctions = Find("Auctions"); var want = Find("Want Board"); var mail = Find("Mail");
                    bool present = auctions != null && want != null && mail != null && auctions.Open != null && want.Open != null && mail.Open != null;
                    bool follows = present && auctions.Off && mail.Off && !want.Off;
                    bool invites = Tabs.MainTabWindow_KMH.GuildHallLabel(2).Contains("2")
                                   && !System.Text.RegularExpressions.Regex.IsMatch(Tabs.MainTabWindow_KMH.GuildHallLabel(0), @"\d");
                    return (present && follows && invites, $"present={present} follows switches={follows} invites={invites} tiles={string.Join(",", tiles.ConvertAll(t => t.Label))}");
                }
                finally { UI.KmhDashboardState.RestoreForTest(saved); }
            });

            Check("reports: a report first seen with a reply on it is announced; a first run and a quiet first sighting are not", () =>
            {
                bool firstReply = Features.Reports.KmhMyReports.ShouldAnnounce(false, true, null, "new||1", 1);
                bool quietSighting = !Features.Reports.KmhMyReports.ShouldAnnounce(false, true, null, "new||0", 0);
                bool quietFirstRun = !Features.Reports.KmhMyReports.ShouldAnnounce(true, true, null, "new||1", 1);
                bool changed = Features.Reports.KmhMyReports.ShouldAnnounce(false, true, "new||0", "seen||0", 0)
                               && !Features.Reports.KmhMyReports.ShouldAnnounce(false, true, "seen||0", "seen||0", 0);
                bool wired = Calls("KMHPatch.Features.Reports.KmhMyReports", "Apply").Contains("ShouldAnnounce")
                             && Calls("KMHPatch.Features.Reports.Dialog_KMHReport", "DrawFooter").Contains("Open");
                return (firstReply && quietSighting && quietFirstRun && changed && wired,
                        $"firstReply={firstReply} quietSighting={quietSighting} quietFirstRun={quietFirstRun} changed={changed} wired={wired}");
            });

            Check("treasury: a pending deposit that reached the save and left the server's list is announced as final; an unsaved one is not", () =>
            {
                var ledger = new Features.Treasury.GameComponent_KMHDepositLedger(null);
                ledger.RecordDeposit("saved");
                ledger.BeginSave();
                ledger.RecordDeposit("unsaved");
                var both = new List<Features.Treasury.Dto.PendingDeposit>
                {
                    new Features.Treasury.Dto.PendingDeposit { TxnId = "saved" }, new Features.Treasury.Dto.PendingDeposit { TxnId = "unsaved" },
                };
                int seen = ledger.NoteFinalized(both);
                int again = ledger.NoteFinalized(both);
                int gone = ledger.NoteFinalized(new List<Features.Treasury.Dto.PendingDeposit>());
                int after = ledger.NoteFinalized(null);
                var selfHeal = typeof(Features.Treasury.GameComponent_KMHDepositLedger).GetMethod("SelfHeal",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public, null,
                    new[] { typeof(string), typeof(List<Features.Treasury.Dto.PendingDeposit>), typeof(DateTime) }, null);
                bool wired = selfHeal != null && KmhIlReader.CallsMadeBy(selfHeal).Contains("NoteFinalized");
                return (seen == 0 && again == 0 && gone == 1 && after == 0 && wired, $"first sight {seen}, unchanged {again}, both gone {gone} (one saved), then {after}, wired={wired}");
            });

            Check("sites: no Build button where the server refuses builds, and a site whose output is not allowed says so instead of 'no workers'", () =>
            {
                bool before = Features.Sites.Dialog_KMHSites.OffersBuild(null);
                bool off = !Features.Sites.Dialog_KMHSites.OffersBuild(new Features.Sites.Dto.SiteSnapshot { AllowCustomSites = false });
                bool on = Features.Sites.Dialog_KMHSites.OffersBuild(new Features.Sites.Dto.SiteSnapshot { AllowCustomSites = true });
                bool blocked = Features.Sites.Dialog_KMHSites.OutputBlocked(new Features.Sites.Dto.SiteEntry { IsProducing = false, PausedReason = "output_blocked" });
                bool idle = !Features.Sites.Dialog_KMHSites.OutputBlocked(new Features.Sites.Dto.SiteEntry { IsProducing = false, PausedReason = "no_workers" });
                bool wired = Calls("KMHPatch.Features.Sites.Dialog_KMHSites", "DrawContents").Contains("OffersBuild");
                return (before && off && on && blocked && idle && wired, $"beforeSnapshot={before} off={off} on={on} blocked={blocked} idle={idle} wired={wired}");
            });

            Check("keys: the Colony Nexus tab has its own rebindable key, shipped unbound so it takes no key RimWorld or RimWorld Together uses", () =>
            {
                RimWorld.MainButtonDef tab = Verse.DefDatabase<RimWorld.MainButtonDef>.GetNamedSilentFail("KMH");
                Verse.KeyBindingDef key = tab?.hotKey;
                bool ok = key != null && key.defName == "KMH_OpenColonyNexusTab" && key.defaultKeyCodeA == UnityEngine.KeyCode.None
                          && key.defaultKeyCodeB == UnityEngine.KeyCode.None && key.category?.defName == "MainTabs";
                return (ok, $"tab={(tab == null ? "missing" : "found")} key={key?.defName ?? "none"} A={key?.defaultKeyCodeA} B={key?.defaultKeyCodeB} category={key?.category?.defName}");
            });

            Check("video: Play here needs the server's video relay too, not only its playback setting", () =>
            {
                var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
                var enabled = typeof(Features.Chat.ChatYouTube).GetField("_enabled", flags);
                var offered = typeof(Features.Chat.ChatVideoServer).GetField("_offered", flags);
                object wasEnabled = enabled.GetValue(null), wasOffered = offered.GetValue(null);
                try
                {
                    enabled.SetValue(null, true);
                    offered.SetValue(null, false);
                    bool refused = !Features.Chat.ChatPanel.CanPlayHere("https://youtu.be/abc123defgh");
                    offered.SetValue(null, true);
                    bool allowed = !SubProtocol.KmhDispatcher.IsKmhServer || Features.Chat.ChatPanel.CanPlayHere("https://youtu.be/abc123defgh");
                    // The download follows the API link's host, which PublicApiHost or the player's override may set.
                    bool host = Features.Chat.ChatVideoServer.VideoHost("api.example.org", "203.0.113.9") == "api.example.org"
                                && Features.Chat.ChatVideoServer.VideoHost("", "203.0.113.9") == "203.0.113.9"
                                && Calls("KMHPatch.Features.Chat.ChatVideoServer", "OnResolved").Contains("get_ConnectedHost");
                    return (refused && allowed && host, $"no relay refused={refused}, relay offered allowed={allowed} (on a server={SubProtocol.KmhDispatcher.IsKmhServer}), api host followed={host}");
                }
                finally { enabled.SetValue(null, wasEnabled); offered.SetValue(null, wasOffered); }
            });
        }
    }
}
