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

        // What an app that was closed in the middle can leave: ours, the one that a transport has made of it, and the one of
        // earlier versions.
        private static readonly string[] s_leftovers = { Ending, Ending + ".tmp", ".tmp" };

        /// <summary>The name of the file while it is written.</summary>
        public static string NameOf(string path) => path + Ending;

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

        /// <summary>
        /// Takes away what is there of the unfinished file. What cannot be deleted does no harm: nobody reads it, and the next
        /// download writes over it or says why it cannot.
        /// </summary>
        public static void Delete(string path)
        {
            foreach (string ending in s_leftovers)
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
