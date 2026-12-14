using System;
using System.Collections.Generic;
using System.Linq;
using KMHPatch.Diagnostics;
using KMHPatch.Features.Sites.Dto;
using KMHPatch.Patches;
using KMHPatch.SubProtocol;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace KMHPatch.Features.Sites
{
    // One planet for everyone: this game sends the tiles of its own quest sites, the whole list, whenever it changes and at
    // every join, and draws everyone else's as markers. The quest itself never leaves its owner's game, so nobody else can
    // enter, loot or end it. On a server without quest-site records none of this runs, and quest sites stay private.
    internal static class KmhQuestSites
    {
        private static readonly KmhSnapshotCache<QuestSiteSnapshot> _c = new KmhSnapshotCache<QuestSiteSnapshot>("Quest sites", s => s.Revision);
        internal static QuestSiteSnapshot Snapshot => _c.Snapshot;

        public static void Register() => KmhDispatcher.RegisterHandler(KmhProtocol.Kind.QuestSiteSnapshot, OnSnapshot);

        // Network thread: nothing here touches Verse.
        private static void OnSnapshot(KmhEnvelope env)
        {
            QuestSiteSnapshot snap = env?.DataAs<QuestSiteSnapshot>();
            if (snap != null && _c.Apply(snap)) KmhMainThread.Post(() => Reconcile(force: true));
        }

        public static bool Available => KmhCapabilities.Has(KmhCapabilities.QuestSites);

        // The only way out of this file.
        private static bool SendGated(string kind, object payload) => Available && KmhDispatcher.Send(kind, payload);

        public static bool RequestSnapshot() => SendGated(KmhProtocol.Kind.QuestSiteRequest, null);

        internal static void Clear()
        {
            _c.Clear();
            _sent = null; _pending = null; _tries = 0;
            KmhMainThread.Post(() => Reconcile(force: true));
        }

        internal static long KeyOf(int layer, int tile) => ((long)layer << 32) | (uint)tile;

        internal static int LayerOf(PlanetTile t)
        {
            try { return t.Layer?.LayerID ?? 0; } catch { return 0; }
        }

        // Read by the tile finder, which may run off the main thread: replaced whole, never changed in place.
        private static readonly HashSet<long> NoTiles = new HashSet<long>();
        private static volatile HashSet<long> _reserved = NoTiles;

        internal static bool Reserved(PlanetTile t)
        {
            HashSet<long> r = _reserved;
            return r.Count > 0 && t.Valid && r.Contains(KeyOf(LayerOf(t), t.tileId));
        }

        // The player's own quest sites, sorted, as the server keeps them: layer and tile only.
        internal static List<(int Layer, int Tile)> OwnSites()
        {
            var own = new List<(int Layer, int Tile)>();
            foreach (Site s in Find.WorldObjects.Sites)
                if (RwtSyncedSites.IsOwn(s) && s.Tile.Valid) own.Add((LayerOf(s.Tile), s.Tile.tileId));
            own.Sort();
            return own;
        }

        internal static string ListKey(IEnumerable<(int Layer, int Tile)> list) => string.Join(",", list.Select(x => x.Layer + ":" + x.Tile));

        private static string _sent, _pending;
        private static float _pendingAt = -999f, _lastSend = -999f;
        private static int _tries;
        internal const float ResendSeconds = 30f;
        internal const int MaxTries = 3;
        // A server held in maintenance drops the list unanswered for as long as the hold lasts.
        internal const float SlowResendSeconds = 600f;

        // Taken once the server's list shows ours as sent; a list it refused in part is tried a few times, then every
        // ten minutes until it changes or the next join.
        internal static bool Acknowledged(string pending, string ownInSnapshot) => pending != null && pending == ownInSnapshot;

        internal static bool Due(bool available, string now, string sent, string pending, float pendingAge, int tries, float sinceLast)
        {
            if (!available || now == sent || sinceLast < 2f) return false;
            if (now != pending) return true;
            return pendingAge >= ResendSeconds && (tries < MaxTries || pendingAge >= SlowResendSeconds);
        }

        private static void SyncOwn(float now)
        {
            if (!KmhDispatcher.IsKmhServer || Current.ProgramState != ProgramState.Playing) return;
            List<(int Layer, int Tile)> own = OwnSites();
            string key = ListKey(own);
            if (_pending != null && Acknowledged(_pending, OwnInSnapshot())) { _sent = _pending; _pending = null; _tries = 0; }
            if (!Due(Available, key, _sent, _pending, now - _pendingAt, _tries, now - _lastSend)) return;
            _lastSend = now;
            if (key != _pending) _tries = 0;
            if (!SendGated(KmhProtocol.Kind.QuestSiteSync, new { tiles = own.Select(x => x.Tile).ToArray(), layers = own.Select(x => x.Layer).ToArray() })) return;
            _pending = key; _pendingAt = now; _tries++;
        }

        private static string OwnInSnapshot()
        {
            QuestSiteSnapshot snap = _c.Snapshot;
            if (snap?.Sites == null) return null;
            string me = UI.KmhSession.Me;
            return ListKey(snap.Sites.Where(e => e != null && e.Owner == me).Select(e => (e.LayerId, e.TileId)).OrderBy(x => x));
        }

        private static bool LayerHas(int layer, int tile)
        {
            try
            {
                return tile >= 0 && Find.WorldGrid?.PlanetLayers != null
                       && Find.WorldGrid.PlanetLayers.TryGetValue(layer, out PlanetLayer l) && l != null && tile < l.TilesCount;
            }
            catch { return false; }
        }

        private static float _lastReconcile = -999f;

        // Driven with the site markers; force for a new list or a session change.
        internal static void Reconcile(bool force = false)
        {
            float now = Time.realtimeSinceStartup;
            // Never mid-load (1.7 builds the world on another thread); the per-frame driver catches up after it.
            if (LongEventHandler.AnyEventNowOrWaiting) return;
            if (!force && now - _lastReconcile < 1f && now >= _lastReconcile) return;
            _lastReconcile = now;
            if (Find.World == null || Find.WorldObjects == null) { _reserved = NoTiles; return; }
            try { SyncOwn(now); } catch (Exception ex) { KmhLog.Warn($"Quest sites: sending this game's list threw: {ex.Message}"); }

            List<KMHQuestSiteWorldObject> existing = Find.WorldObjects.AllWorldObjects.OfType<KMHQuestSiteWorldObject>().ToList();
            QuestSiteSnapshot snap = _c.Snapshot;
            if (!KmhDispatcher.IsKmhServer || !Available || snap?.Sites == null)
            {
                foreach (KMHQuestSiteWorldObject m in existing) Find.WorldObjects.Remove(m);
                _reserved = NoTiles;
                return;
            }

            string me = UI.KmhSession.Me;
            var desired = new Dictionary<long, QuestSiteEntry>();
            foreach (QuestSiteEntry e in snap.Sites)
                if (e != null && !string.IsNullOrEmpty(e.Owner) && e.Owner != me && LayerHas(e.LayerId, e.TileId))
                    desired[KeyOf(e.LayerId, e.TileId)] = e;

            // A site or settlement this world already shows there, such as an old RWT copy with its map still open, gets no
            // marker on top; the tile stays reserved.
            var shown = new HashSet<long>();
            foreach (MapParent p in Find.WorldObjects.MapParents)
                if (p != null && p.Tile.Valid) shown.Add(KeyOf(LayerOf(p.Tile), p.Tile.tileId));

            var have = new HashSet<long>();
            foreach (KMHQuestSiteWorldObject m in existing)
            {
                long k = KeyOf(LayerOf(m.Tile), m.Tile.tileId);
                if (desired.TryGetValue(k, out QuestSiteEntry e) && !shown.Contains(k) && have.Add(k)) m.Owner = e.Owner;
                else Find.WorldObjects.Remove(m);
            }
            WorldObjectDef def = DefDatabase<WorldObjectDef>.GetNamedSilentFail("KMHQuestSite");
            foreach (KeyValuePair<long, QuestSiteEntry> kv in desired)
            {
                if (have.Contains(kv.Key) || shown.Contains(kv.Key) || def == null) continue;
                try
                {
                    var m = (KMHQuestSiteWorldObject)WorldObjectMaker.MakeWorldObject(def);
                    m.Tile = new PlanetTile(kv.Value.TileId, Find.WorldGrid.PlanetLayers[kv.Value.LayerId]);
                    m.Owner = kv.Value.Owner;
                    Find.WorldObjects.Add(m);
                    have.Add(kv.Key);
                }
                catch (Exception ex) { KmhLog.Warn($"Quest sites: could not place a marker at {kv.Value.LayerId}:{kv.Value.TileId}: {ex.Message}"); }
            }
            _reserved = new HashSet<long>(desired.Keys);
        }

        internal static void ApplyForTest(QuestSiteSnapshot snap) { if (snap == null) _c.Clear(); else _c.Apply(snap); Reconcile(force: true); }
        internal static (string Sent, string Pending) SyncStateForTest => (_sent, _pending);
    }
}
