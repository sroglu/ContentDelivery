using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PFound.Compression;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// Turns a catalog bundle into a verified, ready-to-load local file. Content-addressed: the bundle's
    /// <see cref="CatalogBundle.Hash"/> is the remote object name (download + verify target), and the cache file is
    /// named by <see cref="CatalogBundle.UncompressedHash"/> — so the cache holds the RAW bundle exactly once (1×),
    /// even for compressed content: the compressed blob is verified and decompressed in-flight, never persisted.
    /// A present cache file is trusted by its content-addressed name (no per-launch re-hash of a large bundle).
    /// Download is the one external boundary, so retry/backoff + hash verification concentrate here; transports stay dumb.
    /// </summary>
    public sealed class BundleProvisioner
    {
        // The app can open no file at all then, so that says nothing about the one that it wanted. It is the number of Windows,
        // and Unity gives the same one on every system.
        private const int TooManyOpenFiles = unchecked((int)0x80070004);

        private readonly IDownloadTransport _transport;
        private readonly IContentHasher _hasher;
        private readonly string _cacheDirectory;
        private readonly string _baseUrl;
        private readonly string _localBaseUrl;
        private readonly int _maxAttempts;
        // Bounds how many bundles are checked and unpacked at once (CPU-bound + holds a working buffer each) — a
        // count-based mem/CPU guard; leaves a core for the main thread.
        private readonly SemaphoreSlim _storeGate = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount - 1));
        // The cache files that are fetched or deleted just now, each with a task that ends when that is done. Its result is the
        // download, for those who waited for it. Static, because a preload and a load can use two provisioners on the same
        // cache.
        private static readonly ConcurrentDictionary<string, Task<Task>> s_turns = new ConcurrentDictionary<string, Task<Task>>();

        /// <param name="baseUrl">Origin for Remote (CDN) bundles.</param>
        /// <param name="localBaseUrl">
        /// Origin for <c>Local</c> (build-shipped) bundles — the content folder inside of the app as a fetchable
        /// URL. Null falls back to <paramref name="baseUrl"/>, so a remote-only catalog needs only the one origin.
        /// </param>
        /// <param name="hasher">Content hasher; null = SHA-256. MUST match the hasher the catalog was built with.</param>
        public BundleProvisioner(
            IDownloadTransport transport, string cacheDirectory, string baseUrl, string localBaseUrl = null,
            int maxAttempts = 3, IContentHasher hasher = null)
        {
            if (maxAttempts < 1) throw new ArgumentOutOfRangeException(nameof(maxAttempts));
            _transport = transport;
            _hasher = hasher ?? new Sha256ContentHasher();
            _cacheDirectory = cacheDirectory;
            _baseUrl = baseUrl;
            _localBaseUrl = localBaseUrl;
            _maxAttempts = maxAttempts;
        }

        /// <summary>The cache path of the ready-to-load (raw) bundle, named by its uncompressed content hash.</summary>
        public string GetCachePath(CatalogBundle bundle) =>
            Path.Combine(_cacheDirectory, string.IsNullOrEmpty(bundle.UncompressedHash) ? bundle.Hash : bundle.UncompressedHash);

        /// <summary>
        /// Ensures a verified, ready-to-load local copy of <paramref name="bundle"/> and returns its path. A present
        /// cache file (named by the uncompressed hash) is trusted without re-hashing. On a miss, downloads the stored
        /// object with retry, verifies it against <see cref="CatalogBundle.Hash"/>, then materializes the RAW bundle:
        /// uncompressed content is written as-is; compressed content is stream-decompressed in-flight (the compressed
        /// blob is never persisted → the cache stays 1×). The transport is only called on the thread of the caller; the
        /// work on the downloaded bytes is done beside it. When a bundle is asked for while its download runs, that one is
        /// waited for, and when it fails, all who waited get its error. Only when it is cancelled, the next of them begins a
        /// new one.
        /// </summary>
        public async Task<string> EnsureBundleAsync(CatalogBundle bundle, CancellationToken cancellationToken = default)
        {
            string loadable = GetCachePath(bundle);
            // Atomic writes mean a present file is complete; trust the content-addressed name (no per-launch re-hash).
            if (File.Exists(loadable)) return loadable;

            await InTurnAsync(loadable, isDownload: true, async () =>
            {
                if (!File.Exists(loadable)) await DownloadAsync(bundle, loadable, cancellationToken);
            }, cancellationToken);
            return loadable;
        }

        // One after the other for each cache file. A SemaphoreSlim would wake the next one through another thread, and a browser
        // has none. A download that waited for another one ends with the error of that one. With attempts of its own it would
        // tell the same much later, and the last of many after all the attempts of the others.
        private static async Task InTurnAsync(string loadablePath, bool isDownload, Func<Task> work, CancellationToken cancellationToken)
        {
            var turn = new TaskCompletionSource<Task>();
            while (!s_turns.TryAdd(loadablePath, turn.Task))
            {
                if (!s_turns.TryGetValue(loadablePath, out var before)) continue; // it is over just now
                await Task.WhenAny(before, Task.Delay(Timeout.Infinite, cancellationToken));
                cancellationToken.ThrowIfCancellationRequested();
                if (isDownload && before.Result.IsFaulted) await before.Result;
            }

            Task running = Task.CompletedTask;
            try
            {
                running = work();
                await running;
            }
            finally
            {
                s_turns.TryRemove(loadablePath, out _);
                turn.SetResult(isDownload ? running : Task.CompletedTask);
            }
        }

        private async Task DownloadAsync(CatalogBundle bundle, string loadablePath, CancellationToken cancellationToken)
        {
            // Local content ships in the build (StreamingAssets origin); remote content comes from the CDN.
            string origin = bundle.Local && !string.IsNullOrEmpty(_localBaseUrl) ? _localBaseUrl : _baseUrl;
            string url = CombineUrl(origin, bundle.Hash);
            Exception last = null;
            for (int attempt = 1; attempt <= _maxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    byte[] stored = await _transport.DownloadBytesAsync(url, cancellationToken);
                    await StoreBesideCallerAsync(bundle, stored, loadablePath, cancellationToken);
                    return;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (ContentDeliveryException e) when (!e.Retryable)
                {
                    throw; // fatal (no disk, corrupt archive) — don't waste the remaining attempts
                }
                catch (Exception e)
                {
                    last = e;
                }
            }
            throw new RetryCountExceededException(bundle.Name, _maxAttempts, url, last);
        }

        /// <summary>
        /// For a bundle whose file cannot be opened. A file with other bytes than its name says is deleted, so that the next
        /// <see cref="EnsureBundleAsync"/> fetches it again. So is one that cannot be read, unless only the app has too many
        /// files open. One with the right bytes stays: a download would bring the same ones, and without internet none at all.
        /// The files of a cache that is itself the place the bundles come from stay too, they are no downloads. An app without
        /// a server opens the bundles inside of it like that.
        /// </summary>
        /// <returns>Whether the next request can work, and a sentence for the error: what became of the file.</returns>
        public async Task<(bool Retryable, string Why)> DeleteDamagedAsync(CatalogBundle bundle)
        {
            if (IsTheCache(_localBaseUrl) || IsTheCache(_baseUrl)) return (false, "The file belongs to the app and stays.");
            string path = GetCachePath(bundle);
            (bool, string) end = default;
            await InTurnAsync(path, isDownload: false,
                () => RunBesideCaller(() => end = DeleteWhenDamaged(path), CancellationToken.None), CancellationToken.None);
            return end;
        }

        private bool IsTheCache(string origin) =>
            Uri.TryCreate(origin, UriKind.Absolute, out var url) && url.IsFile &&
            string.Equals(FullPath(url.LocalPath), FullPath(_cacheDirectory), StringComparison.Ordinal);

        private static string FullPath(string folder) =>
            Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // What cannot be read is of no use, and nothing else would ever take it away. When it was only for a moment, that costs
        // one more download.
        private (bool Retryable, string Why) DeleteWhenDamaged(string path)
        {
            if (!File.Exists(path)) return (true, "The file is gone, the next request fetches it again.");

            string damage = "has wrong bytes";
            try
            {
                if (string.Equals(_hasher.ComputeFile(path), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
                    return (false, "The file has the right bytes and stays.");
            }
            catch (Exception e) when (IsFileError(e))
            {
                if (e.HResult == TooManyOpenFiles) return (true, "The file cannot be read now (" + e.Message + ") and stays.");
                damage = "cannot be read (" + e.Message + ")";
            }

            try
            {
                File.Delete(path);
                return (true, "The file " + damage + " and is deleted, the next request fetches it again.");
            }
            catch (Exception e) when (IsFileError(e))
            {
                return (false, "The file " + damage + " and cannot be deleted: " + e.Message);
            }
        }

        private static bool IsFileError(Exception e) => e is IOException || e is UnauthorizedAccessException;

        // Hashing, unpacking and writing a large bundle takes longer than a frame, and the thread of the caller may be the
        // one that draws.
        private static Task RunBesideCaller(Action work, CancellationToken cancellationToken)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            work(); // a browser has no other thread, a Task.Run would never end there
            return Task.CompletedTask;
#else
            return Task.Run(work, cancellationToken);
#endif
        }

        private async Task StoreBesideCallerAsync(
            CatalogBundle bundle, byte[] stored, string loadablePath, CancellationToken cancellationToken)
        {
            await _storeGate.WaitAsync(cancellationToken);
            try
            {
                await RunBesideCaller(() => Store(bundle, stored, loadablePath), cancellationToken);
            }
            finally
            {
                _storeGate.Release();
            }
        }

        /// <summary>
        /// Checks the downloaded bytes and writes the ready-to-load (raw) bundle to <paramref name="loadablePath"/>.
        /// Uncompressed content is the bundle itself. Compressed content is decompressed by streaming the in-memory
        /// blob straight into the cache file (input + output streamed → low peak memory) — the compressed blob is
        /// never written to disk, so the cache is 1×. Before that a disk-capacity precheck runs against the uncompressed
        /// size the LZMA header declares.
        /// </summary>
        private void Store(CatalogBundle bundle, byte[] stored, string loadablePath)
        {
            if (File.Exists(loadablePath)) return; // an app can fill the folder by itself, with what it has inside
            if (!_hasher.Verify(stored, bundle.Hash)) throw new HashMismatchException(bundle.Name);

            if (bundle.Compression == BundleCompression.None)
            {
                WriteCache(loadablePath, file => file.Write(stored, 0, stored.Length));
                return;
            }

            EnsureDiskCapacity(Lzma.ReadUncompressedLength(stored), bundle.Name);
            try
            {
                using (var packed = new MemoryStream(stored, false))
                    WriteCache(loadablePath, file => Lzma.DecompressInto(packed, file));
            }
            catch (Exception e)
            {
                throw new DecompressionFailedException("Failed to decompress bundle '" + bundle.Name + "'.", e);
            }
        }

        // Refuse to decompress when the cache drive can't hold the result (re-adds old AssetSystem robustness).
        private void EnsureDiskCapacity(long needed, string bundleName)
        {
            long free;
            try
            {
                string root = Path.GetPathRoot(Path.GetFullPath(_cacheDirectory));
                free = new DriveInfo(root).AvailableFreeSpace;
            }
            catch
            {
                return; // can't determine free space → don't block on a guess
            }
            if (free < needed)
                throw new NotEnoughDiskCapacityException(
                    "Cannot cache bundle '" + bundleName + "': need " + needed + " bytes, " + free + " free.");
        }

        /// <summary>Ensures a whole dependency closure in dependencies-first order; returns each local path.</summary>
        public async Task<IReadOnlyList<string>> EnsureClosureAsync(
            IReadOnlyList<CatalogBundle> closure, CancellationToken cancellationToken = default)
        {
            var paths = new List<string>(closure.Count);
            for (int i = 0; i < closure.Count; i++)
                paths.Add(await EnsureBundleAsync(closure[i], cancellationToken));
            return paths;
        }

        // The bundle gets its name only when it is complete, so a file with that name can be trusted.
        private void WriteCache(string loadablePath, Action<Stream> write)
        {
            Directory.CreateDirectory(_cacheDirectory);
            string temp = loadablePath + ".tmp";
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write)) write(file);
            File.Move(temp, loadablePath);
        }

        private static string CombineUrl(string baseUrl, string name)
        {
            if (string.IsNullOrEmpty(baseUrl)) return name;
            return baseUrl.EndsWith("/", StringComparison.Ordinal) ? baseUrl + name : baseUrl + "/" + name;
        }
    }
}
