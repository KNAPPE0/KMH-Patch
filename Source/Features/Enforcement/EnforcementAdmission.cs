using System;
using System.Linq;
using KMHPatch.Diagnostics;
using KMHPatch.SubProtocol;
using Newtonsoft.Json.Linq;
using Verse;

namespace KMHPatch.Features.Enforcement
{
    internal static class EnforcementAdmission
    {
        internal const string Capability = "preworld_enforcement_gate";
        internal const string VerifyKind = "kmh.enforcement.verified";
        internal const string FailKind = "kmh.enforcement.failed";
        internal static bool Pending { get; private set; }
        internal static bool Verified { get; private set; }
        internal static string Id { get; private set; }
        private static string _serverId, _hash;
        private static long _generation;
        private static object _connection;
        internal static Action<string> FailureForTest;

        internal static void StartConnection(object connection)
        {
            if (ReferenceEquals(connection, _connection)) return;
            _connection = connection;
            KmhDispatcher.ResetSession();
            KmhClientCaches.ClearAll();
            EnforcementHandler.ResetConnectionState();
        }

        internal static void Reset()
        {
            Pending = Verified = IdentityHeld = _ended = false;
            Id = _serverId = _hash = null;
            _generation = 0;
        }

        private static bool _ended;

        // A server-side refusal only closes the connection; without this the player sees RWT's bare "Connection lost".
        internal static void ExplainIfUnadmitted()
        {
            if (_ended || !(Pending || IdentityHeld) || Notifications.KmhNotifications.LeaveNoticePending) return;
            _ended = true;
            // A version refusal already named its reason; repeating a generic one would blame sign-in or settings instead.
            string why = KmhTransport.Status == KmhTransportStatus.VersionMismatch ? KmhHandshakeHandler.LastRefusalText : null;
            if (!string.IsNullOrEmpty(why)) { Notifications.KmhNotifications.AfterLeaving(why); return; }
            Notifications.KmhNotifications.AfterLeaving(UI.KmhText.Get("KMH_Leave_NotAdmitted",
                "The connection ended before this server admitted you. Unless you left yourself, your sign-in or this server's mod settings were not confirmed in time. Join again; if it keeps happening, use Report on the main menu or tell the server owner."));
        }

        // Held for sign-in only: no settings to verify, so the join ticket is what releases it and only control messages go.
        internal static bool IdentityHeld { get; private set; }

        internal static bool Begin(KmhEnvelope env)
        {
            if (!env.GetBool("admission_required")) { IdentityHeld = false; return true; }
            // enforcement_enabled stays true for v1.4.0 clients; without settings the server holds for sign-in alone.
            bool settings = env.GetString("settings_enforced") != null ? env.GetBool("settings_enforced") : env.GetBool("enforcement_enabled");
            if (!settings && (env.GetBool("identity_required") || env.GetString("settings_enforced") != null)) { IdentityHeld = true; return true; }
            if (!(env.GetString("capabilities") ?? "").Split(',').Contains(Capability)
                || !settings
                || string.IsNullOrEmpty(env.GetString("admission_id")) || string.IsNullOrEmpty(env.GetString("server_id")))
            { Fail("The server's admission handshake is incomplete."); return false; }
            string id = env.GetString("admission_id");
            if (Pending && Id != id) { Fail("The admission changed. Reconnect to retry."); return false; }
            Pending = true;
            Id = id;
            _serverId = env.GetString("server_id");
            _hash = env.GetString("admission_hash") ?? "";
            _generation = ReadGeneration(env);
            return true;
        }

        internal static bool IsControl(string kind) => kind == VerifyKind || kind == FailKind
            || kind == KmhProtocol.Kind.Hello || kind == KmhProtocol.Kind.HelloAck
            // Admitted while held: it is the message that ends a hold this client cannot satisfy.
            || kind == KmhProtocol.Kind.Incompatible
            || kind == KmhProtocol.Kind.Ping || kind == KmhProtocol.Kind.Pong
            || kind == KmhProtocol.Kind.EnforcementSnapshot || kind == KmhProtocol.Kind.EnforcementSnapshotRequest
            || kind == KmhProtocol.Kind.EnforcementProfileRequest || kind == KmhProtocol.Kind.EnforcementProfileBegin
            || kind == KmhProtocol.Kind.EnforcementProfileChunk || kind == KmhProtocol.Kind.EnforcementProfileEnd
            || kind == KmhProtocol.Kind.JoinTicket || kind == KmhProtocol.Kind.JoinVerified;

