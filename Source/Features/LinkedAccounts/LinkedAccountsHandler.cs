using KMHPatch.Diagnostics;
using KMHPatch.Features.LinkedAccounts.Dto;
using KMHPatch.Notifications;
using KMHPatch.SubProtocol;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.LinkedAccounts
{
    internal static class LinkedAccountsHandler
    {
        public static void Register()
        {
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.LinkedAccountsSnapshot, OnSnapshot);
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.LinkCode,               OnLinkCode);
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.DiscordGlobalOffer,     OnGlobalOffer);
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.DiscordGlobalConsentResult, OnConsentResult);
            Account.KmhDiscordLinkClient.AfterStatus = ShowWaitingOffer;
        }

        public static bool RequestSnapshot()
        {
            return KmhDispatcher.Send(KmhProtocol.Kind.LinkedAccountsRequest, null);
        }

        // A code is only shown in answer to the player's own request, so a server cannot push text or a clipboard at will.
        private static System.DateTime _requestedUtc = System.DateTime.MinValue;
        internal static readonly System.TimeSpan AnswerWindow = System.TimeSpan.FromMinutes(2);

        public static bool RequestCode()
        {
            bool sent = KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.LinkRequest, null));
            if (sent) _requestedUtc = System.DateTime.UtcNow;
            return sent;
        }

        internal static bool ExpectingCode(System.DateTime nowUtc) => nowUtc - _requestedUtc <= AnswerWindow;

        internal static bool AcceptCode(string code, System.DateTime nowUtc)
        {
            if (!ExpectingCode(nowUtc) || !WellFormed(code)) return false;
            _requestedUtc = System.DateTime.MinValue;
            return true;
        }

        internal static bool WellFormed(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length < 4 || code.Length > 16) return false;
            foreach (char c in code) if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))) return false;
            return true;
        }

        internal static void ArmForTest(System.DateTime requestedUtc) => _requestedUtc = requestedUtc;

        private static void OnSnapshot(KmhEnvelope env)
        {
            LinkedAccountsSnapshot snapshot = env?.DataAs<LinkedAccountsSnapshot>();
            if (snapshot == null)
            {
                KmhLog.Warn("LinkedAccounts snapshot envelope had no parseable payload, ignoring");
                return;
            }
            LinkedAccountsCache.Apply(snapshot);
        }

        private static void OnLinkCode(KmhEnvelope env)
        {
            string code = env?.GetString("code");
            // Said only in answer to the player's own request; an unasked empty frame is ignored like any other.
            if (string.IsNullOrEmpty(code))
            {
                if (ExpectingCode(System.DateTime.UtcNow)) { _requestedUtc = System.DateTime.MinValue; KmhNotifications.Rejected(UI.KmhText.Get("KMH_Link_NoCode", "Server did not return a link code")); }
                return;
            }
            if (!AcceptCode(code, System.DateTime.UtcNow))
            { KmhLog.Warn("LinkedAccounts: ignored a link code that was not asked for or is not a link code."); return; }
            int mins = env.GetInt("ttl_minutes", 0);
            string ttl = mins > 0 && mins <= 1440 ? " " + UI.KmhText.Get("KMH_Link_CodeTtl", "(expires in {0} min, one use)", mins) : "";
            // The clipboard and the window stack are main-thread only, and a throw here would only be logged.
            KmhMainThread.Post(() =>
            {
                // The confirm step is named here too: the code alone links nothing, and the player checks the @username.
                Find.WindowStack.Add(new Dialog_MessageBox(
                    UI.KmhText.Get("KMH_Link_CodeIntro", "Your Discord link code:") + $"\n\n<b>{code}</b>{ttl}\n\n"
                    + UI.KmhText.Get("KMH_Link_CodeWhere", "In Discord, post it in one of this server's bot channels: !kmh-link {0}", code) + "\n\n"
                    + UI.KmhText.Get("KMH_Link_CodeConfirm",
                        "Then type /kmh link confirm here. You are shown the @username of the Discord account that used the code - confirm only if it is yours."),
                    UI.KmhText.Get("KMH_Link_CopyCode", "Copy code"), () => { try { GUIUtility.systemCopyBuffer = code; } catch { } },
                    UI.KmhText.Get("KMH_Link_Close", "Close"), null));
            });
        }

        // The server names no Discord account; this client shows its own link from Global, and Global tells the server
        // only after the player approved that server there.
        // ApprovedHere: this answer made the approval at Global, so a refusal withdraws it; one made before stays.
        internal sealed class Offer { public int Session; public string ServerId = ""; public bool ApprovedHere; }
        private static Offer _offer;
        private static Offer _awaitingResult;
        private static Dialog_MessageBox _offerDialog;
        // The session whose offer waits for this client's own Discord status to arrive.
        private static int _offerWaitingFor = -1;

        internal static Offer PendingOfferForTest => _offer;
        internal static void SetOfferForTest(Offer o) => _offer = o;

        // Seams for the Global calls, so the order and the withdrawal can be checked without Global.
        internal static System.Func<string, System.Threading.Tasks.Task<(string Error, bool Already)>> ApproveForTest;
        internal static System.Func<string, System.Threading.Tasks.Task<string>> RevokeForTest;
        internal static System.Action<bool> ConsentSentForTest;

        private static void OnGlobalOffer(KmhEnvelope env) => KmhMainThread.Post(ShowOffer);

        // Only the server this session's own v2 ticket was verified by: a hello's claim alone is never approved at Global.
        internal static bool TakeOffer()
        {
            int session = KmhDispatcher.SessionGeneration;
            string server = Global.KmhJoinTicketClient.ApprovableServer(session);
            if (!KmhDispatcher.IsKmhServer || server.Length == 0 || server != KmhDispatcher.ServerId) return false;
            _offer = new Offer { Session = session, ServerId = server };
            return true;
        }

        internal static void ShowOffer()
        {
            // The offer comes with the join, while the colony still loads: a window opened then is lost with the scene, so it
            // waits for the loaded game.
            if (!(UiReadyForTest?.Invoke() ?? (Current.ProgramState == ProgramState.Playing && Find.WindowStack != null)))
            {
                _offerWaitingForGame = KmhDispatcher.SessionGeneration;
                return;
            }
            // One question at a time: a server repeating the offer must not stack windows over the game.
            if (_offerDialog != null && Find.WindowStack.IsOpen(_offerDialog)) return;
            // Only a link this client knows is confirmed at Global can be offered; a status not yet loaded is waited for once.
            if (!Account.KmhDiscordLinkClient.LinkedAndConfirmed)
            {
                Account.DiscordLinkState state = Account.KmhDiscordLinkClient.State;
                if (state == Account.DiscordLinkState.Unknown || state == Account.DiscordLinkState.Loading)
                {
                    _offerWaitingFor = KmhDispatcher.SessionGeneration;
                    Account.KmhDiscordLinkClient.Refresh();
                }
                return;
            }
            if (!TakeOffer()) return;
            string server = UI.KmhDisplayText.Inert(string.IsNullOrEmpty(KmhDispatcher.ServerName) ? UI.KmhText.Get("KMH_Link_ThisServer", "this server") : KmhDispatcher.ServerName, 60);
            string shown = Dialogs.Dialog_KMHAccount.DiscordName(Account.KmhDiscordLinkClient.Username);
            _offerDialog = new Dialog_MessageBox(
                UI.KmhText.Get("KMH_Link_OfferTitle", "Use Discord {0} (id {1}) on {2}?", shown, Account.KmhDiscordLinkClient.DiscordId, server) + "\n\n"
                + UI.KmhText.Get("KMH_Link_OfferBody",
                    "This is the Discord account you linked to Colony Nexus. Use lets Colony Nexus Global tell this server which account it is, and the server can then let it trade, buy and post for you from Discord. Change it any time on the Account page or with /kmh unlink."),
                UI.KmhText.Get("KMH_Link_OfferUse", "Use"), () => _ = Answer(true),
                UI.KmhText.Get("KMH_Link_OfferNotHere", "Not on this server"), () => _ = Answer(false));
            Find.WindowStack.Add(_offerDialog);
        }

        // The session whose offer waits for its game to finish loading.
        private static int _offerWaitingForGame = -1;
        internal static int OfferWaitingForGameForTest => _offerWaitingForGame;
        internal static System.Func<bool> UiReadyForTest;

        // Called when a game has loaded or started; shown once loading is done, in the game's own scene.
        internal static void ShowOfferAfterLoad()
        {
            if (_offerWaitingForGame < 0) return;
            LongEventHandler.ExecuteWhenFinished(() =>
            {
                if (_offerWaitingForGame != KmhDispatcher.SessionGeneration) { _offerWaitingForGame = -1; return; }
                _offerWaitingForGame = -1;
                ShowOffer();
            });
        }

        private static void ShowWaitingOffer()
        {
            if (_offerWaitingFor != KmhDispatcher.SessionGeneration) return;
            _offerWaitingFor = -1;
            if (Account.KmhDiscordLinkClient.LinkedAndConfirmed) ShowOffer();
        }

        // Approve at Global first, then consent, and only on the session and server that asked; declining approves nothing.
        internal static async System.Threading.Tasks.Task<bool> Answer(bool accept)
        {
            Offer o = _offer;
            _offer = null;
            if (!StillAsking(o)) return false;
            if (accept)
            {
                (string error, bool already) = await (ApproveForTest ?? (id => Account.KmhDiscordLinkClient.ApproveServerAsync(id, System.Threading.CancellationToken.None)))(o.ServerId);
                if (error.Length > 0)
                {
                    // Global approves only a server joined in the last few minutes; rejoining gives it a fresh join.
                    bool rejoin = error == Account.KmhDiscordLinkClient.CodeNoRecentJoin;
                    KmhMainThread.Post(() => KmhNotifications.Rejected(rejoin
                        ? UI.KmhText.Get("KMH_Link_ApproveRejoin", "Colony Nexus Global has no recent join to this server from you, so nothing was shared. Rejoin this server, then try again.")
                        : UI.KmhText.Get("KMH_Link_ApproveFailed", "Colony Nexus Global could not approve this server, so nothing was shared. Try again with /kmh link use.")));
                    return false;
                }
                o.ApprovedHere = !already;
                if (!StillAsking(o)) { Withdraw(o); return false; }
                _awaitingResult = o;
            }
            if (ConsentSentForTest != null) { ConsentSentForTest(accept); return true; }
            KmhMainThread.Post(() =>
            {
                if (StillAsking(o)) KmhDispatcher.Send(KmhProtocol.Kind.DiscordGlobalConsent, new { accept = accept });
                else Withdraw(o);
            });
            return true;
        }

        private static bool StillAsking(Offer o)
            => o != null && o.Session == KmhDispatcher.SessionGeneration && !string.IsNullOrEmpty(o.ServerId)
            && string.Equals(o.ServerId, KmhDispatcher.ServerId ?? "", System.StringComparison.Ordinal)
            && o.ServerId == Global.KmhJoinTicketClient.ApprovableServer(o.Session);

        private static void OnConsentResult(KmhEnvelope env)
        {
            bool accept = env?.GetBool("accept") ?? false, ok = env?.GetBool("ok") ?? false;
            KmhMainThread.Post(() => ConsentAnswered(accept, ok));
        }

        // The server refused what this client approved at Global: the approval made for it is withdrawn there.
        internal static bool ConsentAnswered(bool accept, bool ok)
        {
            Offer o = _awaitingResult;
            _awaitingResult = null;
            if (o == null || !accept || ok || o.Session != KmhDispatcher.SessionGeneration) return false;
            return Withdraw(o);
        }

        private static bool Withdraw(Offer o)
        {
            if (o == null || !o.ApprovedHere) return false;
            _ = WithdrawAsync(o.ServerId);
            return true;
        }

        private static async System.Threading.Tasks.Task WithdrawAsync(string serverId)
        {
            string error;
            try { error = await (RevokeForTest ?? (id => Account.KmhDiscordLinkClient.RevokeApprovalAsync(id, System.Threading.CancellationToken.None)))(serverId).ConfigureAwait(false); }
            catch (System.Exception ex) { error = ex.GetType().Name; }
            if (error.Length > 0)
                KmhMainThread.Post(() => KmhNotifications.Rejected(UI.KmhText.Get("KMH_Link_WithdrawFailed",
                    "Colony Nexus Global could not be reached to withdraw this server's approval. Revoke it on the Account page.")));
        }

        // A click on a window left open answers nothing, as the offer it would answer is already gone.
        public static void ForgetOffer()
        {
            _offer = null;
            _awaitingResult = null;
            _offerWaitingFor = -1;
            _offerWaitingForGame = -1;
            Dialog_MessageBox open = _offerDialog;
            _offerDialog = null;
            if (open != null) KmhMainThread.Post(() => { try { open.Close(false); } catch { } });
        }
    }
}
