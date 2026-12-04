using KMHPatch.Diagnostics;
using KMHPatch.Features.Quests.Dto;
using KMHPatch.Notifications;
using KMHPatch.SubProtocol;
using KMHPatch.UI;

namespace KMHPatch.Features.Quests
{
    // Mutations send only the quest id and the server rebroadcasts, so no mutation needs its own response handler.
    internal static class QuestHandler
    {
        public static void Register()
        {
            KmhDispatcher.RegisterHandler(KmhProtocol.Kind.QuestSnapshot, OnSnapshot);
        }

        public static bool RequestSnapshot() => KmhDispatcher.Send(KmhProtocol.Kind.QuestRequest, null);

        public static bool TryClaim(long questId)   => SendMutation(KmhProtocol.Kind.QuestClaim, questId, "Claim sent");
        public static bool TrySubmit(long questId)  => SendMutation(KmhProtocol.Kind.QuestSubmit, questId, "Submission sent");
        public static bool TryCancel(long questId)  => SendMutation(KmhProtocol.Kind.QuestCancel, questId, "Cancel sent");
        public static bool TryAbandon(long questId) => SendMutation(KmhProtocol.Kind.QuestAbandon, questId, "Abandon sent");
        // Bounty-kind only: DeliverItem auto-completes server-side on the treasury check inside Submit.
        public static bool TryApprove(long questId) => SendMutation(KmhProtocol.Kind.QuestApprove, questId, "Approval sent");

        // The server trusts this report and pays the escrowed bounty.
        public static bool TryVerify(long questId) => SendMutation(KmhProtocol.Kind.QuestVerify, questId, "Completion reported");

        public static bool TrySubmitProof(long questId, string proofText, string proofImageUrl)
            => KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.QuestSubmitProof, new
            {
                quest_id        = questId,
                proof_text      = proofText ?? "",
                proof_image_url = proofImageUrl ?? "",
            }), "Submitting proof…");

        public static bool TryReview(long questId, bool approve, string note)
            => KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.QuestReview, new
            {
                quest_id = questId,
                approve  = approve,
                note     = note ?? "",
            }), approve ? "Approval sent" : "Rejection sent");

        private static bool Refuse(string why)
        {
            KmhNotifications.Rejected(why);
            return false;
        }

        // Sends the whole QuestEntry shape, so per-kind fields ride along and the server validates them all.
        public static bool TryPostDraft(QuestEntry draft, int expiresInHours)
        {
            if (draft == null) return false;
            if (string.IsNullOrWhiteSpace(draft.Title)) return Refuse("Quest needs a title");
            if (draft.BountySilver < 0) return Refuse("Bounty silver cannot be negative");
            // Built as a JObject because expires_hours lives outside the QuestEntry shape.
            var payload = Newtonsoft.Json.Linq.JObject.FromObject(draft);
            payload["expires_hours"] = expiresInHours < 0 ? 0 : expiresInHours;
            // The whole draft names the action, so two different quests posted close together never share an op id.
            return KmhNotifications.AfterSend(KmhDispatcher.Send(KmhProtocol.Kind.QuestPost, payload,
                KmhOpId.For("quest.post|" + payload.ToString(Newtonsoft.Json.Formatting.None))), "Posting quest…");
        }

        // The SDK's shapes, posted as drafts: no target, so the server marks it manual sign-off.
        public static bool TryPostBounty(string title, string description, int bountySilver,
                                         string visibility = KmhVisibility.Public,
                                         int    expiresInHours = 0)
            => TryPostDraft(new QuestEntry
            {
                Kind = QuestEntry.KindBounty, Visibility = visibility ?? KmhVisibility.Public,
                Title = title, Description = description ?? "", BountySilver = bountySilver,
            }, expiresInHours);

        public static bool TryPostDeliverItem(
            string title,
            string description,
            int    bountySilver,
            string targetItemDefName,
            int    targetItemQty,
            string visibility     = KmhVisibility.Public,
            int    expiresInHours = 0)
        {
            if (string.IsNullOrWhiteSpace(targetItemDefName)) return Refuse("Target item is required");
            if (targetItemQty <= 0) return Refuse("Target quantity must be greater than 0");
            return TryPostDraft(new QuestEntry
            {
                Kind = QuestEntry.KindDeliverItem, Visibility = visibility ?? KmhVisibility.Public,
                Title = title, Description = description ?? "", BountySilver = bountySilver,
                TargetItemDefName = targetItemDefName, TargetItemQty = targetItemQty,
            }, expiresInHours);
        }

        // Optimistic only; a server-side refusal is corrected by the next snapshot.
        private static bool SendMutation(string kind, long questId, string flashOnSent)
            => KmhNotifications.AfterSend(KmhDispatcher.Send(kind, new { quest_id = questId }), flashOnSent);

        private static void OnSnapshot(KmhEnvelope env)
        {
            QuestSnapshot snapshot = env?.DataAs<QuestSnapshot>();
            if (snapshot == null)
            {
                KmhLog.Warn("Quest snapshot envelope had no parseable payload, ignoring");
                return;
            }
            QuestCache.Apply(snapshot);
        }
    }
}
