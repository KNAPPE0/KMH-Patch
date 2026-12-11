#if RWT_RT
using System;
using System.Reflection;
using HarmonyLib;
using KMHPatch.Compat;
using KMHPatch.Diagnostics;
using KMHPatch.UI;
using RimWorld;
using RTClient.Dialogs.Default;
using RTClient.Managers;
using RTNetwork.Components;
using UnityEngine;
using Verse;

namespace KMHPatch.Patches
{
    // By name: the compile-time RWT reference predates this browser flow, and older builds must still load.
    internal static class Patch_RwtBrowserGuard
    {
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static;

        private static MethodInfo _tryConnect;

        internal static bool Applied { get; private set; }

        internal static MethodInfo TryConnectMethod => _tryConnect;

        public static void TryApply(Harmony harmony)
        {
            try
            {
                Assembly rwt = typeof(MainThreadManager).Assembly;
                Type manager = rwt.GetType("RTClient.Managers.ServerBrowserManager");
                Type listing = rwt.GetType("RTClient.PacketManagers.ServerBrowser.PM_Listing");
                Type code = rwt.GetType("RTClient.PacketManagers.ServerBrowser.PM_ServerCode");
                Type handshake = rwt.GetType("RTClient.PacketManagers.PM_Handshake");
                _tryConnect = manager == null ? null : AccessTools.Method(manager, "TryConnect");
                MethodInfo connect = manager == null ? null : AccessTools.Method(manager, "ConnectToServer");
                MethodInfo deny = handshake == null ? null : AccessTools.Method(handshake, "OnHandshakeDeny");
                MethodInfo askListing = manager == null ? null : AccessTools.Method(manager, "AskForServerListings");
                MethodInfo askCode = manager == null ? null : AccessTools.Method(manager, "AskForServerWithCode");
                MethodInfo gotListing = listing == null ? null : AccessTools.Method(listing, "Receive");
                MethodInfo gotCode = code == null ? null : AccessTools.Method(code, "Receive");
                MethodInfo drawWait = AccessTools.Method(typeof(DLG_Wait), nameof(DLG_Wait.DoWindowContents));
                if (_tryConnect == null || connect == null || deny == null || askListing == null || askCode == null
                    || gotListing == null || gotCode == null || drawWait == null)
                {
                    KmhLog.Info("RWT browser guard: this RWT build has no such browser flow - not needed.");
                    return;
                }
                if (!RwtBrowserGuard.PatchTransport(harmony))
                {
                    KmhLog.Warn("RWT browser guard: RWT's Listener has changed shape - left unpatched.");
                    return;
                }
                harmony.Patch(_tryConnect, prefix: Hook(nameof(BeforeTryConnect)), postfix: Hook(nameof(AfterTryConnect)));
                harmony.Patch(connect, prefix: Hook(nameof(BeforeConnect)), postfix: Hook(nameof(AfterConnect)));
                harmony.Patch(askListing, prefix: Hook(nameof(BeforeRequest)));
                harmony.Patch(askCode, prefix: Hook(nameof(BeforeRequest)));
                harmony.Patch(gotListing, prefix: Hook(nameof(BeforeAnswer)), finalizer: Hook(nameof(AfterAnswer)));
                harmony.Patch(gotCode, prefix: Hook(nameof(BeforeAnswer)), finalizer: Hook(nameof(AfterAnswer)));
                harmony.Patch(deny, prefix: new HarmonyMethod(typeof(Patch_RwtBrowserGuard).GetMethod(nameof(DenyOnMainThread), Hidden)) { priority = Priority.First }, postfix: Hook(nameof(AfterDeny)));
                harmony.Patch(drawWait, postfix: Hook(nameof(AfterDrawWait)));
                RwtBrowserGuard.Dispatch = action => MainThreadManager.Instance.Enqueue(action);
                RwtBrowserGuard.Failed = ShowFailure;
                Applied = true;
                KmhLog.Info("RWT browser guard: a dropped browser connection now reports at once.");
            }
            catch (Exception ex) { KmhLog.Warn($"RWT browser guard setup threw: {ex.Message}"); }
        }

        private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(Patch_RwtBrowserGuard).GetMethod(name, Hidden));

