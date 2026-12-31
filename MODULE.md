# ContentDelivery

> **Module group — Content & Assets.** Sibling modules in this group: `AssetPipeline`, `RemoteResourceCache`, `Compression`. Grouped by purpose — see the catalog `Assets/PFound/README.md` and each module's **Dependencies** for exact edges.

## Purpose

Addressable content delivery: author assets into groups, build AssetBundles + a content catalog,
ship them inside of the app (StreamingAssets), update them from a server (CDN), and load them at runtime by
string address with per-owner reference counting. The catalog model, bundle provisioning and download scheduling
are engine-free pure C#; the Unity runtime and the editor build pipeline layer on top.

## Scope boundary — ContentDelivery vs RemoteGameConfig vs RemoteResourceCache

These modules all deal with "remote, updatable-without-an-app-update game data" and are easy to
confuse. The boundary is by DATA TYPE and PURPOSE:

- **ContentDelivery ships ASSETS** — the binary things the game is *made of*: AssetBundles, prefabs,
  textures, audio, scenes, ScriptableObject assets, the content catalog. Loaded by string address,
  ref-counted, hash-verified, disk-cached. Use it when you need the actual bytes/object of an asset.
- **RemoteGameConfig ships VALUES** — small tunable config that changes *behaviour/balance*: feature
  flags, A/B experiments, numbers/strings/bools, cadences, small JSON tuning tables (product catalog,
  reward amounts). Read as typed config. Use it for a knob you *read*, not an asset you *load*.
- **RemoteResourceCache** is the low-level generic "fetch bytes by URL/key, tiered cache" primitive
  (e.g. a remote image not in the catalog). ContentDelivery is the addressable asset pipeline above
  that idea; RemoteGameConfig builds its config fetch on RemoteResourceCache.

**Sharp rule + handoff:**
- Small VALUE you read (`GetInt` / typed section) → RemoteGameConfig. Unity ASSET you load by
  address → ContentDelivery.
- Config carries ADDRESSES/IDS; ContentDelivery resolves them to assets. Config never ships an asset;
  ContentDelivery never ships a tuning value.
- Example: RemoteGameConfig `{ "summerEventEnabled": true, "bannerAddress": "banners/summer2026" }`;
  ContentDelivery loads `banners/summer2026`. The decision/flag is config; the image is content.
- Grey area (a level): its tuning (enemy counts, timers) = RemoteGameConfig; its scene/prefab/art =
  ContentDelivery. Localization tables = LocalizationService. The RemoteGameConfig document itself is
  fetched via RemoteResourceCache, NOT through ContentDelivery.

## Assemblies

| Assembly | Folder | Kind | Notes |
| --- | --- | --- | --- |
| `PFound.ContentDelivery.Core` | `Core/Runtime/` | pure C# | `noEngineReferences: true`; catalog model, provisioning, download scheduling. References `PFound.Compression`. |
| `PFound.ContentDelivery` | `Runtime/` | runtime | The Unity layer: `AssetManager`, `AssetLoader`, `ContentCatalogService`, sources, bootstrap. `allowUnsafeCode: true`. |
| `PFound.ContentDelivery.Editor` | `Editor/` | editor-only | Authoring SOs + the Scriptable Build Pipeline build path (`includePlatforms: [Editor]`). |
| `PFound.ContentDelivery.BestHttp` | `BestHttp/` | runtime (optional) | Define-constrained on `PFOUND_BESTHTTP`; the BestHTTP transport adapter. |
| `PFound.ContentDelivery.Core.Tests` | `Core/Tests/` | pure C# tests | Standalone csc/mono runner (`Program.cs`), `noEngineReferences: true`. |
| `PFound.ContentDelivery.Tests` | `Tests/` | edit/play tests | NUnit suites over the runtime + editor layers. |

All shipped assemblies are `autoReferenced: false` — a consumer references them explicitly.

## Dependencies

- **PFound modules:** `PFound.Compression` (LZMA transfer compression + decompression, used by Core
  and the build pipeline).
- **Third-party (runtime):** UniTask (`Cysharp.Threading.Tasks`), `Unity.Collections`,
  `Unity.Mathematics`.
- **Third-party (editor):** `Unity.ScriptableBuildPipeline` / `Unity.ScriptableBuildPipeline.Editor`
  (SBP) for deterministic bundle builds.
