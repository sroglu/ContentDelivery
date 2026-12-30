using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery
{
    /// <summary>Outcome of a catalog resolution.</summary>
    public readonly struct CatalogResolveResult
    {
        public readonly bool Success;
        public readonly Catalog Catalog;      // null on failure
        public readonly CatalogSource Source; // which branch produced it: Embedded | Cached | Download
        public readonly string Error;         // null on success
        public readonly BundlePlaces Places;  // where the bundles of the catalog are; null on failure

        public CatalogResolveResult(bool success, Catalog catalog, CatalogSource source, string error, BundlePlaces places = null)
        {
            Success = success;
            Catalog = catalog;
            Source = source;
            Error = error;
            Places = places;
        }
    }

    /// <summary>
    /// Opens the newest catalog the app can get, and the one inside of the app when that fails. All of the decisions are
    /// in <see cref="CatalogAcquirer"/>; this reads the catalog inside of the app, fills in the defaults of Unity and
    /// writes the log. Fail-soft: returns a typed <see cref="CatalogResolveResult"/> (carrying the error message) instead
    /// of throwing; only <see cref="OperationCanceledException"/> propagates. Does NOT initialize
    /// <see cref="ContentCatalogService"/> — it resolves the catalog only, so the async runtime
    /// (<see cref="ContentDeliveryBootstrap"/>) and the dormant sync service can share one acquisition/fallback path.
    /// </summary>
    public static class RemoteCatalogResolver
    {
        /// <summary>
        /// Returns the decoded <see cref="Catalog"/> together with the branch it came from. A warning says what went wrong on
        /// the way to the newest one (<see cref="AcquiredCatalog.Problem"/>). The app opens as long as it has a catalog
        /// inside; without one, a failure stays a failure and the result carries the message.
        /// </summary>
        public static async UniTask<CatalogResolveResult> ResolveAsync(
            RemoteContentConfig remoteConfig, ContentServiceOptions options, CancellationToken cancellationToken = default)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));

            var opts = Normalize(options);
            var embedded = await EmbeddedCatalogReader.TryReadEmbeddedCatalogAsync(opts.PlatformFolder);
            var acquirer = new CatalogAcquirer(
                opts.Transport, opts.CacheDirectory, opts.Hasher, CatalogJson.ParseUtf8, opts.PointerTimeLimit, opts.CatalogTimeLimit);
            var acquired = await acquirer.AcquireAsync(remoteConfig, embedded.Catalog, embedded.FileName, cancellationToken);

            if (acquired.Catalog == null)
                return new CatalogResolveResult(false, null, acquired.Source, $"{acquired.Problem}; {embedded.Problem}");

            if (acquired.Problem != null) Debug.LogWarning($"[ContentDelivery] {acquired.Problem}");
            return new CatalogResolveResult(
                true, acquired.Catalog, acquired.Source, null,
                ContentPlatform.PlacesOf(embedded.Catalog, opts.PlatformFolder, opts.CacheDirectory));
        }

        /// <summary>
        /// Fills the optional slots of <paramref name="o"/> with the ContentDelivery defaults: the default transport,
        /// xxHash3, the active platform folder and the downloaded-bundle cache root. Shared by the async runtime and
        /// the sync service so both resolve wiring identically.
        /// </summary>
        internal static ContentServiceOptions Normalize(ContentServiceOptions o)
        {
            string platform = o.PlatformFolder ?? ContentPlatform.ActivePlatformFolder();
            return new ContentServiceOptions
            {
                Transport = o.Transport ?? ContentDeliveryBootstrap.DefaultTransport,
                Hasher = o.Hasher ?? new XxHash3ContentHasher(),
                PlatformFolder = platform,
                CacheDirectory = o.CacheDirectory ?? ContentPlatform.GetRemoteAssetBundlePath(platform),
                PointerTimeLimit = o.PointerTimeLimit,
                CatalogTimeLimit = o.CatalogTimeLimit,
            };
        }
    }
}
