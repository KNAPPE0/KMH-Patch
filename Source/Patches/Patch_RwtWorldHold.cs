using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KMHPatch.Diagnostics;
using Verse;

namespace KMHPatch.Patches
{
    // 1.7 loads saves on a worker thread while RWT applies other players' world changes on the main thread: the two
    // touch the world's lists at once, and BuildPlanet then rebuilds from the older login snapshot over what arrived.
    internal static class Patch_RwtWorldHold
    {
        // Never Console, GlobalData, Save, World, Login or Handshake: a fresh world's creator waits on Console for its admin flag.
        internal static readonly string[] Handlers = { "PM_Settlements", "PM_Sites", "PM_WorldObject", "PM_Caravan", "PM_Roads", "PM_Pollution", "PM_Rivers" };
        internal const double MaxHoldSeconds = 120;
        internal const int MaxHeld = 20000;
        internal const long MaxHeldBytes = 128L * 1024 * 1024;

        private sealed class Held
        {
            public MethodBase Method;
            public object Instance;
            public object[] Args;
            public DateTime At;
            public object Link;
            public long Bytes;
        }

        private static readonly Queue<Held> _held = new Queue<Held>();
        private static long _heldBytes;
        private static int _capDropped;
        private static bool _replaying, _capWarned;
        private static PropertyInfo _endpoint;
        private static readonly FieldInfo EventThread = AccessTools.Field(typeof(LongEventHandler), "eventThread");
        internal static bool Applied { get; private set; }
        internal static int HeldTotal { get; private set; }
        internal static int Replayed { get; private set; }
        internal static int Dropped { get; private set; }
        internal static int Waiting { get { lock (_held) return _held.Count; } }

        // Test hooks: readiness, the connection and the caps instead of the game's.
        internal static Func<bool> ReadyForTest;
        internal static Func<object> LinkForTest;
        internal static Action<int> MissedForTest;
        internal static int CountCap = MaxHeld;
        internal static long BytesCap = MaxHeldBytes;

        public static void TryApply(Harmony harmony)
        {
            try
            {
                string ns = RwtCompat.ClientNsRoot;
                _endpoint = AccessTools.Property(AccessTools.TypeByName("RTNetwork.Components.Network"), "ServerEndpoint");
                var hold = new HarmonyMethod(typeof(Patch_RwtWorldHold).GetMethod(nameof(Hold), BindingFlags.NonPublic | BindingFlags.Static)) { priority = Priority.First };
                var hooked = new List<string>();
                foreach (string name in Handlers)
                {
                    Type t = RwtCompat.ResolveType(ns, name, ns + ".PacketManagers." + name);
                    MethodInfo receive = t == null ? null : AccessTools.DeclaredMethod(t, "Receive");
                    if (receive == null || receive.IsAbstract) continue;
                    harmony.Patch(receive, prefix: hold);
                    hooked.Add(name.Substring(3));
                }
                Applied = hooked.Count > 0;
                KmhLog.Info(Applied ? $"World packets: other players' world changes wait until the world has finished loading ({string.Join(", ", hooked)})."
                                    : "World packets: this RWT build has none of those handlers - left as they are.");
            }
            catch (Exception ex) { KmhLog.Warn($"World packets setup threw: {ex.Message}"); }
        }

        // No load or generation running on another thread, and a world to apply changes to.
        internal static bool WorldSettled()
        {
            if (ReadyForTest != null) return ReadyForTest();
            try { return Find.World != null && !LongEventHandler.AnyEventNowOrWaiting; }
            catch (Exception) { return false; }
        }

        // The connection a packet came in on; one held from an earlier connection is never applied to the next session's world.
        private static object Link()
        {
            if (LinkForTest != null) return LinkForTest();
            try { return _endpoint?.GetValue(null); } catch (Exception) { return null; }
        }

        // Only a load running on another thread makes the world unsafe; a stuck event on the main thread does not.
        internal static bool LoadThreadRunning()
        {
            if (EventThread == null) return true;
            try { return EventThread.GetValue(null) is System.Threading.Thread t && t.IsAlive; }
            catch (Exception) { return true; }
        }