- **Third-party (optional):** BestHTTP — only compiled when the `PFOUND_BESTHTTP` scripting define is
  set (see [Conditional Compilation](#conditional-compilation)).

## Key Types

**`PFound.ContentDelivery` (Runtime)**
- `ContentSession` (+ `ContentSessionOptions`) — the content of an app from its start to its end: opens what the device has, brings what the server names, and goes back to the content of the app when the new one does not work (§3).
- `AssetManager` — static, process-wide async resolution + a ref-counted asset cache over the source chain. All who ask for an address share one load (§4). `LoadFailed` tells of each load that has failed (§7), `ReplaceSourceAsync` goes on with other content (§8).
- `IAssetSource` — the resolve seam; `ResourcesAssetSource` is the built-in fallback. `AssetSourcePlace` — where a source stands in the chain (§4). `IClosableAssetSource` — a source that keeps files open and can be closed for good (§8).
- `RemoteBundleAssetSource` — the primary source: resolves through the catalog, provisions and loads bundles, phased preload. `CloseAsync` gives back all its bundles.
- `ContentCatalogService` — app-owned singleton for *synchronous* catalog-driven load/instantiate. **Dormant synchronous featureset-parity capability**: all runtime loading is async (`AssetManager` / `RemoteBundleAssetSource`); no production code uses the sync service.
- `RemoteCatalogResolver` (+ `CatalogResolveResult`) — the shared, fail-soft catalog resolution: the newest catalog the app can get, and the one inside of the app when that fails (see §2; does NOT init the sync service). Both the async runtime and the sync service route through it.
- `AssetLoader : IDisposable` — owner-scoped handle that releases everything it took on `Dispose`, also what is still on its way, and never what another loader took.
- `AssetLoaderId` — per-owner ref-count key (`FixedString64Bytes`); `Global` for un-owned calls.
- `AsyncAssetLoadHandle<T>` — allocation-free awaitable/pollable value handle; carries `Release()`.
- `AssetLoadingStatus` — `NotLoaded` / `LoadingBundles` / `LoadingAsset` / `Loaded` / `Failed`.
- `AssetAddress` — string-key load address (implicit from `string`); `AssetReference<T>` — its serializable, inspector-friendly form.
- `UnmanagedAssetAddress` — Burst-friendly `FixedString128Bytes` address (`ToManaged()`).
- `AssetPhase` — `Essential` / `Early` / `Standard` / `Deferred` phased-delivery bands.
- `ContentDeliveryBootstrap` — the older ways to start (§3); `DefaultTransport` seam. Installs `ContentDeliveryRuntime` + enables `SpriteAtlasBinder`, as a session does.
- `ContentDeliveryRuntime` — `MonoBehaviour` host (hidden, `DontDestroyOnLoad`): pumps the deferred-unload queue each frame, forwards `Application.lowMemory` to `AssetManager.HandleLowMemory`, and tells the session that the app goes into the background. `Install()` / `Uninstall()`.
- `SpriteAtlasBinder` — late-binds bundle-packed `SpriteAtlas`es (Include-in-Build off) by hooking `SpriteAtlasManager.atlasRequested` and loading the atlas from its bundle. `Enable(resolver)` / `Disable()`.
- `ContentSceneLoader` (+ `SceneBundleTicket`, `LoadedContentScene`) — loads a scene packed in a content bundle: makes the bundle resident, drives `SceneManager` by the in-bundle scene path, and unloads scene + bundle together.
- `ContentDeliveryPaths` — the name of the library's own folder, and where that lies in StreamingAssets.
- `ContentPlatform` — active/editor platform folder, and the ONE definition of the folder inside of the app (`GetEmbeddedAssetBundlePath`) and of the folder for downloads (`DownloadsFolder`), see §2.
- `ContentMemoryReporter` → `ContentMemoryReport` (`AssetMemoryRow` / `BundleMemoryRow` / `LoaderRef`) — residency diagnostics. `AssetMemoryRow.IsReplaced` = of content that is not in use any more (§8).
- `ContentServiceOptions`, `CatalogLoadResult` — `ContentCatalogService` init/acquire types. `PointerTimeLimit` and `CatalogTimeLimit` say how long the start waits for the server (§2).
- `ContentDeliveryInitResult` — outcome of `ContentDeliveryBootstrap.InitializeWithFallbackAsync` (async, fail-soft boot with catalog fallback).
- `UnityWebRequestTransport` (in `Transport/`) — the default transport: tells what arrives, stops a request of a silent server, sends 6 at once to each server (§6).
- `DeviceDiskSpace` — the free room of the device (`IDiskSpace`).
- `IBundleMemorySource`, `LoadedBundleRegistry` (internal), `SyncBundleRegistry`, `EmbeddedCatalogReader`, `CatalogJson`.

**`PFound.ContentDelivery.Core`**
- `InstalledContent` (`ContentVerdict`) — decides which content a start takes: what the device has, what is on trial, what did not work here, and what can be deleted (§3). Its memory is a note among the downloads.
- `ContentUpdate` (+ `ContentUpdateOptions`, `UpdateResult`, `UpdateOutcome`, `DeviceConnection`) — brings what the server names within two time limits. Whatever goes wrong becomes the outcome.
- `Catalog` — in-memory address→asset→bundle graph; `TryResolveAsset`, `GetBundleClosure`, `GetPackClosure`, `AssetsUpToPhase`, `AssetsInPhase`, `PhasesUpTo`, `AssetsWithLabel`. Carries build metadata: `ContentHash` (content-integrity id, formerly `Version`), `AppVersion`, `BuildNumber`, `Platform`, `Mode` — mirrored by the catalog file-name tokens, both filled from one config source. `ComputeContentHash` makes the `ContentHash`, for the build and for the check of a download.
- `CatalogBundle` / `CatalogAsset` / `CatalogPack` / `BundleCompression` — catalog records. `CatalogBundle.SizeBytes` = what a download of the bundle brings, 0 = not known (earlier builds do not say it).
- `BundlePlaces` (`BundlePlace`) — where a bundle is: in the app, among the downloads, or missing (§2). Everybody who needs a bundle asks it. `MissingOf` = which of many have to be downloaded, each once.
- `BundleProvisioner` — gives the file of a bundle. One that is in no place yet is fetched: download → hash-verify → (LZMA-)decompress → downloads folder (1×). A bundle that is stored as it is goes straight into a file and is checked there. A file has its name only when it is whole and checked (§6). One download at a time for each bundle; `DeleteDamagedAsync` for a download that does not open.
- `SharedLoads<TKey, TOwner, T>` — things that many ask for and that are loaded once: one load, a reference for each request, one release. `AssetManager` keeps the assets in it and `LoadedBundleRegistry` the open bundles (§4). `SetAside` is for a change of the content: who holds a thing keeps it, and the next request loads anew.
- `ClosableWork` — the work that runs on something that can be closed: asks it to stop, lets nothing new begin, waits for the last of it.
- `GrowingPause<TKey>` — how often something that happens again and again is worth a word (§7), or another try (§4).
- `DownloadScheduler` (+ `DownloadSchedulerOptions`, `SchedulerProgress`, `SchedulerResult`, `BundleFailure`, `SchedulerConcurrency`) — concurrent multi-bundle provisioning with a **split retry policy** (distinct transient-network vs integrity/corrupt budgets + backoffs), a per-transfer **stall watchdog** (`StallTimeout`), disk precheck, and an optional `DownloadSpeedMeter` feed. The progress counts the bytes that have arrived, the result names what failed and why. `SlowDown` is for the time when the app is in use already, `FindObstacle` for what must not be loaded just now.
- `DownloadSpeedMeter` (`DownloadSpeedRating`) — classifies throughput Good/Bad against a byte/sec threshold and raises transition events (`RatingChanged` / `GoodDetected` / `BadDetected`).
- `DeferredUnloadQueue<TKey>` — frame-delayed release queue (grace window before unload; `Enqueue` / `Cancel` / `Pump` / `Flush`); backs `AssetManager.DeferredUnloadFrames`.
- `CatalogContentDownloader` (`CatalogContentResult`) — downloads every missing bundle of the active catalog.
- `IDownloadTransport` — the thin HTTP fetch boundary; `IDownloadProgressTransport` also tells how many bytes have arrived while a download runs. `ContentDeliveryException` (`Retryable`) + typed subclasses.
- `TransportFile` — writes the file of a transport under another name until all of it is there. A transport of your own calls it too, so that it leaves no half file.
- `FileTrouble` — says what the disk has refused where the app goes on all the same, once for each file. The Unity layer writes it into the log. `TellTo` gives it another log.
- `IDiskSpace` — how much room is free: `DriveDiskSpace` asks .NET (a computer), `DeviceDiskSpace` of the Unity layer asks the device. `DiskFull` — the one definition of the error of a full disk.
- `RemoteContentConfig` — (origin, platform folder, catalog file name) coordinates; `IsOffline`, `IsUsable`, URL resolvers.
- `ContentEnvironments` — dev/staging/prod → CDN origin selection.
- `IContentHasher` — `Sha256ContentHasher` (Core default) / `XxHash3ContentHasher` (runtime/build default); `ContentHash`.
- `CatalogCodec` — decodes catalog bytes (binary or JSON); damaged bytes are always a `ContentDeliveryException`. `DecodeChecked` also compares the hashes that a catalog carries (§2).
- `CatalogAcquirer` (`AcquiredCatalog`) — opens the newest catalog, with the one inside of the app as the fallback (the decisions behind `RemoteCatalogResolver`); `CatalogAcquisitionPlan` / `CatalogSource` — embedded-vs-cached-vs-download decision.
- `RemoteCatalogPointerReader` (`RemoteCatalogPointer`: the name, or `Error` = why there is none).
- `AssetBundleLayout` — the names of folders and files. A bundle has one on the server, one in the app and one among the downloads: `NameOnServer`, `NameInTheApp`, `NameOfDownload`. Where a catalog lies on the server: `CatalogOnServer`. The pointer of one version of the app: `RemoteCatalogPointerFileNameFor`.
- `FolderSweep` — makes a folder hold exactly the named files and folders (and their `.meta`), for the package inside of the app.

**`PFound.ContentDelivery.Editor`**
- `AssetGroup` (`AssetEntry`, `DistributionMode`, `BundlePackingMode`) — authored content unit.
- `ContentBuildManifest` (`ContentSet`, `BuildSelectionMode`) — curated set-based build entry point; `ResolveGroups`.
- `CatalogEditorConfig` (`ContentEnvironmentEntry`, `BuildMode`) — the build "how": platform, mode, env, catalog versioning.
- `BundleBuildPipeline` (`ContentBuildReport`, `BundleReportEntry`) — the SBP build; `Plan(groups)` only says where every file would lie (§2).
- `BundlePlanner` (`BundlePlan`, `IPlanFiles`) — the rules that give every file its bundle. No Unity types, so a test needs only names.
- `ContentLayout` (`LayoutBundle`, `LayoutFile`, `LayoutNeed`, `LayoutCopies`) — where every file lies and which bundle needs which, as data and as text.
- `CatalogBuilder` — builds the catalog document (in-memory); `CatalogEditorBuildRunner` is the **single** on-disk catalog producer (one binary `.lzma`, see §2). `ContentDeliveryMenu` / `CatalogEditorBuildRunner` — menu entry points.
- `BuildScope` / `BuildScopeFilter`, `BundleDuplicateAnalyzer`, `ContentBuildReportExporter`.
- `EditorFastPathMode` (`[InitializeOnLoad]`) + `EditorAssetSource` + `EditorAddressMap` — the play-mode fast path.
- `ICdnUploader` + `DirectoryUploader` / `FtpUploader` / `BunnyCdnUploader` / `S3Uploader`, `CdnUpload`.
- `AssetReferenceDrawer` — the `AssetReference<T>` inspector dropdown.

## Public API

**A whole start — `ContentSession` (main-thread):**
```csharp
static UniTask<ContentSession> OpenAsync(ContentSessionOptions, CancellationToken = default);  // what the device has, without the network
UniTask<UpdateOutcome> UpdateAsync(IProgress<float> = null, CancellationToken = default);      // what the server has, within two time limits
bool Use();                                 // from now on addresses are loaded from it; false = there is no content
void Works();                               // the first screen stands
UniTask<bool> UseContentOfTheAppAsync();    // it does not work: go on with the content inside of the app
UniTask CloseAsync();                       // for an app that begins anew without ending, and for tests
bool HasContent { get; }   bool IsFromServer { get; }   string CatalogFileName { get; }   Task<UpdateOutcome> Loading { get; }

// ContentSessionOptions: Origin (empty = no server), AnswerLimit (5 seconds), TotalLimit (15 seconds), MayUseMobileData (off).
//   The others (version, platform, folders, transport, hasher, disk, reachability) are for tests: null = what the app and the device say.
// UpdateOutcome: Result (UpdateResult), Message (one sentence), Bytes (what has come); ToString() is a line for the log.
```

**Async loads — `AssetManager` (static, main-thread):**
```csharp
AsyncAssetLoadHandle<T> LoadAssetAsync<T>(AssetAddress) where T : Object;
AsyncAssetLoadHandle<T> LoadAssetAsync<T>(AssetAddress, AssetLoaderId);
AsyncAssetLoadHandle<T> LoadAssetAsync<T>(UnmanagedAssetAddress[, AssetLoaderId]);   // Burst-friendly
UniTask<T>              InstantiateAsync<T>(AssetAddress[, AssetLoaderId]);
void UnloadAsset(AssetAddress[, AssetLoaderId]);        // gives back ONE reference, also while the asset still loads
void Destroy(Object instance);
void RegisterSource(IAssetSource);      // as content: in the editor after the open project (§4)
void RegisterSource(IAssetSource, AssetSourcePlace);   // Override / Project / Content / Fallback
bool UnregisterSource(IAssetSource);
UniTask ReplaceSourceAsync(IAssetSource old, IAssetSource next);   // other content in a running app, closes old (§8)
event Action<AssetAddress, Exception> LoadFailed;   // once for each load; without a reason = nobody knows the address (§7)
bool IsAssetLoaded(AssetAddress);       // not yet, as long as it loads
int  RefCountFor(AssetAddress, AssetLoaderId);
int  RefCount(AssetAddress);            // TOTAL references across all owners; a request counts from the moment it asks

// Deferred unload (optional): keep zero-ref entries resident for N frames (re-load within the window
// revives them). ContentDeliveryRuntime pumps the queue; 0 = immediate unload (default).
int  DeferredUnloadFrames { get; set; }
void PumpDeferredUnloads(int currentFrame);   // release entries whose window elapsed (host-driven)
void FlushDeferredUnloads();                   // release all pending now
void HandleLowMemory();                        // flush non-pinned residency + UnloadUnusedAssets + GC
event Action LowMemoryHandled;
```
`AsyncAssetLoadHandle<T>` exposes `Status`, `IsDone` / `IsTerminal`, `Result`, `UniTask Task`,
`Release()`, and is directly awaitable — the awaiter returns the asset, `null` when no source has it (why: §7), and
rethrows the captured exception on a pipeline failure. `Release()` gives back the reference of this one
request, once, and it may be called before the asset is there. `UnloadAsset` gives back one reference of the owner,
and nobody knows which of his requests he means. All who ask without a loader are one owner. Use either `Release()`
or `UnloadAsset` for a request, not both. What a copy stands on belongs to the copy: `Destroy` gives it back, or the
`Dispose` of its loader, and never `UnloadAsset`.

**Scoped loader — `AssetLoader : IDisposable`:**
```csharp
new AssetLoader(FixedString64Bytes id);           // labels the owner for diagnostics
// same LoadAssetAsync / InstantiateAsync / UnloadAsset / Destroy surface, all scoped to this owner
void UnloadAsset(AssetAddress);   // gives back ONE load: what was loaded twice stays until it is unloaded twice
void Dispose();   // destroys its instances, then releases all that it holds or still waits for; can be used again
```

**Shared catalog resolution — `RemoteCatalogResolver` (static):**
```csharp
static UniTask<CatalogResolveResult> ResolveAsync(RemoteContentConfig, ContentServiceOptions, CancellationToken = default);
// fail-soft: the newest catalog, else the one inside of the app + a warning (§2); does NOT init the sync service.
// CatalogResolveResult: bool Success; Catalog Catalog; CatalogSource Source; string Error;
//   BundlePlaces Places = where the bundles of the catalog are, for RemoteBundleAssetSource.
```

**Sync loads — `ContentCatalogService` (`Current` singleton, dormant parity capability):**
```csharp
static ContentCatalogService Initialize(string catalogFileNameNoExt, Catalog, ContentServiceOptions, BundlePlaces places = null);
// without places the catalog has to be the one inside of the app
static UniTask<CatalogLoadResult> AcquireCatalogAsync(RemoteContentConfig, ContentServiceOptions, CancellationToken); // fail-soft (routes through RemoteCatalogResolver)
UniTask<CatalogContentResult>     DownloadCatalogContentAsync(RemoteContentConfig, IProgress<SchedulerProgress>, CancellationToken);
T          LoadAsset<T>(AssetAddress, int count = 1) where T : Object;   // blocks; null when there is no such asset, and the log says what a bundle lacks
void       Unload(AssetAddress);
GameObject Instantiate(AssetAddress[, Transform parent | Vector3, Quaternion, Transform]);
T          Instantiate<T>(AssetAddress) where T : Component;
void       Destroy(Object instance);
Catalog Catalog { get; }   string CatalogFileName { get; }
```

**Bootstrap — `ContentDeliveryBootstrap` (static):**
```csharp
static IDownloadTransport DefaultTransport { get; set; }   // UnityWebRequestTransport, also after null was set
static UniTask<RemoteBundleAssetSource> InitializeAsync(
    string remoteBaseUrl, string catalogUrl = null, string cacheDirectory = null,
    IDownloadTransport transport = null, IContentHasher hasher = null);
static UniTask<RemoteBundleAssetSource> InitializeAsync(
    ContentEnvironments environments, /* …same optionals… */);   // env-selected CDN origin
static UniTask<ContentDeliveryInitResult> InitializeWithFallbackAsync(
    RemoteContentConfig remoteConfig, ContentServiceOptions options = null, CancellationToken = default);
// async, fail-soft boot: resolves the catalog (RemoteCatalogResolver) then registers the source +
// installs runtime wiring; returns { Success, RemoteBundleAssetSource Source, CatalogSource Origin, Error }
// so a consumer never touches the sync ContentCatalogService.
```

**Phased preload — `RemoteBundleAssetSource`:**
```csharp
UniTask<SchedulerResult> PreloadAsync(AssetPhase | int maxPhaseInclusive);  // bring content up to a phase onto disk
UniTask<SchedulerResult> PreloadAsync(AssetPhase | int maxPhaseInclusive, IProgress<SchedulerProgress> progress, CancellationToken = default);
// concurrent (scheduler) fetch + retry with byte-level aggregate progress; the no-progress overloads route here too.
// A bundle that fails is no exception: look at Failed / Failures of the result
UniTask PreloadPhasesSequentialAsync(AssetPhase | int maxPhaseInclusive);  // phase-by-phase, each gated on the last
```

**Closing a source — `IClosableAssetSource`, for example `RemoteBundleAssetSource`:**
```csharp
UniTask CloseAsync();              // for good: stops downloads, waits for what Unity works on, gives back all bundles
string  ReasonToStayOpen { get; }  // why CloseAsync would refuse now (a scene is in use); null = it would not
bool    IsClosed { get; }          // from the call of CloseAsync on. To go back to its content, make a new source
// A load on a closed source fails with an ObjectDisposedException that says so. Assets that somebody holds live on.
// The source that the AssetManager asks is closed by ReplaceSourceAsync (§8).
```

**Scenes from bundles — `ContentSceneLoader` / `RemoteBundleAssetSource`:**
```csharp
// Load a scene packed in a content bundle: provisions + loads its bundle, then drives SceneManager by the
// in-bundle scene path. The handle owns the bundle reference until the scene is unloaded.
static UniTask<LoadedContentScene> ContentSceneLoader.LoadSceneAsync(
    RemoteBundleAssetSource source, AssetAddress sceneAddress, LoadSceneMode mode = Single);
// LoadedContentScene: Scene, ScenePath, IsValid; UnloadAsync() (unloads scene + releases bundle), ReleaseBundleOnly()
// Low-level seam: source.AcquireSceneBundleAsync(addr) → SceneBundleTicket (Token, ScenePath); source.ReleaseSceneBundle(ticket)
```

**Bundle-packed SpriteAtlases — `SpriteAtlasBinder` (static):**
```csharp
static void Enable(Func<string, AssetAddress> resolveAddress = null);  // hook SpriteAtlasManager.atlasRequested
static void Disable();                                                 // default resolver: address == atlas tag
// On a late-bound atlas request it loads the atlas (Include-in-Build off, packed into a bundle) via AssetManager
// under the SpriteAtlasBinder.AtlasLoader owner and hands it to the engine callback. When it does not come, the request
// stays open, and the log says it like for any other load (§7). An atlas that no source has is a warning, also when the
// log has said already what its bundle lacks.
```

**Download policy — `DownloadSchedulerOptions` / `DownloadSpeedMeter`:**
```csharp
// split retry: transient-network vs integrity(corrupt) get INDEPENDENT budgets/backoffs + a stall watchdog
int      MaxItemRetries;         TimeSpan RetryBackoff;          // transient (timeout/reset/5xx), exponential
int      MaxIntegrityRetries;    TimeSpan IntegrityRetryBackoff; // corrupt bytes (hash mismatch / decompress), fixed
TimeSpan StallTimeout;           // per-attempt watchdog: no byte arrives in the window → cancel + retry as transient
Func<Exception> FindObstacle;    // asked before each attempt, null = nothing is in the way. For example: the device has left its Wi-Fi
scheduler.SlowDown();            // from now on one bundle after the other
DownloadSpeedMeter SpeedMeter;   // fed the aggregate bytes/sec each time that a bundle is finished or has failed

// SchedulerProgress: Completed, Failed, Total (bundles); BytesProvisioned (also of bundles on their way), TotalBytes (0 =
//   not known); Fraction = 0 to 1 for a loading bar. None of them goes back.
// SchedulerResult: Succeeded, Failed, BytesProvisioned, Paths; Failures = each bundle that failed, with its last error.

var meter = new DownloadSpeedMeter(slowThresholdBytesPerSecond);
meter.RatingChanged += r => ...;  meter.BadDetected += ...;  meter.GoodDetected += ...;   // fire on transitions only
meter.Sample(bytesPerSecond);              // or meter.Sample(elapsedSeconds, cumulativeBytes) with CheckInterval
```

**Residency under memory pressure — `AssetManager` + `ContentDeliveryRuntime`:**
```csharp
ContentDeliveryRuntime.Install();          // idempotent host (session and bootstrap call it): frame pump + Application.lowMemory
AssetManager.DeferredUnloadFrames = 2;     // opt into a grace window before unload
// On Application.lowMemory the host calls AssetManager.HandleLowMemory() → flush deferred residency + sweep + GC.
```

**Diagnostics — `ContentMemoryReporter`:**
```csharp
static ContentMemoryReport Capture(bool deep = false);   // deep also measures runtime memory via the Profiler
// report: TotalLoadedAssets/Bundles, ref-count + size roll-ups, ByLoaderTotals, ToString(), ToJson()
```

## Setup / wiring

`AssetManager` is a static seam and `ContentCatalogService` is a plain C# singleton — the core needs
**no MonoBehaviour**. The lifecycle is: author + build content in the editor, then open **one
`ContentSession`** at app startup before the first load (§3).

There is one engine-lifecycle host, `ContentDeliveryRuntime` (a hidden `DontDestroyOnLoad`
`MonoBehaviour`, installed idempotently by the session and by `ContentDeliveryBootstrap`): it pumps the
deferred-unload queue each frame, forwards `Application.lowMemory` to `AssetManager.HandleLowMemory`, and tells
the session that the app goes into the background. Without a session it is only needed when you set
`AssetManager.DeferredUnloadFrames > 0` or want the low-memory hook. `ContentCatalogService`-only apps can call
`ContentDeliveryRuntime.Install()` themselves.

### 1. Author content (editor)

Create the ScriptableObjects (both under the `PFound/Content Delivery/` create menu; place them
anywhere under `Assets` — the pipeline finds them via `AssetDatabase`):

- **`AssetGroup`** — one per logical bundle. Set `BundleName` (defaults to the asset file name), `Folder` (on the server),
  `Distribution`, `Packing` (`PackTogether`/`PackSeparately`), `Phase`, an optional
  content-`Pack` id, `ExcludeInProduction`, and the `Entries` (each an asset + stable `Address` +
  free-form `Labels`). `Distribution` says what an app has from the store: a `Local` group ships inside of it, a
  `Remote` one lies only on the server. Both are published, so both can change without a new app. `Phase` says when
  a preload brings the bundle (a Local one only to an app that does not have it inside), and what this one needs
  comes along: a bundle of common files comes with the earliest phase that needs one of them. A build stops when two
  of its bundles would have the same name, and capitals make no difference; with `PackSeparately` the name of a bundle
  is `<BundleName>/<Address>`. `Folder` is only for people who look at the server: it can lie in another one
  (`Places/Forest`), groups can share one, and without a word there it is the bundle name. Another folder is another
  address, but no device downloads again because of it. Two switches decide where files lie (§2):
  - `CollectsShared`: the bundle of this group also takes the common files, for a Local group those that Local
    groups need, for a Remote one the others. Only one group of a build can do that.
  - `MediaApart`: pictures and sounds go into a second bundle `<name>_media`. After a change of a prefab the app
    then loads only the small bundle again. Not with `PackSeparately`.
- **`CatalogEditorConfig`** — the "how" of a build, centered on the `OfflineBuild` switch: it is for an app
  without a server, every group ships inside of it and nothing is published. Carries `BuildPlatform`, `Mode`
  (`Development`/`Production` — Production drops `ExcludeInProduction` groups), `GameId`, the shared
  `Environments` + `ActiveEnvironment`, the `UploadAfterBuild` gate, and catalog versioning:
  `BuildNumberOverride` (empty = auto-increment last+1; a number forces the next build #, clamped to
  ≥ last), `ReuseLastBuildNumber` (build again under the last number; the override is ignored; not for a publish,
  see "What an app in the store gets" in §2) and a button that sets the number back to 0. `CatalogFileName()` =
  `catalog_<gameId>_v<appVersion>_b<build>_<dev|prod>.lzma`, the build adds the hash; `ToRemoteConfig()`
  produces the runtime `RemoteContentConfig` so build and runtime never drift. (Set-selection — the old
  `Scope`/`GroupsToBuild` — moved OUT to `ContentBuildManifest`.)
- **`ContentBuildManifest`** — the "what" of a build: the curated, set-based build **entry point**.
  `Sets` (each a `ContentSet{ string Id, List<AssetGroup> Groups }`) + `AlwaysIncluded` core groups.
  `ResolveGroups(mode, setId)` = union of all sets (`AllSets`) or one named set (`SingleSet`), each
  ∪ `AlwaysIncluded`. The `Build` button resolves the scope and hands it to `CatalogEditorBuildRunner`;
  the shared runner applies the Production `ExcludeInProd` filter (§`config.Mode`) and stamps the
  dev/prod posture into the catalog content as `buildMode`. Generic — a plain `string Id` set key, no
  game vocabulary (a game project maps its own ids onto `ContentSet.Id` in its own layer).

The inspectors of these assets validate all the time and show what is wrong in red. Two of the errors are about
apps that build without a complaint and then miss content: a **group whose asset was deleted** but is still
named in a set, and a **missing or damaged catalog inside of the app** for the platform (in the manifest always,
in the config while `OfflineBuild` is on). Both read it the way the app does and name the file that does not open.
A third one is about a publish: the next catalog would **not get a higher build number** than the last one or than
the one inside of the app. A fourth one is about a server of your own on this machine: its files would lie in a folder
that **every start of an app deletes** (§2).

**Authoring-inspector convention (Odin selector is broken on this Unity):** the Odin enum/dropdown
selector window throws `MissingMethodException` when clicked on this Unity version. So EVERY dropdown in
a ContentDelivery authoring SO (`Mode`, `Selection`, `Distribution`, `Packing`, `Phase`, `BuildPlatform`,
`ActiveEnvironment`, `SelectedSetId`) uses `[CustomValueDrawer(nameof(DrawX))]` + a one-liner over Unity's
native IMGUI popup (`EditorGUILayout.EnumPopup` / `EditorGUILayout.Popup`) — never a plain Odin enum field
or `[ValueDropdown]`. Add new dropdowns the same way.

### 2. Build (editor)

Run a menu item under `PFound/Content Delivery/`:
- **`ContentBuildManifest` → Build button** — the authored path: pick `AllSets` or a `SingleSet`, hit
  Build. This is the normal way to build a set-scoped (or hub-wide) catalog.
- `Build Content (All Groups)` — raw "build every project group" debug shortcut (`ContentDeliveryMenu`).
- `App Build (from Catalog Editor Config)` — config-driven (`CatalogEditorBuildRunner`, all project
  groups), honoring the offline switch + upload gate; `App Clear Embedded Package` clears the staged
  StreamingAssets content. (The old `Selected Groups` / `Production` menus were removed — set-selection
  is the manifest's job, and Production is now `CatalogEditorConfig.Mode`.)
- `Plan Content (All Groups, No Build)` — opens the list of what would lie where, without a build.

The build runs on the **Scriptable Build Pipeline** (`BundleBuildPipeline` → `ContentPipeline`):
it gives every file its bundle, and each bundle output is content-addressed by its hash. Output goes to
`<project>/ContentBuild/`. Remote bundles are LZMA-compressed for transfer by default
(`BundleCompression.Lzma`, Unity-uncompressed underneath); the runtime decompresses. Local bundles are
always `BundleCompression.None`, also on the server: the app opens its own where they lie, and the hash of the
stored bytes has to be one name for both.

**In which bundle a file lies.** The files of a group need other files: a prefab its materials, a material its
pictures and its shader. Left alone, Unity packs a copy of such a file into every bundle that needs it. So the
build first asks Unity's pipeline which file needs which, and then gives every file one place (`BundlePlanner`):

| The file | Its bundle |
| --- | --- |
| It has an address | The one of its group |
| It has none, and one bundle needs it | That one |
| It has none, and two or more bundles need it | A shared bundle |
| The same, but it needs a file with an address itself | The one of that file, so that two bundles never need each other |

- There are two shared bundles, each only when there is something for it. `shared_local` is Local and has the
  common files that a Local bundle needs. `shared` is Remote and has the others, also one that needs a file with an
  address in a Local bundle. So the app does not carry what only Remote groups share. A group with
  `CollectsShared` takes the place of the one of its own kind.
- With `MediaApart` the pictures and sounds of a group lie in `<name>_media`. For the table both bundles count
  as one, so what only this group needs is not shared.
- A file without an address has no line in the catalog. Its name in the bundle is its GUID, so moving it changes
  no bundle.
- Scripts and the parts of Unity itself (for example the material `Sprites-Default`) cannot be shared. They lie
  beside the files that need them, or in a bundle that is always open with these. The list names the copies.
- The same content always gives the same bundles, in whatever order the groups and their entries stand.
- A bundle does not say which Unity has made it (`ContentBuildFlags.StripUnityVersion`). With the version in it, each
  patch of Unity would give every bundle another name, and every player would load everything again. Unity
  [says](https://docs.unity.com/en-us/engine/6000.3/script-reference/unityeditor/buildassetbundleoptions/assetbundlestripunityversion)
  that opening a bundle does not depend on it. A Unity that writes the content itself in another way still gives other names.

**What stops a build.** The error names the group and the file and says what to do:
- an entry without a file or without an address, or with something a bundle cannot hold (a script, a folder)
- one address twice, or one file twice: a file has one place and one address
- a scene in one bundle with other files: Unity does not pack that
- a second group with `CollectsShared`; `CollectsShared` or `MediaApart` together with `PackSeparately`
- an entry with nothing in it for an app (a file that Unity does not know, an asset whose script is only for the
  editor), and a group that was deleted but is still in the call
- two bundles with the same name, also when only the capitals differ or one name is the folder of the other. Two
  groups with one bundle name do not become one bundle: put the entries into one group
- two bundles that would get one name on the server, two folders there that differ only in capitals, and a group in the folder
  `Catalogs`
- bundles that need each other in a circle: the app could open none of them. The error names for every step the
  two files that are the reason
- a file that Unity has packed into two bundles all the same, or something that a file needs and that is in none.
  The build looks for both in what was written, so this also finds a mistake of the plan

The inspectors show the first four before a build.

**The list.** Every build writes `ContentBuild/content-<platform>.txt`: each bundle with its size, the phase that
brings it, the bundles it needs, its files by size, who needs the common ones, and what still lies in more than one
bundle. It also names a Local bundle that does not open without the server because it needs a Remote one. It has no
dates in it, so two of them can be compared. The same as data is `ContentBuildReport.Layout`. A game can also ask
without a build, for example in a test:

```csharp
ContentLayout layout = BundleBuildPipeline.Plan(groups);
Assert.IsFalse(layout.Needs("forest", "seaside"));   // the bundle name of a group, or of a bundle; also through a third one
Assert.AreEqual("shared", layout.BundleOf("Assets/Art/Grass.mat"));
```

Like a build, `Plan` saves all open changes of assets, and Unity can unload the groups meanwhile. Load them again
before you use them once more.

**Where an app finds a bundle.** `BundlePlaces` looks in this order, and everybody asks it, so there is no second way:

| Place | Folder | Name of the file |
| --- | --- | --- |
| In the app | `StreamingAssets/PFoundContent/AssetBundles/<platform>/` | `<hash>.bundle` |
| Among the downloads | `ContentPlatform.DownloadsFolder()` | `<hash>`, for an LZMA bundle the hash of what is unpacked |
| Missing: the server has it | `<origin>/AssetBundles/<platform>/<Folder>/` | `<bundle name>_<hash>` |

- What lies in the app is known from the catalog inside of the app alone: its Local bundles. In a catalog from the
  server the same mark only says that the newest app has the bundle inside. An older one downloads it.
- A bundle in the app is opened there and never copied. Unity can do that on Android too, where the folder lies in the
  package of the app (`jar:file://…`). The ending is for Android: its build stores a file with `.bundle` as it is.
  Others it squeezes, and what is in them loads more slowly.
- .NET finds no file in that package. So nobody looks whether a bundle of the app is there, and its size comes from the
  catalog.

**The folder for downloads** holds what came from the server, bundles and catalogs. It is not part of the backup of the
device: Android stops backing up an app with more than 25 MB, and then the save of the player is lost with it. On Android
it lies in the folder for such files (`getNoBackupFilesDir()`), on iOS below `persistentDataPath` with the mark for it,
elsewhere below `persistentDataPath`; in each of them `PFoundContent/<platform>/`. The two folders of earlier versions
(`persistentDataPath/AssetBundles`, `persistentDataPath/PFoundContent/cache`) are deleted when they are found, with a line
in the log. So `file://{persistentDataPath}` is no address for a server of your own on this machine: its files would lie in
the first, and the config shows it in red. `file://{persistentDataPath}/server` is one.

**What an app in the store gets.** With a new catalog it downloads each bundle whose hash it does not have, a Local one
like a Remote one. The list says how much that is: compare it with the one of the app. A bundle can have a new hash
though nobody has changed the assets of its group:
- a file that it shares with others has changed
- a group begins to use a file that only one bundle had, or stops: the file moves to a shared bundle, or back
- a group uses a shader of a shared bundle in a new way: Unity packs it with the variants of all its users
- a group goes from Local to Remote, or back: only a Remote bundle is packed with LZMA, so the two are different files

Before a publish:
- **The number.** An app tells by the app version and the build number in the name of a catalog which one is newer, and
  it does not take an older one than its own. So a catalog that is published without a new app must have a higher number
  than the one inside of the newest app. Each build raises it, unless `ReuseLastBuildNumber` is on or a
  `BuildNumberOverride` is not higher. It lies in the config, so a button or an older file out of git can set it back. The
  config says all of this in red, except for an offline build. It compares with the last build and with the catalog in the
  folder inside of the app. What the app in the store has it does not know.
- **New code needs a new app.** A bundle only names the scripts that its prefabs use, the app has to bring them. So a
  publish is for the apps of one version, the one in the Player Settings: each version has a pointer of its own on the
  server, and a session asks for the one of its app. The apps of other versions keep what they have. With the older ways
  to start (§3) all apps that ask one server address get the same catalog, whatever their version is.
- **Going back.** When a publish was a mistake, put the pointers of the one before it on the server again. The devices follow
  in their next start, and what they have of the mistake is deleted. Older than the app itself they never go.
- **Nothing is deleted on the server.** An upload only adds files. Those of an earlier publish are still wanted: by the
  pointers of other versions, and for going back.
- **Apps from before this version of the module** must never get a catalog of this one, for example because the new app
  asks another server address. They ask for the general pointer, and they look for every Local bundle inside of themselves
  and never on the server.

**The catalog is a single binary `.lzma` file.** `CatalogEditorBuildRunner` is the one and only catalog
producer (`BundleBuildPipeline` builds the document in-memory but writes no catalog file). Its name
carries every metadata token, hash last:
`catalog_<gameId>_v<appVersion>_b<build>_<dev|prod>_<hash>.lzma`, and the same metadata is serialized
inside the catalog content (`CatalogBinary` v4) — both filled from the one `CatalogEditorConfig` source,
so name ⇄ content can't diverge. The **same** `.lzma` bytes are staged into the folder inside of the app
(embedded) and `publish/` (remote/CDN); there is **no `.json` catalog anywhere**. `publish/` gets **every** bundle
for upload, and the **Local** ones ship inside of the app too. After an offline build `publish/` is empty. The sizes of
the bundles stand at the end of the binary form: an app with an earlier reader passes over them, and a catalog without
them is still read.

**The folder inside of the app** is `Assets/StreamingAssets/PFoundContent/AssetBundles/<platform>/`. Only
`ContentPlatform.GetEmbeddedAssetBundlePath()` says so: the build fills this folder, the catalog is read from
it, and the bundles are opened in it. Never spell the path a second time. When two places disagree, Local bundles
are missing on a device, and the editor does not show it. The bundles that ship wait in `ContentBuild/app/` until the
package is made, outside of `Assets`, so that none goes into the app twice. One that is missing there stops the
build. After a build the folder holds exactly that build: its bundles that ship, its catalog and the pointer.
Everything else in it is deleted (`FolderSweep`), so do not keep files of your own there.

Earlier versions of the module left Local bundles in two more places. Nobody opens them any more, and every app would take
them along. So a build deletes them, and so does "App Clear Embedded Package": all files that lie right in
`StreamingAssets/PFoundContent/`, and each folder in `StreamingAssets/AssetBundles/` that holds an
`embedded-catalog-pointer.txt`, for all platforms. Other folders there are not touched.

**What the server has.** At the top only folders and the pointers, however many groups there are:

```
AssetBundles/<platform>/
  Catalogs/catalog_….lzma            every catalog
  <Folder>/<bundle name>_<hash>      every bundle, in the folder of its group; the shared ones in a folder of their own
  remote-catalog-pointer….txt        their place never changes
```

The catalog names the folder of each bundle, after the sizes, and `AssetBundleLayout.NameOnServer` makes the path of it. What cannot
stand in an address becomes a `-`. A catalog without folders is from an earlier build: its bundles lie at the top, with the hash
alone as the name. **An app with an earlier version of the module** finds neither a catalog in `Catalogs/` nor a bundle in a
folder. It keeps what it has, so new content for it has to be built with its own version of the module.

**Pointer files** name the catalog, so the runtime never predicts the hash-stamped name:

| File | Lies | Who asks for it |
| --- | --- | --- |
| `embedded-catalog-pointer.txt` | In the app | Every way to start |
| `remote-catalog-pointer-<app version>.txt` | On the server | The sessions of the apps with this `Application.version` (§3) |
| `remote-catalog-pointer.txt` | On the server | The older ways to start, whatever the version of the app is |

A build writes both remote ones into `publish/`, and they are uploaded LAST. What a session does with the answer stands in
§3. The older ways go through `RemoteCatalogResolver`: it reads the catalog inside of the app first
(`EmbeddedCatalogReader`) and then asks the server which one is the newest (`CatalogAcquirer`):

| What happens | What opens |
| --- | --- |
| There is no server address | The catalog inside of the app. Nobody is asked |
| The server names the one inside of the app | That one. Nothing is downloaded |
| The server names another one | The other one, from the cache or from the server |
| The server names one that is older than the app | The one inside of the app, with a warning |
| No answer in time, no such file or a damaged file | The one inside of the app, with a warning that says what happened |
| One of these, and the app has no catalog inside | Nothing: the result is a failure with the reason |

The pointer of the server may only name a file, never a path: the app looks for that file in its cache and
writes it there. A pointer with a path (`../save.dat`) counts as one that names no catalog.

The app says how long such a start waits for the pointer and then for the catalog:
`ContentServiceOptions.PointerTimeLimit` and `CatalogTimeLimit`, 10 seconds each without a value. With a limit of nothing or
less the server is not asked, and `TimeSpan.MaxValue` is no limit.

A catalog from the server or the cache opens only when it is the one that was built, also one that the app names itself
(`InitializeAsync` with a `catalogUrl`). The hash in its name is of all its bytes, and its `ContentHash` is of the
bundles it names. One without a single bundle is no catalog: the Wi-Fi of a hotel answers every question with a page of
its own, also in JSON. A damaged download counts as no answer and is never kept. The copy in the cache only saves a
download, and it gets its name when all of it is written. A damaged copy is fetched again in the same start, and when
the new one cannot be written (a full disk), the catalog opens all the same. Both are a warning. A damaged catalog
inside of the app counts as "not there". Every miss inside of the app is a warning with the path.

The build opens its own catalog like that too, before it replaces the last one: a catalog that no app would take stops
the build. So does a build whose groups are all empty.

### 3. What one start does

An app opens one `ContentSession`, behind its loading page and **before** anything is loaded by address:

```csharp
ContentSession session = await ContentSession.OpenAsync(new ContentSessionOptions { Origin = "https://cdn.example.com/game" }, ct);
UpdateOutcome outcome = await session.UpdateAsync(loadingBar, ct);   // ct: Application.exitCancellationToken
Debug.Log(outcome);
session.Use();                                  // from now on addresses can be loaded

// Later, in every start with content from the server (session.IsFromServer), one of these two:
session.Works();                                // the first screen stands
await session.UseContentOfTheAppAsync();        // it does not. Behind the loading page, then open the first screen again
```

`OpenAsync` looks what this device has: the content inside of the app, and what has come from the server before.
`UpdateAsync` asks the server and loads what is missing. The server has 5 seconds to name a content (`AnswerLimit`), and the
app waits 15 seconds in all (`TotalLimit`). `Use` takes the newest content that is whole. The session stays with it, and what
comes later is for the next start. The two that wait only throw when they are cancelled. The token given to `UpdateAsync` is
for this call: what still comes quietly after it ends with `CloseAsync` or with the app, in the editor when Play is stopped.

| What happens | `outcome.Result` | What the app opens with |
| --- | --- | --- |
| The server names the content that is here | `NothingNew` | That one, after one request |
| It names another one, and all of it comes in time | `Loaded` | The new one. Only its catalog and the bundles that are missing have come |
| It does not come in time | `NotInTime` | What the device has. The rest comes quietly, one bundle after the other (`session.Loading`), for the next start |
| It names one that is older than the app | `TooOld` | The content of the app |
| It names one that has not worked on this device | `KnownAsBad` | The last one that has worked |
| It names one for another version of the app or another platform, or no catalog | `Refused` | What the device has |
| It does not answer in time, or nobody has published for this version of the app | `NoAnswer` | What the device has |
| There is no connection, or only mobile data and that is not allowed (`MayUseMobileData`) | `NoConnection`, `MobileData` | What the device has, at once |
| There is no room, or something else goes wrong | `NoRoom`, `Failed` | What the device has. The bundles that have come stay, so the next start has less to load |
| There is no server address, or the open project is the content (§5) | `NotAsked` | What the device has, or the project |

A file gets five attempts, and two when its bytes are wrong. An attempt is over when no byte has arrived for 10 seconds.
Before each one the session looks whether the device is still on its Wi-Fi. The bar goes from 0 to 1 by the bytes and never
back. It stands still while only the server is asked. An error that the bar itself throws is in the log once, and the loading
goes on without the bar. In the address `{PROJECT}` (the name of the product), `{persistentDataPath}` and
`{streamingAssetsPath}` are replaced.

**New content has to show that it works.** With a mistake in it the first screen may not open, or the app even ends, and the
player cannot repair that. So a start with content from the server counts against it until the app says `Works()`:

- After two starts without the word the device gives the content up. It takes the last one that has worked, or the one of the
  app, and never loads the other one again. A content that has worked before has four starts, because then something else is
  to blame more often. A start that ends in the background counts half. The session hears of that itself.
- Often only a file on this device is damaged. So the start after one without the word compares all files of the content with
  their hashes, and a damaged one comes again.
- `UseContentOfTheAppAsync()` gives the content up at once. When a file was to blame, it gets another start with a new one. The
  game calls it when a load has failed (`AssetManager.LoadFailed`) or the first screen does not come for a long time. What has
  to be given back before it, and what it refuses: §8.
- For the content of the app nobody has to say anything. An update of the app brings its own, and all others are forgotten.
- An app without content inside has nothing to go back to. So it gives nothing up as long as there is nothing else to take. Its
  first start has no content yet (`HasContent`): then `UpdateAsync` waits for all of it, however long that takes, and when it
  fails `Use` returns false and the log says why. Show a page that says so, and call `UpdateAsync` again.

**Without `MayUseMobileData` nothing comes over mobile data**, also no bundle that somebody needs while the app runs. That
happens when a file of the content in use was damaged: its load fails until the device is on Wi-Fi again, so the game gives
the content up, and a next start on Wi-Fi loads that file.

`Works()` also deletes the downloads that no start needs any more, but only when the server has answered in this session: a
part of what it wants can have come in an earlier one. The first start of another version of the app does not wait for an
answer. No start of that version has loaded anything yet, and the server says 404 until somebody publishes for it. What the
device knows about its contents stands in a small file among the downloads, `installed-content.txt`. A start without news
does not write it, only the first one of another version of the app does. With a download that has worked before, an empty
file `installed-content.begun` lies beside it from `Use` to `Works`.

**A pack comes when somebody asks for it.** Groups with the same `AssetGroup.Pack` make one, with `Distribution` Remote it is
not inside of the app. A content is complete without the packs that the device does not have, so no start waits for them:

```csharp
if (!session.HasPack("Seaside")) outcome = await session.LoadPackAsync("Seaside", bar);   // while the app is in use, after Use
foreach (string pack in session.PacksToLoad) session.LoadPackAsync(pack).Forget();         // in every start, and when the line may be back
```

- `HasPack` looks whether all of it is here. Ask it before anything of the pack is loaded by address: such a load would wait for
  the network and could fail like any other. It is also true for a pack that lies in the app, and for a name that the content
  does not know.
- `KnowsPack` says whether the content has a pack of this name at all, here or not. Ask it before a pack is offered or sold: for a
  name that nobody has published `HasPack` is true and `SizeOfPack` is 0, as for a pack that lies in the app.
- `SizeOfPack` says how many bytes of it are downloads, from the catalog and without the network, for a button that says how big
  the download is. It stays the same when a part or all of it has come. 0 means that there is nothing to load or that nobody
  knows: then show no size.
- `LoadPackAsync` never throws and never harms the content. It ends with an `UpdateOutcome`: `Loaded` or `NothingNew`, or the
  reason. The bundles that have come stay. The bar counts the whole pack, so the next call goes on where the last one was. A
  second call for a pack that is on its way waits for that one.
- What was asked for once is wanted until somebody gives it up. It stands in `asked-packs.txt` among the downloads, also after an
  update of the app, and in `PacksToLoad` until it is here. The session does not load it by itself, because the app knows better
  when.
- `GiveUpPackAsync` takes a pack off the device to make room. `HasPack` says no at once, nothing brings the pack by itself any more, and
  `LoadPackAsync` brings it again. Its bundles are deleted in every form that the device has (the content inside of the app can
  name an older one), but none that something else needs. A bundle that is open stays until it is closed, or until the next
  start. When the app ends in the middle, the next start goes on: a pack is whole or gone. The content stays complete, and no
  other one waits because of it. `CanGiveUpPack` says whether there is something to win: never for a pack that the app has inside, also not
  when newer content brings it in another form. A pack that was given up and that a later version of the app has inside is not given
  up any more. `IsGivenUp` is for an app that brings packs on its own account: it must not bring that one.
  Two gaps are known. On a full device there is no room to note it before the first file is deleted, so when the app ends before that,
  the pack comes back. And a damaged `asked-packs.txt` forgets what was given up and what was asked for: the module loads
  and deletes nothing because of that, but an app that goes by `IsGivenUp` brings its pack again.
- Newer content is only ready with the packs that the device has in the present one, so an update takes none away. Those
  that were asked for and are not here do not hold it up. A pack can also come while newer content waits for the next start.
  Then that content waits until it has its own form of the pack: without internet the device stays with the content and the
  pack it has, and the next start with the server loads what is missing.
- So publish all bundles of a pack before the catalog. When one is missing on the server, a device that has the pack stays with
  its present content. Each start tries again and ends with `Failed` and the name of the bundle, until the bundle is there or
  a newer content is published. Devices without the pack take the update all the same.
- Nothing outside of a pack may need a file in it, or every start needs that bundle. `BundleBuildPipeline.Plan` shows that.

An app has one session at a time, because both would write that file. A second `OpenAsync` throws an
`InvalidOperationException` until `CloseAsync` has ended the first one. That is for an app that begins anew without ending.

**An app that is not ended for days** hears of nothing new by itself. When it has been away for long it asks once more, with the
session that is open. Nothing changes on the screen by that, and the loading is as quiet as after a start that was too short:

```csharp
await session.UpdateAsync();                    // whatever comes of it
if (session.IsAnotherWaiting)                   // newer content is whole here, or the owner has gone back
{
    // At a moment that suits the player: the loading page over all, the screen away with what it held (§8), then
    await session.CloseAsync();
    // and the start from above once more, from OpenAsync to Works.
}
```

It is also true when the app has its own content in use although a good download is here: a newer one did not work and was thrown
out, or a file was missing at the start and has come since. `IsAnotherWaiting` is not the same as the outcome: what came quietly some time ago is `NothingNew` for the server, and it still
waits. Packs that were on their way end with the session, and `PacksToLoad` of the next one names them.

**The older ways to start** know nothing of all this. A new content is in use as soon as its catalog is here, its bundles come
when somebody needs them, and the next start takes it again, also when it is broken. Both ways register a
`RemoteBundleAssetSource` as the content of the app (§4), and what the app has inside is opened there:

```csharp
var server = new RemoteContentConfig("https://cdn.example.com/game", ContentPlatform.ActivePlatformFolder(), catalogFileName: null);

// The newest content: the catalog that the server names, or the one inside of the app when the server does not help (§2).
ContentDeliveryInitResult start = await ContentDeliveryBootstrap.InitializeWithFallbackAsync(server);
if (start.Success) await start.Source.PreloadAsync(AssetPhase.Essential);   // downloads only what is missing

// Or the content that the app was built with. The server is only asked for bundles that are missing.
RemoteBundleAssetSource source = await ContentDeliveryBootstrap.InitializeAsync(remoteBaseUrl: server.ResolveContentUrl());

// then, anywhere:
AsyncAssetLoadHandle<Texture2D> handle = AssetManager.LoadAssetAsync<Texture2D>("ui/hero");
Texture2D tex = await handle;
// ...
handle.Release();
```

An overload of `InitializeAsync` takes a `ContentEnvironments`: the origins by name, and which one is active. It makes the
folder on the server out of the origin by itself. For app-owned catalog control,
`ContentCatalogService.Initialize(name, catalog, options)` (you deserialize the `Catalog`), or
`ContentCatalogService.AcquireCatalogAsync(remoteConfig, options)` (fail-soft, §2), then
`DownloadCatalogContentAsync(...)` to provision the missing bundles up front.

The `IContentHasher` you pass, to them or to a session, must match the hasher the catalog was **built** with (default
`XxHash3ContentHasher`).

### 4. The IAssetSource chain (resolution order)

`AssetManager` resolves an address by asking its sources one after the other and taking the first
non-null result; a `null` from a source lets the next one try, and a miss is never cached (stays
retryable). `AssetManager` alone decides the order, by the **place** a source is registered for
(`AssetSourcePlace`), not by the time:

```
Override  ← tools and tests that swap or slow down single assets; nobody in an app
Project   ← EditorAssetSource, the open project, while the editor fast-path is on (§5)
Content   ← RemoteBundleAssetSource (ContentSession, ContentDeliveryBootstrap), and every source registered without a place
Fallback  ← ResourcesAssetSource, built in (Resources.LoadAsync by address)
```

Of two sources in the same place the one registered later is asked first.

`RemoteBundleAssetSource` resolves through the `Catalog`, provisions the owning bundle **and its full
dependency closure** (`GetBundleClosure`, dependencies-first) via `BundleProvisioner`
(in the app, or among the downloads, or download → hash-verify → LZMA-decompress), loads them ref-counted
through `LoadedBundleRegistry`, and pulls the asset out by its in-bundle name (including `main[sub]`
sub-asset selectors for sprite-in-atlas / mesh-in-fbx). An address unknown to the catalog returns
`null` so the fallback can serve it. So does one whose bundle came without the asset, or with it as another
type. When no other source has it either, `LoadFailed` and the log say what the bundle lacks (§7).

**All who ask for a thing share it** (`SharedLoads`). That many ask at once is the normal case, not the exception:

| What happens | What follows |
| --- | --- |
| Many ask at the same time for one address, or for assets of one bundle | One load, one download, one opening. Each request has a reference of its own, from the moment it asks |
| The load fails | All who wait get the error, and nothing is kept: the next request tries again. How the game and the log hear of it: §7 |
| Somebody unloads while it still loads | His handle ends without an asset (`Failed`, no `Error`). When nobody else waits, the asset is released as soon as it is there |
| An owner has asked twice and calls `UnloadAsset` once while it still loads | Both handles get the asset, and he holds one reference. `Release()` ends the handle that it is called on |
| An address is asked for as another type than it is loaded as | `null`, no reference, and an error in the log that names both types. A base type is fine |
| A bundle fails after some of its dependencies were opened | They are given back |
| A source cannot release an asset | An error in the log. The asset counts as released all the same, and the others are released too |
| Unity cannot open the file of a bundle | An error with the name, the path and what became of the file. A download that is damaged or cannot be read is deleted, so the next request fetches it again. A file with the right bytes stays: Unity had another reason and says it in the log, for example that a bundle with this name is open already. Such a file is tried again when a bundle was closed since, or when the log would tell it again (§7). Until then every request gets the same error at once: Unity writes an error of its own for each try. Nothing inside of the app is ever deleted. When its file is damaged, the error says that the app itself is. In an Android app nobody can check that, there the error names both reasons |

**Never ask for a component.** A bundle finds an asset by its main type only, so `LoadAssetAsync<Transform>`
returns nothing in a build, while the open project finds it. In the editor and in development builds this is an
assertion. Load the `GameObject` and take the component from the instance.

### 5. Editor fast-path (iteration)

`EditorFastPathMode` (`[InitializeOnLoad]`, toggle at `PFound/Content Delivery/Editor Fast-Path
(project assets)`, `Enabled` persisted in `EditorPrefs`, default **on**) registers an
`EditorAssetSource` (built from `EditorAddressMap.Build()`) for the place `Project`, so Play mode
loads live project assets instead of yesterday's built bundles, also when the app registers its content
later. It re-syncs on domain load, on entering Play, and on toggle. Turn it **off** to validate the true
built-bundle path before shipping, and do it before you press Play: a session that finds the open project when it opens
stays with it. Such a session asks no server and writes nothing.

### 6. When the network or the device does not help

A download has its name only when all of it is there and its hash is right. Until then it has `.part` or
`.tmp` behind its name, and nobody opens it.

| What happens | What follows |
| --- | --- |
| The server takes the request and says nothing, or falls silent in the middle | `UnityWebRequestTransport` stops a request for which no byte has arrived for 10 seconds (its constructor takes another limit). A slow server that sends something is not stopped. Neither is a request that waits for its turn: 6 at once ask one server, as on iOS |
| That, a line that breaks, a missing file, wrong bytes | A failed attempt. The unfinished file is deleted and the download begins again, as often as `BundleProvisioner` and the `DownloadSchedulerOptions` say |
| The app is closed in the middle | What is left is never used. The next preload or load of this bundle deletes it before it looks for room, and begins again |
| A bundle is missing and there is no server address | An error that says so, without further attempts |
| There is no room for all that is missing | Nothing is downloaded, and each missing bundle has failed with a `NotEnoughDiskCapacityException`. A bundle that is on its way already needs room only for the rest of it |
| The device gets full in the middle | The unfinished file is deleted. The same error, without further attempts |
| Some bundles of a run fail | The others come. The result names the failed ones with their last error, `PreloadAsync` also in the log (§7) |
| The caller cancels | `OperationCanceledException`, as soon as all downloads of the run have stopped. Nothing unfinished stays |
| The device refuses to delete a file that nobody needs, or to read or write the note about its contents | The app goes on without it. One warning with the path and the reason, once for each file while the app runs (`FileTrouble`). A damaged bundle that stays is not used: its content does not count as complete |

Whether there is room is only known beforehand when the catalog knows the sizes and the device says how much is
free. Otherwise the download begins, and a full device is noticed in the middle. Of an LZMA bundle the catalog knows the
packed size: whether it fits unpacked is seen when it has arrived.

A loading page can move while one large bundle comes when the transport tells what arrives
(`IDownloadProgressTransport`, the default one does). With another transport the numbers move at the end of each
bundle.

### 7. When a load fails

Most loads are started far away from the code that can do something about it. So the game hears of all of them in one
place:

```csharp
AssetManager.LoadFailed += (address, reason) => ...;   // reason is null when no source knows the address
```

- It is raised once for each load, however many wait for it, and before they hear of it. They get what they always get:
  nothing when no source has the asset, else the error.
- There is a reason too when a source knows the address and does not have the asset: its bundle came without it, or has it
  as another type. That is a mistake in the content or in the code, and a game that passes over an address that nobody
  knows must not pass over this one. Those who wait get nothing, and no error. Only `Resources` cannot say that it has the
  address as another type, so there this looks like an address that nobody knows.
- It is not raised for a load that was cancelled because its source was closed, for one that everybody gave back before it
  had ended, and for a request with another type than the one that is loaded already (that is an error in the log, §4). A
  source that gives up by itself with an `OperationCanceledException`, for example when a time of its own is over, has
  failed like any other.
- When a listener throws, that is in the log. The other listeners and those who wait still get the reason of the load.
- A listener that asks for the same address again at once can make a ring, because that load can fail at once too.

The log is written on the main thread, so it is kept short:

| What | What it says |
| --- | --- |
| A bundle that did not come, for a load or a preload | The whole story, once: its name, its place on the device, the address on the server, the last error |
| Each address that needed it | One line: `Load failed for '<address>' as <type>: the bundle '<name>' did not come.` |
| An address with another error | `Load failed for '<address>' as <type>:` and the error with its stack |
| An asset that its bundle does not have, or has as another type | One line: `Load failed for '<address>' as <type>:` and `The bundle '<name>' came, but has no '<asset>' as <type>: there is no '<asset>' in it.` |
| An address that nobody knows | Nothing, only `LoadFailed` tells it |
| A load that has failed while the content was changed (§8) | A warning with the error and its stack, because `LoadFailed` does not tell it. Nothing when a bundle did not come: it has told that itself, or it is one of the old content that nobody needs any more |

A game can ask again in every frame. So the same bundle or address is told again after 1 second, then after 2, 4, 8 and
so on, later once a minute, and the line counts what was left out: `(+57 since this was last said)`. When it has worked
in between, the next failure is news and is told at once. `LoadFailed` leaves nothing out. Measured with 240 requests for
120 addresses of one missing bundle: 121 messages with 133 lines and 17,000 letters. Before, with the story and a stack
behind each address, it was 1.4 million letters.

### 8. Changing the content while the app runs

A game finds out that its new content is broken and goes on with the one of the app, without a new start. With a session
that is one call, `UseContentOfTheAppAsync` (§3), and the table and the points below are true for it too. Whoever has
registered a source himself does it like this:

```csharp
void OnLoadFailed(AssetAddress address, Exception reason)
{
    AssetManager.LoadFailed -= OnLoadFailed;      // one change is enough
    ChangeAsync().Forget();
}

async UniTask ChangeAsync()
{
    loadingPage.Show();
    screenLoader.Dispose();                       // the screen goes and gives back what it held
    var next = new RemoteBundleAssetSource(...);  // is not registered: it takes the place of the other one
    await AssetManager.ReplaceSourceAsync(source, next);
    source = next;                                // the old one is closed for good
    OpenTheScreen();
}
```

| Who | What he gets |
| --- | --- |
| Asks after the call has begun | The thing of `next`, also for an address that was loaded before. He waits until the call is over |
| Still waits for a load of `old` | The thing of `next` too. An error of `old` is no failure any more |
| Holds a thing of `old` | He keeps it until he gives it back as always (`Release`, `UnloadAsset`, `Dispose`, `Destroy`). That never touches the thing of `next`. Whoever holds both gives back the old one first with `UnloadAsset`. So for one address use only one of the two, `Release` for each handle or `UnloadAsset` for each load: mixed, the thing of `next` can stay open |
| Holds a thing of a source that stands before `old` | Nothing changes for him: that one is still asked first |

- **What nobody holds is freed** by the call itself, with a garbage collection and `Resources.UnloadUnusedAssets`. That
  takes a moment (0.12 seconds in the editor with a small project), so the place for it is behind a loading page. What is
  given back later is free after the next `Resources.UnloadUnusedAssets`. Until then its memory is used twice.
- **The bundles of `old` are closed**, because Unity opens no bundle as long as one of the same name is open, also when
  the bytes are different ones. So `next` may be preloaded before the call, but nothing may be opened from it (a scene for
  example) before the call is over.
- **A scene out of a bundle** stops the change with an `InvalidOperationException`, and nothing has changed. Unity still
  reads from the bundle while a scene loads: closed too early, the scene comes up empty. Unload it first
  (`LoadedContentScene.UnloadAsync`, or `ReleaseBundleOnly` when the scene is gone already).
- **Sounds**: Unity reads the data of some of them only when they are played. A sound of `old` that is streamed stops after a
  few seconds, and one without "Preload Audio Data" that was never played stays silent. So ask for the sounds again.
- **Atlases that Unity asks for** (`SpriteAtlasBinder`): as long as a sprite of the old atlas is in use, sprites of `next`
  get their picture from the old one too. Unity asks for the new one when the old one is gone from memory.
- **Grace time** (`DeferredUnloadFrames`): over for all of `old`, what is given back later is released at once.
- **`RefCount`, `RefCountFor`, `IsAssetLoaded`** speak of what a request gets now, so of `next`.
- **The memory report** has a row for each thing of `old` that somebody still holds: `IsReplaced`, in the text
  `(replaced)`. So it shows who has forgotten to give something back. It has no bundle of `old`.
- **Two changes at once** are done one after the other, and everybody gets the thing of the last one.
- **A source of your own** that keeps files open implements `IClosableAssetSource`. One that does not is only taken out of
  the chain. Nobody waits for its running loads any more, not even when they never end, and what they still bring is
  released again.
- **A source behind `old`** stays, and is asked again for what `next` does not have, also when somebody still holds the
  first asset. It hears one `Release` for each load that gave something. So a source of your own that frees by address has
  to count them, as `RemoteBundleAssetSource` does.

## File Structure

```
ContentDelivery/
├─ README.md · MODULE.md
├─ Core/
│  ├─ Runtime/                       # PFound.ContentDelivery.Core — engine-free (noEngineReferences)
│  │  ├─ Catalog.cs                  # address→asset→bundle graph + closures/phases/labels
│  │  ├─ CatalogBinary.cs · CatalogCodec.cs     # binary/JSON catalog decode
│  │  ├─ ContentCatalogIndex.cs      # resolution index (alias/sub-asset)
│  │  ├─ InstalledContent.cs         # which content a start takes: trial, going back, clean-up
│  │  ├─ ContentNote.cs              # what a device remembers about its contents, as a file
│  │  ├─ ContentUpdate.cs            # asks the server while an app starts, and loads within two time limits
│  │  ├─ BundlePlaces.cs             # where a bundle is: in the app, among the downloads, missing
│  │  ├─ BundleProvisioner.cs        # the file of a bundle; a missing one: download → verify → decompress
│  │  ├─ UnfinishedFile.cs           # the other name of a file that is not whole and checked yet
│  │  ├─ TransportFile.cs            # the same for a file that a transport writes
│  │  ├─ FileTrouble.cs              # what the disk has refused, told once for each file
│  │  ├─ DiskSpace.cs                # how much room is free (IDiskSpace), the error of a full disk (DiskFull)
│  │  ├─ DownloadScheduler.cs        # concurrent provisioning + split retry (network/integrity) + stall watchdog
│  │  ├─ DownloadSpeedMeter.cs       # Good/Bad throughput classification + transition events
│  │  ├─ SharedLoads.cs              # one load and one release for all who ask (assets, open bundles)
│  │  ├─ ClosableWork.cs             # work on something that can be closed: stop it, wait for the last of it
│  │  ├─ BesideCaller.cs             # work on another thread, where there is one
│  │  ├─ GrowingPause.cs             # how often the same trouble is told again
│  │  ├─ DeferredUnloadQueue.cs      # frame-delayed release queue (grace window before unload)
│  │  ├─ CatalogContentDownloader.cs # download all missing bundles of a catalog
│  │  ├─ CatalogAcquirer.cs          # opens the newest catalog, falls back to the one inside of the app
│  │  ├─ CatalogAcquisitionPlan.cs   # embedded vs cached vs download decision (CatalogSource)
│  │  ├─ RemoteContentConfig.cs · ContentEnvironments.cs · AssetBundleLayout.cs
│  │  ├─ RemoteCatalogPointerReader.cs · TimedDownload.cs   # a download with a time limit (pointer, catalog)
│  │  ├─ IDownloadTransport.cs · ContentDeliveryExceptions.cs
│  │  ├─ IContentHasher.cs · ContentHash.cs      # Sha256ContentHasher (Core default)
│  │  ├─ FolderSweep.cs              # a folder holds exactly what is named (the package inside of the app)
│  │  ├─ RankedList.cs               # a list in the order of a rank (the source chain)
│  │  └─ PFound.ContentDelivery.Core.asmdef
│  └─ Tests/                         # standalone csc/mono runner (Program.cs)
├─ Runtime/                          # PFound.ContentDelivery — the Unity layer
│  ├─ ContentSession.cs              # one start of an app, and its options
│  ├─ InstalledContentSession.cs · OpenProjectSession.cs     # with builds, with the editor fast-path
│  ├─ AssetManager.cs · AssetLoader.cs · AssetLoaderId.cs · AssetOwner.cs
│  ├─ AsyncAssetLoadHandle.cs · IAssetSource.cs (+ ResourcesAssetSource) · AssetSourcePlace.cs
│  ├─ IClosableAssetSource.cs        # a source that keeps files open and can be closed for good
│  ├─ RemoteBundleAssetSource.cs · LoadedBundleRegistry.cs · IBundleMemorySource.cs
│  ├─ FailureLog.cs                  # writes what has failed, ever more seldom when it is always the same
│  ├─ FileTroubleLog.cs              # writes the FileTrouble of the core into the log
│  ├─ ContentSceneLoader.cs          # scene-from-bundle load (SceneBundleTicket, LoadedContentScene)
│  ├─ SpriteAtlasBinder.cs           # late-bind bundle-packed SpriteAtlases (atlasRequested)
│  ├─ ContentDeliveryRuntime.cs      # host object: deferred-unload pump, Application.lowMemory, into the background
│  ├─ ContentCatalogService.cs · SyncBundleRegistry.cs · EmbeddedCatalogReader.cs · CatalogJson.cs
│  ├─ ContentDeliveryBootstrap.cs · ContentDeliveryPaths.cs · ContentPlatform.cs
│  ├─ AssetAddress.cs · UnmanagedAssetAddress.cs · AssetReference.cs · AssetPhase.cs
│  ├─ XxHash3ContentHasher.cs        # runtime/build default hasher
│  ├─ DeviceDiskSpace.cs             # asks Android, iOS or macOS how much room is free
│  ├─ ContentMemoryReporter.cs · ContentMemoryReport.cs
│  ├─ Transport/UnityWebRequestTransport.cs      # dependency-free default transport
│  └─ PFound.ContentDelivery.asmdef
├─ Editor/                           # PFound.ContentDelivery.Editor (Editor-only)
│  ├─ AssetGroup.cs · CatalogEditorConfig.cs · AssetReferenceDrawer.cs
│  ├─ BundleBuildPipeline.cs · CatalogBuilder.cs      # Scriptable Build Pipeline build + catalog emit
│  ├─ BundlePlanner.cs               # the rules: in which bundle every file lies (no Unity types)
│  ├─ ProjectFiles.cs · UnityPipeline.cs      # asks Unity which file needs which, runs its pipeline
│  ├─ ContentLayout.cs               # the finished layout, as data and as text
│  ├─ BuildScope.cs · BundleDuplicateAnalyzer.cs · ContentBuildReportExporter.cs
│  ├─ ContentDeliveryMenu.cs · CatalogEditorBuildRunner.cs   # menu entry points
│  ├─ EditorFastPathMode.cs · EditorAssetSource.cs · EditorAddressMap.cs
│  ├─ CdnUploader.cs                 # ICdnUploader: Directory/Ftp/BunnyCdn/S3
│  └─ PFound.ContentDelivery.Editor.asmdef
├─ BestHttp/                         # PFound.ContentDelivery.BestHttp — PFOUND_BESTHTTP only
│  ├─ BestHttpTransport.cs · BestHttpDefaultTransport.cs
│  └─ PFound.ContentDelivery.BestHttp.asmdef
└─ Tests/                            # PFound.ContentDelivery.Tests (NUnit edit/play)
```

## Conditional Compilation

The default download transport is `UnityWebRequestTransport` (dependency-free): `ContentDeliveryBootstrap.DefaultTransport`
is one from the start.

Adding **`PFOUND_BESTHTTP`** to the project's Scripting Define Symbols compiles the
`PFound.ContentDelivery.BestHttp` assembly (define-constrained). Its `BestHttpDefaultTransport` runs a
`[RuntimeInitializeOnLoadMethod(BeforeSceneLoad)]` hook that sets `DefaultTransport = new
BestHttpTransport()` — making BestHTTP (HTTP/2, connection reuse) the default **without the foundation
taking a hard reference** to the optional library: the optional assembly reaches in, not the reverse.
Both source files are wrapped in `#if PFOUND_BESTHTTP`. Assign `DefaultTransport` yourself (or pass a
`transport:` to `InitializeAsync`) for any other custom transport.

## Threading

`ContentSession`, `AssetManager`, `AssetLoader`, `ContentCatalogService` and the sources are **main-thread only**.
`DownloadScheduler` and `BundleProvisioner` call the transport only on the thread of their caller, because
`UnityWebRequest` works on Unity's main thread and nowhere else. Several downloads still run at once: a download is
waiting, not work. One bundle has one download at a time, also when a preload and a load want it together: the second
one waits, hears of the bytes too, and then finds the file or gets the error of the first. Only when the first was
cancelled, the second downloads it. The work on the downloaded bytes (hash check, LZMA decompression, writing the
cache file) runs on worker threads, under a concurrency gate that doubles as a memory guard, and so does the
comparison of all files after a start that did not end well, when the app opens and once more when a missing file is
loaded. Progress is told on the thread of the caller. WebGL has no worker threads, there the work runs on the main
thread too. The Core layer is BCL-only and free of Unity types, so its logic is unit-testable off-engine.

## Downstream Dependents

None within PFound today — ContentDelivery is a leaf capability a game project consumes directly
(author groups, build, open a session at startup, load by address). A game's own bootstrap/startup flow is
the natural caller.

## Limitations / Known Gaps

- **Catalog updates are whole-catalog swaps**, not shard/diff: there is no partial catalog merge. Downloaded are only
  the bundles that the app does not have yet (§2).
- **There is one shared bundle for all common files of a kind** (Local, Remote). Whoever needs one of them gets all
  of them, in the phase of the first who asks. Common files are shared whole: when two bundles use one mesh each of a
  large model, the whole model is in the shared bundle.
- **Hasher must match end-to-end.** The runtime source and the build must use the same `IContentHasher`
  (runtime/build default `XxHash3ContentHasher`; `BundleProvisioner`'s bare default is
  `Sha256ContentHasher`). A mismatch fails hash verification.
- **Environments select a load path, not a catalog variant** — the same bundles/hashes, only the CDN
  origin differs.
- **Deep memory measurement** (`ContentMemoryReporter.Capture(deep: true)`) only yields real runtime
  sizes in the editor / development builds; elsewhere it reports unmeasured (`-1`).
- **BestHTTP tells no progress** (`BestHttpTransport` is a plain `IDownloadTransport`) and keeps the time limits of
  that library. A bundle is in memory as a whole while it comes.
- **WebGL was not tried with the time limits, nor with a session.** A browser has no timers for `Task.Delay`, so the limits
  for pointer and catalog, those of a session and the stall watchdog do nothing there. The silence limit of
  `UnityWebRequestTransport` needs none.
  The build makes no package for WebGL, so such an app has nothing inside and downloads everything.
- **A missing/failed resolve is not cached** — repeated loads of an unknown address re-walk the chain
  each time (intentional: keeps misses retryable). Only those that ask while it runs share it.

## Testing

A test that needs a server has a small one of its own (`Tests/TestServer.cs`): it can be slow, fall silent or break off
in the middle.

The engine-free catalog/provisioning/scheduling core has a standalone csc/mono runner
(`Core/Tests/Program.cs`, asmdef `noEngineReferences: true`); the runtime + editor layers have NUnit
EditMode/PlayMode suites under `Tests/`. `BundlePlannerTests` checks the rules of the plan with names only;
`SharedPackTests`, `SharedPackAppTests` and `AppFirstTests` make small prefabs, pictures, sounds and scenes, build them
and open the finished bundles as an app does (`SmallContent`). The last one also lets an app in the store take newer
content. `ContentSessionTests` runs whole starts against such a server: no news, new content, trouble on the way, content that
does not work, going back, an update of the app. Two of them press Play. The rules behind them have their tests in the core
(`InstalledContentTests`, `ContentUpdateTests`), also with thousands of random lives of a device. `ContentChangeTests` builds
two contents with the same names, one with red pictures and one with blue ones, and
changes from one to the other. `MissingBundleTests` counts what is in the log. `ContentDeliveryRuntimeTests` goes into play
mode, because the host that it is about is only there while a game plays.

What a test starts, its `TearDown` ends, also when the test fails in the middle: `TestTools.ForgetTheApp()` for everything that
the start of an app has registered. The classes that stand on `SmallContent` have that already.
