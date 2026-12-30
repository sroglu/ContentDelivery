using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using PFound.ContentDelivery.Core;
using PFound.ContentDelivery.Transport;

namespace PFound.ContentDelivery
{
    /// <summary>Outcome of an async, fail-soft ContentDelivery boot with catalog fallback.</summary>
    public readonly struct ContentDeliveryInitResult
    {
        public readonly bool Success;
        public readonly RemoteBundleAssetSource Source; // null on failure
        public readonly CatalogSource Origin;           // which branch the catalog came from: Embedded | Cached | Download
        public readonly string Error;                   // null on success

        public ContentDeliveryInitResult(bool success, RemoteBundleAssetSource source, CatalogSource origin, string error)
        {
            Success = success;
            Source = source;
            Origin = origin;
            Error = error;
        }
    }

    /// <summary>
    /// Entry point that wires the remote content system up: picks the default download transport and, given a
    /// catalog, registers a <see cref="RemoteBundleAssetSource"/> as the primary <see cref="IAssetSource"/>.
    /// <para>
    /// The default transport is <see cref="UnityWebRequestTransport"/> (dependency-free). When the BestHTTP
    /// adapter assembly is compiled in (the <c>PFOUND_BESTHTTP</c> define), it self-registers
    /// <c>BestHttpTransport</c> here at startup, making BestHTTP the default — without the foundation taking a
    /// hard reference to the optional library.
    /// </para>
    /// An app that takes new content from a server better opens a <see cref="ContentSession"/>: here nobody notices that a
    /// content does not work, and every start takes it again.
    /// </summary>
    public static class ContentDeliveryBootstrap
    {
        private static IDownloadTransport s_defaultTransport = new UnityWebRequestTransport();

        /// <summary>
        /// The transport new sources use when none is passed. Defaults to <see cref="UnityWebRequestTransport"/>;
        /// the BestHTTP adapter overrides it at startup when present. Null goes back to the <see cref="UnityWebRequestTransport"/>.
        /// </summary>
        public static IDownloadTransport DefaultTransport
        {
            get => s_defaultTransport;
            set => s_defaultTransport = value ?? new UnityWebRequestTransport();
        }

        /// <summary>
        /// Fetches the bootstrap catalog (StreamingAssets by default), builds a
        /// <see cref="RemoteBundleAssetSource"/> over it and registers it ahead of the Resources fallback. What the app has
        /// inside is opened there, also when another catalog names it.
        /// </summary>
        /// <param name="remoteBaseUrl">The folder of the bundles on the server; empty = there is no server.</param>
        /// <param name="catalogUrl">
        /// Catalog location; null = the catalog shipped in StreamingAssets. It is checked like one that the server names.
        /// </param>
        /// <param name="cacheDirectory">Where the downloads lie; null = <see cref="ContentPlatform.DownloadsFolder"/>.</param>
        /// <param name="transport">Download transport; null = <see cref="DefaultTransport"/>.</param>
        /// <param name="hasher">Content hasher; null = xxHash3. MUST match the hasher the catalog was built with.</param>
        public static async UniTask<RemoteBundleAssetSource> InitializeAsync(
            string remoteBaseUrl,
            string catalogUrl = null,
            string cacheDirectory = null,
            IDownloadTransport transport = null,
            IContentHasher hasher = null)
        {
            var options = RemoteCatalogResolver.Normalize(
                new ContentServiceOptions { Transport = transport, CacheDirectory = cacheDirectory, Hasher = hasher });

            // Catalog: an explicit URL is fetched + decoded (any PFound form); otherwise the SINGLE embedded catalog
            // (pointer-named .lzma, inside of the app) — the same source the fail-soft path uses. That one is read in both
            // cases, because it says what the app has inside.
            var embedded = await EmbeddedCatalogReader.TryReadEmbeddedCatalogAsync(options.PlatformFolder);
            Catalog catalog;
            if (catalogUrl != null)
            {
                byte[] bytes = await options.Transport.DownloadBytesAsync(catalogUrl).AsUniTask();
                string fileName = Path.GetFileName(new Uri(catalogUrl).AbsolutePath); // without a '?token=...'
                catalog = CatalogCodec.DecodeChecked(bytes, fileName, options.Hasher, CatalogJson.ParseUtf8);
            }
            else
            {
                if (!embedded.Found)
                    throw new ContentDeliveryException(
                        "No embedded catalog found — run App Build to stage the content package: " + embedded.Problem);
                catalog = embedded.Catalog;
            }

            var places = ContentPlatform.PlacesOf(embedded.Catalog, options.PlatformFolder, options.CacheDirectory);
            return Start(catalog, places, remoteBaseUrl, options);
        }

