using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace PFound.ContentDelivery.Core
{
    /// <summary>How many bundles a <see cref="DownloadScheduler"/> provisions at once.</summary>
    public enum SchedulerConcurrency
    {
        Sequential = 0, // one bundle at a time — gentlest on a constrained connection
        Balanced = 1,   // up to MaxConcurrency in flight — the default
    }

    /// <summary>Tuning for a <see cref="DownloadScheduler"/> run.</summary>
    public sealed class DownloadSchedulerOptions
    {
        public SchedulerConcurrency Concurrency = SchedulerConcurrency.Balanced;
        public int MaxConcurrency = 4;                 // in-flight bundles when Balanced (also the mem-guard: only this
                                                       // many packed bundles hold their bytes in memory at once)

        // --- split retry policy: a flaky connection deserves many patient retries, but bytes that keep arriving
        //     corrupt almost never heal, so they get a short, distinct budget (mirrors a long transient budget
        //     vs. a tiny integrity budget). Transient and integrity failures are counted independently. ---
        public int MaxItemRetries = 5;                 // transient/network retries (timeout, reset, 5xx). Set high
                                                       // (e.g. 100) to ride out a long outage.
        public TimeSpan RetryBackoff = TimeSpan.FromMilliseconds(200); // transient base backoff; doubled each retry
        public int MaxIntegrityRetries = 3;            // retries for corrupt bytes (hash mismatch / decompress fail)
        public TimeSpan IntegrityRetryBackoff = TimeSpan.FromSeconds(5); // fixed wait between integrity retries

        // Per-transfer stall watchdog: a single provision attempt for which no byte arrives within this window is
        // cancelled and counted as a transient failure (then retried). When somebody else downloads the bundle just now,
        // his bytes count. A transport that is no IDownloadProgressTransport tells nothing before the end, so with it the
        // whole attempt has to fit. Zero/negative disables the watchdog.
        public TimeSpan StallTimeout = TimeSpan.Zero;

        // If > 0, a run without room for so much ends with a NotEnoughDiskCapacityException before downloading. For a
        // catalog that does not know the sizes of its bundles; the known ones are checked in any case.
        public long EstimatedTotalBytes = 0;

        [Obsolete("Has no effect. The free room is asked where the provisioner writes.")]
        public string CacheDirectory;

        // Asked before each attempt for a bundle that is not there yet, on the thread of the caller. The error it gives is the
        // one of that attempt, and nobody is asked for the bundle; with null as the answer nothing is in the way. For what can
        // change while a run goes on: a tablet leaves its Wi-Fi, and the rest would come over mobile data.
        public Func<Exception> FindObstacle = () => null;

        // Optional: fed the aggregate bytes/sec each time that a bundle is finished or has failed, so it can classify the
        // connection Good/Bad and raise transition events (see DownloadSpeedMeter). Null = no speed classification.
        public DownloadSpeedMeter SpeedMeter;
    }

    /// <summary>
    /// Aggregate progress pushed to the caller's <see cref="IProgress{T}"/> each time that bytes arrive and that a bundle is
    /// finished or has failed. The counts and the bytes never go back, also when a bundle has to begin again.
    /// </summary>
    public struct SchedulerProgress
    {
        public int Completed;
        public int Failed;
        public int Total;

        /// <summary>The bytes that have arrived, also of bundles that are still on their way.</summary>
        public long BytesProvisioned;

        /// <summary>The bytes of all bundles of the run, or 0 when the catalog does not know the size of each of them.</summary>
        public long TotalBytes;

        public double BytesPerSecond;

        /// <summary>For a loading bar, 0 to 1: by the bytes, or by the finished bundles when their sizes are not known.</summary>
        public float Fraction =>
            TotalBytes > 0 ? (float)((double)BytesProvisioned / TotalBytes) :
            Total > 0 ? (float)Completed / Total : 0f;
    }

    /// <summary>A bundle that a run could not provision.</summary>
    public readonly struct BundleFailure
    {
        public readonly CatalogBundle Bundle;

        /// <summary>The last one of all attempts. The reason of a <see cref="RetryCountExceededException"/> is in it.</summary>
        public readonly Exception Error;

        public BundleFailure(CatalogBundle bundle, Exception error)
        {
            Bundle = bundle;
            Error = error;
        }

        /// <summary>One line for a log.</summary>
        public override string ToString() =>
            Bundle.Name + ": " + Error.Message + (Error.InnerException == null ? "" : " " + Error.InnerException.Message);
    }

    /// <summary>Outcome of a scheduler run.</summary>
    public struct SchedulerResult
    {
        public int Succeeded;
        public int Failed;
        public long BytesProvisioned;    // as in the last SchedulerProgress
        public string[] Paths;           // provisioned path per input index (null where that bundle failed)
        public BundleFailure[] Failures; // the bundles that failed, in the order of the input; empty when none did
    }

    /// <summary>
    /// Provisions many bundles through a <see cref="BundleProvisioner"/> under a concurrency policy, layering the
    /// cross-bundle concerns the per-bundle provisioner does not own: a parallelism cap (which doubles as a memory
    /// guard, since only that many packed bundles hold bytes at once), a whole-bundle retry budget with exponential
    /// backoff on transient failures, aggregate progress + a download speed meter, and an up-front disk-capacity
    /// check. Stays on the thread of its caller: a transport may only work there (<c>UnityWebRequest</c> on Unity's main
    /// thread). Several downloads at once need no other thread, a download is waiting and not work. Progress is reported
    /// on that thread too. Pure C# (BCL only) — schedulable and testable without Unity.
    /// </summary>
    public sealed class DownloadScheduler
    {
        private readonly BundleProvisioner _provisioner;
        private readonly DownloadSchedulerOptions _options;
        private volatile bool _isSlow;

        public DownloadScheduler(BundleProvisioner provisioner, DownloadSchedulerOptions options = null)
        {
            _provisioner = provisioner ?? throw new ArgumentNullException(nameof(provisioner));
            _options = options ?? new DownloadSchedulerOptions();
        }

        /// <summary>
        /// From now on one bundle comes after the other, also in a run that has begun: the app is in use by now, and it needs the
        /// line and the processor itself. What is on its way comes to its end.
        /// </summary>
        public void SlowDown() => _isSlow = true;

        /// <summary>
        /// Brings the bundles into the cache. One that fails does not stop the others, the result names it with its error. When
        /// all that is missing does not fit on the device together, nothing is downloaded and each of them has failed: what
        /// comes to an end in the middle has filled the device for nothing. What earlier runs have left of them is deleted before
        /// the room is measured, and of a bundle that somebody else downloads just now only the rest is counted.
        /// </summary>
        /// <exception cref="OperationCanceledException">The run was cancelled. By then all of its downloads have stopped.</exception>
        /// <exception cref="NotEnoughDiskCapacityException">
        /// There is no room for <see cref="DownloadSchedulerOptions.EstimatedTotalBytes"/>.
        /// </exception>
        public async Task<SchedulerResult> ProvisionAsync(
            IReadOnlyList<CatalogBundle> bundles,
            IProgress<SchedulerProgress> progress = null,
            CancellationToken cancellationToken = default)
        {
            if (bundles == null) throw new ArgumentNullException(nameof(bundles));

            _provisioner.DeleteLeftovers(bundles); // before the room is measured, they take some of it
            Exception tooLarge = _provisioner.FindLackOfRoom(_options.EstimatedTotalBytes, "The content");
            if (tooLarge != null) throw tooLarge;
            Exception noRoom = _provisioner.FindLackOfRoom(SizeOfMissing(bundles), "The missing content");

            var run = new Run(bundles, progress, _options.SpeedMeter);
            int atOnce = _options.Concurrency == SchedulerConcurrency.Sequential ? 1 : Math.Max(1, _options.MaxConcurrency);
            var workers = new Task[Math.Min(atOnce, bundles.Count)];
            for (int i = 0; i < workers.Length; i++) workers[i] = WorkAsync(run, isFirst: i == 0, noRoom, cancellationToken);
            await Task.WhenAll(workers);

            cancellationToken.ThrowIfCancellationRequested();
            return run.GetResult();
        }

        private long SizeOfMissing(IReadOnlyList<CatalogBundle> bundles)
        {
            long bytes = 0;
            foreach (var bundle in bundles)
            {
                long written = _provisioner.LengthOfPiece(bundle); // the first question: a piece can become the bundle in between
                if (_provisioner.Places.IsMissing(bundle)) bytes += Math.Max(0, bundle.SizeBytes - written);
            }
            return bytes;
        }

        // Takes one bundle after the other until none is left. When it has to be slow, only the first one goes on.
        private async Task WorkAsync(Run run, bool isFirst, Exception noRoom, CancellationToken cancellationToken)
        {
            while ((isFirst || !_isSlow) && !cancellationToken.IsCancellationRequested && run.TryTakeNext(out Item item))
            {
                string path;
                try
                {
                    path = await RetryAsync(() => ProvisionOnceAsync(item, noRoom, cancellationToken), cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return; // the caller hears of it when the others have stopped too
                }
                catch (Exception e)
                {
                    run.HasFailed(item, e);
                    continue;
                }
                run.HasSucceeded(item, path);
            }
        }

        // A failure is one of three kinds, each retried under its own budget/backoff (or not at all).
        private enum FailureKind { Fatal, Transient, Integrity }

        /// <summary>
        /// Goes on until an attempt succeeds or the options allow no more of them. For the bundles, and for what has to come
        /// before them: a catalog needs the same patience with a bad line.
        /// </summary>
        internal async Task<T> RetryAsync<T>(Func<Task<T>> attempt, CancellationToken cancellationToken)
        {
            int transientBudget = Math.Max(1, _options.MaxItemRetries);
            int integrityBudget = Math.Max(1, _options.MaxIntegrityRetries);
            int transientUsed = 0, integrityUsed = 0;

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    return await attempt();
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception e)
                {
                    switch (Classify(e))
                    {
                        case FailureKind.Fatal:
                            throw; // disk full / non-retryable — burning attempts cannot help
                        case FailureKind.Integrity:
                            if (++integrityUsed >= integrityBudget) throw;
                            if (_options.IntegrityRetryBackoff > TimeSpan.Zero)
                                await Task.Delay(_options.IntegrityRetryBackoff, cancellationToken);
                            break;
                        default: // Transient
                            if (++transientUsed >= transientBudget) throw;
                            // exponential backoff: base, 2×, 4×, …
                            long ticks = _options.RetryBackoff.Ticks * (1L << Math.Min(transientUsed - 1, 30));
                            if (ticks > 0) await Task.Delay(new TimeSpan(ticks), cancellationToken);
                            break;
                    }
                }
            }
        }

        // Wraps one provision attempt in the stall watchdog: if no byte arrives within StallTimeout it is cancelled and
        // surfaced as a transient failure so the retry loop can try afresh.
        private async Task<string> ProvisionOnceAsync(Item item, Exception noRoom, CancellationToken cancellationToken)
        {
            Exception obstacle = _provisioner.Places.IsMissing(item.Bundle) ? noRoom ?? _options.FindObstacle() : null;
            if (obstacle != null) throw obstacle;
            if (_options.StallTimeout <= TimeSpan.Zero)
                return await _provisioner.EnsureBundleAsync(item.Bundle, item, cancellationToken);

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            item.RestartClock();
            Task<string> attempt = _provisioner.EnsureBundleAsync(item.Bundle, item, stop.Token);
            TimeSpan left = _options.StallTimeout;
            while (left > TimeSpan.Zero && !attempt.IsCompleted && !cancellationToken.IsCancellationRequested)
            {
                await Task.WhenAny(attempt, TimedDownload.DelayAsync(left, stop.Token));
                left = _options.StallTimeout - item.Silence;
            }

            bool hasStalled = !attempt.IsCompleted && !cancellationToken.IsCancellationRequested;
            stop.Cancel(); // the attempt, or only the timer when it has ended
            try
            {
                return await attempt; // it has to be over before the next one begins
            }
            catch (OperationCanceledException) when (hasStalled)
            {
                throw new NetworkException("Bundle '" + item.Bundle.Name + "' stalled (nothing arrived within " + _options.StallTimeout + ").");
            }
        }

        // Corrupt bytes (hash mismatch / decompress failure) are integrity failures; no room and no server is fatal;
        // everything else (timeout, reset, 5xx, stall) is transient. RetryCountExceededException is unwrapped to
        // its underlying cause so a provisioner that already gave up on a corrupt download is still classified right.
        private static FailureKind Classify(Exception e)
        {
            switch (Unwrap(e))
            {
                case HashMismatchException _:          return FailureKind.Integrity;
                case DecompressionFailedException _:   return FailureKind.Integrity;
                case ContentDeliveryException known when !known.Retryable: return FailureKind.Fatal;
                default:                               return FailureKind.Transient;
            }
        }

        private static Exception Unwrap(Exception e) =>
            e is RetryCountExceededException && e.InnerException != null ? e.InnerException : e;

        /// <summary>One bundle of a run. The transport tells it how many bytes have arrived.</summary>
        private sealed class Item : IProgress<long>
        {
            private readonly Run _run;
            private long _heardAt;

            public readonly CatalogBundle Bundle;
            public long Arrived; // the most that an attempt had
            public string Path;
            public bool HasFailed;
            public Exception Error;

            public Item(Run run, CatalogBundle bundle)
            {
                _run = run;
                Bundle = bundle;
            }

            /// <summary>For how long nothing has arrived.</summary>
            public TimeSpan Silence => _run.Elapsed - new TimeSpan(Volatile.Read(ref _heardAt));

            public void RestartClock() => Volatile.Write(ref _heardAt, _run.Elapsed.Ticks);

            public void Report(long bytes)
            {
                RestartClock();
                _run.HasArrived(this, bytes);
            }
        }

        /// <summary>
        /// What has become of the bundles so far. A caller without a synchronization context gets its downloads back on several
        /// threads, so each change is made and told inside of a lock: otherwise higher numbers could be told before lower ones.
        /// </summary>
        private sealed class Run
        {
            private static readonly IProgress<SchedulerProgress> s_nobody = new Progress<SchedulerProgress>(); // for those who do not want to know

            private readonly Item[] _items;
            private readonly IProgress<SchedulerProgress> _progress;
            private readonly DownloadSpeedMeter _speedMeter;
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            private SchedulerProgress _state;
            private int _taken;

            public Run(IReadOnlyList<CatalogBundle> bundles, IProgress<SchedulerProgress> progress, DownloadSpeedMeter speedMeter)
            {
                _progress = progress ?? s_nobody;
                _speedMeter = speedMeter ?? new DownloadSpeedMeter(0); // nobody listens to this one
                _items = new Item[bundles.Count];
                bool areSizesKnown = true;
                long bytes = 0;
                for (int i = 0; i < _items.Length; i++)
                {
                    _items[i] = new Item(this, bundles[i]);
                    areSizesKnown &= bundles[i].SizeBytes > 0;
                    bytes += bundles[i].SizeBytes;
                }
                _state.Total = _items.Length;
                _state.TotalBytes = areSizesKnown ? bytes : 0;
            }

            public TimeSpan Elapsed => _clock.Elapsed;

            public bool TryTakeNext(out Item item)
            {
                lock (_items)
                {
                    item = _taken < _items.Length ? _items[_taken++] : null;
                    return item != null;
                }
            }

            public void HasArrived(Item item, long bytes)
            {
                lock (_items)
                {
                    if (item.Bundle.SizeBytes > 0) bytes = Math.Min(bytes, item.Bundle.SizeBytes); // wrong bytes can be more
                    if (bytes <= item.Arrived) return; // a new attempt begins with none
                    Count(item, bytes);
                    Tell(isEndOfOne: false);
                }
            }

            public void HasSucceeded(Item item, string path)
            {
                lock (_items)
                {
                    // Nothing was heard of its bytes when it was there already.
                    if (item.Bundle.SizeBytes > 0) Count(item, item.Bundle.SizeBytes);
                    item.Path = path;
                    _state.Completed++;
                    Tell(isEndOfOne: true);
                }
            }

            public void HasFailed(Item item, Exception error)
            {
                lock (_items)
                {
                    item.HasFailed = true;
                    item.Error = error;
                    _state.Failed++;
                    Tell(isEndOfOne: true);
                }
            }

            public SchedulerResult GetResult()
            {
                var paths = new string[_items.Length];
                var failures = new List<BundleFailure>();
                for (int i = 0; i < _items.Length; i++)
                {
                    paths[i] = _items[i].Path;
                    if (_items[i].HasFailed) failures.Add(new BundleFailure(_items[i].Bundle, _items[i].Error));
                }
                return new SchedulerResult
                {
                    Succeeded = _state.Completed,
                    Failed = _state.Failed,
                    BytesProvisioned = _state.BytesProvisioned,
                    Paths = paths,
                    Failures = failures.ToArray(),
                };
            }

            private void Count(Item item, long bytes)
            {
                _state.BytesProvisioned += bytes - item.Arrived;
                item.Arrived = bytes;
            }

            private void Tell(bool isEndOfOne)
            {
                double seconds = _clock.Elapsed.TotalSeconds;
                _state.BytesPerSecond = seconds > 0 ? _state.BytesProvisioned / seconds : 0;

                // Classify the connection off the same aggregate rate (Good/Bad transitions raise events on the meter). Not
                // with every byte: the first ones come after a wait for the server, a good connection would begin as a bad one.
                if (isEndOfOne) _speedMeter.Sample(_state.BytesPerSecond);
                _progress.Report(_state);
            }
        }
    }
}
