using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KMHPatch.Diagnostics;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace KMHPatch.Patches
{
    // RWT rebuilds the world at every login and removes what the server has no record of, the player's own quest sites included.
    internal static class Patch_RwtWorldSweep
    {
        [ThreadStatic] private static int _depth, _repeats;
        [ThreadStatic] private static Holds _holds;
        [ThreadStatic] private static HashSet<WorldObject> _keptThisSweep;
        [ThreadStatic] private static HashSet<MethodBase> _checksRun;
        [ThreadStatic] private static System.Diagnostics.Stopwatch _clock;
        private static readonly FieldInfo SpawnedField = AccessTools.Field(typeof(QuestPart_SpawnWorldObject), "spawned");
        private static MethodInfo _getBypass, _setBypass;
        internal static bool Applied { get; private set; }
        internal static int Kept { get; private set; }
        internal static int RepeatsSkipped { get; private set; }
        internal static List<MethodInfo> Filters { get; private set; } = new List<MethodInfo>();

        public static void TryApply(Harmony harmony)
        {
            try
            {
                string ns = RwtCompat.ClientNsRoot;
                Type pm = RwtCompat.ResolveType(ns, "PM_WorldObject", ns + ".PacketManagers.PM_WorldObject");
                List<MethodInfo> sweeps = new[] { "ClearAllObjects", "SanitizeSites", "SanitizeSettlements" }
                    .Select(n => pm == null ? null : AccessTools.Method(pm, n)).Where(m => m != null).ToList();
                MethodInfo remove = AccessTools.Method(typeof(WorldObjectsHolder), nameof(WorldObjectsHolder.Remove), new[] { typeof(WorldObject) });
                if (sweeps.Count == 0 || remove == null)
                {
                    KmhLog.Info("World sweep guard: this RWT build has no login sweep - nothing to guard.");
                    return;
                }
                _getBypass = AccessTools.PropertyGetter(pm, "IsBypass");
                _setBypass = AccessTools.Method(pm, "SetBypass", new[] { typeof(bool) });
                var enter = new HarmonyMethod(typeof(Patch_RwtWorldSweep).GetMethod(nameof(Enter), BindingFlags.NonPublic | BindingFlags.Static));
                var enterCheck = new HarmonyMethod(typeof(Patch_RwtWorldSweep).GetMethod(nameof(EnterCheck), BindingFlags.NonPublic | BindingFlags.Static));
                var leave = new HarmonyMethod(typeof(Patch_RwtWorldSweep).GetMethod(nameof(Leave), BindingFlags.NonPublic | BindingFlags.Static));
                foreach (MethodInfo m in sweeps) harmony.Patch(m, prefix: m.Name == "ClearAllObjects" ? enter : enterCheck, finalizer: leave);
                harmony.Patch(remove,
                    prefix: new HarmonyMethod(typeof(Patch_RwtWorldSweep).GetMethod(nameof(KeepOwn), BindingFlags.NonPublic | BindingFlags.Static)) { priority = Priority.First },
                    postfix: new HarmonyMethod(typeof(Patch_RwtWorldSweep).GetMethod(nameof(AfterKeep), BindingFlags.NonPublic | BindingFlags.Static)) { priority = Priority.Last });
                Filters = CandidateFilters(pm);
                var notKept = new HarmonyMethod(typeof(Patch_RwtWorldSweep).GetMethod(nameof(NotKept), BindingFlags.NonPublic | BindingFlags.Static));
                foreach (MethodInfo f in Filters) harmony.Patch(f, postfix: notKept);
                Applied = true;
                KmhLog.Info($"World sweep guard: RWT's login sweep ({string.Join(", ", sweeps.Select(m => m.Name))}) keeps the player's quest sites, places with an open map and anything off the surface; "
                            + $"each settlement and site check runs once per sweep, and {Filters.Count} of RWT's candidate filters leave kept objects out.");
                Type planet = RwtCompat.ResolveType(ns, "PlanetManager", ns + ".Managers.PlanetManager");
                MethodInfo build = planet == null ? null : AccessTools.Method(planet, "BuildPlanet");
                if (build == null) { KmhLog.Info("World sweep guard: no BuildPlanet on this RWT build - quests that already lost their site stay as they are."); return; }
                harmony.Patch(build, postfix: new HarmonyMethod(typeof(Patch_RwtWorldSweep).GetMethod(nameof(AfterBuild), BindingFlags.NonPublic | BindingFlags.Static)));
            }
            catch (Exception ex) { KmhLog.Warn($"World sweep guard setup threw: {ex.Message}"); }
        }

        private static void Enter()
        {
            if (_depth++ == 0) { _holds = null; _keptThisSweep = null; _checksRun = null; _repeats = 0; _clock = System.Diagnostics.Stopwatch.StartNew(); }
        }

        // RWT's ClearAllObjects re-runs the whole settlement or site check for each one it meets, and nothing in between adds one.
        private static bool EnterCheck(MethodBase __originalMethod)
        {
            Enter();
            if ((_checksRun ??= new HashSet<MethodBase>()).Add(__originalMethod)) return true;
            _repeats++;
            RepeatsSkipped++;
            return false;
        }

        private static Exception Leave(Exception __exception)
        {
            if (_depth > 0 && --_depth == 0)
            {
                KmhLog.Info($"World sweep guard: RWT's sweep took {_clock?.ElapsedMilliseconds ?? 0} ms; {_repeats} repeated check(s) skipped, {_keptThisSweep?.Count ?? 0} object(s) kept.");
                _holds = null; _keptThisSweep = null; _checksRun = null; _clock = null;
            }
            return __exception;
        }

        // The lambdas RWT's settlement and site checks pick their candidates with (a world object in, a bool out).
        internal static List<MethodInfo> CandidateFilters(Type pm)
        {
            var found = new List<MethodInfo>();
            foreach (Type nested in pm?.GetNestedTypes(AccessTools.all) ?? Type.EmptyTypes)
                foreach (MethodInfo m in AccessTools.GetDeclaredMethods(nested))
                    if ((m.Name.StartsWith("<SanitizeSettlements>", StringComparison.Ordinal) || m.Name.StartsWith("<SanitizeSites>", StringComparison.Ordinal))
                        && m.ReturnType == typeof(bool) && m.GetParameters().Length == 1 && typeof(WorldObject).IsAssignableFrom(m.GetParameters()[0].ParameterType))
                        found.Add(m);
            return found;
        }

        // What the guard keeps is no candidate, so RWT neither tries to remove it nor reports it removed.
        private static void NotKept(WorldObject __0, ref bool __result)
        {
            if (__result && _depth > 0 && Keep(__0) != null) __result = false;
        }

        private static string Keep(WorldObject o)
        {
            if (_holds == null)
            {
                _holds = Holds.From(Find.QuestManager?.QuestsListForReading);
                _holds.SettlementRecords = SettlementRecords();
            }
            string why = OwnReason(o, _holds);
            if (why == null) return null;
            _keptThisSweep ??= new HashSet<WorldObject>();
            if (_keptThisSweep.Add(o))
            {
                Kept++;
                KmhLog.Info($"World sweep guard: kept {o.def?.defName} at tile {o.Tile} ({why}) - RWT would have removed it.");
            }
            return why;
        }

        // A skipped original still runs RWT's postfix, which would report a removal that never happened; RWT's bypass mutes it.
        private static bool KeepOwn(WorldObject o, out bool? __state)
        {
            __state = null;
            if (_depth == 0 || Keep(o) == null) return true;
            try
            {
                if (_getBypass != null && _setBypass != null)
                {
                    __state = (bool)_getBypass.Invoke(null, null);
                    _setBypass.Invoke(null, new object[] { true });
                }
            }
            catch (Exception) { __state = null; }
            return false;
        }

        private static void AfterKeep(bool? __state)
        {
            if (__state == null) return;
            try { _setBypass.Invoke(null, new object[] { __state.Value }); } catch (Exception) { }
        }

        // What open quests hold: objects their parts point at, and the tag prefix each one puts on its objects.
        internal sealed class Holds
        {
            internal readonly HashSet<WorldObject> Objects = new HashSet<WorldObject>();
            internal readonly List<string> Prefixes = new List<string>();
            // Tile to the faction def of RWT's settlement record there; null when it could not be read.
            internal Dictionary<int, string> SettlementRecords;

            // RWT puts a plain settlement on a recorded tile unless one of that faction stands there already.
            internal bool MayKeepModded(WorldObject o)
                => SettlementRecords == null || !SettlementRecords.TryGetValue(o.Tile.tileId, out string faction) || faction == o.Faction?.def?.defName;
            private static readonly Dictionary<Type, FieldInfo[]> _fields = new Dictionary<Type, FieldInfo[]>();

            internal static Holds From(IEnumerable<Quest> quests)
            {
                var h = new Holds();
                if (quests == null) return h;
                foreach (Quest q in quests)
                {
                    if (!Open(q)) continue;
                    h.Prefixes.Add("Quest" + q.id + ".");
                    foreach (QuestPart p in q.PartsListForReading)
                    {
                        if (p == null) continue;
                        foreach (FieldInfo f in WorldObjectFields(p.GetType()))
                            if (f.GetValue(p) is WorldObject w) h.Objects.Add(w);
                    }
                }
                return h;
            }

            internal bool Tags(WorldObject o) => !o.questTags.NullOrEmpty() && o.questTags.Any(t => t != null && Prefixes.Any(p => t.StartsWith(p, StringComparison.Ordinal)));

            private static FieldInfo[] WorldObjectFields(Type t)
            {
                lock (_fields)
                {
                    if (_fields.TryGetValue(t, out FieldInfo[] found)) return found;
                    found = AccessTools.GetDeclaredFields(t).Where(f => !f.IsStatic && typeof(WorldObject).IsAssignableFrom(f.FieldType))
                        .Concat(t.BaseType != null && t.BaseType != typeof(QuestPart) && t.BaseType != typeof(object) ? WorldObjectFields(t.BaseType) : Array.Empty<FieldInfo>())
                        .ToArray();
                    _fields[t] = found;
                    return found;
                }
            }
        }

        internal static bool Open(Quest q) => q != null && (q.State == QuestState.Ongoing || q.State == QuestState.NotYetAccepted);

        internal static bool OnSurface(PlanetTile t) => !t.Valid || t.LayerDef == null || t.LayerDef == PlanetLayerDefOf.Surface;

        // Null when RWT may remove it: its own copies, other players' objects, and anything no quest or map of this player holds.
        internal static string OwnReason(WorldObject o, Holds holds)
        {
            if (o == null) return null;
            if (o is MapParent mp && mp.HasMap) return "a map is open there";
            if (IsRwtObject(o)) return null;
            if (!OnSurface(o.Tile)) return "off the surface, where RWT records nothing";
            if (holds != null && holds.Objects.Contains(o)) return "an open quest holds it";
            if (o is Settlement && o.def != WorldObjectDefOf.Settlement && (holds == null || holds.MayKeepModded(o))) return "a modded settlement, which RWT never records";
            if (o.questTags.NullOrEmpty()) return null;
            if (!(o is Settlement)) return "quest site";
            return holds != null && holds.Tags(o) ? "an open quest holds it" : null;
        }

        private static PropertyInfo _globalData;

        // RWT's world-object records of this login (Type 0 settlement, 1 site), from its GlobalData; null when unreadable.
        internal static List<(int Tile, int Type, string Faction)> ServerRecords()
        {
            try
            {
                string ns = RwtCompat.ClientNsRoot;
                _globalData ??= AccessTools.Property(RwtCompat.ResolveType(ns, "SessionManager", ns + ".Managers.SessionManager"), "GlobalData");
                if (!(Traverse.Create(_globalData?.GetValue(null)).Property("WorldObjects").GetValue() is System.Collections.IEnumerable records)) return null;
                var list = new List<(int, int, string)>();
                foreach (object r in records)
                {
                    Traverse t = Traverse.Create(r);
                    list.Add((Convert.ToInt32(t.Property("Tile").GetValue()), Convert.ToInt32(t.Property("Type").GetValue()), t.Property("FactionDefName").GetValue() as string));
                }
                return list;
            }
            catch (Exception) { return null; }
        }

        // The settlement records of this login, by tile.
        internal static Dictionary<int, string> SettlementRecords()
        {
            List<(int Tile, int Type, string Faction)> records = ServerRecords();
            if (records == null) return null;
            var map = new Dictionary<int, string>();
            foreach ((int tile, int type, string faction) in records) if (type == 0) map[tile] = faction;
            return map;
        }

        internal static bool IsRwtObject(WorldObject o)
        {
            string ns = o.GetType().Namespace ?? "";
            return ns.StartsWith(RwtCompat.ClientNsRoot, StringComparison.Ordinal) || o.def?.defName == "RTSite" || o.def?.defName == "RTSettlement";
        }

        private static void AfterBuild()
        {
            try { RecoverLostSites(); }
            catch (Exception ex) { KmhLog.Warn($"World sweep guard: recovering quests that lost their site threw: {ex.Message}"); }
        }

        // Quests an earlier login stripped of their site end the way the quest itself ends when that site goes: as unknown, no penalty.
        internal static List<Quest> RecoverLostSites()
        {
            var ended = new List<Quest>();
            if (Current.Game == null || Find.QuestManager == null || Find.WorldObjects == null) return ended;
            var liveTags = new HashSet<string>(Find.WorldObjects.AllWorldObjects.Where(o => o.questTags != null).SelectMany(o => o.questTags));
            foreach (Quest q in Find.QuestManager.QuestsListForReading.ToList())
            {
                if (!LostItsSite(q, Find.WorldObjects.Contains) || SiteGoneExit(q, liveTags) == null) continue;
                q.End(QuestEndOutcome.Unknown, false, false);
                ended.Add(q);
                KmhLog.Info($"World sweep guard: quest #{q.id} {q.root?.defName} lost its site to an earlier RWT login - ended as unknown.");
            }
            if (ended.Count > 0)
                Find.LetterStack.ReceiveLetter(
                    UI.KmhText.Get("KMH_LostSites_Title", "Quests closed"),
                    UI.KmhText.Get("KMH_LostSites_Body", "A RimWorld Together login before Colony Nexus 1.4.0.1 removed the site of these quests from your world, so they could never finish. They are now closed, which lets new ones come:")
                    + "\n\n" + string.Join("\n", ended.Select(q => "- " + q.name)),
                    LetterDefOf.NeutralEvent);
            return ended;
        }

        // A quest whose spawned world object is gone from the world, which nothing in the game will ever end.
        internal static bool LostItsSite(Quest q, Func<WorldObject, bool> inWorld)
        {
            if (!Open(q)) return false;
            bool any = false;
            foreach (QuestPart p in q.PartsListForReading)
            {
                if (!(p is QuestPart_SpawnWorldObject s) || SpawnedField == null || !(bool)SpawnedField.GetValue(s)) continue;
                if (s.worldObject != null && inWorld(s.worldObject)) return false;
                any = true;
            }
            return any;
        }

        // The quest's own end for "its site lost its map or was destroyed", directly or through pass-through steps, for a tag no world object carries any more.
        internal static string SiteGoneExit(Quest q, ICollection<string> liveTags)
        {
            var ends = new HashSet<string>(q.PartsListForReading.OfType<QuestPart_QuestEnd>().Select(e => e.inSignal).Where(s => s != null));
            for (bool grew = true; grew;)
            {
                grew = false;
                foreach (QuestPart_Pass pass in q.PartsListForReading.OfType<QuestPart_Pass>())
                    if (pass.outSignal != null && pass.inSignal != null && ends.Contains(pass.outSignal) && ends.Add(pass.inSignal)) grew = true;
            }
            string prefix = "Quest" + q.id + ".";
            foreach (string signal in ends)
            {
                if (!signal.StartsWith(prefix, StringComparison.Ordinal)) continue;
                string tag = signal.EndsWith(".MapRemoved", StringComparison.Ordinal) ? signal.Substring(0, signal.Length - ".MapRemoved".Length)
                           : signal.EndsWith(".Destroyed", StringComparison.Ordinal) ? signal.Substring(0, signal.Length - ".Destroyed".Length)
                           : null;
                if (tag != null && !liveTags.Contains(tag)) return signal;
            }
            return null;
        }
    }
}
