using System;
using System.Collections.Generic;
using KMHPatch.Diagnostics;
using KMHPatch.Features.Quests.Dto;
using KMHPatch.Patches;
using KMHPatch.SubProtocol;
using KMHPatch.UI;
using RimWorld;
using Verse;

namespace KMHPatch.Features.Quests
{
    // Auto-reports observable claimed quests, while Report stays the fallback for quests we can't verify.
    public class QuestAutoVerify : GameComponent
    {
        private const int IntervalTicks = 250;
        private int _next;

        private const int RetryTicks = 1800;

        private HashSet<long>        _sent          = new HashSet<long>();
        private Dictionary<long, int> _huntBaseline  = new Dictionary<long, int>();
        private Dictionary<long, int> _buildBaseline = new Dictionary<long, int>();
        private Dictionary<long, int> _sentAtTick    = new Dictionary<long, int>();
        // Session-only: after a reload the tick record alone paces the first retry.
        private readonly Dictionary<long, float> _sentAtReal = new Dictionary<long, float>();

        public QuestAutoVerify(Game game) { }

        // The server's floor is real time, so a retry is paced no faster than third speed would pace it.
        internal static bool RetryDue(int ticksSince, float realSecondsSince) => Speed.KmhGamePace.Due(ticksSince, realSecondsSince, RetryTicks);

        // Persist quest progress so reloads don't replay completions or reset hunt and build baselines.
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref _sent, "kmhQavSent", LookMode.Value);
            Scribe_Collections.Look(ref _huntBaseline, "kmhQavHuntBaseline", LookMode.Value, LookMode.Value);
            Scribe_Collections.Look(ref _buildBaseline, "kmhQavBuildBaseline", LookMode.Value, LookMode.Value);
            Scribe_Collections.Look(ref _sentAtTick, "kmhQavSentTick", LookMode.Value, LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                _sent ??= new HashSet<long>();
                _huntBaseline ??= new Dictionary<long, int>();
                _buildBaseline ??= new Dictionary<long, int>();
                _sentAtTick ??= new Dictionary<long, int>();
            }
        }

        public override void GameComponentTick()
        {
            if (Find.TickManager.TicksGame < _next) return;
            _next = Find.TickManager.TicksGame + IntervalTicks;
            try { Scan(); }
            catch (Exception ex) { KmhLog.Warn($"Quest auto-verify threw: {ex.Message}"); }
        }

        private void Scan()
        {
            if (!KmhDispatcher.IsKmhServer || !QuestCache.HasSnapshot) return;
            QuestSnapshot snap = QuestCache.Snapshot;
            if (snap?.Quests == null) return;
            string me = KmhSession.Me;
            if (string.IsNullOrEmpty(me)) return;

            var mine = new HashSet<long>();
            foreach (QuestEntry q in snap.Quests)
            {
                if (q == null) continue;
                if (q.State != QuestEntry.StateClaimed) continue;   // acceptance changes the state, ending the loop
                if (!KmhSession.Same(q.ClaimedByUsername, me)) continue;
                mine.Add(q.Id);

                bool done = q.Kind == QuestEntry.KindHunt  ? HuntDone(q)
                          : q.Kind == QuestEntry.KindBuild ? BuildDone(q)
                          : false;

                if (done)
                {
                    // Retried while Claimed: the server's anti-macro floor rejects a legitimately fast completion once.
                    int nowTick = Find.TickManager.TicksGame;
                    float nowReal = UnityEngine.Time.realtimeSinceStartup;
                    bool first = !_sent.Contains(q.Id);
                    if (!first && _sentAtTick.TryGetValue(q.Id, out int last)
                        && !RetryDue(nowTick - last, _sentAtReal.TryGetValue(q.Id, out float lastReal) ? nowReal - lastReal : float.MaxValue)) continue;
                    QuestHandler.TryVerify(q.Id);
                    _sent.Add(q.Id);
                    _sentAtTick[q.Id] = nowTick;
                    _sentAtReal[q.Id] = nowReal;
                    if (first) KmhLog.Info($"KMH: auto-verified claimed quest #{q.Id} ({q.Kind}).");
                }
            }

            // A quest no longer mine starts over if claimed again: kills or builds in between never count.
            KmhQuestProgress.Prune(_huntBaseline, mine);
            KmhQuestProgress.Prune(_buildBaseline, mine);
            KmhQuestProgress.Prune(_sentAtTick, mine);
            KmhQuestProgress.Prune(_sentAtReal, mine);
            _sent.IntersectWith(mine);
        }

        private bool HuntDone(QuestEntry q)
            => !string.IsNullOrEmpty(q.HuntTargetDefName) && q.HuntTargetCount > 0
               && KmhQuestProgress.Since(_huntBaseline, q.Id, Patch_Pawn_Kill_HuntTally.KillsOf(q.HuntTargetDefName)) >= q.HuntTargetCount;

        // Structures standing when the quest was first seen never count: the server pays on this report alone.
        private bool BuildDone(QuestEntry q)
        {
            if (q.BuildCount <= 0) return false;
            ThingDef def = KmhQuestProgress.ResolveThingDef(q.BuildStructureDefName);
            return def != null && KmhQuestProgress.Since(_buildBaseline, q.Id, KmhQuestProgress.CountStanding(def)) >= q.BuildCount;
        }

        internal bool BuildDoneForTest(QuestEntry q) => BuildDone(q);
    }
}
