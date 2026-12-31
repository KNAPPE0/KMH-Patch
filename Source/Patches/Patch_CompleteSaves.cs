using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using KMHPatch.Diagnostics;
using RimWorld;
using Verse;

namespace KMHPatch.Patches
{
    // RimWorld replaces the last good save with whatever was written, also when a map failed halfway or was still being made:
    // the colony then loads empty. Only a complete save may take its place.
    internal static class Patch_CompleteSaves
    {
        internal const string Marker = "rwt.savefix";
        internal static readonly List<string> On = new List<string>();

        internal static void TryApply(Harmony harmony)
        {
            // Handed out on its own before this release; whichever is there first stays.
            if (AppDomain.CurrentDomain.GetData(Marker) != null) { KmhLog.Info("Complete saves: already active from another mod."); return; }
            AppDomain.CurrentDomain.SetData(Marker, "1");
            Part("complete saves only", () => Whole.Install(harmony));
            Part("no save while a map is made", () => Wait.Install(harmony));
            Part("steady item list", () => Steady.Install(harmony));
            KmhLog.Info("Complete saves: " + string.Join(", ", On) + ".");
        }

        private static void Part(string name, Action install)
        {
            try { install(); On.Add(name); }
            catch (Exception ex) { KmhLog.Warn($"Complete saves: {name} is off ({ex.Message})."); }
        }

        internal static HarmonyMethod Hook(Type type, string name, int priority = Priority.Normal)
            => new HarmonyMethod(AccessTools.Method(type, name)) { priority = priority };

        internal static T Need<T>(T member, string name) where T : class
            => member ?? throw new MissingMemberException(name);

        internal static class Wait
        {
            private static FieldInfo _current, _queue, _thread, _async;
            private static string _waiting;
            private static bool _running;

            internal static void Install(Harmony harmony)
            {
                Type handler = typeof(LongEventHandler);
                _current = Need(AccessTools.Field(handler, "currentEvent"), "currentEvent");
                _queue = Need(AccessTools.Field(handler, "eventQueue"), "eventQueue");
                _thread = Need(AccessTools.Field(handler, "eventThread"), "eventThread");
                _async = Need(AccessTools.Field(_current.FieldType, "doAsynchronously"), "doAsynchronously");
                harmony.Patch(AccessTools.Method(handler, nameof(LongEventHandler.ClearQueuedEvents)), postfix: Hook(typeof(Wait), nameof(Cleared)));
                harmony.Patch(AccessTools.Method(typeof(GameDataSaveLoader), nameof(GameDataSaveLoader.SaveGame)),
                    prefix: Hook(typeof(Wait), nameof(BeforeSave), 1000));
            }

            private static bool BeforeSave(string __0)
            {
                if (_running || !BackgroundWork()) return true;
                Later(__0, "a map is still being made or loaded");
                return false;
            }

            internal static void Later(string name, string why)
            {
                if (_waiting != null) return;
                _waiting = name;
                Log.Message("[Colony Nexus] Saving waits: " + why + ".");
                LongEventHandler.QueueLongEvent(Now, "Autosaving", false, null);
            }

            private static void Now()
            {
                string name = _waiting;
                _waiting = null;
                if (name == null || Current.Game == null || Current.ProgramState != ProgramState.Playing) return;
                _running = true;
                try { GameDataSaveLoader.SaveGame(name); }
                finally { _running = false; }
            }

            private static void Cleared() => _waiting = null;

            private static bool BackgroundWork()
            {
                var thread = _thread.GetValue(null) as Thread;
                if (thread == Thread.CurrentThread) return false;
                if (thread != null && thread.IsAlive) return true;
                object current = _current.GetValue(null);
                if (current != null && (bool)_async.GetValue(current)) return true;
                return ((System.Collections.IEnumerable)_queue.GetValue(null)).Cast<object>().Any(e => (bool)_async.GetValue(e));
            }
        }

        internal static class Steady
        {
            internal static void Install(Harmony harmony)
                => harmony.Patch(AccessTools.Method(typeof(Map), nameof(Map.ExposeData)), transpiler: Hook(typeof(Steady), nameof(UseCopy)));

