using System;
using System.Threading;
using System.Threading.Tasks;

namespace KMHPatch.Persistence
{
    // A store's save run off the game thread; a request while one is queued folds into it.
    internal sealed class KmhBackgroundSave
    {
        private readonly Action _save;
        private int _queued, _running;

        internal KmhBackgroundSave(Action save) { _save = save; }

        internal void Request()
        {
            if (Interlocked.Exchange(ref _queued, 1) == 1) return;
            Interlocked.Increment(ref _running);
            Task.Run(() =>
            {
                try { Interlocked.Exchange(ref _queued, 0); _save(); }
                finally { Interlocked.Decrement(ref _running); }
            });
        }

        internal bool WaitForTest(TimeSpan timeout) => SpinWait.SpinUntil(() => Volatile.Read(ref _running) == 0, timeout);
    }
}
