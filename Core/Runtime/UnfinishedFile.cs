using System;
using System.IO;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// A file that is not finished yet has another name. So a file with the right name is whole and checked, however the app
    /// has ended while it was written.
    /// </summary>
    internal static class UnfinishedFile
    {
        private const string Ending = ".part";

        // The names that a piece can have: the one that a transport makes of ours, ours, and the one of earlier versions. In the
        // order in which a file gets them, so that LengthOf finds a file that is just being renamed.
        private static readonly string[] s_endings = { Ending + ".tmp", Ending, ".tmp" };

        /// <summary>The name of the file while it is written.</summary>
        public static string NameOf(string path) => path + Ending;

        /// <summary>The name that a piece gets when it is finished. A file that is no piece has it already.</summary>
        public static string FinishedNameOf(string file)
        {
            foreach (string ending in s_endings)
                if (file.EndsWith(ending, StringComparison.Ordinal)) return file.Substring(0, file.Length - ending.Length);
            return file;
        }

        /// <summary>
        /// Gives the finished file its name, in place of an older one. Its bytes go to the storage before that: when the
        /// battery is empty a moment later, the name must not be there without them.
        /// </summary>
        public static void Finish(string path)
        {
            using (var file = new FileStream(NameOf(path), FileMode.Open, FileAccess.Write)) file.Flush(true);
            if (File.Exists(path)) File.Delete(path);
            File.Move(NameOf(path), path);
        }

        /// <summary>How many bytes of the file have been written so far. 0 when nothing of it is there.</summary>
        public static long LengthOf(string path)
        {
            long bytes = 0;
            foreach (string ending in s_endings)
            {
                var piece = new FileInfo(path + ending); // asked once for both, it can be gone a moment later
                if (piece.Exists) bytes += piece.Length;
            }
            return bytes;
        }

        /// <summary>
        /// Takes away what is there of the unfinished file. What cannot be deleted does no harm: nobody reads it, and the next
        /// download writes over it or says why it cannot.
        /// </summary>
        public static void Delete(string path)
        {
            foreach (string ending in s_endings)
            {
                try
                {
                    if (File.Exists(path + ending)) File.Delete(path + ending);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
        }
    }
}
