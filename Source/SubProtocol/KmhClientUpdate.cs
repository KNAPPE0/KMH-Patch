using System.Text.RegularExpressions;
using KMHPatch.Diagnostics;
using KMHPatch.Notifications;
using RimWorld;
using Verse;

namespace KMHPatch.SubProtocol
{
    // The server names the client release it ships beside; a client older than that asks its player to update.
    internal static class KmhClientUpdate
    {
        // Volatile: hellos arrive on the network thread, the letter goes out from a game update.
        private static volatile string _heard;
        private static volatile string _pending;

        internal static void Heard(string release)
        {
            if (!ShouldTell(KmhProtocol.DisplayVersion, release, _heard)) return;
            _heard = release;
            _pending = release;
            KmhLog.Warn($"This server's Colony Nexus release is v{release}; this client is {KmhProtocol.ClientBuild} - asking the player to update.");
        }

        internal static void Reset() { _heard = null; _pending = null; }

        // Once per release per session: a join sends several hellos.
        internal static bool ShouldTell(string mine, string release, string alreadyHeard)
            => release != alreadyHeard && IsBehind(mine, release);

        // 1.3.1 and 1.3.1.0 are one release; anything else is unreadable, and unreadable is never newer.
        internal static bool IsBehind(string mine, string release)
        {
            System.Version have = ReleaseOf(mine), want = ReleaseOf(release);
            return have != null && want != null && have < want;
        }

        internal static System.Version ReleaseOf(string version)
        {
            Match m = Regex.Match(version ?? "", @"^(\d{1,5})\.(\d{1,5})(?:\.(\d{1,5}))?(?:\.(\d{1,5}))?$");
            if (!m.Success) return null;
            int Part(int g) => m.Groups[g].Success ? int.Parse(m.Groups[g].Value) : 0;
            return new System.Version(Part(1), Part(2), Part(3), Part(4));
        }

        internal static string Title() => UI.KmhText.Get("KMH_Update_Title", "Update Colony Nexus");

        internal static string Body(string release)
            => UI.KmhText.Get("KMH_Update_Body",
                "This server expects Colony Nexus v{0} or newer, and you have v{1}. Steam updates Workshop mods when RimWorld "
              + "restarts. If you installed Colony Nexus from a zip, delete that folder in RimWorld\\Mods and subscribe on the "
              + "Workshop, or the old copy keeps loading.", release, KmhProtocol.DisplayVersion);

        // A letter outlives the join; there is no letter stack until a game exists.
        internal static void ShowIfPending()
        {
            string release = _pending;
            if (release == null) return;
            _pending = null;
            KmhNotifications.Letter(Title(), Body(release), LetterDefOf.NegativeEvent);
        }
    }

    public class GameComponent_KMHUpdateNotice : GameComponent
    {
        public GameComponent_KMHUpdateNotice(Game game) { }

        public override void GameComponentUpdate() => KmhClientUpdate.ShowIfPending();
    }
}