        private static bool Hold(MethodBase __originalMethod, object __instance, object[] __args)
        {
            if (_replaying) return true;
            lock (_held)
            {
                if (_held.Count == 0 && WorldSettled()) return true;
                long bytes = __args?.OfType<byte[]>().Sum(b => (long)b.Length) ?? 0;
                while (_held.Count > 0 && (_held.Count >= CountCap || _heldBytes + bytes > BytesCap))
                {
                    _heldBytes -= _held.Dequeue().Bytes;
                    Dropped++;
                    _capDropped++;
                    if (!_capWarned) { _capWarned = true; KmhLog.Warn($"World packets: more than {CountCap} changes or {BytesCap >> 20} MiB held while the world loads; the oldest are dropped, the player is told once the world is up, and they come back at the next login."); }
                }
                _held.Enqueue(new Held { Method = __originalMethod, Instance = __instance, Args = (object[])__args?.Clone(), At = DateTime.UtcNow, Link = Link(), Bytes = bytes });
                _heldBytes += bytes;
                HeldTotal++;
            }
            return false;
        }

        // In arrival order, after anything RWT queued before them; a world that never settles gets them anyway after MaxHoldSeconds of play.
        internal static void Pump()
        {
            List<Held> batch;
            int stale = 0, missed;
            lock (_held)
            {
                if (_held.Count == 0) return;
                if (ReadyForTest == null && RwtCompat.NetworkState != "Connected")
                {
                    Dropped += _held.Count;
                    _held.Clear();
                    _heldBytes = 0;
                    _capDropped = 0;
                    return;
                }
                bool overdue = (DateTime.UtcNow - _held.Peek().At).TotalSeconds > MaxHoldSeconds && Current.ProgramState == ProgramState.Playing
                               && Find.World != null && !LoadThreadRunning();
                if (!WorldSettled() && !overdue) return;
                object link = Link();
                batch = _held.Where(h => Equals(h.Link, link)).ToList();
                stale = _held.Count - batch.Count;
                Dropped += stale;
                _held.Clear();
                _heldBytes = 0;
                _capWarned = false;
                missed = _capDropped;
                _capDropped = 0;
            }
            if (stale > 0) KmhLog.Info($"World packets: dropped {stale} change(s) held from an earlier connection; this session's login brought the world up to date.");
            _replaying = true;
            int failed = 0;
            try
            {
                foreach (Held h in batch)
                {
                    try { h.Method.Invoke(h.Instance, h.Args); Replayed++; }
                    catch (Exception ex) { failed++; KmhLog.Warn($"World packets: replaying a {h.Method.DeclaringType?.Name} change threw {(ex.InnerException ?? ex).GetType().Name}: {(ex.InnerException ?? ex).Message}"); }
                }
            }
            finally { _replaying = false; }
            KmhLog.Info($"World packets: applied {batch.Count - failed} world change(s) that arrived while the world was loading" + (failed > 0 ? $"; {failed} failed." : "."));
            if (missed > 0) TellMissed(missed);
        }

        // The world now lacks changes the cap dropped; only a rejoin brings them, so the player hears it once.
        private static void TellMissed(int missed)
        {
            if (MissedForTest != null) { MissedForTest(missed); return; }
            try { Messages.Message("KMH_WorldHold_Missed".Translate(missed), RimWorld.MessageTypeDefOf.CautionInput, false); }
            catch (Exception ex) { KmhLog.Warn($"World packets: could not tell the player about {missed} missed change(s): {ex.Message}"); }
        }

        internal static void ResetForTest()
        {
            lock (_held) { _held.Clear(); _heldBytes = 0; _capWarned = false; _capDropped = 0; }
            ReadyForTest = null;
            LinkForTest = null;
            MissedForTest = null;
            CountCap = MaxHeld;
            BytesCap = MaxHeldBytes;
        }
    }
}