        internal static object Bind(object data)
        {
            var payload = data == null ? new JObject() : JObject.FromObject(data);
            payload["admission_id"] = Id;
            payload["server_id"] = _serverId;
            payload["admission_hash"] = _hash;
            payload["admission_generation"] = _generation;
            return payload;
        }

        internal static bool Matches(KmhEnvelope env) => !Pending || (env != null
            && env.GetString("admission_id") == Id && env.GetString("server_id") == _serverId
            && env.GetString("admission_hash") == _hash && ReadGeneration(env) == _generation);

        private static long ReadGeneration(KmhEnvelope env)
            => long.TryParse(env.GetString("admission_generation"), out long value) ? value : -1;

        internal static void Complete()
        {
            if (!Pending) return;
            if (EnforcementProfileApplier.RecoveryRequired) { Fail("Config recovery is required."); return; }
            Verified = true;
            string resolution = EnforcementCache.AdminBypass && EnforcementCache.IsAdmin ? "AdminBypass"
                : !EnforcementCache.HasProfile ? "NoProfile" : "ProfileVerified";
            if (!KmhDispatcher.Send(VerifyKind, new { active = true, resolution }))
            { Verified = false; Fail("Could not send admission verification. Reconnect to retry."); }
        }

        internal static bool ReceiveGlobalData()
        {
            if (Pending && !Verified) { Fail("Server data arrived before config verification."); return false; }
            Pending = IdentityHeld = false;
            return true;
        }

        internal static void ShowConsentSurface()
        {
            if (!Pending || Find.WindowStack == null) return;
            foreach (var window in Find.WindowStack.Windows.ToArray())
                if (window.GetType().Name == "DLG_Wait") window.Close();
        }

        // declined: the player's own choice, logged as such rather than as an error that reaches problem reports.
        internal static void Fail(string reason, bool declined = false)
        {
            _ended = true;
            if (declined) KmhLog.Info("Enforcement admission ended: " + reason);
            else KmhLog.Error("Enforcement admission failed: " + reason);
            if (Pending) KmhDispatcher.Send(FailKind, new { reason });
            Verified = false;
            if (!declined) Notifications.KmhNotifications.AfterLeaving(LeaveText(reason));
            if (FailureForTest != null) { FailureForTest(reason); return; }
            RwtCompat.DisconnectToMainMenu();
        }

        internal static string LeaveText(string reason)
        {
            string r = reason ?? "";
            const string conflict = "Repeated config conflict: ";
            if (r.StartsWith(conflict, StringComparison.Ordinal))
                return UI.KmhText.Get("KMH_Leave_ConfigConflict", "A mod changed the same settings after a restart. Another restart will not resolve this conflict. Send this detail to the server owner and ask them to compare mod versions and the published profile. No further settings were written. {0}",
                    UI.KmhDisplayText.InertLine(r.Substring(conflict.Length), 160));
            if (r.StartsWith("RimWorld must restart", StringComparison.Ordinal))
                return UI.KmhText.Get("KMH_Leave_Restart", "This server's mod settings are in place, but RimWorld has to restart before they take effect. Restart RimWorld, then join again.");
            if (EnforcementProfileApplier.RecoveryRequired || r.IndexOf("ecovery", StringComparison.Ordinal) >= 0)
                return UI.KmhText.Get("KMH_Leave_Recovery", "Your game still uses another server's mod settings, and Colony Nexus could not put your own back by itself. Use \"Restore my original configs\" on the main menu, then join again.");
            return UI.KmhText.Get("KMH_Leave_Admission", "Colony Nexus left the server while checking its required mod settings ({0}). Join again; if it keeps happening, use Report on the main menu.",
                UI.KmhDisplayText.InertLine(r, 160));
        }
    }
}
