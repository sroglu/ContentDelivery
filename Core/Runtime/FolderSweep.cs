using System;
using System.Collections.Generic;
using System.IO;

namespace PFound.ContentDelivery.Core
{
    /// <summary>
    /// Makes a folder hold exactly the files that belong into it. What an earlier build has left in the content folder of
    /// the app is shipped with the app, for nobody.
    /// </summary>
    public static class FolderSweep
    {
        private const string MetaExtension = ".meta"; // Unity lays such a file beside every file and folder of a project

        /// <summary>
        /// Deletes everything in <paramref name="folder"/> except the files and folders named in <paramref name="keep"/> and
        /// their .meta files: other files, their .meta files, and other folders with all that is in them.
        /// </summary>
        public static void KeepOnly(string folder, ICollection<string> keep)
        {
            foreach (string path in Directory.GetFiles(folder))
                if (!keep.Contains(WithoutMeta(Path.GetFileName(path)))) File.Delete(path);
            foreach (string path in Directory.GetDirectories(folder))
                if (!keep.Contains(Path.GetFileName(path))) Directory.Delete(path, true);
        }

        // A .meta file belongs to the file or folder whose name it carries, so it stays and goes with that one.
        private static string WithoutMeta(string fileName) =>
            fileName.EndsWith(MetaExtension, StringComparison.Ordinal)
                ? fileName.Substring(0, fileName.Length - MetaExtension.Length)
                : fileName;
    }
}