        // Nothing answers a report, so no reply can be waited for.
        private static bool BeforeTryConnect(object type, out RwtBrowserAttempt __state)
        {
            __state = null;
            if (type?.ToString() == "Report") return true;
            __state = RwtBrowserGuard.Begin(type);
            if (__state != null) return true;
            Messages.Message(KmhText.Get("KMH_RwtBrowser_Busy", "Still closing the last browser connection. Try again in a moment."), MessageTypeDefOf.RejectInput, false);
            return false;
        }

        private static void AfterTryConnect(RwtBrowserAttempt __state)
        {
            if (__state != null) __state.WaitDialog = DLG_Wait.Instance;
        }

        private static void BeforeConnect() => RwtBrowserGuard.ConnectStarting();

        private static void AfterConnect(ref bool __result) => __result = RwtBrowserGuard.ConnectFinished(__result);

        private static bool BeforeRequest() => RwtBrowserGuard.MaySend();

        private static bool BeforeAnswer(ServerClient client) => client?.Listener == null || !RwtBrowserGuard.Superseded(client.Listener.Ruleset);

        private static Exception AfterAnswer(ServerClient client, Exception __exception)
        {
            CloseWait(RwtBrowserGuard.Answered(client?.Listener, __exception == null));
            return __exception;
        }

        // RWT runs the handshake on its network thread, and its deny pushes a window from there.
        private static bool DenyOnMainThread(MethodBase __originalMethod, object[] __args)
        {
            if (!KmhMainThread.OffMainThread) return true;
            object[] args = (object[])__args?.Clone();
            KmhMainThread.Later(() =>
            {
                try { __originalMethod.Invoke(null, args); }
                catch (Exception ex) { KmhLog.Warn($"RWT handshake: showing the refusal threw {(ex.InnerException ?? ex).Message}"); }
            });
            return false;
        }

        private static void AfterDeny(ServerClient client, bool __runOriginal)
        {
            if (__runOriginal) RwtBrowserGuard.Denied(client?.Listener);
        }

        private static void AfterDrawWait(Window __instance, Rect rect)
        {
            RwtBrowserAttempt attempt = RwtBrowserGuard.Current;
            if (attempt == null || attempt.Settled || attempt.WaitDialog != __instance) return;
            Rect button = new Rect(rect.xMax - 80f, rect.yMax - 20f, 80f, 20f);
            if (Widgets.ButtonText(button, KmhText.Get("KMH_RwtBrowser_Cancel", "Cancel"))) Cancel(attempt);
        }

        internal static void Cancel(RwtBrowserAttempt attempt)
        {
            if (RwtBrowserGuard.Cancel(attempt)) CloseWait(attempt);
        }

        private static void CloseWait(RwtBrowserAttempt attempt) => (attempt?.WaitDialog as Window)?.Close();

        internal static string FailureText(RwtBrowserOutcome outcome)
        {
            switch (outcome)
            {
                case RwtBrowserOutcome.TimedOut:
                    return KmhText.Get("KMH_RwtBrowser_TimedOut", "RimWorld Together's server browser accepted the connection but sent no server list for {0} seconds. Its service may be overloaded. You can still join by address with Direct Connect, or through the Colony Nexus browser.", Mathf.RoundToInt((float)RwtBrowserGuard.AnswerSeconds));
                case RwtBrowserOutcome.Unreadable:
                    return KmhText.Get("KMH_RwtBrowser_Unreadable", "RimWorld Together's server browser sent a reply this copy of RimWorld Together could not read. Updating RimWorld Together usually fixes this. You can still join by address with Direct Connect, or through the Colony Nexus browser.");
                default:
                    return KmhText.Get("KMH_RwtBrowser_Closed", "RimWorld Together's server browser closed the connection without sending a server list. Its service may be offline, or it may be refusing your network address. You can still join by address with Direct Connect, or through the Colony Nexus browser.");
            }
        }

        private static void ShowFailure(RwtBrowserAttempt attempt)
        {
            KmhLog.Warn($"RWT server browser: {attempt.Outcome} after {attempt.ElapsedSeconds:F1} s, no server list received.");
            CloseWait(attempt);
            Find.WindowStack.Add(new Dialog_MessageBox(FailureText(attempt.Outcome),
                KmhText.Get("KMH_RwtBrowser_Retry", "Try again"), () => _tryConnect.Invoke(null, new[] { attempt.ConnectionType }),
                "Close".Translate(), null,
                KmhText.Get("KMH_RwtBrowser_Title", "RimWorld Together server browser")));
        }
    }
}
#endif
