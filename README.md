# PFound.ContentDelivery

Addressable content delivery: author assets into groups, build AssetBundles + a content catalog, ship
them inside of the app (StreamingAssets), update them from a server (CDN), and load them at runtime by string
address with per-owner reference counting. `AssetManager` is a static seam (author + build in the editor, then call
one initialize at startup); an optional `ContentDeliveryRuntime` host adds the frame pump for deferred
unload and the `Application.lowMemory` hook.

## Quick reference

```csharp
// 1. Wire the content up once at app startup (before any load): the newest that the server has, or what the app has inside.
ContentDeliveryInitResult start = await ContentDeliveryBootstrap.InitializeWithFallbackAsync(new RemoteContentConfig(
    "https://cdn.example.com/game", ContentPlatform.ActivePlatformFolder(), catalogFileName: null));

// 2. Load by address, ref-counted; release when done. All who ask for an address share one load.
AsyncAssetLoadHandle<Texture2D> handle = AssetManager.LoadAssetAsync<Texture2D>("ui/hero");
Texture2D tex = await handle;
handle.Release();

// Scope a screen/system's loads so they all drop at once:
using var loader = new AssetLoader("MainMenu");
var hero = await loader.InstantiateAsync<GameObject>("props/hero");   // never a component: a bundle does not find it
```

| Surface | Type |
| --- | --- |
| Async load / instantiate | `AssetManager` (static) → `AsyncAssetLoadHandle<T>` |
| Owner-scoped loads | `AssetLoader : IDisposable` |
| What has failed | `AssetManager.LoadFailed` (address, reason), once for each load |
| Other content in a running app | `await AssetManager.ReplaceSourceAsync(old, next)`, behind a loading page |
| Sync catalog-driven load | `ContentCatalogService` (`Current`) |
| Startup wiring | `ContentDeliveryBootstrap.InitializeWithFallbackAsync`, or `InitializeAsync` for the content the app was built with |
| Where bundles lie on the device | in the app, or in `ContentPlatform.DownloadsFolder()`, which is not in the backup; `BundlePlaces` says which |
| Scenes from bundles | `ContentSceneLoader.LoadSceneAsync` → `LoadedContentScene` |
| Bundle-packed SpriteAtlases | `SpriteAtlasBinder.Enable()` (auto via bootstrap) |
| Memory pressure / grace unload | `AssetManager.DeferredUnloadFrames`, `HandleLowMemory` + `ContentDeliveryRuntime` |
| Download beforehand | `RemoteBundleAssetSource.PreloadAsync` → `SchedulerResult` (which bundles failed and why); `SchedulerProgress.Fraction` for a loading bar |
| Download policy | `DownloadSchedulerOptions` (split retry + stall watchdog), `DownloadSpeedMeter` |
| How long the start waits | `ContentServiceOptions.PointerTimeLimit`, `CatalogTimeLimit`; then the content that the app has |
| Authoring (editor) | `AssetGroup`, `CatalogEditorConfig` SOs + `PFound/Content Delivery/…` menu |
| What lies in which bundle (editor) | `ContentBuildReport.Layout`, or without a build `BundleBuildPipeline.Plan(groups)` → `ContentLayout` |
| Diagnostics | `ContentMemoryReporter.Capture(deep)` → `ContentMemoryReport` |

A group lists the assets the app asks for. What they need beside that (materials, pictures, shaders) is packed
by the build itself: into the bundle that needs it, or into a shared bundle when two or more do. Every build
writes a readable list of it, `ContentBuild/content-<platform>.txt`.

A `Local` group ships inside of the app, a `Remote` one lies only on the server. Both are published, so both can change
without an update of the app. The first publish with this version must not reach the apps from before. MODULE.md says
why, and what else to know before a publish (§2, "What an app in the store gets").

## Dependencies

`PFound.Compression`; UniTask, `Unity.Collections`/`Unity.Mathematics`; SBP (editor); BestHTTP
(optional, `PFOUND_BESTHTTP`). All assemblies `autoReferenced: false`.

## Docs

Deep reference: [MODULE.md](MODULE.md) — assemblies, the full API, the IAssetSource chain, the SBP
build path, editor fast-path, what happens without network or room and when a load fails, how to change the content
while the app runs, and `PFOUND_BESTHTTP` transport selection.

Part of the PFound modular Unity foundation.
