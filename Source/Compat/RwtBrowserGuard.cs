#if RWT_RT
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using RTNetwork.Components;

namespace KMHPatch.Compat
{
    internal enum RwtBrowserOutcome { Pending, Answered, Denied, Cancelled, ConnectFailed, Closed, TimedOut, Unreadable }

    internal sealed class RwtBrowserAttempt
    {
        private int _outcome;
        private readonly long _started = Stopwatch.GetTimestamp();

        internal object ConnectionType;
        internal object WaitDialog;
        internal volatile NetworkRuleset Rules;
        internal volatile bool Connecting = true;

        internal RwtBrowserOutcome Outcome => (RwtBrowserOutcome)Volatile.Read(ref _outcome);
        internal bool Settled => Outcome != RwtBrowserOutcome.Pending;
        internal double ElapsedSeconds => (Stopwatch.GetTimestamp() - _started) / (double)Stopwatch.Frequency;

        // First result wins, so a close after a denial or a cancel cannot raise a second dialog.
        internal bool Settle(RwtBrowserOutcome outcome)
            => Interlocked.CompareExchange(ref _outcome, (int)outcome, (int)RwtBrowserOutcome.Pending) == (int)RwtBrowserOutcome.Pending;
    }

    // RWT polls DataAvailable, which cannot see FIN or RST; game links write keep-alives, browser links only hit the 60 s watchdog.
    internal static class RwtBrowserGuard
    {
        internal const double DefaultAnswerSeconds = 15.0;

        private static readonly object Gate = new object();
        private static volatile RwtBrowserAttempt _current;
        [ThreadStatic] private static RwtBrowserAttempt _binding;
        private static Func<Listener, TcpClient> _connection;

        internal static double AnswerSeconds = DefaultAnswerSeconds;
        // Past any TCP connect timeout: however an attempt got stuck, it cannot lock the browser until a restart.
        internal static double BusyLimitSeconds = 60.0;
        internal static Action<RwtBrowserAttempt> Failed;
        // RWT queues replies for the main thread; a close judged on that same queue cannot overtake a reply read just before it.
        internal static Action<Action> Dispatch = action => action();
        internal static RwtBrowserAttempt Current => _current;

        internal static bool PatchTransport(Harmony harmony)
        {
            ConstructorInfo create = AccessTools.Constructor(typeof(Listener), new[] { typeof(ServerClient), typeof(TcpClient), typeof(NetworkRuleset) });
            MethodInfo read = AccessTools.Method(typeof(Listener), "Read");
            MethodInfo connection = AccessTools.PropertyGetter(typeof(Listener), "Connection");
            if (create == null || read == null || connection == null) return false;
            _connection = AccessTools.MethodDelegate<Func<Listener, TcpClient>>(connection);
            harmony.Patch(create, prefix: Hook(nameof(BindListener)));
            harmony.Patch(read, prefix: Hook(nameof(BeforeRead)), finalizer: Hook(nameof(AfterRead)));
            return true;
        }

        private static HarmonyMethod Hook(string name)
            => new HarmonyMethod(typeof(RwtBrowserGuard).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));

        // Null while one runs: RWT has one endpoint slot, and a second connection would overwrite it.
        internal static RwtBrowserAttempt Begin(object connectionType)
        {
            lock (Gate)
            {
                RwtBrowserAttempt running = _current;
                if (running != null && (!running.Settled || running.Connecting) && running.ElapsedSeconds < BusyLimitSeconds) return null;
                running?.Settle(RwtBrowserOutcome.Cancelled);
                RetireEndpoint();
                var attempt = new RwtBrowserAttempt { ConnectionType = connectionType };
                _current = attempt;
                return attempt;
            }
        }

        // A report dials without Begin, and must not bind to an attempt that already ended.
        internal static void ConnectStarting()
        {
            RwtBrowserAttempt attempt = _current;
            _binding = attempt != null && attempt.Connecting ? attempt : null;
        }

