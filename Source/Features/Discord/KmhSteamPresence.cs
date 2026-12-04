using System;
using System.Reflection;
using KMHPatch.Diagnostics;
using KMHPatch.Features.Global;

namespace KMHPatch.Features.Discord
{
    // Steam offers Join Game only for its reserved "connect" key. Reflected: outside Steam there is no Steamworks.
    internal static class KmhSteamPresence
    {
        internal const string ConnectKey = "connect";

        // Steam caps a rich presence value at 256 bytes and drops the whole key if it is longer.
        internal const int MaxConnectLength = 256;

        internal const string Prefix = "+kmh ";

        private static string _lastConnect = "";
        internal static string LastConnectForTest => _lastConnect;
        internal static Func<string, bool> SetForTest;

        // Same rules as the Discord join: a password or an unlisted server is not ours to hand to a friend.
        internal static string ConnectFor(ServerCardDto card)
        {
            if (card == null || !KmhJoinGate.MayAdvertise(card)) return "";
            string s = Prefix + card.ServerId;
            return s.Length <= MaxConnectLength ? s : "";
        }

        internal static bool TryReadServerId(string connect, out string serverId)
            => KmhPresenceJoin.TryReadServerId(connect, Prefix, out serverId);

        // Presence off hides which server you are on, so Steam's Join Game (which names it) is withdrawn too.
        internal static bool MayOffer(KMHPatchSettings s, bool onKmhServer) => s.DiscordPresenceEnabled && s.AllowDiscordJoin && onKmhServer;

        // Throttled: Tick runs every frame and finding the card walks the whole directory under a lock.
        private static readonly TimeSpan Recheck = TimeSpan.FromSeconds(1);
        private static DateTime _nextCheck = DateTime.MinValue;

        public static void Tick()
        {
            try
            {
                if (DateTime.UtcNow < _nextCheck) return;
                _nextCheck = DateTime.UtcNow + Recheck;

                string wanted = MayOffer(KMHPatchMod.SettingsOrDefault, SubProtocol.KmhDispatcher.IsKmhServer)
                    ? ConnectFor(KmhRichPresence.CardForCurrentServer())
                    : "";

                if (wanted == _lastConnect) return;
                // Recorded only once Steam took it: a withdrawal Steam missed would keep advertising a server left behind.
                if (!(SetForTest ?? (v => Set(ConnectKey, v)))(wanted)) return;
                _lastConnect = wanted;
                KmhLog.Debug(wanted.Length == 0 ? "Steam: Join Game withdrawn." : "Steam: Join Game offered to friends.");
            }
            catch (Exception ex) { KmhLog.Debug($"Steam presence: tick failed ({ex.GetType().Name})."); }
        }

        // An empty value is how Steamworks clears one key without touching the others.
        private static bool Set(string key, string value)
        {
            if (!Account.KmhSteamPersona.SteamIsRunning) return false;
            try
            {
                Type friends = Features.Account.KmhSteamInterop.Find("Steamworks.SteamFriends");
                MethodInfo m = friends?.GetMethod("SetRichPresence", BindingFlags.Public | BindingFlags.Static,
                                                  null, new[] { typeof(string), typeof(string) }, null);
                if (m == null)
                {
                    KmhLog.Debug("Steam: this Steamworks build does not expose SetRichPresence.");
                    return false;
                }
                return m.Invoke(null, new object[] { key, value }) as bool? ?? false;
            }
            catch (Exception ex) { KmhLog.Debug($"Steam presence: could not set '{key}' ({ex.GetType().Name})."); return false; }
        }

        internal static void ResetForTest(string last = "") { _lastConnect = last; _nextCheck = DateTime.MinValue; }
    }
}
