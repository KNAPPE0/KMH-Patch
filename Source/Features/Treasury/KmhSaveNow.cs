using System;
using System.Reflection;
using KMHPatch.Diagnostics;
using Verse;

namespace KMHPatch.Features.Treasury
{
    // RimWorld Together only offers "Save and quit"; its in-place ForceSave is what turns pending deposits spendable.
    internal static class KmhSaveNow
    {
        internal static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);

        private static bool _resolved;
        private static MethodInfo _forceSave;
        private static Func<string> _saveName;
        private static DateTime _lastUtc = DateTime.MinValue;

        internal static bool Available
        {
            get
            {
                Resolve();
                return _forceSave != null && RwtCompat.NetworkState == "Connected" && Current.ProgramState == ProgramState.Playing;
            }
        }

        internal static bool CoolingDown(DateTime last, DateTime now) => now - last < Cooldown;

        internal static bool Busy => CoolingDown(_lastUtc, DateTime.UtcNow);

        internal static bool TrySave()
        {
            if (!Available || Busy) return false;
            _lastUtc = DateTime.UtcNow;
            try
            {
                _forceSave.Invoke(null, null);
                KmhLog.Info("Treasury: saving now so pending deposits finalize (RimWorld Together's own save, no quit).");
                return true;
            }
            catch (Exception ex)
            {
                // Nothing was saved, so the button comes back at once instead of resting for a save that never happened.
                _lastUtc = DateTime.MinValue;
                KmhLog.Warn($"Treasury: Save now failed ({(ex.InnerException ?? ex).GetType().Name}: {(ex.InnerException ?? ex).Message}).");
                return false;
            }
        }

        // RimWorld never saves mid-cutscene, in a tile picker or under a window that forbids it: during a gravship's landing
        // its colonists and engine are not on the map yet, and a save then loads without them.
        internal static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(15);
        internal static Func<bool> BlockedForTest;
        internal static Func<string, bool> SaveForTest;
        private static string _waiting;
        private static DateTime _waitingSince;
        internal static string WaitingForTest { get => _waiting; set => _waiting = value; }

        internal static bool Blocked()
        {
            if (BlockedForTest != null) return BlockedForTest();
            try { return GameDataSaveLoader.SavingIsTemporarilyDisabled; }
            catch (Exception) { return false; }
        }

        // No cooldown: a short hop's landing must not be skipped for the takeoff save before it.
        internal static bool SaveForWorldChange(string why)
        {
            if (SaveForTest == null && !Available) return false;
            if (Blocked())
            {
                if (_waiting == null) { _waiting = why; _waitingSince = DateTime.UtcNow; KmhMainThread.Later(SaveWhenAllowed); }
                else if (!_waiting.Contains(why)) _waiting += "; " + why;
                return false;
            }
            return Save(why);
        }

        // One save, as soon as RimWorld allows it again, for every change that waited.
        internal static void SaveWhenAllowed()
        {
            string why = _waiting;
            if (why == null) return;
            if (DateTime.UtcNow - _waitingSince > MaxWait || (SaveForTest == null && !Available))
            {
                _waiting = null;
                KmhLog.Info($"Saving after '{why}' dropped: the game left the server, or RimWorld kept saving off for {MaxWait.TotalMinutes:0} minutes.");
                return;
            }
            if (Blocked()) { KmhMainThread.Later(SaveWhenAllowed); return; }
            _waiting = null;
            Save(why);
        }

        private static bool Save(string why)
        {
            if (SaveForTest != null) return SaveForTest(why);
            try
            {
                _forceSave.Invoke(null, null);
                _lastUtc = DateTime.UtcNow;
                KmhLog.Info($"Saving now: {why} (RimWorld Together's own save, no quit).");
                return true;
            }
            catch (Exception ex)
            {
                KmhLog.Warn($"Saving after '{why}' failed ({(ex.InnerException ?? ex).GetType().Name}: {(ex.InnerException ?? ex).Message}).");
                return false;
            }
        }

        private static void Resolve()
        {
            if (_resolved) return;
            _resolved = true;
            _forceSave = ForceSaveOn(RwtType());
            _saveName = SaveNameOn(RwtType());
        }

        // RimWorld Together's file for this server's save ("RT - address-port - name"), or null outside its session.
        internal static string OnlineSaveNameForTest;

        internal static string OnlineSaveName()
        {
            if (OnlineSaveNameForTest != null) return OnlineSaveNameForTest;
            if (RwtCompat.NetworkState != "Connected" || Current.ProgramState != ProgramState.Playing) return null;
            Resolve();
            return _saveName?.Invoke();
        }

        // RimWorld Together uploads its own file after every save, whatever name the save asked for.
        internal static string SaveNameFor(string requested, string online) => string.IsNullOrEmpty(online) ? requested : online;

        internal static Func<string> SaveNameOn(Type t) => TextOn(t, "CustomSaveName", "GetSaveName");
        internal static Func<string> SavePathOn(Type t) => TextOn(t, "SaveFilePath", "GetSaveFilePath");

        // A static property until RWT 26.12.24.1, a method in 26.12.31.1.
        private static Func<string> TextOn(Type t, string property, string method)
        {
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            MethodInfo m = t?.GetProperty(property, any)?.GetGetMethod(true) ?? t?.GetMethod(method, any, null, Type.EmptyTypes, null);
            return m == null || m.ReturnType != typeof(string) ? (Func<string>)null : () => (string)m.Invoke(null, null);
        }

        internal static Type RwtType()
            => RwtCompat.ResolveType("RTClient", "PM_Saves", "RTClient.PacketManagers.PM_Saves", "GameClient.PacketManagers.PM_Saves");

        // Static and parameterless, as RimWorld Together's console command calls it; anything else is not the same call.
        internal static MethodInfo ForceSaveOn(Type t)
            => t?.GetMethod("ForceSave", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
    }
}
