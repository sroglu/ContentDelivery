using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Unity.Profiling;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery
{
    /// <summary>What a source gave for an address. The source has to hear when nobody needs it any more.</summary>
    internal sealed class LoadedAsset
    {
        public readonly Object Asset;
        public readonly IAssetSource Source;

        public LoadedAsset(Object asset, IAssetSource source)
        {
            Asset = asset;
            Source = source;
        }
    }

    /// <summary>
    /// Process-wide asset resolution: an ordered source chain (the runtime catalog) plus ref-counted
    /// caching by address. This is the one place that decides which source is asked first, by the
    /// <see cref="AssetSourcePlace"/> of each. All requests for one address share one load, also those that come while it
    /// runs. Instantiated copies hold a reference on their source asset until destroyed, so
    /// the backing bundle stays resident exactly as long as something it produced is alive. Main-thread only.
    /// </summary>
    public static class AssetManager
    {
        private static readonly RankedList<IAssetSource> s_sources = new RankedList<IAssetSource>
        {
            { new ResourcesAssetSource(), (int)AssetSourcePlace.Fallback },
        };
        private static SharedLoads<AssetAddress, AssetOwner, LoadedAsset> s_assets = NothingLoaded();
        // The type that a running load asks for.
        private static readonly Dictionary<AssetAddress, System.Type> s_loadingAs = new Dictionary<AssetAddress, System.Type>();
        // By the id of an instance: what it holds until it is destroyed.
        private static readonly Dictionary<int, SharedLoads<AssetAddress, AssetOwner, LoadedAsset>.Reference> s_instances =
            new Dictionary<int, SharedLoads<AssetAddress, AssetOwner, LoadedAsset>.Reference>();
        private static readonly FailureLog<AssetAddress> s_failures = new FailureLog<AssetAddress>();
        // The newest change of the content (ReplaceSourceAsync). It is over when the files of the content before are closed.
        private static Task s_change = Task.CompletedTask;
        // Each change makes it another one. A load that began before knows by it that it does not count any more.
        private static int s_contentNumber;

        // Deferred unload: when > 0, an entry whose ref-count reaches zero is kept resident for that many frames
        // (a re-load within the window revives it) before its source is released — the configurable alternative to
        // immediate unload. Zero = release the instant the count hits zero (the default).
        private static int s_deferredUnloadFrames;
        private static DeferredUnloadQueue<AssetAddress> s_deferredUnloads = new DeferredUnloadQueue<AssetAddress>(0);

        /// <summary>Raised after a low-memory cleanup (<see cref="HandleLowMemory"/>) runs.</summary>
        public static event System.Action LowMemoryHandled;

        /// <summary>
        /// A load has failed: its address and the reason, which is null when no source knows the address. There is one when a
        /// source knows it and does not have the asset, or not as this type. Raised once for each load, however many wait for
        /// it, and before they hear of it. Not raised for a load that was cancelled because its source was closed, and not for
        /// one that everybody gave back before it had ended. An error in a listener is in the log and changes nothing for the
        /// others. A listener that asks for the address again at once can make a ring: that load can fail at once too.
        /// </summary>
        public static event System.Action<AssetAddress, System.Exception> LoadFailed = (_, _) => { };

        // Wraps the whole resolve (source-chain walk + load) — the outermost ContentDelivery
        // load span; the remote source and bundle registry nest their own markers beneath it.
        private static readonly ProfilerMarker s_resolveMarker = new(ProfilerCategory.Loading, "ContentDelivery.Resolve");

        /// <summary>
        /// Registers a source for the content of the app (<see cref="AssetSourcePlace.Content"/>), before the ones that are
        /// there already. In the editor the open project stands before all of them, as long as the fast path is on.
        /// </summary>
        public static void RegisterSource(IAssetSource source) => RegisterSource(source, AssetSourcePlace.Content);

        /// <summary>Registers a source for <paramref name="place"/> in the line.</summary>
        public static void RegisterSource(IAssetSource source, AssetSourcePlace place)
        {
            if (source == null) throw new System.ArgumentNullException(nameof(source));
            s_sources.Add(source, (int)place);
        }

        /// <summary>Removes a previously-registered source (e.g. the editor fast-path source when toggled off).
        /// Returns whether it was present.</summary>
        public static bool UnregisterSource(IAssetSource source) => source != null && s_sources.Remove(source);

        /// <summary>
        /// Goes on with other content in a running app: <paramref name="next"/> takes the place of <paramref name="old"/>, and
        /// that is closed for good. From the call on every request gets the thing of <paramref name="next"/>, also for an address
        /// that was loaded before, and so does who still waits for a load of <paramref name="old"/>. They all wait until the call
        /// is over, because Unity opens no bundle as long as one of the same name is open. For the same reason nothing may be
        /// loaded from <paramref name="next"/> itself before that, like a scene. To preload it is fine. A source that cannot be
        /// closed (<see cref="IClosableAssetSource"/>) is not waited for, and what it still brings goes back to it.
        /// <para>
        /// Who holds a thing of <paramref name="old"/> keeps it until he gives it back, in the same way as always. What nobody
        /// holds and no object uses is freed here, with a garbage collection and <see cref="Resources.UnloadUnusedAssets"/>, and
        /// that takes a moment. So the place for this call is behind a loading page, when the screen is gone.
        /// </para>
        /// </summary>
        /// <exception cref="System.ArgumentException">
        /// <paramref name="old"/> is not registered, or <paramref name="next"/> is, or it is closed already. Nothing has changed.
        /// </exception>
        /// <exception cref="System.InvalidOperationException">
        /// <paramref name="old"/> cannot be closed now, for example because of a scene. Nothing has changed.
        /// </exception>
        public static async UniTask ReplaceSourceAsync(IAssetSource old, IAssetSource next)
        {
            if (old == null) throw new System.ArgumentNullException(nameof(old));
            if (next == null) throw new System.ArgumentNullException(nameof(next));
            var line = new List<IAssetSource>(s_sources);
            int place = line.IndexOf(old);
            if (place < 0) throw new System.ArgumentException("It is not registered.", nameof(old));
            if (line.Contains(next)) throw new System.ArgumentException("It is registered already.", nameof(next));
            if (next is IClosableAssetSource { IsClosed: true })
                throw new System.ArgumentException("It is closed for good. To go back to its content, make a new source.", nameof(next));
            if (old is IClosableAssetSource { ReasonToStayOpen: string reason }) throw new System.InvalidOperationException(reason);

            var changeBefore = s_change;
            var isOver = new TaskCompletionSource<bool>();
            s_change = isOver.Task;
            s_contentNumber++;
            try
            {
                // Up to the first wait all belongs together: nobody can ask for something in between.
                s_sources.Replace(old, next);
                s_failures.Clear(); // what goes wrong from now on is news
                s_loadingAs.Clear(); // every load that still runs begins again in SetAside, or nobody wants it any more
                // The sources in front are asked first as before. What came from another one can be in next too.
                var inFront = line.GetRange(0, place);
                s_assets.SetAside(loaded => !inFront.Contains(loaded.Source));
                // The binder never gives an atlas back. A sprite that is still on the screen keeps its own alive.
                s_assets.GiveBackAllSetAside(new AssetOwner(SpriteAtlasBinder.AtlasLoader));
                var closing = old is IClosableAssetSource open ? open.CloseAsync() : UniTask.CompletedTask;

                await changeBefore;
                await closing;
                // Unity keeps what a load has brought as long as the object of that load (AssetBundleRequest) lives, and that
                // ends in its finalizer. The last one can be the caller of this line, and in the next frame it is still in use.
                await UniTask.DelayFrame(2);
                System.GC.Collect();
                System.GC.WaitForPendingFinalizers();
                await Resources.UnloadUnusedAssets();
            }
            finally
            {
                isOver.SetResult(true);
            }
        }

        /// <summary>
        /// Frames to keep a zero-ref entry resident before releasing its source. 0 (default) releases immediately.
        /// Raising it trades a little extra residency for absorbing load / unload / re-load churn without a bundle
        /// reload; the <see cref="ContentDeliveryRuntime"/> host pumps the queue each frame. Changing the value
        /// flushes anything already pending under the old policy.
        /// </summary>
        public static int DeferredUnloadFrames
        {
            get => s_deferredUnloadFrames;
            set
            {
                if (value < 0) throw new System.ArgumentOutOfRangeException(nameof(value));
                if (value == s_deferredUnloadFrames) return;
                FlushDeferredUnloads();
                s_deferredUnloadFrames = value;
                s_deferredUnloads = new DeferredUnloadQueue<AssetAddress>(value);
            }
        }

        public static AsyncAssetLoadHandle<T> LoadAssetAsync<T>(AssetAddress address) where T : Object =>
            LoadAssetAsync<T>(address, AssetLoaderId.Global);

        /// <summary>
        /// Loads <paramref name="address"/> on behalf of <paramref name="loader"/> (per-owner ref-count). The reference counts
        /// from here on, not only when the asset is there. Everybody who asks for an address has to ask for the same type:
        /// what is loaded as another one is no result, and an error in the log.
        /// </summary>
        public static AsyncAssetLoadHandle<T> LoadAssetAsync<T>(AssetAddress address, AssetLoaderId loader) where T : Object =>
            LoadAssetAsync<T>(address, new AssetOwner(loader));

        internal static AsyncAssetLoadHandle<T> LoadAssetAsync<T>(AssetAddress address, AssetOwner owner) where T : Object
        {
            var op = new AssetLoadOperation<T>(address, owner) { Status = AssetLoadingStatus.LoadingAsset };
            DriveLoad(op).Forget();
            return new AsyncAssetLoadHandle<T>(op);
        }

        /// <summary>Burst-friendly overload: resolves the <see cref="UnmanagedAssetAddress"/> to a managed address.</summary>
        public static AsyncAssetLoadHandle<T> LoadAssetAsync<T>(UnmanagedAssetAddress address) where T : Object =>
            LoadAssetAsync<T>(address.ToManaged(), AssetLoaderId.Global);

        public static AsyncAssetLoadHandle<T> LoadAssetAsync<T>(UnmanagedAssetAddress address, AssetLoaderId loader) where T : Object =>
            LoadAssetAsync<T>(address.ToManaged(), loader);

        // Drives one load to a terminal status. A resolve to null is a clean miss (Failed, no Error); an exception
        // in the pipeline is a Failed with the captured Error so the awaiter can rethrow it.
        private static async UniTaskVoid DriveLoad<T>(AssetLoadOperation<T> op) where T : Object
        {
            try
            {
                var asset = await LoadInternal(op);
                op.Asset = asset;
                op.Status = asset != null ? AssetLoadingStatus.Loaded : AssetLoadingStatus.Failed;
            }
            catch (System.Exception e)
            {
                op.Error = e; // it is in the log already, see OnLoadFailed
                op.Status = AssetLoadingStatus.Failed;
            }
        }

        /// <summary>
        /// <see cref="UnloadAsset(AssetAddress, AssetLoaderId)"/> for those who have asked without a loader. All of them are
        /// one owner.
        /// </summary>
        public static void UnloadAsset(AssetAddress address) => UnloadAsset(address, AssetLoaderId.Global);

        /// <summary>
        /// Releases one reference of <paramref name="loader"/> on <paramref name="address"/>. While the asset still loads that
        /// counts too: when nobody else waits for it, it is released as soon as it is there. From a loader that holds nothing
        /// it changes nothing. When the loader has asked twice, nobody knows which request this is for, and both handles still
        /// get the asset. To end a certain one, release that handle (<see cref="AsyncAssetLoadHandle{T}.Release"/>).
        /// </summary>
        public static void UnloadAsset(AssetAddress address, AssetLoaderId loader) => UnloadAsset(address, new AssetOwner(loader));

        internal static void UnloadAsset(AssetAddress address, AssetOwner owner) => s_assets.GiveBack(address, owner);

        /// <summary>Releases every reference of <paramref name="owner"/>, also on what still loads.</summary>
        internal static void UnloadAll(AssetOwner owner) => s_assets.GiveBackAll(owner);

        private static SharedLoads<AssetAddress, AssetOwner, LoadedAsset> NothingLoaded() =>
            new SharedLoads<AssetAddress, AssetOwner, LoadedAsset>(Release, OnUnused, OnOvertaken);

        // The source of an asset that nobody holds any more frees the backing resources (ref-counted bundle closure, etc.).
        // When it cannot, the error goes no further than the log. At the end of a load nobody waits for this, so let through it
        // would be lost, and in a Dispose the assets after this one would not be released any more.
        private static void Release(AssetAddress address, LoadedAsset loaded)
        {
            try
            {
                loaded.Source.Release(address);
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[ContentDelivery] {loaded.Source.GetType().Name} could not release '{address.Value}': {e}");
            }
        }

        // With a grace window the asset stays resident for a while; a re-load in the meantime revives it.
        private static void OnUnused(AssetAddress address)
        {
            if (s_deferredUnloadFrames > 0) s_deferredUnloads.Enqueue(address, Time.frameCount);
            else s_assets.CloseUnused(address);
        }

        // When the content is changed a running load begins again, and those who wait never hear of the error of the first one. So
        // it is said here: a mistake that shows only during a change would never be found otherwise. Not for a bundle that did not
        // come: it has told its story itself, or nobody needs it any more. Every address that waits for it would have a line.
        private static void OnOvertaken(AssetAddress address, System.Exception reason)
        {
            if (reason.Data.Contains(LoadedBundleRegistry.MissingBundle)) return;
            Debug.LogWarning($"[ContentDelivery] The content was changed while '{address.Value}' was loading, and that load has failed. It does not count: {reason}");
        }

        /// <summary>Releases every entry whose deferred-unload grace window has elapsed as of <paramref name="currentFrame"/>.
        /// The runtime host calls this each frame; a no-op when no unload is deferred.</summary>
        public static void PumpDeferredUnloads(int currentFrame)
        {
            if (s_deferredUnloads.Count > 0) s_deferredUnloads.Pump(currentFrame, s_assets.CloseUnused);
        }

        /// <summary>Immediately releases every entry pending a deferred unload (teardown / low-memory).</summary>
        public static void FlushDeferredUnloads() => s_deferredUnloads.Flush(s_assets.CloseUnused);

        /// <summary>
        /// Low-memory response: releases all non-pinned residency — everything pending a deferred unload is freed now
        /// (assets still referenced stay put, pinned by their holders) — then runs an unused-asset sweep + GC and
        /// raises <see cref="LowMemoryHandled"/>. Wired to <c>Application.lowMemory</c> by <see cref="ContentDeliveryRuntime"/>.
        /// </summary>
        public static void HandleLowMemory()
        {
            FlushDeferredUnloads();
            Resources.UnloadUnusedAssets();
            System.GC.Collect();
            LowMemoryHandled?.Invoke();
        }

        /// <summary>
        /// Is the asset there? Not yet, as long as it loads. This, <see cref="RefCount"/> and <see cref="RefCountFor"/> tell of
        /// what a request gets now. What somebody still holds of content that was replaced (<see cref="ReplaceSourceAsync"/>)
        /// is only in the memory report.
        /// </summary>
        public static bool IsAssetLoaded(AssetAddress address) => s_assets.IsLoaded(address);

        /// <summary>Total references held on <paramref name="address"/> across ALL owners, also while it loads.</summary>
        public static int RefCount(AssetAddress address) => s_assets.CountOf(address);

        /// <summary>
        /// Clears all cached entries, instances and registered sources (default Resources re-added). Tests only. What the test
        /// before has left running ends for itself: it asks no source of the next one, and nobody hears that it has failed.
        /// </summary>
        /// <param name="onlyFakes">
        /// No bundle was opened. Otherwise the loads of the next test wait for a change of the content that still runs: until it
        /// is over there are open bundles, and Unity opens no other one of the same name.
        /// </param>
        internal static void ResetForTests(bool onlyFakes = false)
        {
            s_assets = NothingLoaded();
            s_contentNumber++;
            s_loadingAs.Clear();
            s_instances.Clear();
            s_sources.Clear();
            RegisterSource(new ResourcesAssetSource(), AssetSourcePlace.Fallback);
            s_deferredUnloads.Clear();
            s_failures.Clear();
            if (onlyFakes) s_change = Task.CompletedTask;
            else if (!s_change.IsCompleted) s_change = Task.WhenAny(s_change, Task.Delay(5000)); // it can wait for something that never comes now
            LoadFailed = (_, _) => { };
        }

        /// <summary>
        /// Loads <paramref name="address"/> (taking a reference) and instantiates a copy. The instance
        /// holds the reference until passed to <see cref="Destroy"/>, <see cref="UnloadAsset(AssetAddress)"/> does not touch it;
        /// null if the address cannot resolve.
        /// </summary>
        public static UniTask<T> InstantiateAsync<T>(AssetAddress address) where T : Object =>
            InstantiateAsync<T>(address, AssetLoaderId.Global);

        // Each copy is an owner of its own. Otherwise an UnloadAsset for a load of the same prefab could take what the copy
        // stands on, and after a change of the content the two are not the same thing any more.
        public static UniTask<T> InstantiateAsync<T>(AssetAddress address, AssetLoaderId loader) where T : Object =>
            InstantiateAsync<T>(address, AssetOwner.New(loader));

        internal static async UniTask<T> InstantiateAsync<T>(AssetAddress address, AssetOwner owner) where T : Object
        {
            var op = new AssetLoadOperation<T>(address, owner);
            var asset = await LoadInternal(op);
            if (asset == null) return null;
            var instance = Object.Instantiate(asset);
            s_instances[instance.GetInstanceID()] = op.Reference;
            return instance;
        }

        /// <summary>Destroys an instance from <see cref="InstantiateAsync{T}"/>, releasing its asset reference.</summary>
        public static void Destroy(Object instance)
        {
            if (instance == null) return;
            int id = instance.GetInstanceID();
            if (s_instances.TryGetValue(id, out var held))
            {
                s_instances.Remove(id);
                held.GiveBack();
            }
            // Object.Destroy is deferred and throws in edit mode; DestroyImmediate is the edit-mode/tooling path.
            if (Application.isPlaying) Object.Destroy(instance);
            else Object.DestroyImmediate(instance);
        }

        // Null when there is no such asset, or when the reference was released before it was there.
        private static async UniTask<T> LoadInternal<T>(AssetLoadOperation<T> op) where T : Object
        {
            bool isLoadingAsOther = s_loadingAs.TryGetValue(op.Address, out var type) && type != typeof(T);
            // A re-load within the grace window revives the entry — cancel any pending deferred unload.
            s_deferredUnloads.Cancel(op.Address);
            var assets = s_assets;
            System.Exception miss = null;
            op.Reference = assets.Take(op.Address, op.Owner, () => LoadFromSourcesAsync<T>(op.Address, why => miss = why), reason =>
            {
                if (assets == s_assets) OnLoadFailed<T>(op.Address, reason ?? miss); // else it is a load of the test before
            });

            var loaded = await op.Reference.GetAsync();
            if (loaded == null)
            {
                // That another type found nothing says nothing about this one, so this one has to be asked for itself.
                return isLoadingAsOther && !op.Reference.IsGivenBack ? await LoadInternal(op) : null;
            }
            if (loaded.Asset is T asset)
            {
                s_failures.Forget(op.Address);
                return asset;
            }

            op.Reference.GiveBack();
            Debug.LogError($"[ContentDelivery] '{op.Address.Value}' is loaded as {loaded.Asset.GetType().Name} and asked for as {typeof(T).Name}. Everybody who asks for an address has to ask for the same type.");
            return null;
        }

        // The one load behind all requests for an address. Null = no source has it: a miss is not kept, so it stays retryable.
        // missed is told why a source has nothing though it knows the address, or null when nobody knows it. That is no error
        // for those who wait: one of them can ask for another type, and that one can be there.
        private static async Task<LoadedAsset> LoadFromSourcesAsync<T>(AssetAddress address, System.Action<System.Exception> missed) where T : Object
        {
            // Marker spans the async resolve so the Profiler attributes the full time-to-resolve here.
            using var _ = s_resolveMarker.Auto();
            int content = s_contentNumber;
            s_loadingAs[address] = typeof(T);
            try
            {
                await s_change; // the files of the content before have to be closed first
                var asked = new List<IAssetSource>();
                var reasons = new List<System.Exception>();
                // When the content changes meanwhile, another load has begun for all who wait. This one asks nobody any more.
                while (content == s_contentNumber && TryGetNextSource(asked, out var source))
                {
                    asked.Add(source);
                    var asset = await LoadFromAsync<T>(source, address, content, reasons.Add);
                    if (asset != null) return new LoadedAsset(asset, source);
                }
                missed(reasons.Count > 0 ? reasons[0] : null); // the source in front is the one that should have had it
                return null;
            }
            finally
            {
                if (content == s_contentNumber) s_loadingAs.Remove(address); // else it is the mark of another load
            }
        }

        private static async UniTask<T> LoadFromAsync<T>(
            IAssetSource source, AssetAddress address, int content, System.Action<System.Exception> missed) where T : Object
        {
            try
            {
                return source is IExplainingAssetSource explains
                    ? await explains.LoadAsync<T>(address, missed)
                    : await source.LoadAsync<T>(address);
            }
            catch (System.OperationCanceledException e) when (content == s_contentNumber && !(source is IClosableAssetSource { IsClosed: true }))
            {
                // Nobody here has cancelled it. The source has given up by itself, for example when a time of its own was over,
                // and as a cancellation neither the log nor the game would hear of it.
                throw new ContentDeliveryException($"{source.GetType().Name} has given up: {e.Message}", e, retryable: true);
            }
        }

        // Here every load ends that has failed, once for all who wait for it.
        private static void OnLoadFailed<T>(AssetAddress address, System.Exception reason)
        {
            // Who waits for the task of a handle never sees the error, only that there is no asset. So the reason is said here.
            // A bundle that did not come has told its story itself, and that is long: many assets can need it.
            if (reason != null)
            {
                s_failures.Tell(address, () => $"Load failed for '{address.Value}' as {typeof(T).Name}: " +
                    (reason.Data[LoadedBundleRegistry.MissingBundle] is string bundle ? $"the bundle '{bundle}' did not come." : reason.ToString()));
            }

            foreach (System.Action<AssetAddress, System.Exception> listener in LoadFailed.GetInvocationList())
            {
                try
                {
                    listener(address, reason);
                }
                catch (System.Exception e)
                {
                    // The code of a game, in the middle of the load: the other listeners have to hear of the failure all the
                    // same, and those who wait need its reason and not the error of a listener. Nobody waits for that one, so
                    // the log is the only place for it.
                    Debug.LogException(e);
                }
            }
        }

        // The first in the line that was not asked yet. While one of them loads the line can change: one that is registered now
        // has to be asked too, because those who ask from now on wait for this load.
        private static bool TryGetNextSource(List<IAssetSource> asked, out IAssetSource next)
        {
            foreach (var source in s_sources)
            {
                if (asked.Contains(source)) continue;
                next = source;
                return true;
            }
            next = null;
            return false;
        }

        // By id: several loaders can have the same one, and each is an owner of its own.
        private static Dictionary<AssetLoaderId, int> CountByLoader(IReadOnlyDictionary<AssetOwner, int> owners)
        {
            var counts = new Dictionary<AssetLoaderId, int>();
            foreach (var held in owners)
            {
                counts.TryGetValue(held.Key.Id, out int count);
                counts[held.Key.Id] = count + held.Value;
            }
            return counts;
        }

        /// <summary>How many references <paramref name="loader"/> currently holds on <paramref name="address"/>, also while it loads.</summary>
        public static int RefCountFor(AssetAddress address, AssetLoaderId loader) =>
            CountByLoader(s_assets.OwnersOf(address)).TryGetValue(loader, out int count) ? count : 0;

        /// <summary>The live source chain, for the memory reporter to collect bundle residency from.</summary>
        internal static IReadOnlyList<IAssetSource> Sources => s_sources;

        /// <summary>Whether a source stands at this place in the line.</summary>
        internal static bool HasSourceAt(AssetSourcePlace place) => s_sources.HasRank((int)place);

        /// <summary>
        /// Snapshots every resident asset entry into detached <see cref="AssetMemoryRow"/>s (address, type, total
        /// and per-owner ref-counts, resolving source), and after them what somebody still holds of content that was replaced.
        /// When <paramref name="deep"/>, also measures each asset's runtime memory via the Profiler; otherwise the size is left
        /// unmeasured (-1).
        /// </summary>
        internal static IReadOnlyList<AssetMemoryRow> SnapshotAssetRows(bool deep)
        {
            var rows = new List<AssetMemoryRow>();
            foreach (var pair in s_assets.Loaded) rows.Add(RowOf(pair.Key, pair.Value, s_assets.OwnersOf(pair.Key), deep, isReplaced: false));
            foreach (var (address, loaded, owners) in s_assets.StillHeld) rows.Add(RowOf(address, loaded, owners, deep, isReplaced: true));
            return rows;
        }

        private static AssetMemoryRow RowOf(
            AssetAddress address, LoadedAsset loaded, IReadOnlyDictionary<AssetOwner, int> owners, bool deep, bool isReplaced)
        {
            int refCount = 0;
            var byLoader = new List<LoaderRef>();
            foreach (var count in CountByLoader(owners))
            {
                refCount += count.Value;
                byLoader.Add(new LoaderRef(count.Key.ToString(), count.Value));
            }

            var asset = loaded.Asset;
            string typeName = asset != null ? asset.GetType().Name : "null";
            return new AssetMemoryRow(
                address.Value, typeName, refCount, loaded.Source.GetType().Name, byLoader, deep ? RuntimeMemorySizeOf(asset) : -1, isReplaced);
        }

        // The deep-pass size is meaningful only where the Profiler tracks runtime sizes (editor / dev builds);
        // elsewhere it is reported as unmeasured rather than a misleading zero.
        private static long RuntimeMemorySizeOf(Object asset)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return asset != null ? UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(asset) : 0;
#else
            return -1;
#endif
        }
    }
}
