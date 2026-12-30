using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Unity.Profiling;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery
{
    /// <summary>
    /// Primary <see cref="IAssetSource"/>: resolves an address through the <see cref="Catalog"/>,
    /// provisions the owning bundle and its dependency closure (what the app has inside is opened there, the rest goes
    /// download → hash-verify → disk-cache via <see cref="BundleProvisioner"/>), loads the bundles ref-counted, and pulls
    /// the asset out by its in-bundle name. An address unknown to the catalog returns null so a lower-priority source (e.g.
    /// <see cref="ResourcesAssetSource"/>) can still serve it. A bundle present but missing the asset is
    /// treated as a miss — the closure is released and not pinned. When no other source has the asset,
    /// <see cref="AssetManager.LoadFailed"/> and the log say what the bundle lacks. Main-thread only.
    /// </summary>
    public sealed class RemoteBundleAssetSource : IClosableAssetSource, IExplainingAssetSource, IBundleMemorySource
    {
        // Spans this source's resolve→closure→bundle-asset-load; the registry's provision/load markers nest beneath.
        private static readonly ProfilerMarker s_loadMarker = new(ProfilerCategory.Loading, "ContentDelivery.LoadAsset");

        private readonly Catalog _catalog;
        private readonly LoadedBundleRegistry _registry;
        private readonly BundleProvisioner _provisioner;
        private readonly ClosableWork _work = new ClosableWork(nameof(RemoteBundleAssetSource)); // loads and preloads
        // What each load of an address holds open. An address can be loaded several times, and each Release frees one of them.
        private readonly Dictionary<string, Stack<LoadedBundleRegistry.OpenClosure>> _held =
            new Dictionary<string, Stack<LoadedBundleRegistry.OpenClosure>>();
        // Scene-bundle closures held resident by ticket id (a scene keeps its bundle loaded while the scene lives).
        private readonly Dictionary<int, LoadedBundleRegistry.OpenClosure> _heldScenes =
            new Dictionary<int, LoadedBundleRegistry.OpenClosure>();
        private int _nextSceneTicket;

        /// <param name="catalog">The catalog to open, of the app or of the server.</param>
        /// <param name="places">Where its bundles are: inside of the app or among the downloads.</param>
        /// <param name="baseUrl">The folder of the bundles on the server; empty = there is no server.</param>
        /// <param name="hasher">Content hasher; null = xxHash3. MUST match the hasher the catalog was built with.</param>
        /// <param name="diskSpace">Says how much room there is for downloads; null = the device is asked.</param>
        /// <param name="findObstacle">
        /// Says why nothing may be downloaded just now, see <see cref="BundleProvisioner"/>; null = nothing is ever in the way.
        /// </param>
        public RemoteBundleAssetSource(
            Catalog catalog, IDownloadTransport transport, BundlePlaces places, string baseUrl,
            IContentHasher hasher = null, IDiskSpace diskSpace = null, System.Func<System.Exception> findObstacle = null)
        {
            _catalog = catalog;
            _provisioner = new BundleProvisioner(
                transport, places, baseUrl,
                hasher: hasher ?? new XxHash3ContentHasher(), diskSpace: diskSpace ?? new DeviceDiskSpace(), findObstacle: findObstacle);
            _registry = new LoadedBundleRegistry(_provisioner, _work.Closing);
        }

        public UniTask<T> LoadAsync<T>(AssetAddress address) where T : Object =>
            ((IExplainingAssetSource)this).LoadAsync<T>(address, _ => { });

        async UniTask<T> IExplainingAssetSource.LoadAsync<T>(AssetAddress address, System.Action<System.Exception> missed)
        {
            if (!address.IsValid) return null;
            if (!_catalog.TryResolveAsset(address.Value, out var entry)) return null;

            using var _ = s_loadMarker.Auto();
            using var work = _work.Begin();

            var open = await _registry.AcquireClosureAsync(_catalog.GetBundleClosure(entry.Bundle));
            T asset = null;
            try
            {
                asset = await LoadFromBundle<T>(open.Primary, entry.AssetName);
                if (asset == null) missed(WhyMissed<T>(open.Primary, entry));
            }
            finally
            {
                // Missing inside the bundle, or an error: don't keep the closure resident for a load that yielded
                // nothing. A miss stays retryable.
                if (asset == null) _registry.ReleaseClosure(open);
            }
            if (asset != null) Hold(address, open);
            return asset;
        }

        private void Hold(AssetAddress address, LoadedBundleRegistry.OpenClosure open)
        {
            if (!_held.TryGetValue(address.Value, out var loads))
            {
                loads = new Stack<LoadedBundleRegistry.OpenClosure>();
                _held.Add(address.Value, loads);
            }
            loads.Push(open);
        }

        /// <summary>A bundle could not be opened, and not the content was to blame but its file on this device.</summary>
        internal bool HasFoundDamage => _registry.HasFoundDamage;

        /// <summary>Reports the bundles this source currently holds resident (for the memory report).</summary>
        public IReadOnlyList<BundleMemoryRow> SnapshotBundleRows() => _registry.SnapshotMemoryRows();

        /// <summary>
        /// Loads the named asset from a bundle, resolving a sub-asset selector. An in-bundle name of the form
        /// <c>main[sub]</c> pulls <c>sub</c> out of the composite asset <c>main</c> (sprite-in-atlas, mesh-in-fbx)
        /// via <see cref="AssetBundle.LoadAssetWithSubAssetsAsync"/>; a plain name is a direct load.
        /// </summary>
        private static async UniTask<T> LoadFromBundle<T>(AssetBundle bundle, string assetName) where T : Object
        {
            AssertNoComponent<T>(assetName);
            if (TrySplitSubAsset(assetName, out string mainName, out string subName))
            {
                var subRequest = bundle.LoadAssetWithSubAssetsAsync<T>(mainName);
                await subRequest.ToUniTask();
                foreach (var obj in subRequest.allAssets)
                    if (obj is T typed && obj.name == subName) return typed;
                return null;
            }

            var request = bundle.LoadAssetAsync<T>(assetName);
            await request.ToUniTask();
            return request.asset as T;
        }

        // The catalog says that it is in this bundle. So the two do not fit together, or somebody asks for the wrong type.
        private static System.Exception WhyMissed<T>(AssetBundle bundle, CatalogAsset entry) where T : Object
        {
            bool isPart = TrySplitSubAsset(entry.AssetName, out string main, out string _);
            string found = !bundle.Contains(main) ? $"there is no '{main}' in it"
                : isPart ? $"'{main}' is there, but not this part of it" : "it is there, but of another type";
            return new ContentDeliveryException($"The bundle '{entry.Bundle}' came, but has no '{entry.AssetName}' as {typeof(T).Name}: {found}.");
        }

        // A bundle knows an asset by its main type. Asked for a component of a prefab (Transform, Animator, …) it returns
        // null without a word, and the null shows up somewhere else. The open project does find components, so without this
        // check the mistake is only seen in a build. Every source that serves the content of a bundle calls it.
        internal static void AssertNoComponent<T>(string assetName) where T : Object =>
            Debug.Assert(!typeof(Component).IsAssignableFrom(typeof(T)),
                $"[ContentDelivery] '{assetName}' is asked for as {typeof(T).Name}. A bundle does not find components: load the GameObject and take the component from the instance.");

        // "main[sub]" → ("main","sub"); anything else → false. A trailing ']' with a non-empty selector is required.
        internal static bool TrySplitSubAsset(string assetName, out string main, out string sub)
        {
            main = assetName; sub = null;
            if (string.IsNullOrEmpty(assetName) || assetName[assetName.Length - 1] != ']') return false;
            int open = assetName.IndexOf('[');
            if (open <= 0) return false;
            main = assetName.Substring(0, open);
            sub = assetName.Substring(open + 1, assetName.Length - open - 2);
            return sub.Length > 0;
        }

        /// <summary>
        /// Provisions (download → verify → disk-cache, without loading into memory) every bundle backing an asset
        /// whose phase is at or below <paramref name="maxPhaseInclusive"/>, dependencies included, concurrently
        /// through the <see cref="DownloadScheduler"/> (parallel fetch + retry) and reporting byte-level aggregate
        /// progress. This is the phased-delivery primitive: <c>PreloadAsync((int)AssetPhase.Essential, ...)</c> brings
        /// boot content onto disk before the rest, so a later <see cref="LoadAsync{T}"/> is a cache hit with no
        /// network wait. Only missing bundles are fetched (deduplicated), and what the app has inside is not missing.
        /// </summary>
        /// <returns>
        /// How it ended. A bundle that failed is no exception, because the others are there and can be used: it is in
        /// <see cref="SchedulerResult.Failures"/> with its reason, and in the log like one that a load needs. Without any
        /// missing bundle all numbers are 0.
        /// </returns>
        public async UniTask<SchedulerResult> PreloadAsync(
            int maxPhaseInclusive, System.IProgress<SchedulerProgress> progress, CancellationToken cancellationToken = default)
        {
            using var work = _work.Begin();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _work.Closing);
            var result = await new DownloadScheduler(_provisioner)
                .ProvisionAsync(BuildPreloadQueue(maxPhaseInclusive), progress, stop.Token).AsUniTask();
            foreach (var failure in result.Failures) _registry.OnMissing(failure.Bundle, failure.Error);
            return result;
        }

        /// <summary>Convenience overload taking the <see cref="AssetPhase"/> band directly.</summary>
        public UniTask<SchedulerResult> PreloadAsync(
            AssetPhase maxPhaseInclusive, System.IProgress<SchedulerProgress> progress, CancellationToken cancellationToken = default) =>
            PreloadAsync((int)maxPhaseInclusive, progress, cancellationToken);

        /// <summary>No-progress prewarm: same concurrent+retry fetch as the byte-progress overload, without reporting.</summary>
        public UniTask<SchedulerResult> PreloadAsync(int maxPhaseInclusive) => PreloadAsync(maxPhaseInclusive, progress: null, default);

        /// <summary>Convenience overload taking the <see cref="AssetPhase"/> band directly.</summary>
        public UniTask<SchedulerResult> PreloadAsync(AssetPhase maxPhaseInclusive) => PreloadAsync((int)maxPhaseInclusive);

        // The deduplicated download queue for a phase band: for every asset up to the band, each missing bundle in its
        // closure, deduped by bundle name (mirrors CatalogContentDownloader's BuildDownloadQueue/TryEnqueue
        // semantics — missing + first-seen).
        private List<CatalogBundle> BuildPreloadQueue(int maxPhaseInclusive)
        {
            var queue = new List<CatalogBundle>();
            var enqueued = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (var asset in _catalog.AssetsUpToPhase(maxPhaseInclusive))
            {
                var closure = _catalog.GetBundleClosure(asset.Bundle);
                for (int i = 0; i < closure.Count; i++)
                {
                    var bundle = closure[i];
                    if (!_provisioner.Places.IsMissing(bundle)) continue;
                    if (!enqueued.Add(bundle.Name)) continue;
                    queue.Add(bundle);
                }
            }
            return queue;
        }

        /// <summary>
        /// Like <see cref="PreloadAsync(int)"/>, but provisions one phase at a time IN ASCENDING ORDER, gating each
        /// phase on the previous completing: every Essential bundle is on disk before any Early bundle starts, Early
        /// before Standard, and so on up to <paramref name="maxPhaseInclusive"/>. A bundle shared across phases is
        /// provisioned once, in the earliest phase that needs it. Use when later, less-critical content must not
        /// compete for bandwidth/IO until the earlier content has landed. (A game layers its own content-specific
        /// prerequisites on top of this via labels + <see cref="PreloadAsync(int)"/>; this primitive is ordering only.)
        /// </summary>
        public async UniTask PreloadPhasesSequentialAsync(int maxPhaseInclusive)
        {
            using var work = _work.Begin();
            var seen = new HashSet<string>(System.StringComparer.Ordinal);
            foreach (var phase in _catalog.PhasesUpTo(maxPhaseInclusive))
            {
                // Awaited inside this loop, so the whole phase lands before the next phase iteration begins.
                foreach (var asset in _catalog.AssetsInPhase(phase))
                {
                    var closure = _catalog.GetBundleClosure(asset.Bundle);
                    for (int i = 0; i < closure.Count; i++)
                        if (seen.Add(closure[i].Hash))
                            await _provisioner.EnsureBundleAsync(closure[i], _work.Closing).AsUniTask();
                }
            }
        }

        /// <summary>Convenience overload taking the <see cref="AssetPhase"/> band directly.</summary>
        public UniTask PreloadPhasesSequentialAsync(AssetPhase maxPhaseInclusive) =>
            PreloadPhasesSequentialAsync((int)maxPhaseInclusive);

        /// <summary>
        /// Gives back what one <see cref="LoadAsync{T}"/> of the address took. An address that was loaded twice stays until it
        /// is released twice; one release too many changes nothing.
        /// </summary>
        public void Release(AssetAddress address)
        {
            if (!address.IsValid || !_held.TryGetValue(address.Value, out var loads)) return;
            _registry.ReleaseClosure(loads.Pop());
            if (loads.Count == 0) _held.Remove(address.Value);
        }

        /// <summary>
        /// Provisions + loads the bundle (and its dependency closure) that packs the scene at
        /// <paramref name="sceneAddress"/> and returns a ticket carrying the in-bundle <c>scenePath</c> the engine
        /// scene loader needs, plus a token to release the bundle with. A scene is NOT a loadable
        /// <see cref="Object"/> — its bundle must be resident for the engine's own scene load to find it — so this
        /// keeps the closure resident until <see cref="ReleaseSceneBundle"/>. Use <see cref="ContentSceneLoader"/>
        /// to load + unload the scene together with its bundle. Returns an invalid ticket if the address is unknown.
        /// </summary>
        public async UniTask<SceneBundleTicket> AcquireSceneBundleAsync(AssetAddress sceneAddress)
        {
            if (!sceneAddress.IsValid || !_catalog.TryResolveAsset(sceneAddress.Value, out var entry))
                return SceneBundleTicket.Invalid;

            using var work = _work.Begin();
            var open = await _registry.AcquireClosureAsync(_catalog.GetBundleClosure(entry.Bundle));

            string scenePath = ResolveScenePath(open.Primary, entry.AssetName, sceneAddress);
            if (string.IsNullOrEmpty(scenePath))
            {
                _registry.ReleaseClosure(open); // no scene in the bundle — don't pin it
                return SceneBundleTicket.Invalid;
            }

            int token = ++_nextSceneTicket;
            _heldScenes[token] = open;
            return new SceneBundleTicket(token, scenePath);
        }

        /// <summary>Releases the bundle a <see cref="AcquireSceneBundleAsync"/> ticket holds resident. Idempotent.</summary>
        public void ReleaseSceneBundle(SceneBundleTicket ticket)
        {
            if (!ticket.IsValid || !_heldScenes.TryGetValue(ticket.Token, out var open)) return;
            _heldScenes.Remove(ticket.Token);
            _registry.ReleaseClosure(open);
        }

        /// <summary>
        /// A scene keeps its bundles: Unity reads from them as long as it loads, and nobody can take a scene over into other
        /// content. So it has to be unloaded first.
        /// </summary>
        public string ReasonToStayOpen
        {
            get
            {
                foreach (var open in _heldScenes.Values)
                    return $"A scene out of the bundle '{open.Bundles[open.Bundles.Count - 1].Name}' is still in use. Unload it first " +
                        "(LoadedContentScene.UnloadAsync, or ReleaseBundleOnly when the scene is gone already).";
                return null;
            }
        }

        public bool IsClosed => _work.IsClosed;

        /// <summary>
        /// Closes the source for good and gives back all its bundles. Downloads are cancelled: who waits for them, or for a
        /// preload, gets an <see cref="System.OperationCanceledException"/>. A bundle that is just being opened and an asset that
        /// is just being taken out of one are waited for. The source that the <see cref="AssetManager"/> asks is closed by
        /// <see cref="AssetManager.ReplaceSourceAsync"/>.
        /// <para>
        /// The assets that somebody holds go on living, with what Unity has read of them. What it reads only when it is needed is
        /// lost with the file: a sound that is streamed stops after a few seconds, and one without "Preload Audio Data" that
        /// nobody has played yet stays silent.
        /// </para>
        /// </summary>
        public async UniTask CloseAsync()
        {
            if (ReasonToStayOpen is string reason) throw new System.InvalidOperationException(reason);
            await _work.CloseAsync();
            foreach (var loads in _held.Values)
                foreach (var open in loads) _registry.ReleaseClosure(open);
            _held.Clear();
        }

        // A scene bundle exposes its scenes as asset paths. Prefer the one whose scene name matches the catalog's
        // in-bundle asset name; otherwise take the only/first path (warning when the bundle packs several).
        private static string ResolveScenePath(AssetBundle bundle, string assetName, AssetAddress address)
        {
            string[] paths = bundle.GetAllScenePaths();
            if (paths == null || paths.Length == 0) return null;

            if (!string.IsNullOrEmpty(assetName))
                for (int i = 0; i < paths.Length; i++)
                    if (string.Equals(System.IO.Path.GetFileNameWithoutExtension(paths[i]), assetName, System.StringComparison.Ordinal))
                        return paths[i];

            if (paths.Length > 1)
                Debug.LogWarning($"[ContentDelivery] Scene bundle for '{address}' packs {paths.Length} scenes; using '{paths[0]}'.");
            return paths[0];
        }
    }
}
