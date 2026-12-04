using System.Collections.Generic;
using RimWorld;
using Verse;

namespace KMHPatch.Patches
{
    // A hunt target that bleeds out after a colonist hurt it still counts; a predator or disease death does not.
    internal static class KmhRecentDamage
    {
        private const int AttributionWindowTicks = 60000;  // mirrors GlobalQuestKillAttributionWindowTicks
        private const int MinDamageForAttribution = 1;     // mirrors GlobalQuestMinDamageForAttribution
        private const int MaxTracked = 512;

        private static readonly Dictionary<int, int> _lastPlayerDamageTick = new Dictionary<int, int>();
        // Thing ids restart with every loaded save, so a hit recorded in one game must never credit a kill in the next.
        private static object _game;

        public static void Record(Pawn victim, DamageInfo dinfo)
        {
            if (victim == null || victim.Dead) return;
            if (dinfo.Amount < MinDamageForAttribution) return;
            Thing inst = dinfo.Instigator;
            if (inst == null || inst.Faction != Faction.OfPlayer) return;
            ForThisGame(Current.Game);
            int now = CurTick();
            _lastPlayerDamageTick[victim.thingIDNumber] = now;
            if (_lastPlayerDamageTick.Count > MaxTracked) Prune(now);
        }

        public static bool PlayerDamagedRecently(Pawn victim)
        {
            if (victim == null) return false;
            ForThisGame(Current.Game);
            return _lastPlayerDamageTick.TryGetValue(victim.thingIDNumber, out int tick) && Recent(CurTick(), tick);
        }

        // A tick later than now is from another timeline (a reloaded save), never "just now".
        internal static bool Recent(int now, int tick) => tick <= now && now - tick <= AttributionWindowTicks;

        internal static void ForThisGame(object game)
        {
            if (ReferenceEquals(_game, game)) return;
            _game = game;
            _lastPlayerDamageTick.Clear();
        }

        internal static void RecordForTest(int thingId, int tick) => _lastPlayerDamageTick[thingId] = tick;
        internal static bool HeldForTest(int thingId) => _lastPlayerDamageTick.ContainsKey(thingId);

        public static void Forget(Pawn victim)
        {
            if (victim != null) _lastPlayerDamageTick.Remove(victim.thingIDNumber);
        }

        private static int CurTick()
        {
            try { return Find.TickManager?.TicksGame ?? 0; } catch { return 0; }
        }

        private static void Prune(int now)
        {
            List<int> drop = null;
            foreach (KeyValuePair<int, int> kv in _lastPlayerDamageTick)
                if (!Recent(now, kv.Value)) (drop ?? (drop = new List<int>())).Add(kv.Key);
            if (drop != null) foreach (int k in drop) _lastPlayerDamageTick.Remove(k);
            // Still over the cap: drop arbitrary entries; attribution is best-effort, memory must stay bounded.
            if (_lastPlayerDamageTick.Count > MaxTracked)
            {
                drop = new List<int>();
                foreach (int k in _lastPlayerDamageTick.Keys) { drop.Add(k); if (drop.Count >= _lastPlayerDamageTick.Count - MaxTracked + 1) break; }
                foreach (int k in drop) _lastPlayerDamageTick.Remove(k);
            }
        }
    }
}
