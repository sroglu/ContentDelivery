# PFound.ContentDelivery

Addressable content delivery: author assets into groups, build AssetBundles + a content catalog, ship
them inside of the app (StreamingAssets), update them from a server (CDN), and load them at runtime by string
address with per-owner reference counting. `AssetManager` is a static seam (author + build in the editor, then open
one `ContentSession` at startup); a hidden host object, `ContentDeliveryRuntime`, hears from Unity that the app goes into
the background or that memory is low, and adds the frame pump for deferred unload.

## Quick reference

```csharp
// 1. Once at app startup, behind the loading page and before any load: the newest content that is whole on this device.
ContentSession session = await ContentSession.OpenAsync(new ContentSessionOptions { Origin = "https://cdn.example.com/game" }, ct);
UpdateOutcome outcome = await session.UpdateAsync(loadingBar, ct);   // 15 seconds at most. Without a server it goes on too
session.Use();

// 2. In every start: say that the first screen stands. New content that never comes so far is given up.
session.Works();                              // or: await session.UseContentOfTheAppAsync();

// 3. Load by address, ref-counted; release when done. All who ask for an address share one load.
AsyncAssetLoadHandle<Texture2D> handle = AssetManager.LoadAssetAsync<Texture2D>("ui/hero");
Texture2D tex = await handle;
handle.Release();

// Scope a screen/system's loads so they all drop at once:
using var loader = new AssetLoader("MainMenu");
var hero = await loader.InstantiateAsync<GameObject>("props/hero");   // never a component: a bundle does not find it
```

| Surface | Type |
| --- | --- |
| A whole start | `ContentSession` (+ `ContentSessionOptions`): what the device has, what the server has, and the way back when new content does not work |
| What has come of it | `UpdateOutcome`: `UpdateResult`, a sentence for the log, bytes |
| Async load / instantiate | `AssetManager` (static) → `AsyncAssetLoadHandle<T>` |
| Owner-scoped loads | `AssetLoader : IDisposable` |
| What has failed | `AssetManager.LoadFailed` (address, reason), once for each load |
| Other content in a running app | `await AssetManager.ReplaceSourceAsync(old, next)`, behind a loading page |
| Sync catalog-driven load | `ContentCatalogService` (`Current`) |
| The older ways to start | `ContentDeliveryBootstrap.InitializeWithFallbackAsync`, or `InitializeAsync` for the content the app was built with |
| Where bundles lie on the device | in the app, or in `ContentPlatform.DownloadsFolder()`, which is not in the backup; `BundlePlaces` says which |
| Scenes from bundles | `ContentSceneLoader.LoadSceneAsync` → `LoadedContentScene` |
| Bundle-packed SpriteAtlases | `SpriteAtlasBinder.Enable()` (a session does it) |
| Memory pressure / grace unload | `AssetManager.DeferredUnloadFrames`, `HandleLowMemory` + `ContentDeliveryRuntime` |
| Download beforehand | `RemoteBundleAssetSource.PreloadAsync` → `SchedulerResult` (which bundles failed and why); `SchedulerProgress.Fraction` for a loading bar |
| Download policy | `DownloadSchedulerOptions` (split retry + stall watchdog), `DownloadSpeedMeter` |
| How long the start waits | `ContentSessionOptions.AnswerLimit`, `TotalLimit`; then the content that the device has |
| Authoring (editor) | `AssetGroup`, `CatalogEditorConfig` SOs + `PFound/Content Delivery/…` menu |
| What lies in which bundle (editor) | `ContentBuildReport.Layout`, or without a build `BundleBuildPipeline.Plan(groups)` → `ContentLayout` |
| Diagnostics | `ContentMemoryReporter.Capture(deep)` → `ContentMemoryReport` |

A group lists the assets the app asks for. What they need beside that (materials, pictures, shaders) is packed
by the build itself: into the bundle that needs it, or into a shared bundle when two or more do. Every build
writes a readable list of it, `ContentBuild/content-<platform>.txt`.

A `Local` group ships inside of the app, a `Remote` one lies only on the server. Both are published, so both can change
without an update of the app. A publish is for the apps of one version: each version has a pointer of its own on the server.
The first publish with this version of the module must not reach the apps from before. MODULE.md says why, and what else to
know before a publish (§2, "What an app in the store gets").

## Dependencies

`PFound.Compression`; UniTask, `Unity.Collections`/`Unity.Mathematics`; SBP (editor); BestHTTP
(optional, `PFOUND_BESTHTTP`). All assemblies `autoReferenced: false`.

## Docs

Deep reference: [MODULE.md](MODULE.md) — assemblies, the full API, the SBP build path, what one start does (§3), the
IAssetSource chain, editor fast-path, what happens without network or room and when a load fails, how to change the content
while the app runs, and `PFOUND_BESTHTTP` transport selection.

Part of the PFound modular Unity foundation.