        // The return replaces ConnectToServer's: true after a cancel, so RWT opens no error over a WAIT the player closed.
        internal static bool ConnectFinished(bool connected)
        {
            RwtBrowserAttempt attempt = _binding;
            _binding = null;
            if (attempt == null) return connected;
            lock (Gate)
            {
                attempt.Connecting = false;
                bool cancelled = attempt.Outcome == RwtBrowserOutcome.Cancelled;
                if (connected)
                {
                    if (cancelled) RetireEndpoint();
                    return true;
                }
                if (cancelled) return true;
                attempt.Settle(RwtBrowserOutcome.ConnectFailed);
                return false;
            }
        }

        internal static bool MaySend() => Network.MultipurposeEndpoint != null;

        internal static bool Cancel(RwtBrowserAttempt attempt)
        {
            lock (Gate)
            {
                if (attempt == null || !attempt.Settle(RwtBrowserOutcome.Cancelled)) return false;
                if (!attempt.Connecting) RetireEndpoint();
                return true;
            }
        }

        // A reply still queued for the main thread when its attempt was cancelled or replaced.
        internal static bool Superseded(NetworkRuleset rules)
        {
            RwtBrowserAttempt attempt = _current;
            return attempt != null && (attempt.Rules != rules || attempt.Outcome == RwtBrowserOutcome.Cancelled);
        }

        // Null for a reply to anything but the current attempt. An answered link is retired: closing later, it would close a join's WAIT.
        internal static RwtBrowserAttempt Answered(Listener listener, bool understood)
        {
            RwtBrowserAttempt attempt = _current;
            if (listener == null || attempt == null || attempt.Rules != listener.Ruleset) return null;
            lock (Gate)
            {
                if (!understood) { if (attempt.Settle(RwtBrowserOutcome.Unreadable)) listener.MarkForDisconnect(sendDisconnectPacket: false); }
                else if (attempt.Settle(RwtBrowserOutcome.Answered)) RetireEndpoint();
            }
            return attempt;
        }

        internal static void Denied(Listener listener)
        {
            RwtBrowserAttempt attempt = _current;
            if (listener != null && attempt != null && attempt.Rules == listener.Ruleset) attempt.Settle(RwtBrowserOutcome.Denied);
        }

        // RWT's OnDisconnect closes whichever WAIT is current and clears the shared slot, so a retired link must not run it.
        private static void RetireEndpoint()
        {
            Listener old = Network.MultipurposeEndpoint;
            if (old == null) return;
            Network.MultipurposeEndpoint = null;
            old.Ruleset.OnDisconnect = null;
            old.MarkForDisconnect(sendDisconnectPacket: false);
        }

        internal static bool PeerClosed(Socket socket) => socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0;

        private static void BindListener(NetworkRuleset ruleset)
        {
            RwtBrowserAttempt attempt = _binding;
            if (attempt == null || ruleset == null) return;
            attempt.Rules = ruleset;
            ruleset.OnDisconnect += _ => Dispatch(() => Ended(attempt));
        }

        private static void Ended(RwtBrowserAttempt attempt)
        {
            attempt.Settle(RwtBrowserOutcome.Closed);
            if (attempt.Outcome >= RwtBrowserOutcome.Closed) Failed?.Invoke(attempt);
        }

        private static bool Expired(NetworkRuleset rules)
        {
            RwtBrowserAttempt attempt = _current;
            return attempt != null && attempt.Rules == rules && attempt.ElapsedSeconds >= AnswerSeconds && attempt.Settle(RwtBrowserOutcome.TimedOut);
        }

        private static bool BeforeRead(Listener __instance)
        {
            NetworkRuleset rules = __instance.Ruleset;
            if (rules.HandleKeepAlive) return true;
            if (!Expired(rules) && !PeerClosed(_connection(__instance).Client)) return true;
            __instance.MarkForDisconnect(sendDisconnectPacket: false);
            return false;
        }

        private static Exception AfterRead(Listener __instance, Exception __exception)
        {
            RwtBrowserAttempt attempt = _current;
            if (__exception != null && !(__exception is IOException || __exception is SocketException || __exception is ObjectDisposedException)
                && attempt != null && attempt.Rules == __instance.Ruleset)
                attempt.Settle(RwtBrowserOutcome.Unreadable);
            return __exception;
        }
    }
}
#endif
