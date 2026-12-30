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
    /// Turns a catalog bundle into a verified, ready-to-load local file: the one inside of the app, a download that is there, or
    /// a new download (<see cref="BundlePlaces"/>). Content-addressed: the bundle's
    /// <see cref="CatalogBundle.Hash"/> is the remote object name (download + verify target), and the cache file is
    /// named by <see cref="CatalogBundle.UncompressedHash"/> — so the cache holds the RAW bundle exactly once (1×),
    /// even for compressed content: the compressed blob is verified and decompressed in-flight, never persisted.
    /// A present cache file is trusted by its content-addressed name (no per-launch re-hash of a large bundle): what is not
    /// whole and checked yet has another one (<see cref="UnfinishedFile"/>).
    /// Download is the one external boundary, so retry/backoff + hash verification concentrate here; transports stay dumb.
    /// </summary>
    public sealed class BundleProvisioner
    {
        // The app can open no file at all then, so that says nothing about the one that it wanted. It is the number of Windows,
        // and Unity gives the same one on every system.
        private const int TooManyOpenFiles = unchecked((int)0x80070004);

        private readonly IDownloadTransport _transport;
        private readonly IContentHasher _hasher;
        private readonly string _baseUrl;
        private readonly int _maxAttempts;
        private readonly IDiskSpace _diskSpace;
        private readonly Func<Exception> _findObstacle;
        // Bounds how many bundles are checked and unpacked at once (CPU-bound + holds a working buffer each) — a
        // count-based mem/CPU guard; leaves a core for the main thread.
        private readonly SemaphoreSlim _storeGate = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount - 1));
        // The cache files that are fetched or deleted just now. Static, because a preload and a load can use two provisioners on
        // the same cache.
        private static readonly ConcurrentDictionary<string, Turn> s_turns = new ConcurrentDictionary<string, Turn>();
        private static readonly IProgress<long> s_nobody = new Progress<long>(); // for those who do not want to know

        /// <param name="places">Where the bundles are, and where the downloads go.</param>
        /// <param name="baseUrl">The folder of the bundles on the server; empty = there is no server.</param>
        /// <param name="hasher">Content hasher; null = SHA-256. MUST match the hasher the catalog was built with.</param>
        /// <param name="diskSpace">Says how much room there is; null = .NET is asked, which has no answer on a tablet.</param>
        /// <param name="findObstacle">
        /// Asked before each attempt of a download, on the thread of the caller. The error it gives is the one of that attempt, and
        /// the server is not asked; with null as the answer nothing is in the way. Null = nothing ever is.
        /// </param>
        public BundleProvisioner(
            IDownloadTransport transport, BundlePlaces places, string baseUrl,
            int maxAttempts = 3, IContentHasher hasher = null, IDiskSpace diskSpace = null, Func<Exception> findObstacle = null)
        {
            if (maxAttempts < 1) throw new ArgumentOutOfRangeException(nameof(maxAttempts));
            Places = places ?? throw new ArgumentNullException(nameof(places));
            _transport = transport;
            _hasher = hasher ?? new Sha256ContentHasher();
            _baseUrl = baseUrl;
            _maxAttempts = maxAttempts;
            _diskSpace = diskSpace ?? new DriveDiskSpace();
            _findObstacle = findObstacle ?? (() => null);
        }

        /// <summary>Where the bundles are.</summary>
        public BundlePlaces Places { get; }

        /// <summary>The file that a download of the bundle makes, named by its uncompressed content hash.</summary>
        public string GetCachePath(CatalogBundle bundle) => Places.PathOfDownload(bundle);

        /// <summary>
        /// Ensures a verified, ready-to-load local file of <paramref name="bundle"/> and returns its path. What lies inside of the
        /// app is opened there, it is never copied. A present
        /// cache file (named by the uncompressed hash) is trusted without re-hashing. On a miss, downloads the stored
        /// object with retry, verifies it against <see cref="CatalogBundle.Hash"/>, then materializes the RAW bundle:
        /// uncompressed content goes straight into a file and is checked there, so it is never in memory as a whole;
        /// compressed content is stream-decompressed in-flight (the compressed blob is never persisted → the cache stays
        /// 1×). The transport is only called on the thread of the caller; the work on the downloaded bytes is done beside
        /// it. When a bundle is asked for while its download runs, that one is waited for, and when it fails, all who waited
        /// get its error. Only when it is cancelled, the next of them begins a new one.
        /// <para>
        /// However it ends, nothing half is left behind. A device without room is a
        /// <see cref="NotEnoughDiskCapacityException"/>: before the download when the size of the bundle is known, otherwise
        /// as soon as the device is full. It is not tried again. Neither is a missing bundle of an app without a server.
        /// </para>
        /// </summary>
        public Task<string> EnsureBundleAsync(CatalogBundle bundle, CancellationToken cancellationToken = default) =>
            EnsureBundleAsync(bundle, null, cancellationToken);

        /// <param name="received">
        /// Is told how many bytes of the stored object have arrived so far, also while somebody else downloads the bundle. A new
        /// attempt begins with none. Null when nobody wants to know.
        /// </param>
        public async Task<string> EnsureBundleAsync(CatalogBundle bundle, IProgress<long> received, CancellationToken cancellationToken)
        {
            // Atomic writes mean a present file is complete; trust the content-addressed name (no per-launch re-hash).
            if (Places.Find(bundle, out string loadable) != BundlePlace.Missing) return loadable;
            if (AssetBundleLayout.IsOfflineBaseUrl(_baseUrl))
                throw new ContentDeliveryException(
                    "The bundle '" + bundle.Name + "' lies neither in the app nor among its downloads, and there is no server address.");

            await InTurnAsync(loadable, isDownload: true, received ?? s_nobody, async turn =>
            {
                if (!File.Exists(loadable)) await DownloadAsync(bundle, loadable, turn, cancellationToken);
            }, cancellationToken);
            return loadable;
        }

        // One after the other for each cache file. A SemaphoreSlim would wake the next one through another thread, and a browser
        // has none. A download that waited for another one ends with the error of that one. With attempts of its own it would
        // tell the same much later, and the last of many after all the attempts of the others.
        private static async Task InTurnAsync(
            string loadablePath, bool isDownload, IProgress<long> received, Func<Turn, Task> work, CancellationToken cancellationToken)
        {
            var turn = new Turn(received);
            while (!s_turns.TryAdd(loadablePath, turn))
            {
                if (!s_turns.TryGetValue(loadablePath, out Turn before)) continue; // it is over just now
                Task end = await before.WaitAsync(received, cancellationToken);
                if (isDownload && end.IsFaulted) await end;
            }

            Task running = Task.CompletedTask;
            try
            {
                running = work(turn);
                await running;
            }
            finally
            {
                EndTurn(loadablePath, turn, isDownload ? running : Task.CompletedTask);
            }
        }

        // First the place, then the word: who has waited for the end takes the place at once, in the middle of this. While it is
        // taken he would ask for it for ever.
        private static void EndTurn(string path, Turn turn, Task download)
        {
            s_turns.TryRemove(path, out _);
            turn.End(download);
        }

        /// <summary>
        /// The work on one cache file, for all who want this file meanwhile. What arrives is told to it and not only to the one
        /// who has begun the download: a bundle that comes is no stalled one for the others either.
        /// </summary>
        private sealed class Turn : IProgress<long>
        {
            private readonly IProgress<long> _received; // of the one who has begun
            private readonly TaskCompletionSource<Task> _end = new TaskCompletionSource<Task>();
            private TaskCompletionSource<bool> _more = new TaskCompletionSource<bool>(); // a new one each time that bytes arrive
            private long _arrived;

            public Turn(IProgress<long> received) { _received = received; }

            public void Report(long bytes)
            {
                _received.Report(bytes);
                Volatile.Write(ref _arrived, bytes);
                Interlocked.Exchange(ref _more, new TaskCompletionSource<bool>()).SetResult(true);
            }

            /// <param name="download">For those who waited for it: its error is theirs too.</param>
            public void End(Task download) => _end.SetResult(download);

            /// <summary>
            /// Waits for the end and returns the download. Everybody who waits is woken and then looks for himself. So he hears
            /// of the bytes on his own thread, and nothing any more when he has left.
            /// </summary>
            public async Task<Task> WaitAsync(IProgress<long> received, CancellationToken cancellationToken)
            {
                Task left = Task.Delay(Timeout.Infinite, cancellationToken);
                while (true)
                {
                    // Both are asked before the number: what comes a moment later is told in the next round.
                    Task more = Volatile.Read(ref _more).Task;
                    bool hasEnded = _end.Task.IsCompleted;
                    long arrived = Volatile.Read(ref _arrived);
                    if (arrived > 0) received.Report(arrived);
                    if (hasEnded) return _end.Task.Result;

                    await Task.WhenAny(_end.Task, more, left);
                    cancellationToken.ThrowIfCancellationRequested();
                }
            }
        }

        private async Task DownloadAsync(
            CatalogBundle bundle, string loadablePath, IProgress<long> received, CancellationToken cancellationToken)
        {
            string url = AssetBundleLayout.CombineUrl(_baseUrl, AssetBundleLayout.NameOnServer(bundle));
            UnfinishedFile.Delete(loadablePath); // of a run that was cut off: it is never used, and it takes room
            Exception last = null;
            for (int attempt = 1; attempt <= _maxAttempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    Exception obstacle = _findObstacle() ?? FindLackOfRoom(bundle.SizeBytes, "The bundle '" + bundle.Name + "'");
                    if (obstacle != null) throw obstacle;
                    Directory.CreateDirectory(Places.DownloadsFolder);
                    if (bundle.Compression == BundleCompression.None)
                        await FetchPlainAsync(bundle, url, loadablePath, received, cancellationToken);
                    else
                        await FetchPackedAsync(bundle, url, loadablePath, received, cancellationToken);
                    return;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw; // any other one is the transport giving up, and that is a failed attempt
                }
                catch (ContentDeliveryException e) when (!e.Retryable)
                {
                    throw; // fatal (no disk, corrupt archive) — don't waste the remaining attempts
                }
                catch (IOException e) when (DiskFull.IsReasonFor(e))
                {
                    throw new NotEnoughDiskCapacityException("The device is full, the bundle '" + bundle.Name + "' does not fit.", e);
                }
                catch (Exception e)
                {
                    last = e;
                }
                finally
                {
                    UnfinishedFile.Delete(loadablePath);
                }
            }
            throw new RetryCountExceededException(bundle.Name, _maxAttempts, url, last);
        }

        // The stored object is the bundle itself: it goes straight into a file, however large it is, and is checked there.
        private async Task FetchPlainAsync(
            CatalogBundle bundle, string url, string loadablePath, IProgress<long> received, CancellationToken cancellationToken)
        {
            string file = UnfinishedFile.NameOf(loadablePath);
            if (_transport is IDownloadProgressTransport watched)
                await watched.DownloadToFileAsync(url, file, received, cancellationToken);
            else
                await _transport.DownloadToFileAsync(url, file, cancellationToken);
            received.Report(new FileInfo(file).Length);

            await StoreBesideCallerAsync(() =>
            {
                if (!HasHash(file, bundle.Hash)) throw new HashMismatchException(bundle.Name);
                Finish(loadablePath);
            }, cancellationToken);
        }

        // The stored object is packed: it stays in memory and is unpacked straight into the file (input and output streamed →
        // low peak memory). It is never written to disk itself, so the cache is 1×.
        private async Task FetchPackedAsync(
            CatalogBundle bundle, string url, string loadablePath, IProgress<long> received, CancellationToken cancellationToken)
        {
            byte[] stored = _transport is IDownloadProgressTransport watched
                ? await watched.DownloadBytesAsync(url, received, cancellationToken)
                : await _transport.DownloadBytesAsync(url, cancellationToken);
            received.Report(stored.Length);

            // The room is asked here, because Android only answers the caller's thread.
            if (!_diskSpace.TryGetFree(Places.DownloadsFolder, out long free)) free = long.MaxValue;
            await StoreBesideCallerAsync(() =>
            {
                if (!_hasher.Verify(stored, bundle.Hash)) throw new HashMismatchException(bundle.Name);
                Unpack(bundle, stored, UnfinishedFile.NameOf(loadablePath), free);
                Finish(loadablePath);
            }, cancellationToken);
        }

        private static void Unpack(CatalogBundle bundle, byte[] stored, string path, long free)
        {
            try
            {
                // The archive says how large it is unpacked. The codec counts that in an int, so what says more is no archive, and
                // not one that is too large for the device.
                int unpacked = checked((int)Lzma.ReadUncompressedLength(stored));
                if (free < unpacked) throw LackOfRoom("The bundle '" + bundle.Name + "', unpacked,", unpacked, free);

                using (var packed = new MemoryStream(stored, false))
                using (var file = new FileStream(path, FileMode.Create, FileAccess.Write))
                    Lzma.DecompressInto(packed, file);
            }
            catch (Exception e) when (!(FileError.Is(e) || e is NotEnoughDiskCapacityException))
            {
                throw new DecompressionFailedException("Failed to decompress bundle '" + bundle.Name + "'.", e);
            }
        }

        // On a computer two programs can have the same folder: the editor and the app, or the app twice. When the other one was
        // faster, its file is good, and it may be open.
        private static void Finish(string loadablePath)
        {
            if (!File.Exists(loadablePath)) UnfinishedFile.Finish(loadablePath);
        }

        /// <summary>
        /// Takes away the pieces of these bundles whose download was cut off, also when none of them can be downloaded now. They
        /// take room, and nobody goes on with them. A piece that is written just now is none of them.
        /// </summary>
        internal void DeleteLeftovers(IReadOnlyList<CatalogBundle> bundles)
        {
            foreach (var bundle in bundles)
            {
                string path = GetCachePath(bundle);
                var turn = new Turn(s_nobody);
                if (!s_turns.TryAdd(path, turn)) continue; // somebody works on it, so the piece is his
                try
                {
                    UnfinishedFile.Delete(path);
                }
                finally
                {
                    EndTurn(path, turn, Task.CompletedTask);
                }
            }
        }

        /// <summary>The room that the unfinished file of a bundle has already.</summary>
        internal long LengthOfPiece(CatalogBundle bundle) => UnfinishedFile.LengthOf(GetCachePath(bundle));

        /// <summary>
        /// The error for something that does not fit on the device, so that it can be told before the download. Null when it fits,
        /// and when the size (0) or the free room is not known.
        /// </summary>
        internal Exception FindLackOfRoom(long needed, string what) =>
            needed > 0 && _diskSpace.TryGetFree(Places.DownloadsFolder, out long free) && free < needed ? LackOfRoom(what, needed, free) : null;

        private static Exception LackOfRoom(string what, long needed, long free) =>
            new NotEnoughDiskCapacityException(what + " needs " + needed + " bytes, and only " + free + " are free.");

        /// <summary>
        /// For a bundle whose file cannot be opened. A file with other bytes than its name says is deleted, so that the next
        /// <see cref="EnsureBundleAsync"/> fetches it again. So is one that cannot be read, unless only the app has too many
        /// files open. One with the right bytes stays: a download would bring the same ones, and without internet none at all.
        /// Nothing inside of the app is ever deleted, there it only says whether the file is damaged.
        /// </summary>
        /// <returns>Whether the next request can work, and a sentence for the error: what became of the file.</returns>
        public async Task<(bool Retryable, string Why)> DeleteDamagedAsync(CatalogBundle bundle)
        {
            if (Places.Find(bundle, out string inTheApp) == BundlePlace.InTheApp)
                return await LookInTheAppAsync(inTheApp, AssetBundleLayout.NameOfDownload(bundle));
            string path = GetCachePath(bundle);
            (bool, string) end = default;
            await InTurnAsync(path, isDownload: false, s_nobody,
                _ => BesideCaller.RunAsync(() => end = DeleteWhenDamaged(path), CancellationToken.None), CancellationToken.None);
            return end;
        }

        private async Task<(bool Retryable, string Why)> LookInTheAppAsync(string path, string hash)
        {
            const string WhatToDo = "it has to be installed again, or its content has to be built again.";
            if (AssetBundleLayout.IsUrl(path)) // .NET cannot read it there, so nobody knows whether it is whole
                return (false, "It lies inside of the app. Either a bundle with this name is open already, then Unity says so in the log. " +
                               "Or the app itself is damaged: " + WhatToDo);

            (bool IsDamaged, bool Retryable, string Finding) file = default;
            await BesideCaller.RunAsync(() => file = Look(path, hash), CancellationToken.None);
            return file.IsDamaged
                ? (false, "It lies inside of the app. " + file.Finding + ". The app itself is damaged: " + WhatToDo)
                : (file.Retryable, "It lies inside of the app. " + file.Finding);
        }

        // What cannot be read is of no use, and nothing else would ever take it away. When it was only for a moment, that costs
        // one more download.
        private (bool Retryable, string Why) DeleteWhenDamaged(string path)
        {
            if (!File.Exists(path)) return (true, "The file is gone, the next request fetches it again.");

            var (isDamaged, retryable, finding) = Look(path, Path.GetFileName(path));
            if (!isDamaged) return (retryable, finding);
            try
            {
                File.Delete(path);
                return (true, finding + " and is deleted, the next request fetches it again.");
            }
            catch (Exception e) when (FileError.Is(e))
            {
                return (false, finding + " and cannot be deleted: " + e.Message);
            }
        }

        // Whether the file is the reason why Unity opens nothing. There are others, and then a new file would not help.
        private (bool IsDamaged, bool Retryable, string Finding) Look(string path, string hash)
        {
            try
            {
                return HasHash(path, hash)
                    ? (false, false, "The file has the right bytes and stays. Unity says in the log what is wrong, " +
                                     "for example that a bundle with this name is open already.")
                    : (true, false, "The file has wrong bytes");
            }
            catch (Exception e) when (FileError.Is(e))
            {
                return e.HResult == TooManyOpenFiles
                    ? (false, true, "The file cannot be read now (" + e.Message + ") and stays.")
                    : (true, false, "The file cannot be read (" + e.Message + ")");
            }
        }

        private bool HasHash(string path, string hash) =>
            string.Equals(_hasher.ComputeFile(path), hash, StringComparison.OrdinalIgnoreCase);

        private async Task StoreBesideCallerAsync(Action work, CancellationToken cancellationToken)
        {
            await _storeGate.WaitAsync(cancellationToken);
            try
            {
                await BesideCaller.RunAsync(work, cancellationToken);
            }
            finally
            {
                _storeGate.Release();
            }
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
    }
}
