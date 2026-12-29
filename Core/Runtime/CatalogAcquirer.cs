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

        /// <summary>Where the catalog comes from; without one, <see cref="CatalogSource.Download"/>: it should have come from
        /// the server.</summary>
        public readonly CatalogSource Source;

        /// <summary>
        /// What went wrong on the way, null when nothing did. With a catalog it is worth a warning: the app opens with
        /// the catalog it was built with and not with the newest one, or with the newest one after trouble with its copy in
        /// the cache. Without a catalog it is the reason why.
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
    /// (<see cref="CatalogAcquisitionPlan"/>): inside of the app, the cache, the server. What comes from the server and from
    /// the cache is compared with the hashes it carries (<see cref="CatalogCodec.DecodeChecked"/>). A copy in the cache only
    /// saves a download: when it is damaged the server is asked, and when it cannot be written the catalog opens without one.
    /// When the server does not help (no answer in time, no such file, a damaged file), the catalog inside of the app opens
    /// instead. <see cref="AcquiredCatalog.Problem"/> says what happened. Only a cancellation by the caller is thrown.
    /// Pure Core: the Unity layer reads the catalog inside of the app and writes the log.
    /// </summary>
    public sealed class CatalogAcquirer
    {
        private const string NoServer = "There is no server address, and no catalog inside of the app";

        private readonly IDownloadTransport _transport;
        private readonly string _cacheDirectory;
        private readonly IContentHasher _hasher;
        private readonly Func<byte[], Catalog> _jsonParser;
        private readonly TimeSpan? _pointerTimeLimit;
        private readonly TimeSpan _catalogTimeLimit;

        /// <param name="cacheDirectory">Where downloaded catalogs are kept, under their own name.</param>
        /// <param name="hasher">MUST match the hasher the catalogs are built with.</param>
        /// <param name="jsonParser">Parses a catalog in JSON form, see <see cref="CatalogCodec"/>.</param>
        /// <param name="pointerTimeLimit">How long the server may take to say which catalog is the newest; null = 10 seconds.</param>
        /// <param name="catalogTimeLimit">How long it may take for that catalog then; null = 10 seconds.</param>
        public CatalogAcquirer(
            IDownloadTransport transport, string cacheDirectory, IContentHasher hasher, Func<byte[], Catalog> jsonParser,
            TimeSpan? pointerTimeLimit = null, TimeSpan? catalogTimeLimit = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _cacheDirectory = cacheDirectory ?? throw new ArgumentNullException(nameof(cacheDirectory));
            _hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
            _jsonParser = jsonParser ?? throw new ArgumentNullException(nameof(jsonParser));
            _pointerTimeLimit = pointerTimeLimit;
            _catalogTimeLimit = catalogTimeLimit ?? TimedDownload.DefaultLimit;
        }

        /// <param name="embedded">The catalog inside of the app; null when it has none.</param>
        /// <param name="embeddedFileName">Its file name; null when the app has none.</param>
        public async Task<AcquiredCatalog> AcquireAsync(
            RemoteContentConfig remote, Catalog embedded, string embeddedFileName, CancellationToken cancellationToken = default)
        {
            var pointer = await new RemoteCatalogPointerReader(_transport, _pointerTimeLimit)
                .TryReadPointerAsync(remote.OriginUrl, remote.PlatformFolder, cancellationToken);

            // The server says which catalog is the newest. Without a server that is the one inside of the app. A server
            // that does not say it (no answer, or nothing published yet) leaves it to the name in the config.
            string required = pointer.Resolved ? pointer.CatalogFileName
                : remote.IsOffline && embedded != null ? embeddedFileName
                : remote.CatalogFileName;

            if (string.IsNullOrEmpty(required))
                return Instead(remote.IsOffline ? NoServer : pointer.Error);

            // The error of the pointer is told with every later problem: it is the reason why the name of the config was tried.
            if (embedded != null && IsOlder(required, embeddedFileName))
                return Instead(Both(pointer.Error, "'" + required + "' is older than the app"));

            string trouble = null; // with the copy in the cache
            try
            {
                string copy = Path.Combine(_cacheDirectory, required);
                var source = CatalogAcquisitionPlan.Decide(required, embeddedFileName, File.Exists(copy));
                if (source == CatalogSource.Embedded)
                    return pointer.Error == null ? new AcquiredCatalog(embedded, source, null) : Instead(pointer.Error);
                if (source == CatalogSource.Cached && TryOpen(copy, out Catalog cached, out trouble))
                    return new AcquiredCatalog(cached, source, null);
                if (remote.IsOffline)
                    return Instead(Both(trouble, NoServer));

                byte[] bytes = await TimedDownload.GetBytesAsync(
                    _transport, AssetBundleLayout.CombineUrl(remote.ResolveContentUrl(), required), _catalogTimeLimit, cancellationToken);
                Catalog newest = Decode(bytes, required); // first, so that a damaged file is never kept
                return new AcquiredCatalog(newest, CatalogSource.Download, Both(trouble, Keep(copy, bytes)));
            }
            catch (Exception e) when (!(e is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                return Instead(Both(Both(pointer.Error, trouble), "'" + required + "' could not be fetched: " + e.Message));
            }

            AcquiredCatalog Instead(string problem) => embedded == null
                ? new AcquiredCatalog(null, CatalogSource.Download, problem)
                : new AcquiredCatalog(embedded, CatalogSource.Embedded, "The app opens with the catalog inside of it, '" + embeddedFileName + "'. " + problem);
        }

        private static string Both(string problem, string next) =>
            problem == null ? next : next == null ? problem : problem + "; " + next;

        // The server can name a catalog that is older than the app: it was set back, or nobody has published since. The
        // content of the app is made for the app, so it wins.
        private static bool IsOlder(string name, string than)
        {
            var version = CatalogNameVersion.Parse(name);
            var other = CatalogNameVersion.Parse(than);
            return version.Parsed && other.Parsed && version.CompareTo(other) < 0;
        }

        private bool TryOpen(string copy, out Catalog catalog, out string trouble)
        {
            try
            {
                catalog = Decode(File.ReadAllBytes(copy), Path.GetFileName(copy));
                trouble = null;
                return true;
            }
            catch (Exception e)
            {
                catalog = null;
                trouble = "The copy '" + copy + "' does not open and has to be fetched again: " + e.Message;
                return false;
            }
        }

        // Returns what went wrong.
        private string Keep(string copy, byte[] bytes)
        {
            try
            {
                Directory.CreateDirectory(_cacheDirectory);
                File.WriteAllBytes(UnfinishedFile.NameOf(copy), bytes);
                UnfinishedFile.Finish(copy);
                return null;
            }
            catch (Exception e)
            {
                UnfinishedFile.Delete(copy);
                return "The copy '" + copy + "' could not be written, so the next start has to fetch it again: " + e.Message;
            }
        }

        private Catalog Decode(byte[] bytes, string fileName) => CatalogCodec.DecodeChecked(bytes, fileName, _hasher, _jsonParser);
    }
}
