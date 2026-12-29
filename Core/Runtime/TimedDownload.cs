using System;
using System.Threading;
using System.Threading.Tasks;

namespace PFound.ContentDelivery.Core
{
    /// <summary>A download that the start of an app waits for, so it may only take a certain time.</summary>
    internal static class TimedDownload
    {
        /// <summary>For callers that do not give a limit.</summary>
        public static readonly TimeSpan DefaultLimit = TimeSpan.FromSeconds(10);

        /// <summary>
        /// When the time is over, the download is cancelled and that is a <see cref="NetworkException"/>. Only a cancellation by
        /// the caller is one. Neither of them waits for a transport that does not listen. A limit of nothing or less is a time that
        /// was over before: nobody is asked.
        /// </summary>
        public static async Task<byte[]> GetBytesAsync(
            IDownloadTransport transport, string url, TimeSpan limit, CancellationToken cancellationToken)
        {
            if (limit <= TimeSpan.Zero) throw new NetworkException("no time is left for it");

            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Task<byte[]> download = transport.DownloadBytesAsync(url, stop.Token);
            await Task.WhenAny(download, Task.Delay(limit, stop.Token));

            // Cancelled here and not by a timer: a timer has a thread of its own, and a request may only be stopped on the thread
            // that has begun it. When the download has ended, this ends the delay.
            bool hasEnded = download.IsCompleted;
            stop.Cancel();
            if (hasEnded) return await download;

            // Nobody waits for it any more, so its error has to be looked at here. Otherwise it counts as a forgotten one.
            _ = download.ContinueWith(ended => ended.Exception, TaskContinuationOptions.OnlyOnFaulted);
            cancellationToken.ThrowIfCancellationRequested();
            throw new NetworkException("it did not come within " + limit.TotalSeconds + " seconds");
        }
    }
}
