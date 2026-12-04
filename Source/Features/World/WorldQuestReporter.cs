using System;
using System.Collections.Generic;
using KMHPatch.Diagnostics;
using KMHPatch.Features.World.Dto;
using KMHPatch.Patches;
using KMHPatch.SubProtocol;
using RimWorld;
using Verse;

namespace KMHPatch.Features.World
{
    // Auto-reports global quest progress; cumulative and safe to resend since the server keeps each player's max.
    public class WorldQuestReporter : GameComponent
    {
        private const int IntervalTicks = 250;

        private int _next;
        private Dictionary<long, int> _huntBaseline  = new Dictionary<long, int>();
        private Dictionary<long, int> _buildBaseline = new Dictionary<long, int>();
        private Dictionary<long, int> _lastSent      = new Dictionary<long, int>();

        public WorldQuestReporter(Game game) { }

        // Persisted so a reload resumes each quest's contribution (alongside the persistent kill tally).
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref _huntBaseline, "kmhWqHuntBaseline", LookMode.Value, LookMode.Value);
            Scribe_Collections.Look(ref _buildBaseline, "kmhWqBuildBaseline", LookMode.Value, LookMode.Value);
            Scribe_Collections.Look(ref _lastSent, "kmhWqLastSent", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                _huntBaseline ??= new Dictionary<long, int>();
                _buildBaseline ??= new Dictionary<long, int>();
                _lastSent ??= new Dictionary<long, int>();
            }
        }

        public override void GameComponentTick()
        {
            if (Find.TickManager.TicksGame < _next) return;
            _next = Find.TickManager.TicksGame + IntervalTicks;
            try { Scan(); }
            catch (Exception ex) { KmhLog.Warn($"World quest reporter threw: {ex.Message}"); }
        }

        private void Scan()
        {
            if (!KmhDispatcher.IsKmhServer || !WorldCache.HasSnapshot) return;
            WorldSnapshot snap = WorldCache.Snapshot;
            if (snap?.ServerQuests == null || snap.ServerQuests.Count == 0) return;

            HashSet<long> seen = new HashSet<long>();
            foreach (ServerQuestDto q in snap.ServerQuests)
            {
                if (q == null) continue;
                if (!string.Equals(q.State, ServerQuestDto.StateActive, StringComparison.OrdinalIgnoreCase)) continue;
                seen.Add(q.Id);

                int total;
                if (string.Equals(q.Objective, ServerQuestDto.ObjHunt, StringComparison.OrdinalIgnoreCase))
                    total = HuntContribution(q);
                else if (string.Equals(q.Objective, ServerQuestDto.ObjBuild, StringComparison.OrdinalIgnoreCase))
                    total = BuildContribution(q);
                else continue;

                if (total <= 0) continue;
                if (_lastSent.TryGetValue(q.Id, out int prev) && total <= prev) continue;
                if (WorldHandler.SendContribution(q.Id, total))
                {
                    _lastSent[q.Id] = total;
                    KmhLog.Debug($"KMH: reported {total} toward global quest #{q.Id} ({q.Objective} {q.TargetDefName})");
                }
            }

            // Forget quests that are gone so the maps don't grow unbounded across a long session.
            Quests.KmhQuestProgress.Prune(_huntBaseline, seen);
            Quests.KmhQuestProgress.Prune(_buildBaseline, seen);
            Quests.KmhQuestProgress.Prune(_lastSent, seen);
        }

        private int HuntContribution(ServerQuestDto q)
            => string.IsNullOrEmpty(q.TargetDefName) ? -1
             : Quests.KmhQuestProgress.Since(_huntBaseline, q.Id, Patch_Pawn_Kill_HuntTally.KillsOf(q.TargetDefName));

        private int BuildContribution(ServerQuestDto q)
        {
            ThingDef def = Quests.KmhQuestProgress.ResolveThingDef(q.TargetDefName);
            return def == null ? -1 : Quests.KmhQuestProgress.Since(_buildBaseline, q.Id, Quests.KmhQuestProgress.CountStanding(def));
        }
    }
}