        private static RemoteBundleAssetSource Start(Catalog catalog, BundlePlaces places, string serverUrl, ContentServiceOptions options)
        {
            var source = new RemoteBundleAssetSource(catalog, options.Transport, places, serverUrl, options.Hasher);
            AssetManager.RegisterSource(source);
            ConnectWithEngine();
            return source;
        }

        /// <summary>
        /// Engine-lifecycle wiring: the host object (<see cref="ContentDeliveryRuntime"/>), and late-binding of bundle-packed
        /// SpriteAtlases (Include-in-Build off). Both are idempotent.
        /// </summary>
        internal static void ConnectWithEngine()
        {
            ContentDeliveryRuntime.Install();
            SpriteAtlasBinder.Enable();
        }

        /// <summary>
        /// Same as <see cref="InitializeAsync(string,string,string,IDownloadTransport,IContentHasher)"/>, but
        /// the server is taken from <paramref name="environments"/>' active environment (dev / staging / prod).
        /// Content is environment-agnostic — only the CDN origin differs — so nothing else about the wiring changes.
        /// The bundles are looked for in <c>AssetBundles/&lt;platform&gt;/</c> below the origin, not in the origin itself.
        /// </summary>
        public static UniTask<RemoteBundleAssetSource> InitializeAsync(
            ContentEnvironments environments,
            string catalogUrl = null,
            string cacheDirectory = null,
            IDownloadTransport transport = null,
            IContentHasher hasher = null)
        {
            if (environments == null) throw new ArgumentNullException(nameof(environments));
            var server = new RemoteContentConfig(environments.ResolveRemoteBaseUrl(), ContentPlatform.ActivePlatformFolder(), catalogFileName: null);
            return InitializeAsync(server.ResolveContentUrl(), catalogUrl, cacheDirectory, transport, hasher);
        }

        /// <summary>
        /// Async, fail-soft boot with catalog fallback: opens the newest catalog the app can get, and the one inside of
        /// the app when that fails (via <see cref="RemoteCatalogResolver.ResolveAsync"/>), registers a
        /// <see cref="RemoteBundleAssetSource"/> over it and installs the engine-lifecycle wiring. When there is no
        /// catalog at all it returns an unsuccessful result carrying the reason instead of throwing, so a consumer never
        /// has to touch the dormant sync <see cref="ContentCatalogService"/>.
        /// </summary>
        public static async UniTask<ContentDeliveryInitResult> InitializeWithFallbackAsync(
            RemoteContentConfig remoteConfig, ContentServiceOptions options = null, CancellationToken cancellationToken = default)
        {
            // The source uses the same transport, places and hasher the catalog was acquired with.
            options = RemoteCatalogResolver.Normalize(options ?? new ContentServiceOptions());

            var result = await RemoteCatalogResolver.ResolveAsync(remoteConfig, options, cancellationToken);
            if (!result.Success)
                return new ContentDeliveryInitResult(false, null, result.Source, result.Error);

            // ResolveContentUrl(), NOT OriginUrl: bundles live under <origin>/AssetBundles/<platform>/, and
            // RemoteContentConfig is the one place that knows it — the catalog fetch above already goes through
            // it (GetCatalogUrl). Handing the provisioner the bare origin drops those two segments and every
            // missing bundle 404s, which the provisioner reports as a retry-exhausted null far from here.
            var source = Start(result.Catalog, result.Places, remoteConfig.ResolveContentUrl(), options);
            return new ContentDeliveryInitResult(true, source, result.Source, null);
        }
    }
}
