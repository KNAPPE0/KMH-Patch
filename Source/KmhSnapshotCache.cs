using System;

namespace KMHPatch
{
    // One holder per board: a stale revision is dropped, server text made inert once, one Updated per apply.
    internal sealed class KmhSnapshotCache<T> where T : class
    {
        private readonly string _name;
        private readonly Func<T, long> _revision;
        private readonly Func<T, T> _prepare;

        internal KmhSnapshotCache(string name, Func<T, long> revision = null, Func<T, T> prepare = null)
        {
            _name = name;
            _revision = revision;
            _prepare = prepare;
        }

        public T Snapshot { get; private set; }
        public DateTime LastUpdatedUtc { get; private set; } = DateTime.MinValue;
        public bool HasSnapshot => Snapshot != null;
        public event Action Updated;

        // Transports reorder; Clear() on disconnect is what lets a new server's lower revision still apply.
        internal bool Apply(T snapshot)
        {
            if (snapshot == null) return false;
            T current = Snapshot;
            if (_revision != null && current != null && _revision(snapshot) < _revision(current)) return false;
            Snapshot = _prepare != null ? _prepare(snapshot) : snapshot;
            LastUpdatedUtc = DateTime.UtcNow;
            KmhCacheEvents.Raise(Updated, _name);
            return true;
        }

        internal void Clear()
        {
            Snapshot = null;
            LastUpdatedUtc = DateTime.MinValue;
        }
    }
}
