using System.Collections.Concurrent;
using System.Diagnostics;

namespace S3Migrator.Services
{
    public class Metrics
    {
        private long _attempted;
        private long _succeeded;
        private long _failed;
        private long _skipped;
        private long _bytesUploaded;
        private readonly Stopwatch _sw = Stopwatch.StartNew();

        private readonly ConcurrentQueue<(DateTime ts, int uploaded)> _perSecond = new();

        public void IncAttempted() => Interlocked.Increment(ref _attempted);
        public void IncSucceeded(long bytes)
        {
            Interlocked.Increment(ref _succeeded);
            Interlocked.Add(ref _bytesUploaded, bytes);
            _perSecond.Enqueue((DateTime.UtcNow, 1));
            while (_perSecond.TryPeek(out var head) && (DateTime.UtcNow - head.ts).TotalSeconds > 60)
                _perSecond.TryDequeue(out _);
        }
        public void IncFailed() => Interlocked.Increment(ref _failed);
        public void IncSkipped() => Interlocked.Increment(ref _skipped);

        public object Snapshot()
        {
            var total = Math.Max(1, _sw.Elapsed.TotalSeconds);
            var perSec = _perSecond.Count;
            return new
            {
                uptimeSeconds = (int)total,
                attempted = _attempted,
                succeeded = _succeeded,
                failed = _failed,
                skipped = _skipped,
                bytesUploaded = _bytesUploaded,
                avgPerSecond = _succeeded / total,
                currPerSecondApprox = perSec
            };
        }
    }
}
