using System;
using System.Collections.Concurrent;
using System.IO;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// Trouble with a file that stops nobody: the app goes on without it, and nobody hears of it as an error. So that it is not
    /// lost it is said here, once for each file while the app runs: the same file is tried again at every start and download.
    /// The core knows no log, the layer of the engine gives it one.
    /// </summary>
    public static class FileTrouble
    {
        private static readonly ConcurrentDictionary<string, bool> s_told = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        private static Action<string> s_log = Console.Error.WriteLine; // for a program without an engine

        /// <summary>For the start of an app: from now on this log gets the trouble, and nothing counts as told yet.</summary>
        /// <param name="log">Is called on any thread.</param>
        public static void TellTo(Action<string> log)
        {
            s_log = log ?? throw new ArgumentNullException(nameof(log));
            s_told.Clear();
        }

        /// <param name="what">What cannot be done with it, for example "deleted".</param>
        internal static void Tell(string path, string what, Exception reason)
        {
            if (s_told.TryAdd(path, true)) s_log("'" + path + "' cannot be " + what + ": " + reason.Message);
        }

        /// <summary>
        /// Deletes a file that nobody needs, when it is there. One that cannot be deleted does no harm to the one who calls this.
        /// </summary>
        internal static void DeleteOrTell(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception e) when (FileError.Is(e))
            {
                Tell(path, "deleted", e);
            }
        }
    }
}
