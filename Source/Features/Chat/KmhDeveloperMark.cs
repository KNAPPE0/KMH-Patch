using System;
using KMHPatch.Features.Chat.Dto;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Chat
{
    // The developer mark is believed only from Colony Nexus's own Global: on a Global line from its field, on a server line
    // only when that server is an official one this client dialled. A name, however it reads, never carries it.
    [StaticConstructorOnStartup]
    internal static class KmhDeveloperMark
    {
        internal const string GlobalPrefix = "[Developer] ";
        internal static readonly Color Gold = new Color(0.957f, 0.722f, 0.235f);
        internal const float IconSize = 18f;

        public static readonly Texture2D Icon = Load();

        internal static bool? TrustForTest;
        internal static bool? OfficialServerForTest;

        private static Texture2D Load()
        {
            try { return ContentFinder<Texture2D>.Get("KMHPatch/Brand/DevShield", reportFailure: false); }
            catch { return null; }
        }

        internal static bool Shows(ChatMessage m)
        {
            if (m == null || !m.SenderDeveloper || !(TrustForTest ?? Global.GlobalHttp.IsFirstParty)) return false;
            if (ChatChannels.IsGlobal(m.Channel)) return true;
            return !m.FromDiscord && (OfficialServerForTest ?? OnOfficialServer());
        }

        internal static bool OnOfficialServer()
        {
            Global.ServerCardDto card = Discord.KmhRichPresence.CardForCurrentServer();
            return card != null && card.Official;
        }

        // Older clients read the title in the name, so Global keeps it there; this client shows the mark instead.
        internal static string Name(string shown)
            => shown != null && shown.StartsWith(GlobalPrefix, StringComparison.Ordinal) ? shown.Substring(GlobalPrefix.Length) : shown ?? "";

        internal static string Label()
            => $"<color={UI.KmhTheme.Hex(Gold)}><b>[{UI.KmhText.Get("KMH_Chat_DevTitle", "Developer")}]</b></color> ";

        internal static string Tip()
            => UI.KmhText.Get("KMH_Chat_DevTip", "Colony Nexus developer. Colony Nexus Global confirmed this account and its Steam sign-in; nobody else can show this mark.");
    }
}
