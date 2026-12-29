using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PFound.ContentDelivery.Core
{
    /// <summary>What a <see cref="CatalogAcquirer"/> has opened, or why there is nothing to open.</summary>
    public readonly struct AcquiredCatalog
    {
        /// <summary>Null when nothing could be opened.</summary>
        public readonly Catalog Catalog;

        /// <summary>Where the catalog comes from; without one, where it should have come from.</summary>
        public readonly CatalogSource Source;

        /// <summary>
        /// What went wrong on the way, null when nothing did. With a catalog it is worth a warning: the app opens with
        /// the catalog it was built with and not with the newest one. Without a catalog it is the reason why.
        /// </summary>
        public readonly string Problem;

        public AcquiredCatalog(Catalog catalog, CatalogSource source, string problem)
        {
            Catalog = catalog;
            Source = source;
            Problem = problem;
        }
    }

    /// <summary>
    /// Opens the newest catalog the app can get. The server names it in its pointer file
    /// (<see cref="RemoteCatalogPointerReader"/>), then it is taken from the cheapest place that has it
    /// (<see cref="CatalogAcquisitionPlan"/>): inside of the app, the cache, the server. Whatever goes wrong on this way
    /// (no answer, no such file, a damaged file), the catalog inside of the app opens instead, and
    /// <see cref="AcquiredCatalog.Problem"/> says what happened. Only a cancellation by the caller is thrown.
    /// Pure Core: the Unity layer reads the catalog inside of the app and writes the log.
    /// </summary>
    public sealed class CatalogAcquirer
    {
        private const string NoServer = "There is no server address, and no catalog inside of the app";

        private readonly IDownloadTransport _transport;
        private readonly string _cacheDirectory;
        private readonly Func<byte[], Catalog> _jsonParser;

        /// <param name="cacheDirectory">Where downloaded catalogs are kept, under their own name.</param>
        /// <param name="jsonParser">Parses a catalog in JSON form, see <see cref="CatalogCodec"/>.</param>
        public CatalogAcquirer(IDownloadTransport transport, string cacheDirectory, Func<byte[], Catalog> jsonParser)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _cacheDirectory = cacheDirectory ?? throw new ArgumentNullException(nameof(cacheDirectory));
            _jsonParser = jsonParser ?? throw new ArgumentNullException(nameof(jsonParser));
        }

        /// <param name="embedded">The catalog inside of the app; null when it has none.</param>
        /// <param name="embeddedFileName">Its file name; null when the app has none.</param>
        public async Task<AcquiredCatalog> AcquireAsync(
            RemoteContentConfig remote, Catalog embedded, string embeddedFileName, CancellationToken cancellationToken = default)
        {
            var pointer = await new RemoteCatalogPointerReader(_transport)
                .TryReadPointerAsync(remote.OriginUrl, remote.PlatformFolder, cancellationToken);

            // The server says which catalog is the newest. Without a server that is the one inside of the app. A server
            // that does not say it (no answer, or nothing published yet) leaves it to the name in the config.
            string required = pointer.Resolved ? pointer.CatalogFileName
                : remote.IsOffline && embedded != null ? embeddedFileName
                : remote.CatalogFileName;

            if (string.IsNullOrEmpty(required))
                return Instead(CatalogSource.Download, remote.IsOffline ? NoServer : pointer.Error);

            string before = pointer.Error == null ? string.Empty : pointer.Error + "; "; // why the name of the config was tried
            if (embedded != null && IsOlder(required, embeddedFileName))
                return Instead(CatalogSource.Download, before + "'" + required + "' is older than the app");

            var source = CatalogSource.Download;
            try
            {
                string cachedPath = Path.Combine(_cacheDirectory, required);
                source = CatalogAcquisitionPlan.Decide(required, embeddedFileName, File.Exists(cachedPath));
                switch (source)
                {
                    case CatalogSource.Embedded:
                        return pointer.Error == null ? new AcquiredCatalog(embedded, source, null) : Instead(source, pointer.Error);
                    case CatalogSource.Cached:
                        return new AcquiredCatalog(OpenCached(cachedPath), source, null);
                    case CatalogSource.Download when remote.IsOffline:
                        return Instead(source, NoServer);
                    default:
                        string url = AssetBundleLayout.CombineUrl(remote.ResolveContentUrl(), required);
                        return new AcquiredCatalog(await DownloadAsync(url, cachedPath, cancellationToken), source, null);
                }
            }
            catch (Exception e) when (!(e is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                return Instead(source, before + "'" + required + "' could not be opened (" + source + "): " + e.Message);
            }

            AcquiredCatalog Instead(CatalogSource missed, string problem) => embedded == null
                ? new AcquiredCatalog(null, missed, problem)
                : new AcquiredCatalog(embedded, CatalogSource.Embedded, "The app opens with the catalog inside of it, '" + embeddedFileName + "'. " + problem);
        }

        // The server can name a catalog that is older than the app: it was set back, or nobody has published since. The
        // content of the app is made for the app, so it wins.
        private static bool IsOlder(string name, string than)
        {
            var version = CatalogNameVersion.Parse(name);
            var other = CatalogNameVersion.Parse(than);
            return version.Parsed && other.Parsed && version.CompareTo(other) < 0;
        }

        private Catalog OpenCached(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            try
            {
                return Decode(bytes);
            }
            catch
            {
                // It would be found again at every start, and nothing would ever fetch a good one.
                File.Delete(path);
                throw;
            }
        }

        private async Task<Catalog> DownloadAsync(string url, string cachedPath, CancellationToken cancellationToken)
        {
            byte[] bytes = await _transport.DownloadBytesAsync(url, cancellationToken);
            Catalog catalog = Decode(bytes); // first, so that a damaged file is never kept
            Directory.CreateDirectory(_cacheDirectory);
            File.WriteAllBytes(cachedPath, bytes);
            return catalog;
        }

        private Catalog Decode(byte[] bytes) => CatalogCodec.Decode(bytes, _jsonParser);
    }
}
