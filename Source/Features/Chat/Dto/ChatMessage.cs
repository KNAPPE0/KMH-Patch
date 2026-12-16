using Newtonsoft.Json;

namespace KMHPatch.Features.Chat.Dto
{
    // Field names must stay byte-identical with the server DTO (KMH-Server-Addon Features/Chat/Dto/ChatMessage.cs).
    public class ChatMessage
    {
        [JsonProperty("id")]             public long   Id           { get; set; } = 0;
        [JsonProperty("channel")]        public string Channel      { get; set; } = "";
        [JsonProperty("from")]           public string FromUsername { get; set; } = "";
        [JsonProperty("body")]           public string Body         { get; set; } = "";
        [JsonProperty("sent_utc_ticks")] public long   SentUtcTicks { get; set; } = 0;
        [JsonProperty("origin")]         public string Origin       { get; set; } = "ingame";
        [JsonProperty("verified")]       public bool   SenderVerified { get; set; }
        // A claim until KmhDeveloperMark believes it: from Global's field, or from an official server.
        [JsonProperty("dev")]            public bool   SenderDeveloper { get; set; }
        // Server-vetted host, not "fetch this": the client waits for a player click because fetching reveals their IP.
        [JsonProperty("image")]          public string ImageUrl      { get; set; } = "";
        [JsonProperty("is_video")]       public bool   IsVideo       { get; set; }
        // Server-converted copy for formats this client cannot decode; ImageUrl stays populated as the fallback.
        [JsonProperty("media_id")]       public string MediaId       { get; set; } = "";
        // Opaque re-fetch handle: Discord signs CDN urls for 24h but history keeps messages for 48.
        [JsonProperty("media_ref")]      public string MediaRef      { get; set; } = "";

        // Global Chat only, set by this client: the sender's Global account, never a server's wire field.
        [JsonIgnore]                     public string SenderGlobalId { get; set; } = "";

        // Global Chat only, set by this client: the server whose Discord bridge relayed the line, as Global names it.
        [JsonIgnore]                     public string RelayedBy { get; set; } = "";

        // These are set by GlobalChatBridge only. No game server can opt in to player-authenticated Global fetches.
        [JsonIgnore] internal string GlobalImageKey { get; set; } = "";
        [JsonIgnore] internal bool SuppressBodyPreviews { get; set; }

        public bool FromDiscord => Origin == "discord";

        // The name is a self-chosen display string, not a player; old servers omit the flag and correctly read false.
        public bool UnverifiedSender => FromDiscord && !SenderVerified;

        // Every field, the client-set ones included, with another body: a hand-listed copy dropped RelayedBy.
        internal ChatMessage WithBody(string body)
        {
            var c = (ChatMessage)MemberwiseClone();
            c.Body = body;
            return c;
        }
    }
}
