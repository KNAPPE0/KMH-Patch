using System;
using System.Collections.Generic;
using KMHPatch.Features.Sites.Dto;
using KMHPatch.Notifications;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Sites
{
    // A colonist is moved inside a site only once the server lists it working there: a refused, unsent or out-raced
    // assignment leaves it in its caravan. Until then the server already counts a claimed colonist parked on the tile.
    internal static class SiteAssignments
    {
        internal const float WaitSeconds = 90f;
        private const int MaxPending = 32;

        private sealed class Pending
        {
            public int Tile, PawnId;
            public string User = "", Name = "";
            public Pawn Pawn;
            public float Until;
        }

        private static readonly List<Pending> _pending = new List<Pending>();

        internal static int PendingCount => _pending.Count;

        internal static bool IsPending(Pawn pawn)
        {
            foreach (Pending p in _pending) if (p.Pawn == pawn) return true;
            return false;
        }

        internal static void Expect(int tile, string user, Pawn pawn, string name, float now)
        {
            if (pawn != null) Add(tile, user, pawn, pawn.thingIDNumber, name, now);
        }

        internal static void ExpectForTest(int tile, string user, int pawnId, string name, float now) => Add(tile, user, null, pawnId, name, now);

        private static void Add(int tile, string user, Pawn pawn, int pawnId, string name, float now)
        {
            _pending.RemoveAll(p => p.PawnId == pawnId && p.User == (user ?? ""));
            if (_pending.Count >= MaxPending) _pending.RemoveAt(0);
            _pending.Add(new Pending { Tile = tile, User = user ?? "", Pawn = pawn, PawnId = pawnId, Name = name ?? "", Until = now + WaitSeconds });
        }

        internal static void Clear() => _pending.Clear();

        // Run with every site snapshot. An active row is the server's acceptance; a blocked or missing one keeps waiting.
        internal static void OnSnapshot(SiteSnapshot snap)
            => Settle(snap, Time.realtimeSinceStartup, Hold, p => p == null || p.Destroyed || p.Dead, KmhNotifications.Positive, KmhNotifications.Neutral);

        internal static List<(int Tile, int PawnId, bool Held)> Settle(SiteSnapshot snap, float now, Func<Pawn, int, string, bool> hold,
                                                                     Func<Pawn, bool> gone, Action<string> accepted, Action<string> lapsed)
        {
            var settled = new List<(int, int, bool)>();
            if (_pending.Count == 0 || snap?.Sites == null) return settled;
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                Pending p = _pending[i];
                if (gone(p.Pawn)) { _pending.RemoveAt(i); continue; }
                if (now > p.Until)
                {
                    _pending.RemoveAt(i);
                    lapsed?.Invoke(UI.KmhText.Get("KMH_SitesWork_Unconfirmed", "{0} stays with your caravan: the server did not confirm the assignment. Try Assign again.", p.Name));
                    continue;
                }
                WorkerProgressDto row = RowFor(snap, p.Tile, p.User, p.PawnId);
                if (row == null || !row.IsActivePawnWorker) continue;
                _pending.RemoveAt(i);
                bool held = hold(p.Pawn, p.Tile, p.User);
                settled.Add((p.Tile, p.PawnId, held));
                accepted?.Invoke(held
                    ? UI.KmhText.Get("KMH_SitesWork_EnteredSite", "{0} entered the site and is now working there (recall from the Sites menu to bring them home).", p.Name)
                    : UI.KmhText.Get("KMH_SitesWork_KeepCaravan", "{0} is working the site - keep a caravan on tile {1} so they keep working (couldn't move them inside).", p.Name, p.Tile));
            }
            return settled;
        }

        internal static WorkerProgressDto RowFor(SiteSnapshot snap, int tile, string user, int pawnLoadId)
        {
            foreach (SiteEntry s in snap?.Sites ?? new List<SiteEntry>())
            {
                if (s == null || s.Tile != tile || s.WorkerProgress == null) continue;
                return s.WorkerProgress.TryGetValue(SiteWorkerKey.For(user, pawnLoadId), out WorkerProgressDto row) ? row : null;
            }
            return null;
        }

        private static bool Hold(Pawn pawn, int tile, string user)
            => WorldComponent_KMHSiteWorkers.Instance?.Hold(pawn, tile, user) == true;
    }
}
