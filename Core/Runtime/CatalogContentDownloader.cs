using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace PFound.ContentDelivery.Core
{
    /// <summary>Outcome of a <see cref="CatalogContentDownloader"/> run.</summary>
    public readonly struct CatalogContentResult
    {
        /// <summary>Bundles the run decided to fetch (the missing ones); 0 means the queue was empty.</summary>
        public readonly int Requested;
        public readonly int Succeeded;
        public readonly int Failed;
        public readonly long BytesProvisioned;
        /// <summary>True when nothing needed downloading (everything already resident) — the fast exit.</summary>
        public readonly bool Skipped;
        /// <summary>The bundles that failed, each with its last error; empty when none did.</summary>
        public readonly BundleFailure[] Failures;

        public CatalogContentResult(
            int requested, int succeeded, int failed, long bytes, bool skipped, BundleFailure[] failures = null)
        {
            Requested = requested;
            Succeeded = succeeded;
            Failed = failed;
            BytesProvisioned = bytes;
            Skipped = skipped;
            Failures = failures ?? Array.Empty<BundleFailure>();
        }
    }

    /// <summary>
    /// Bulk, conditional content provisioning for a whole catalog: works out which bundles are actually missing,
    /// batches them pack-by-pack (then the standalone remainder), and provisions the deduplicated set concurrently
    /// with retry, decompression and per-bundle hash validation via the existing <see cref="DownloadScheduler"/> +
    /// <see cref="BundleProvisioner"/>. An empty queue short-circuits (<see cref="CatalogContentResult.Skipped"/>).
    ///
    /// <para>Pack model: PFound stores every bundle as its own content-addressed object (the hash IS the file name),
    /// so a "pack" is purely a logical grouping, not a packed blob. "Download the whole pack once" therefore means
    /// enqueue every not-yet-present bundle in the pack's closure as a single batch; each bundle is still fetched and
    /// hash-validated on its own, so packed and standalone bundles are indistinguishable to the loader.</para>
    ///
    /// Pure Core (BCL + the engine-free provisioner/scheduler) — schedulable and testable without Unity.
    /// </summary>
    public sealed class CatalogContentDownloader
    {
        private readonly BundleProvisioner _provisioner;
        private readonly DownloadSchedulerOptions _schedulerOptions;

        /// <param name="transport">HTTP fetch boundary.</param>
        /// <param name="places">Where the bundles are, and where the downloads go.</param>
        /// <param name="remoteConfig">Origin/platform/catalog coordinates; supplies the bundle download URL.</param>
        /// <param name="hasher">Content hasher; MUST match the one the catalog was built with.</param>
        /// <param name="schedulerOptions">Concurrency/retry tuning; null = the scheduler defaults.</param>
        /// <param name="diskSpace">Says how much room there is; null = .NET is asked, which has no answer on a tablet.</param>
        public CatalogContentDownloader(
            IDownloadTransport transport, BundlePlaces places, RemoteContentConfig remoteConfig,
            IContentHasher hasher, DownloadSchedulerOptions schedulerOptions = null, IDiskSpace diskSpace = null)
        {
            if (transport == null) throw new ArgumentNullException(nameof(transport));
            if (hasher == null) throw new ArgumentNullException(nameof(hasher));
            _provisioner = new BundleProvisioner(
                transport, places, remoteConfig.ResolveContentUrl(), hasher: hasher, diskSpace: diskSpace);
            _schedulerOptions = schedulerOptions;
        }

        /// <summary>For an app without content inside: every bundle is a download and goes into <paramref name="cacheDirectory"/>.</summary>
        public CatalogContentDownloader(
            IDownloadTransport transport, string cacheDirectory, RemoteContentConfig remoteConfig,
            IContentHasher hasher, DownloadSchedulerOptions schedulerOptions = null, IDiskSpace diskSpace = null)
            : this(transport, new BundlePlaces(cacheDirectory), remoteConfig, hasher, schedulerOptions, diskSpace) { }

        /// <summary>
        /// Provisions every bundle of the catalog that is missing (<see cref="BundlePlaces"/>), in pack-grouped then
        /// standalone order, deduplicated. <paramref name="progress"/> is pushed the aggregate of the run as bytes arrive.
        /// </summary>
        public async Task<CatalogContentResult> DownloadCatalogContentAsync(
            Catalog catalog,
            IProgress<SchedulerProgress> progress = null,
            CancellationToken cancellationToken = default)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));

            var queue = BuildDownloadQueue(catalog);
            if (queue.Count == 0)
                return new CatalogContentResult(0, 0, 0, 0, skipped: true);

            var scheduler = new DownloadScheduler(_provisioner, _schedulerOptions);
            SchedulerResult run = await scheduler.ProvisionAsync(queue, progress, cancellationToken);

            return new CatalogContentResult(
                queue.Count, run.Succeeded, run.Failed, run.BytesProvisioned, skipped: false, run.Failures);
        }

        /// <summary>
        /// The deduplicated, pack-grouped list of bundles to fetch: for each pack whose closure has any missing
        /// member, all of that closure's missing bundles; then the missing bundles owned by no pack. What the app has
        /// inside and what is already downloaded is excluded. Pure — the network-free half.
        /// </summary>
        public List<CatalogBundle> BuildDownloadQueue(Catalog catalog)
        {
            if (catalog == null) throw new ArgumentNullException(nameof(catalog));

            var queue = new List<CatalogBundle>();
            var enqueued = new HashSet<string>(StringComparer.Ordinal);
            var inSomePack = new HashSet<string>(StringComparer.Ordinal);

            // Pack-grouped: a pack with any missing bundle contributes its whole missing closure as one batch.
            foreach (var pack in catalog.AllPacks)
            {
                var closure = catalog.GetPackClosure(pack.Name);
                for (int i = 0; i < closure.Count; i++) inSomePack.Add(closure[i].Name);

                bool anyMissing = false;
                for (int i = 0; i < closure.Count; i++)
                    if (_provisioner.Places.IsMissing(closure[i])) { anyMissing = true; break; }
                if (!anyMissing) continue;

                for (int i = 0; i < closure.Count; i++)
                    TryEnqueue(closure[i], queue, enqueued);
            }

            // Standalone: bundles owned by no pack, plus dependency closure, fetched when missing.
            foreach (var bundle in catalog.AllBundles)
            {
                if (inSomePack.Contains(bundle.Name)) continue;
                if (!_provisioner.Places.IsMissing(bundle)) continue;
                var closure = catalog.GetBundleClosure(bundle.Name);
                for (int i = 0; i < closure.Count; i++)
                    TryEnqueue(closure[i], queue, enqueued);
            }

            return queue;
        }

        private void TryEnqueue(CatalogBundle bundle, List<CatalogBundle> queue, HashSet<string> enqueued)
        {
            if (!_provisioner.Places.IsMissing(bundle)) return;
            if (!enqueued.Add(bundle.Name)) return;
            queue.Add(bundle);
        }
    }
}
