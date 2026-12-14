namespace KMHPatch.SubProtocol
{
    public enum KmhTransportStatus
    {
        Offline,          // not on a KMH server (or disconnected)
        ApiConnecting,
        ApiConnected,
        ChatFallback,     // talking over the legacy RWT-chat transport
        VersionMismatch,
        AuthFailed,
    }

    public static class KmhTransport
    {
        public static KmhTransportStatus Status { get; internal set; } = KmhTransportStatus.Offline;

        // Set only when an advertised transport could not be reached; a chat-only server and a dead port look alike without it.
        public static string DegradedReason { get; internal set; }

        public static string StatusLabel
        {
            get
            {
                switch (Status)
                {
                    case KmhTransportStatus.ApiConnected:    return UI.KmhText.Get("KMH_Transport_Connected", "Colony Nexus API connected");
                    case KmhTransportStatus.ApiConnecting:   return UI.KmhText.Get("KMH_Transport_Connecting", "Colony Nexus API connecting…");
                    case KmhTransportStatus.ChatFallback:
                        return string.IsNullOrEmpty(DegradedReason) ? UI.KmhText.Get("KMH_Transport_ChatFallback", "RWT chat fallback")
                                                                    : UI.KmhText.Get("KMH_Transport_PortDown", "RWT chat - Colony Nexus port unreachable");
                    case KmhTransportStatus.VersionMismatch: return UI.KmhText.Get("KMH_Transport_VersionMismatch", "Version mismatch");
                    case KmhTransportStatus.AuthFailed:      return UI.KmhText.Get("KMH_Transport_AuthFailed", "Colony Nexus auth failed");
                    default:                                 return UI.KmhText.Get("KMH_Transport_Offline", "Colony Nexus offline");
                }
            }
        }
    }
}
