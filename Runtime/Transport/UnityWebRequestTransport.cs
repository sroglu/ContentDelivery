using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using PFound.ContentDelivery.Core;

namespace PFound.ContentDelivery.Transport
{
    /// <summary>
    /// Dependency-free <see cref="IDownloadTransport"/> over <see cref="UnityWebRequest"/>. The default
    /// transport and the supported path on WebGL (where BestHTTP is limited). Stays dumb: retry/backoff,
    /// hash verification and caching live above it in <see cref="BundleProvisioner"/>. Main-thread only
    /// (UnityWebRequest must be issued from the main thread).
    /// <para>
    /// Unity itself waits for ever for a server that has taken the connection and says nothing. So a request for which no
    /// byte arrives for a while is stopped here, and that is a <see cref="NetworkException"/>.
    /// </para>
    /// </summary>
    public sealed class UnityWebRequestTransport : IDownloadProgressTransport
    {
        // iOS opens 6 connections to a server and lets more requests to it wait inside of it, without a word. That wait would
        // count as silence of the server. So they wait here, and the clock of each begins when it is its turn. The file too is
        // only opened then: an app may not have many open at once. Each server has a line of its own, and so have the files of
        // the device: nobody waits for a server that he does not ask.
        private const int MostAtOnce = 6;
        private static readonly Dictionary<string, Line> s_lines = new Dictionary<string, Line>();

        // Each system says in another way that a file does not fit any more. They agree in how much room is left then: less
        // than one more piece of a download.
        private const long LeftWhenFull = 1 << 20;

        private readonly TimeSpan _silenceLimit;
        private readonly IDiskSpace _diskSpace;

        /// <param name="silenceLimit">A request for which no byte arrives for so long is stopped; null = 10 seconds.</param>
        /// <param name="diskSpace">Tells whether a file has failed because of a full disk; null = the device is asked.</param>
        public UnityWebRequestTransport(TimeSpan? silenceLimit = null, IDiskSpace diskSpace = null)
        {
            if (silenceLimit <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(silenceLimit));
            _silenceLimit = silenceLimit ?? TimeSpan.FromSeconds(10);
            _diskSpace = diskSpace ?? new DeviceDiskSpace();
        }

        // Without a reload of the domain, the requests of the last play mode never come back to give their places free.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ForgetLastPlayMode() => s_lines.Clear();

        public Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default) =>
            DownloadBytesAsync(url, null, cancellationToken);

        public Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default) =>
            DownloadToFileAsync(url, destinationPath, null, cancellationToken);

        public async Task<byte[]> DownloadBytesAsync(string url, IProgress<long> received, CancellationToken cancellationToken)
        {
            using (await WaitForPlaceAsync(url, cancellationToken))
            using (var request = UnityWebRequest.Get(url))
            {
                await ReceiveAsync(request, received, cancellationToken);
                return request.downloadHandler.data ?? Array.Empty<byte>(); // Unity has null for an empty file
            }
        }

        public async Task DownloadToFileAsync(
            string url, string destinationPath, IProgress<long> received, CancellationToken cancellationToken)
        {
            var dir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            // Stream straight to a temp file, then publish atomically so a cancelled/failed download
            // never leaves a partial file at the real path.
            string temp = destinationPath + ".tmp";
            using (await WaitForPlaceAsync(url, cancellationToken))
            try
            {
                using (var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET, CreateFile(temp), null))
                {
                    try
                    {
                        await ReceiveAsync(request, received, cancellationToken);
                    }
                    catch (NetworkException e) when (IsDiskFull(temp)) // asked while the piece still takes its room
                    {
                        throw DiskFull.Error(e.Message);
                    }
                }
                if (File.Exists(destinationPath)) File.Delete(destinationPath);
                File.Move(temp, destinationPath);
            }
            catch
            {
                if (File.Exists(temp)) File.Delete(temp);
                throw;
            }
        }

        // Unity calls every trouble with the file a wrong argument.
        private DownloadHandlerFile CreateFile(string path)
        {
            try
            {
                return new DownloadHandlerFile(path);
            }
            catch (ArgumentException e)
            {
                throw IsDiskFull(path) ? DiskFull.Error(e.Message) : new IOException(e.Message, e);
            }
        }

        private bool IsDiskFull(string path) =>
            _diskSpace.TryGetFree(Path.GetDirectoryName(path), out long free) && free < LeftWhenFull;

        private static async Task<Place> WaitForPlaceAsync(string url, CancellationToken cancellationToken)
        {
            string server = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : ""; // also "" for a jar:
            if (!s_lines.TryGetValue(server, out Line line)) s_lines.Add(server, line = new Line());
            while (line.Running >= MostAtOnce && !cancellationToken.IsCancellationRequested) await UniTask.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            return new Place(line);
        }

        private sealed class Line
        {
            public int Running;
        }

        /// <summary>One of the few that may ask a server at once. Disposing gives it to the next one.</summary>
        private readonly struct Place : IDisposable
        {
            private readonly Line _line;

            public Place(Line line)
            {
                _line = line;
                line.Running++;
            }

            public void Dispose() => _line.Running--;
        }

        // Throws when the request does not succeed. In every case it has ended by then, and nothing arrives any more.
        private async Task ReceiveAsync(UnityWebRequest request, IProgress<long> received, CancellationToken cancellationToken)
        {
            string url = request.url;
            var sent = request.SendWebRequest();
            var silence = Stopwatch.StartNew(); // a clock: frames can be slow, and there are none while the app sleeps
            ulong arrived = 0;
            bool isStopped = false;
            while (true)
            {
                bool isDone = sent.isDone; // asked before the bytes, so that the last ones are told too
                if (request.downloadedBytes > arrived)
                {
                    arrived = request.downloadedBytes;
                    silence.Restart();
                    if (received != null) received.Report((long)arrived);
                }
                if (isDone) break;

                if (!isStopped && (cancellationToken.IsCancellationRequested || silence.Elapsed >= _silenceLimit))
                {
                    request.Abort();
                    isStopped = true; // it needs a moment until it is done
                }
                await UniTask.Yield();
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (request.result == UnityWebRequest.Result.Success) return;
            throw new NetworkException("GET '" + url + "' failed: " +
                (isStopped ? "nothing has arrived for " + _silenceLimit.TotalSeconds + " seconds." : request.error));
        }
    }
}
