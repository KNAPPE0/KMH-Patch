using System;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using KMHPatch.Diagnostics;

namespace KMHPatch.Patches
{
    // RWT drops any packet of 16 MiB or more, and a long-running modded colony's save grows past it: the player can no longer save or join.
    internal static class Patch_RwtLargePackets
    {
        internal const int RwtCap = 16 * 1024 * 1024;
        internal const int Cap = 64 * 1024 * 1024;
        private static readonly long LongWrite = Stopwatch.Frequency * 10;
        private static MethodInfo _setKa;
        internal static bool Applied { get; private set; }

        public static void TryApply(Harmony harmony)
        {
            try
            {
                Type net = AccessTools.TypeByName("RTNetwork.Components.Network");
                Type listener = AccessTools.TypeByName("RTNetwork.Components.Listener");
                MethodInfo check = net == null ? null : AccessTools.Method(net, "CheckForPacketSize");
                if (check == null || check.ReturnType != typeof(bool))
                {
                    KmhLog.Info("Large packets: this RWT build has no packet size check - nothing to widen.");
                    return;
                }
                harmony.Patch(check, prefix: new HarmonyMethod(typeof(Patch_RwtLargePackets).GetMethod(nameof(Widen), BindingFlags.NonPublic | BindingFlags.Static)));
                MethodInfo write = listener == null ? null : AccessTools.Method(listener, "Write");
                _setKa = listener == null ? null : AccessTools.PropertySetter(listener, "LastKAReceivedPacket");
                if (write != null && _setKa != null)
                    harmony.Patch(write,
                        prefix: new HarmonyMethod(typeof(Patch_RwtLargePackets).GetMethod(nameof(StartWrite), BindingFlags.NonPublic | BindingFlags.Static)),
                        postfix: new HarmonyMethod(typeof(Patch_RwtLargePackets).GetMethod(nameof(EndWrite), BindingFlags.NonPublic | BindingFlags.Static)));
                ConstructorInfo ctor = listener == null ? null : AccessTools.GetDeclaredConstructors(listener).FirstOrDefault(c => c.GetParameters().Any(p => p.ParameterType == typeof(TcpClient)));
                if (ctor != null) harmony.Patch(ctor, postfix: new HarmonyMethod(typeof(Patch_RwtLargePackets).GetMethod(nameof(ArmDeadLink), BindingFlags.NonPublic | BindingFlags.Static)));
                Applied = true;
                KmhLog.Info($"Large packets: RWT packets up to {Cap / (1024 * 1024)} MiB are read" + (_setKa != null ? ", and a long upload no longer times the connection out" : "")
                            + (ctor != null ? $"; a server gone silent mid-packet ends the session after {DeadLinkMs / 1000} s instead of hanging." : "."));
            }
            catch (Exception ex) { KmhLog.Warn($"Large packets setup threw: {ex.Message}"); }
        }

        private static bool Widen(object[] __args, ref bool __result)
        {
            byte[] head = __args?.OfType<byte[]>().FirstOrDefault();
            if (!Allows(head)) return true;
            __result = true;
            return false;
        }

        internal static bool Allows(byte[] head)
        {
            if (head == null || head.Length < 4) return false;
            int length = BitConverter.ToInt32(head, 0);
            if (length >= Cap) KmhLog.Warn($"Large packets: the server sent {length / (1024 * 1024)} MiB, over even the widened cap - RWT drops the connection.");
            return length >= RwtCap && length < Cap;
        }

        // RWT reads a packet to its end with no timeout, so a link lost mid-packet (no FIN, no RST) blocks its thread for good.
        internal const int DeadLinkMs = 90_000;

        private static void ArmDeadLink(object[] __args)
        {
            foreach (object a in __args ?? Array.Empty<object>())
                if (a is TcpClient tcp) Arm(tcp);
        }

        internal static void Arm(TcpClient tcp)
        {
            try { tcp.ReceiveTimeout = DeadLinkMs; } catch (Exception) { }
            try { tcp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true); } catch (Exception) { }
            // TcpKeepAliveTime, Interval and RetryCount by value: the reference framework this builds against predates them.
            foreach ((int option, int value) in new[] { (3, 30), (17, 10), (16, 3) })
                try { tcp.Client.SetSocketOption(SocketOptionLevel.Tcp, (SocketOptionName)option, value); } catch (Exception) { }
        }

        private static void StartWrite(out long __state) => __state = Stopwatch.GetTimestamp();

        // The server reads nothing else while it takes in a long upload, so its silence then is not a dead link.
        private static void EndWrite(object __instance, long __state)
        {
            if (Stopwatch.GetTimestamp() - __state < LongWrite) return;
            try { _setKa.Invoke(__instance, new object[] { DateTime.Now }); } catch (Exception) { }
        }
    }
}
