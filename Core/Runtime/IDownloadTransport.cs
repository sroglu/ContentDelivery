using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// Thin HTTP fetch boundary. Retry/backoff, hash verification and caching live ABOVE this (in
    /// <see cref="BundleProvisioner"/>), so transports stay dumb and swappable: BestHTTP,
    /// UnityWebRequest, or a fake for tests.
    /// <para>
    /// What stands above relies on this: a cancelled download ends soon, and whoever waits for it knows that it is over. A
    /// file gets its name when all of it is there, until then it has <c>.tmp</c> behind its name, and a failed download
    /// leaves none (<see cref="TransportFile"/> writes it so). A full disk is an <see cref="IOException"/> that
    /// <see cref="DiskFull"/> knows.
    /// </para>
    /// </summary>
    public interface IDownloadTransport
    {
        Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken = default);
        Task DownloadToFileAsync(string url, string destinationPath, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// A transport that says how much has arrived while a download runs, so that a loading page can move while one large
    /// bundle comes. A transport without it works too, its bytes are only known at the end of each download.
    /// </summary>
    public interface IDownloadProgressTransport : IDownloadTransport
    {
        /// <param name="received">Is told how many bytes have arrived so far, each time that there are more, on the thread of the caller.</param>
        Task<byte[]> DownloadBytesAsync(string url, IProgress<long> received, CancellationToken cancellationToken);

        /// <param name="received">Is told how many bytes have arrived so far, each time that there are more, on the thread of the caller.</param>
        Task DownloadToFileAsync(string url, string destinationPath, IProgress<long> received, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Base for content-delivery failures. <see cref="Retryable"/> classifies whether retrying the operation
    /// could plausibly succeed (transient network / bad bytes) versus a fatal condition (no disk, corrupt
    /// archive, retries exhausted). See the typed subclasses in <c>ContentDeliveryExceptions.cs</c>.
    /// </summary>
    public class ContentDeliveryException : Exception
    {
        /// <summary>True if retrying the failed operation might succeed; false for fatal/terminal failures.</summary>
        public bool Retryable { get; }

        public ContentDeliveryException(string message, bool retryable = false) : base(message) { Retryable = retryable; }
        public ContentDeliveryException(string message, Exception inner, bool retryable = false) : base(message, inner) { Retryable = retryable; }
    }
}