            private static IEnumerable<CodeInstruction> UseCopy(IEnumerable<CodeInstruction> code)
            {
                MethodInfo all = AccessTools.PropertyGetter(typeof(ListerThings), nameof(ListerThings.AllThings));
                List<CodeInstruction> list = code.ToList();
                int found = 0;
                foreach (CodeInstruction c in list)
                {
                    if (!c.Calls(all)) continue;
                    c.opcode = OpCodes.Call;
                    c.operand = AccessTools.Method(typeof(Steady), nameof(Copy));
                    found++;
                }
                if (found == 0) throw new MissingMemberException("ListerThings.AllThings in Map.ExposeData");
                return list;
            }

            private static List<Thing> Copy(ListerThings things) => new List<Thing>(things.AllThings);
        }

        internal static class Whole
        {
            private static FieldInfo _compressor;
            private static bool _saving, _refused, _retried;
            private static string _cut;

            internal static void Install(Harmony harmony)
            {
                _compressor = Need(AccessTools.Field(typeof(Map), "compressor"), "compressor");
                MethodInfo write = Need(AccessTools.Method(typeof(SafeSaver), "DoSave"), "DoSave");
                harmony.Patch(write, prefix: Hook(typeof(Whole), nameof(Begin)), finalizer: Hook(typeof(Whole), nameof(End)));
                harmony.Patch(AccessTools.Method(typeof(Map), nameof(Map.ExposeData)), finalizer: Hook(typeof(Whole), nameof(AfterMap)));
                harmony.Patch(AccessTools.Method(typeof(ScribeSaver), nameof(ScribeSaver.FinalizeSaving)), prefix: Hook(typeof(Whole), nameof(BeforeFinish), 1000));
                harmony.Patch(AccessTools.Method(typeof(GameDataSaveLoader), nameof(GameDataSaveLoader.SaveGame)), finalizer: Hook(typeof(Whole), nameof(AfterSave)));
                harmony.Patch(AccessTools.Method(typeof(GenUI), nameof(GenUI.ErrorDialog)), prefix: Hook(typeof(Whole), nameof(BeforeErrorWindow)));
            }

            private static bool BeforeErrorWindow() => !_refused;

            private static void Begin(string documentElementName)
            {
                _saving = documentElementName == "savegame";
                _cut = null;
            }

            private static void End() => _saving = false;

            private static void AfterMap(Map __instance, Exception __exception)
            {
                if (!_saving || _compressor.GetValue(__instance) == null) return;
                _compressor.SetValue(__instance, null);
                _cut = __instance + ": " + (__exception?.Message ?? "not everything on it was written");
            }

            private static void BeforeFinish()
            {
                if (!_saving) return;
                string why = Scribe.mode != LoadSaveMode.Saving ? "the save was stopped before it was finished" : _cut;
                if (why == null) return;
                _saving = false;
                _refused = true;
                Scribe.ForceStop();
                throw new IOException("Save not finished, the last good save stays in place (" + why + ").");
            }

            private static void AfterSave(string __0)
            {
                if (!_refused) { if (_cut == null) _retried = false; return; }
                _refused = false;
                Log.Warning("[Colony Nexus] A save was not finished, so it did not replace the last good one.");
                if (!_retried)
                {
                    _retried = true;
                    Wait.Later(__0, "trying the unfinished save once more");
                    return;
                }
                _retried = false;
                LongEventHandler.ExecuteWhenFinished(Tell);
            }

            private static void Tell()
            {
                try
                {
                    Type session = AccessTools.TypeByName("RTClient.Managers.SessionManager");
                    if (session != null) AccessTools.Property(session, "IsExiting")?.SetValue(null, false);
                    Find.WindowStack.Windows.Where(w => w.GetType().Name == "DLG_Wait").ToList().ForEach(w => w.Close(false));
                }
                catch (Exception ex) { Log.Warning("[Colony Nexus] " + ex.Message); }
                Find.WindowStack.Add(new Dialog_MessageBox(UI.KmhText.Get("KMH_SaveIncomplete", "Your colony could not be saved completely, so nothing was replaced. Your last good save is still there. Please copy your Player.log before you close the game and send it to your server owner.")));
            }
        }
    }
}
