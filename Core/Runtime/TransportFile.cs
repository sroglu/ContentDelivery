using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// Writes a file as <see cref="IDownloadTransport"/> asks it of every transport: under another name until all of it is there.
    /// So a download that is cancelled or fails leaves nothing, and never a half file under the real name.
    /// </summary>
    public static class TransportFile
    {
        internal const string Ending = ".tmp";

        /// <summary>Makes the folder too when it is not there, and takes the place of an older file.</summary>
        /// <param name="write">Writes the whole file under the name that it is given.</param>
        public static async Task WriteAsync(string destinationPath, Func<string, Task> write)
        {
            string folder = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            string unfinished = destinationPath + Ending;
            try
            {
                await write(unfinished);
                if (File.Exists(destinationPath)) File.Delete(destinationPath);
                File.Move(unfinished, destinationPath);
            }
            catch
            {
                FileTrouble.DeleteOrTell(unfinished); // the error of the download is the one that counts
                throw;
            }
        }

        /// <summary>For a transport that has the whole file in memory.</summary>
        public static Task WriteAsync(string destinationPath, byte[] bytes) => WriteAsync(destinationPath, path =>
            BesideCaller.RunAsync(() => File.WriteAllBytes(path, bytes), CancellationToken.None));
    }
}
