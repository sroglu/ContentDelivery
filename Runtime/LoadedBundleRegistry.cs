using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Unity.Profiling;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// The bundles that are open in memory, by content hash. A bundle (and each of its transitive dependencies) is opened
    /// once, however many ask for it at the same time, and unloaded only when the last load that stands on it is released.
    /// The <see cref="BundleProvisioner"/> guarantees a hash-verified local file before we ever touch
    /// <c>LoadFromFileAsync</c>. Main-thread only.
    /// </summary>
    internal sealed class LoadedBundleRegistry
    {
        /// <summary>
        /// The error of a bundle that did not come has the name of the bundle under this key (<see cref="System.Exception.Data"/>),
        /// so that the assets that need it do not have to tell its whole story again: that is in the log.
        /// </summary>
        public const string MissingBundle = "ContentDelivery.MissingBundle";

        private sealed class OpenBundle
        {
            public readonly AssetBundle Bundle;
            public readonly string Name;
            public readonly long SizeOnDisk;

            public OpenBundle(AssetBundle bundle, string name, long sizeOnDisk)
            {
                Bundle = bundle;
                Name = name;
                SizeOnDisk = sizeOnDisk;
            }
        }

        /// <summary>The bundles that one load stands on. They stay open until it is released.</summary>
        public sealed class OpenClosure
        {
            /// <summary>Dependencies first.</summary>
            public readonly IReadOnlyList<CatalogBundle> Bundles;
            /// <summary>The last one of them, which owns the requested asset.</summary>
            public AssetBundle Primary;

            public OpenClosure(IReadOnlyList<CatalogBundle> bundles) { Bundles = bundles; }
        }

        // Provision wraps the engine-free Core download→verify→decompress (where Unity.Profiling can't reach);
        // the load marker wraps the actual AssetBundle.LoadFromFileAsync.
        private static readonly ProfilerMarker s_provisionMarker = new(ProfilerCategory.Loading, "ContentDelivery.Provision");
        private static readonly ProfilerMarker s_loadFileMarker = new(ProfilerCategory.Loading, "ContentDelivery.LoadBundleFile");

        private readonly BundleProvisioner _provisioner;
        private readonly CancellationToken _closing;
        // An open bundle belongs to Unity, and anybody can unload it: AssetBundle.UnloadAllAssetBundles does. So it can be gone
        // before its last reference is.
        private readonly SharedLoads<string, OpenClosure, OpenBundle> _bundles;
        private readonly FailureLog<string> _failures = new FailureLog<string>();
        // By hash: the bundles that Unity does not open although their bytes are right, the error for that, and what was open.
        private readonly Dictionary<string, (string Error, List<AssetBundle> Open)> _refused = new Dictionary<string, (string, List<AssetBundle>)>();

        /// <summary>
        /// A bundle could not be opened because of its file on this device: it was damaged, gone, or could not be read just then.
        /// The next request sets that right, so later nobody can see it any more.
        /// </summary>
        public bool HasFoundDamage { get; private set; }

        /// <param name="closing">From then on no bundle is opened any more, and what is opened just then is given back.</param>
        /// <param name="closed">Is told after each bundle that was closed.</param>
        public LoadedBundleRegistry(BundleProvisioner provisioner, CancellationToken closing, System.Action closed)
        {
            _bundles = new SharedLoads<string, OpenClosure, OpenBundle>((hash, open) =>
            {
                if (open.Bundle != null) open.Bundle.Unload(false);
                closed();
            });
            _provisioner = provisioner;
            _closing = closing;
        }

        /// <summary>
        /// Ensures every bundle in <paramref name="closure"/> (dependencies first) is provisioned and open. When one of them
        /// fails, nothing stays open for this load, and the error says which one.
        /// </summary>
        public async UniTask<OpenClosure> AcquireClosureAsync(IReadOnlyList<CatalogBundle> closure)
        {
            var open = new OpenClosure(closure);
            try
            {
                foreach (var bundle in closure)
                {
                    ThrowWhenRefused(bundle);
                    open.Primary = (await _bundles.Take(
                        bundle.Hash, open, () => OpenAsync(bundle), reason => OnMissing(bundle, reason)).GetAsync()).Bundle;
                    _closing.ThrowIfCancellationRequested(); // this one was on its way when the closing began, and is the last one
                }
                return open;
            }
            catch
            {
                ReleaseClosure(open); // those before the one that failed
                throw;
            }
        }

        /// <summary>Whether it is open or just being opened.</summary>
        public bool IsOpen(CatalogBundle bundle) => _bundles.CountOf(bundle.Hash) > 0;

        /// <summary>Gives back what <see cref="AcquireClosureAsync"/> took; a bundle that nobody needs any more is unloaded.</summary>
        public void ReleaseClosure(OpenClosure open)
        {
            foreach (var bundle in open.Bundles) _bundles.GiveBack(bundle.Hash, open);
        }

        // Another try would most likely end in the same way. It costs an error that Unity writes itself, and a look at the whole
        // file. So it has to wait until there is a word for it in the log again. But Unity also says no when a bundle with the
        // same name is open, and that can only be over when one of those that were open is closed. Then it is tried at once.
        private void ThrowWhenRefused(CatalogBundle bundle)
        {
            if (!_refused.TryGetValue(bundle.Hash, out var refusal) || refusal.Open.Exists(other => other == null)) return;
            if (!_failures.IsSilent(bundle.Hash)) return;
            throw new ContentDeliveryException(refusal.Error) { Data = { [MissingBundle] = bundle.Name } };
        }

        private async Task<OpenBundle> OpenAsync(CatalogBundle bundle)
        {
            _refused.Remove(bundle.Hash); // it is tried again, and can end in another way
            string path;
            using (s_provisionMarker.Auto())
                path = await _provisioner.EnsureBundleAsync(bundle, _closing);

            // On-disk size of the loadable file we are about to load (the cheap, always-available size figure).
            if (!_provisioner.Places.TryGetSizeInTheApp(bundle, out long sizeOnDisk)) sizeOnDisk = new FileInfo(path).Length;

            AssetBundle opened;
            using (s_loadFileMarker.Auto())
            {
                var request = AssetBundle.LoadFromFileAsync(path);
                await request.ToUniTask();
                opened = request.assetBundle;
            }
            if (opened != null)
            {
                _failures.Forget(bundle.Hash);
                return new OpenBundle(opened, bundle.Name, sizeOnDisk);
            }

            // Unity gives no exception, only a null, which would show up somewhere else.
            var open = new List<AssetBundle>(AssetBundle.GetAllLoadedAssetBundles()); // one can be closed during the look at the file
            var (retryable, why) = await _provisioner.DeleteDamagedAsync(bundle);
            HasFoundDamage |= retryable;
            string error = $"Unity cannot open the bundle '{bundle.Name}' at '{path}'. {why}";
            if (!retryable) _refused.Add(bundle.Hash, (error, open));
            throw new ContentDeliveryException(error, retryable);
        }

        /// <summary>
        /// Here every bundle ends that did not come, once for all who need it, also one that a preload has wanted. So its story
        /// is told once, whoever asks for it.
        /// </summary>
        public void OnMissing(CatalogBundle bundle, System.Exception reason)
        {
            reason.Data[MissingBundle] = bundle.Name;
            if (_closing.IsCancellationRequested) return; // nobody needs it any more, so it is no news
            _failures.Tell(bundle.Hash, () =>
            {
                _provisioner.Places.Find(bundle, out string path);
                return $"The bundle '{bundle.Name}' did not come. Its place on this device is '{path}'. {reason}";
            });
        }

        /// <summary>Snapshots every resident bundle into detached <see cref="BundleMemoryRow"/>s for the report.</summary>
        public IReadOnlyList<BundleMemoryRow> SnapshotMemoryRows()
        {
            var rows = new List<BundleMemoryRow>();
            foreach (var pair in _bundles.Loaded)
                rows.Add(new BundleMemoryRow(pair.Value.Name, pair.Key, _bundles.CountOf(pair.Key), pair.Value.SizeOnDisk));
            return rows;
        }
    }
}
