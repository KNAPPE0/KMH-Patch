using KMHPatch.Features.Mail;
using KMHPatch.Features.Mail.Dto;

namespace KMHPatch.Features.Wealth.Sources
{
    // Unaccepted outgoing attachments stay the sender's until claimed or refunded; uncounted, mail shelters value.
    internal sealed class MailWealthSource : IKmhWealthSource
    {
        public string Name => "Mail";

        public float SilverValue()
        {
            MailSnapshot s = MailCache.Snapshot;
            return s == null ? 0f : s.EscrowedOutSilver + s.EscrowedOutPayloadValue + KmhWealthValue.Keyed(s.EscrowedOutItems);
        }
    }
}
