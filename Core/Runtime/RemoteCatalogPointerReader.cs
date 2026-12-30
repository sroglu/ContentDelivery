using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PFound.ContentDelivery.Core
{
    /// <summary>What reading the remote pointer file yielded: whether it named a catalog, and if so which one.</summary>
    public readonly struct RemoteCatalogPointer
    {
        /// <summary>True when the pointer file was fetched and it named a catalog file.</summary>
        public readonly bool Resolved;

        /// <summary>The catalog file name (with extension) the pointer advertises; null when unresolved.</summary>
        public readonly string CatalogFileName;

        /// <summary>Why the server names no catalog (no answer, no such file, nothing in it, a path instead of a name). Null
        /// when it names one, and when there was no server to ask.</summary>
        public readonly string Error;

        public RemoteCatalogPointer(bool resolved, string catalogFileName, string error = null)
        {
            Resolved = resolved;
            CatalogFileName = catalogFileName;
            Error = error;
        }

        public static readonly RemoteCatalogPointer NotFound = new RemoteCatalogPointer(false, null);
    }

    /// <summary>
    /// Learns the current remote catalog file name without listing any directory: it fetches one fixed pointer file
    /// (<see cref="AssetBundleLayout.RemoteCatalogPointerFileName"/>, or the one for the version of the app,
    /// <see cref="AssetBundleLayout.RemoteCatalogPointerFileNameFor"/>) from the platform folder and reads the
    /// <see cref="AssetBundleLayout.CatalogFileNameKey"/> entry out of it. That is how the app discovers which
    /// versioned catalog to pull. Fail-soft: an offline, missing or unparsable pointer, and one that does not come within
    /// the time limit, comes back unresolved, with the reason in <see cref="RemoteCatalogPointer.Error"/>, and only a
    /// cancellation is allowed to surface. Pure Core over an injected <see cref="IDownloadTransport"/>.
    /// </summary>
    public sealed class RemoteCatalogPointerReader
    {
        private readonly IDownloadTransport _transport;
        private readonly TimeSpan _timeLimit;

        /// <param name="timeLimit">How long the server may take for the whole file; null = 10 seconds.</param>
        public RemoteCatalogPointerReader(IDownloadTransport transport, TimeSpan? timeLimit = null)
        {
            if (transport == null) throw new ArgumentNullException(nameof(transport));
            _transport = transport;
            _timeLimit = timeLimit ?? TimedDownload.DefaultLimit;
        }

        /// <summary>Reads the general pointer, the same one for the apps of all versions.</summary>
        public Task<RemoteCatalogPointer> TryReadPointerAsync(
            string originUrl, string platformFolder, CancellationToken cancellationToken = default) =>
            TryReadAsync(originUrl, platformFolder, AssetBundleLayout.RemoteCatalogPointerFileName, cancellationToken);

        /// <summary>
        /// Reads the pointer for the apps of this version. The general one is not asked instead when it is not there: that one
        /// can name content for another version.
        /// </summary>
        public Task<RemoteCatalogPointer> TryReadPointerAsync(
            string originUrl, string platformFolder, string appVersion, CancellationToken cancellationToken) =>
            TryReadAsync(originUrl, platformFolder, AssetBundleLayout.RemoteCatalogPointerFileNameFor(appVersion), cancellationToken);

        private async Task<RemoteCatalogPointer> TryReadAsync(
            string originUrl, string platformFolder, string pointerFile, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(originUrl)) return RemoteCatalogPointer.NotFound; // offline

            string url = AssetBundleLayout.CombineUrl(
                AssetBundleLayout.CombineUrl(originUrl, AssetBundleLayout.PlatformSubPath(platformFolder)), pointerFile);

            try
            {
                string named = ReadEntry(Encoding.UTF8.GetString(
                    await TimedDownload.GetBytesAsync(_transport, url, _timeLimit, cancellationToken)));
                if (AssetBundleLayout.IsFileName(named)) return new RemoteCatalogPointer(true, named);
                return new RemoteCatalogPointer(false, null, "'" + url + "' names no catalog" + (named.Length == 0 ? "" : ", '" + named + "' is no file name"));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                // No reachable pointer just means "no remote catalog advertised yet" — a normal state, not a failure.
                return new RemoteCatalogPointer(false, null, "'" + url + "' could not be read: " + e.Message);
            }
        }

        /// <summary>
        /// Reads the <see cref="AssetBundleLayout.CatalogFileNameKey"/> value out of a line-oriented key=value pointer
        /// document (blank lines and <c>#</c>/<c>!</c> comment lines skipped; the first <c>=</c> or <c>:</c> divides key
        /// from value). False without such a value, and when it is a path (<see cref="AssetBundleLayout.IsFileName"/>).
        /// Pure — the network-free half of the fetch.
        /// </summary>
        public static bool TryParseCatalogFileName(string pointerText, out string catalogFileName)
        {
            string named = ReadEntry(pointerText);
            catalogFileName = AssetBundleLayout.IsFileName(named) ? named : null;
            return catalogFileName != null;
        }

        // Empty when the text names nothing.
        private static string ReadEntry(string pointerText)
        {
            if (string.IsNullOrEmpty(pointerText)) return string.Empty;

            foreach (var rawLine in pointerText.Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == '!') continue;

                int divider = FindDivider(line);
                if (divider <= 0) continue;

                string key = line.Substring(0, divider).Trim();
                if (string.Equals(key, AssetBundleLayout.CatalogFileNameKey, StringComparison.Ordinal)) return line.Substring(divider + 1).Trim();
            }
            return string.Empty;
        }

        private static int FindDivider(string line)
        {
            for (int i = 0; i < line.Length; i++)
                if (line[i] == '=' || line[i] == ':') return i;
            return -1;
        }
    }
}
